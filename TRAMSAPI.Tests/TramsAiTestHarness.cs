using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TRAMSAPI.Application;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Uploads;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;
using TRAMSAPI.Infrastructure;
using TRAMSAPI.Infrastructure.Persistence;

namespace TRAMSAPI.Tests;

public sealed class MutableTestCurrentUser : ICurrentUser
{
    public long? UserId { get; set; }
    public long? TenantId { get; set; }
    public long? RequestedHeaderTenantId { get; set; }
    public bool IsSystemUser { get; set; }
    public string? Name { get; set; } = "Test User";
    public string? Email { get; set; } = "test@trams.local";
    public string? PhoneNo { get; set; } = "9000000001";
    public string? IpAddress { get; set; } = "127.0.0.1";
    public string? DeviceInfo { get; set; } = "xUnit-Test";
    public IReadOnlyList<string> Roles { get; set; } = Array.Empty<string>();
    public bool IsAuthenticated { get; set; } = true;
    public bool IsInRole(string roleName) => Roles.Any(r => string.Equals(r, roleName, StringComparison.OrdinalIgnoreCase));

    public void ActAs(long tenantId, long userId, string name, params string[] roles)
    {
        TenantId = tenantId;
        UserId = userId;
        IsSystemUser = false;
        Name = name;
        Roles = roles;
        IsAuthenticated = true;
    }
}

public sealed class TestEventBusRecorder : IBackgroundWriteQueue
{
    public ConcurrentBag<DataAudit> Audits { get; } = new();
    public ConcurrentBag<string> MediaCleanups { get; } = new();

    public void PublishDataAudits(IReadOnlyList<DataAudit> audits)
    {
        foreach (var a in audits) Audits.Add(a);
    }

    public void EnqueueDataAudits(IReadOnlyList<DataAudit> audits) => PublishDataAudits(audits);
    public void PublishLoginHistory(UserLoginHistory history) { }
    public void EnqueueLoginHistory(UserLoginHistory history) { }
    public void PublishErrorLog(ErrorLog errorLog) { }
    public void PublishMediaCleanup(IReadOnlyList<string> cloudinaryUrls)
    {
        foreach (var u in cloudinaryUrls) MediaCleanups.Add(u);
    }
    public void PublishTenantCacheWarmup(long tenantId) { }
}

public sealed class FakeAiEngineClient : IAiEngineClient
{
    public Queue<Func<AiEngineChatTurnRequestDto, AiEngineChatTurnResponseDto>> ChatTurns { get; } = new();
    public List<AiEngineChatTurnRequestDto> CapturedChatRequests { get; } = new();
    public Func<AiEngineMeterRequestDto, AiEngineMeterResponseDto>? MeterHandler { get; set; }
    public Func<AiEngineAssetEnrichRequestDto, AiEngineAssetEnrichResponseDto>? EnrichHandler { get; set; }
    public int HealthCheckCallCount { get; private set; }
    public bool LastHealthProbeRequested { get; private set; }

    public IReadOnlyList<AiProviderInfoDto> Providers { get; set; } = new List<AiProviderInfoDto>
    {
        new() { ProviderKey = "gemini", DisplayName = "Google Gemini", ModelName = "gemini-2.5-flash", Enabled = true, SupportsVision = true, SupportsTools = true },
        new() { ProviderKey = "openai", DisplayName = "OpenAI", ModelName = "gpt-4.1-mini", Enabled = false, SupportsVision = true, SupportsTools = true, Reason = "Disabled until OPENAI_API_KEY is configured." }
    };

    public Task<IReadOnlyList<AiProviderInfoDto>> GetProvidersAsync(CancellationToken ct = default) =>
        Task.FromResult(Providers);

    public Task<AiEngineChatTurnResponseDto> RunChatTurnAsync(AiEngineChatTurnRequestDto request, CancellationToken ct = default)
    {
        CapturedChatRequests.Add(request);
        if (ChatTurns.Count > 0)
        {
            return Task.FromResult(ChatTurns.Dequeue().Invoke(request));
        }
        return Task.FromResult(new AiEngineChatTurnResponseDto
        {
            Status = "final_answer",
            Reply = "Default fake answer.",
            DetectedLanguage = request.Language,
            Usage = new AiEngineUsageDto
            {
                ProviderKey = "gemini",
                ModelName = "gemini-2.5-flash",
                PromptTokens = 50,
                CompletionTokens = 20,
                TotalTokens = 70,
                EstimatedCostUsd = 0.0001m,
                LatencyMs = 45
            }
        });
    }

    public Task<AiEngineMeterResponseDto> ExtractMeterAsync(AiEngineMeterRequestDto request, CancellationToken ct = default)
    {
        if (MeterHandler != null)
            return Task.FromResult(MeterHandler(request));

        return Task.FromResult(new AiEngineMeterResponseDto
        {
            MeterType = "odometer",
            ReadingValue = 14250,
            Unit = "km",
            Confidence = 0.94,
            VehicleHint = request.VehicleHint,
            DetectedText = "ODO 14250 km",
            RequiresReview = true,
            Usage = new AiEngineUsageDto
            {
                ProviderKey = "gemini",
                ModelName = "gemini-2.5-flash",
                PromptTokens = 120,
                CompletionTokens = 30,
                TotalTokens = 150,
                EstimatedCostUsd = 0.0002m,
                LatencyMs = 110
            }
        });
    }

    public Task<AiEngineAssetEnrichResponseDto> EnrichAssetAsync(AiEngineAssetEnrichRequestDto request, CancellationToken ct = default)
    {
        if (EnrichHandler != null)
            return Task.FromResult(EnrichHandler(request));

        return Task.FromResult(new AiEngineAssetEnrichResponseDto
        {
            AssetKind = request.AssetKind == "implement" ? "implement" : "vehicle",
            VehicleNumber = request.VehicleNumber,
            RtoState = request.VehicleNumber?.StartsWith("TN", StringComparison.OrdinalIgnoreCase) == true ? "Tamil Nadu" : null,
            RtoOffice = request.VehicleNumber?.StartsWith("TN36", StringComparison.OrdinalIgnoreCase) == true ? "Gobichettipalayam" : null,
            BrandName = request.BrandName ?? "Swaraj",
            ModelName = request.ModelName ?? "855 FE",
            VehicleCategoryName = "Tractor",
            VehicleTypeName = "Tractor",
            FuelTypeName = request.FuelName ?? "Diesel",
            SupportsImplements = true,
            RecommendedTopSpeed = 33m,
            Confidence = 0.92,
            ContributingProviders = new List<string> { "trams-kb", "gemini" },
            Usage = new AiEngineUsageDto
            {
                ProviderKey = "gemini",
                ModelName = "gemini-3.5-flash-lite",
                PromptTokens = 60,
                CompletionTokens = 25,
                TotalTokens = 85
            }
        });
    }

    public Task<IReadOnlyList<AiOpenDataSourceItemDto>> GetOpenDataCatalogAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<AiOpenDataSourceItemDto>>(new List<AiOpenDataSourceItemDto>
        {
            new() { SourceId = "open-meteo", Name = "Open-Meteo", Category = "Weather", Auth = "No API Key", Benefit = "Weather & field advisory", ExamplePrompt = "Coimbatore weather today" }
        });

    public Task<AiExcelAnalyzeResponseDto> AnalyzeExcelAsync(AiEngineExcelAnalyzeRequestDto request, CancellationToken ct = default) =>
        Task.FromResult(new AiExcelAnalyzeResponseDto
        {
            FileName = request.FileName,
            Sheets = new List<string> { "Sheet1" },
            SelectedSheet = "Sheet1",
            DetectedModule = request.TargetModule ?? "expenses",
            ModuleLabel = "Expenses",
            RequiredMenuKey = "expenses",
            Columns = new List<string> { "Title", "Amount" },
            Rows = new List<AiExcelParsedRowDto>
            {
                new()
                {
                    RowIndex = 1,
                    Mapped = new Dictionary<string, object?> { ["title"] = "Diesel Fill", ["amount"] = 2500m },
                    IsValid = true
                }
            },
            TotalRows = 1,
            ValidRows = 1,
            InvalidRows = 0
        });

    public Task<AiOpenDataLookupResponseDto> LookupOpenDataAsync(AiOpenDataLookupRequestDto request, CancellationToken ct = default) =>
        Task.FromResult(new AiOpenDataLookupResponseDto
        {
            Found = true,
            SourceId = request.Kind,
            SourceName = "Open-Source Fake",
            Title = request.Query
        });

    public Task<AiKeepAliveStatusDto> CheckHealthAndWakeAsync(bool probeProvider = false, CancellationToken ct = default)
    {
        HealthCheckCallCount++;
        LastHealthProbeRequested = probeProvider;
        return Task.FromResult(new AiKeepAliveStatusDto
        {
            ServiceUrl = "https://tramsai.example.local",
            IsReachable = true,
            Status = "Ready",
            LatencyMs = 35,
            RagChunksLoaded = 18,
            EnabledProviders = new List<string> { "gemini", "openai" },
            FailoverEnabled = true,
            CheckedAtUtc = DateTime.UtcNow,
            ActiveProviderKey = probeProvider ? "gemini" : null,
            ActiveModelName = probeProvider ? "gemini-3.5-flash-lite" : null,
            ProbeReply = probeProvider ? "OK" : null,
            Message = probeProvider ? "TRAMSAI awake & AI probe answered via gemini." : "TRAMSAI awake & internal warmup verified."
        });
    }
}

public sealed class FakeCloudinaryService : ICloudinaryService
{
    public bool IsPrivateFolder(string folder) => true;

    public Task<UploadResultDto> UploadAsync(
        Stream fileStream, string fileName, string contentType, long fileLength, long tenantId, string folder,
        bool? isPrivate = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(new UploadResultDto
        {
            Url = $"https://res.cloudinary.com/demo/image/authenticated/{folder}/{tenantId}/{fileName}",
            PublicId = $"{folder}/{tenantId}/{Guid.NewGuid():N}",
            ResourceType = "image",
            DeliveryType = "authenticated",
            IsPrivate = true,
            Bytes = fileLength
        });

    public Task<UploadResultDto> UploadAsync(
        FileUploadInput file, long tenantId, string folder, bool? isPrivate = null, CancellationToken cancellationToken = default) =>
        UploadAsync(file.Stream, file.FileName, file.ContentType, file.Length, tenantId, folder, isPrivate, cancellationToken);

    public string? GetAccessibleUrl(string? storedUrl, int? expiryMinutes = null) => storedUrl;
    public Task<bool> DeleteByPublicIdAsync(string publicId, string? resourceType = null, string? deliveryType = null, CancellationToken cancellationToken = default) => Task.FromResult(true);
    public Task DeleteByUrlSafeAsync(string? url, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public CloudinaryAssetInfo? TryExtractAssetInfoFromUrl(string? url) => null;
}

public sealed class TramsAiTestHarness : IDisposable
{
    public ServiceProvider Provider { get; }
    public IServiceScope Scope { get; }
    public ApplicationDbContext Db { get; }
    public MutableTestCurrentUser CurrentUser { get; }
    public FakeAiEngineClient FakeEngine { get; }
    public TestEventBusRecorder EventBus { get; }

    public TramsAiTestHarness()
    {
        var dbName = $"trams_ai_test_{Guid.NewGuid():N}";
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Host=127.0.0.1;Database=unused_inmemory",
                ["JwtSettings:SecretKey"] = "unit-test-jwt-secret-key-minimum-32-chars",
                ["AiSettings:ServiceUrl"] = "http://127.0.0.1:8000",
                ["AiSettings:MaxHistoryMessages"] = "20",
                ["AiSettings:MaxToolHops"] = "4",
                ["AiSettings:ProposalExpiryMinutes"] = "10",
                ["AiSettings:RetentionDays"] = "90"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddLogging();
        services.AddMemoryCache();
        services.AddApplicationServices();
        services.AddInfrastructureServices(config);

        var toRemove = services
            .Where(d =>
                d.ServiceType == typeof(DbContextOptions<ApplicationDbContext>) ||
                d.ServiceType == typeof(DbContextOptions) ||
                d.ServiceType == typeof(ApplicationDbContext) ||
                d.ServiceType == typeof(Microsoft.EntityFrameworkCore.Storage.IDatabaseProvider) ||
                (d.ServiceType.FullName?.Contains("DbContextOptionsConfiguration", StringComparison.OrdinalIgnoreCase) ?? false) ||
                (d.ServiceType.Assembly.GetName().Name?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) ?? false) ||
                (d.ImplementationType?.Assembly.GetName().Name?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) ?? false) ||
                (d.ImplementationInstance?.GetType().Assembly.GetName().Name?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) ?? false))
            .ToList();
        foreach (var d in toRemove) services.Remove(d);

        services.AddDbContext<ApplicationDbContext>(opt =>
            opt.UseInMemoryDatabase(dbName)
               .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning)));

        CurrentUser = new MutableTestCurrentUser();
        FakeEngine = new FakeAiEngineClient();
        EventBus = new TestEventBusRecorder();

        services.Replace(ServiceDescriptor.Singleton<ICurrentUser>(CurrentUser));
        services.Replace(ServiceDescriptor.Singleton<IBackgroundWriteQueue>(EventBus));
        services.Replace(ServiceDescriptor.Singleton<ITramsEventBus>(EventBus));
        services.Replace(ServiceDescriptor.Singleton<IAiEngineClient>(FakeEngine));
        services.Replace(ServiceDescriptor.Singleton<ICloudinaryService, FakeCloudinaryService>());

        Provider = services.BuildServiceProvider();
        Scope = Provider.CreateScope();
        Db = Scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Db.Database.EnsureCreated();
    }

    public T GetService<T>() where T : notnull => Scope.ServiceProvider.GetRequiredService<T>();

    public async Task SeedBaselineAsync()
    {
        var yesterday = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1));

        Db.TenantMasters.AddRange(
            new TenantMaster { TenantId = 100, TenantCode = "ALPHA", BusinessName = "Alpha Transport", IsActive = true },
            new TenantMaster { TenantId = 200, TenantCode = "OMEGA", BusinessName = "Omega Logistics", IsActive = true }
        );

        Db.Roles.AddRange(
            new Role { RoleId = 101, TenantId = 100, RoleName = "FleetAdmin", IsActive = true },
            new Role { RoleId = 102, TenantId = 100, RoleName = "ExpenseViewer", IsActive = true },
            new Role { RoleId = 201, TenantId = 200, RoleName = "OmegaAdmin", IsActive = true }
        );

        Db.Users.AddRange(
            new User { UserId = 1001, TenantId = 100, Name = "Karthik Admin", Email = "admin@alpha.test", PhoneNo = "9111111001", PasswordHash = "x", IsActive = true },
            new User { UserId = 1002, TenantId = 100, Name = "Meena Viewer", Email = "viewer@alpha.test", PhoneNo = "9111111002", PasswordHash = "x", IsActive = true },
            new User { UserId = 2001, TenantId = 200, Name = "Suresh Omega", Email = "admin@omega.test", PhoneNo = "9222222001", PasswordHash = "x", IsActive = true }
        );

        Db.UserRoleMappings.AddRange(
            new UserRoleMapping { UserRoleId = 1001, TenantId = 100, UserId = 1001, RoleId = 101, IsActive = true },
            new UserRoleMapping { UserRoleId = 1002, TenantId = 100, UserId = 1002, RoleId = 102, IsActive = true },
            new UserRoleMapping { UserRoleId = 2001, TenantId = 200, UserId = 2001, RoleId = 201, IsActive = true }
        );

        var menus = await Db.MenuMasters.IgnoreQueryFilters().ToListAsync();
        var actions = await Db.ActionMasters.IgnoreQueryFilters().ToDictionaryAsync(a => a.ActionName, a => a.ActionId, StringComparer.OrdinalIgnoreCase);

        long MenuIdOf(string key) => menus.First(m => string.Equals(m.MenuKey, key, StringComparison.OrdinalIgnoreCase)).MenuId;

        var expMenuId = MenuIdOf("expenses");
        var vehMenuId = MenuIdOf("vehicles");
        var maintMenuId = MenuIdOf("maintenance");
        var aiMenuId = MenuIdOf("ai_assistant");
        var aiUsageMenuId = MenuIdOf("ai_usage");

        long permId = 10001;
        foreach (var menuId in new[] { expMenuId, vehMenuId, maintMenuId, aiMenuId, aiUsageMenuId })
        {
            foreach (var actionId in new[] { actions["View"], actions["Create"], actions["Edit"], actions["Delete"] })
            {
                Db.AccessPermissionMappings.Add(new AccessPermissionMapping
                {
                    AccessPermissionId = permId++,
                    TenantId = 100,
                    RoleId = 101,
                    MenuId = menuId,
                    ActionId = actionId,
                    IsActive = true
                });
                Db.AccessPermissionMappings.Add(new AccessPermissionMapping
                {
                    AccessPermissionId = permId++,
                    TenantId = 200,
                    RoleId = 201,
                    MenuId = menuId,
                    ActionId = actionId,
                    IsActive = true
                });
            }
        }

        // Read-only ExpenseViewer: ONLY expenses:View and ai_assistant:View
        Db.AccessPermissionMappings.AddRange(
            new AccessPermissionMapping { AccessPermissionId = permId++, TenantId = 100, RoleId = 102, MenuId = expMenuId, ActionId = actions["View"], IsActive = true },
            new AccessPermissionMapping { AccessPermissionId = permId++, TenantId = 100, RoleId = 102, MenuId = aiMenuId, ActionId = actions["View"], IsActive = true }
        );

        Db.ExpenseCategories.AddRange(
            new ExpenseCategory { ExpenseCategoryId = 1001, TenantId = 100, CategoryName = "Fuel", IsActive = true, CreatedBy = 1001 },
            new ExpenseCategory { ExpenseCategoryId = 2001, TenantId = 200, CategoryName = "Fuel", IsActive = true, CreatedBy = 2001 }
        );

        Db.VehicleCategories.AddRange(
            new VehicleCategory { VehicleCategoryId = 1001, TenantId = 100, CategoryName = "Heavy", CreatedBy = 1001 },
            new VehicleCategory { VehicleCategoryId = 2001, TenantId = 200, CategoryName = "Heavy", CreatedBy = 2001 }
        );
        Db.VehicleTypes.AddRange(
            new VehicleType { VehicleTypeId = 1001, TenantId = 100, VehicleCategoryId = 1001, TypeName = "Tractor", CreatedBy = 1001 },
            new VehicleType { VehicleTypeId = 2001, TenantId = 200, VehicleCategoryId = 2001, TypeName = "Tractor", CreatedBy = 2001 }
        );
        Db.VehicleBrands.AddRange(
            new VehicleBrand { VehicleBrandId = 1001, TenantId = 100, BrandName = "Mahindra", CreatedBy = 1001 },
            new VehicleBrand { VehicleBrandId = 2001, TenantId = 200, BrandName = "Mahindra", CreatedBy = 2001 }
        );
        Db.FuelTypes.AddRange(
            new FuelType { FuelTypeId = 1001, TenantId = 100, FuelName = "Diesel", CreatedBy = 1001 },
            new FuelType { FuelTypeId = 2001, TenantId = 200, FuelName = "Diesel", CreatedBy = 2001 }
        );

        Db.Vehicles.AddRange(
            new Vehicle
            {
                VehicleId = 1001, TenantId = 100, VehicleTypeId = 1001, VehicleBrandId = 1001, FuelTypeId = 1001,
                VehicleNumber = "TN561234", ModelName = "Arjun", CurrentKilometers = 14000, CreatedBy = 1001
            },
            new Vehicle
            {
                VehicleId = 2001, TenantId = 200, VehicleTypeId = 2001, VehicleBrandId = 2001, FuelTypeId = 2001,
                VehicleNumber = "KA019999", ModelName = "Swaraj", CurrentKilometers = 9000, CreatedBy = 2001
            }
        );

        Db.Expenses.AddRange(
            new Expense
            {
                ExpenseId = 1001, TenantId = 100, ExpenseCategoryId = 1001, IsForVehicle = true, VehicleId = 1001,
                ExpenseDate = yesterday, Title = "Diesel Fill TN56", Amount = 1800m, PaymentMode = "Cash", CreatedBy = 1001
            },
            new Expense
            {
                ExpenseId = 2001, TenantId = 200, ExpenseCategoryId = 2001, IsForVehicle = true, VehicleId = 2001,
                ExpenseDate = yesterday, Title = "Omega Diesel Confidential", Amount = 9999m, PaymentMode = "UPI", CreatedBy = 2001
            }
        );

        await Db.SaveChangesAsync();
    }

    public void Dispose()
    {
        Scope.Dispose();
        Provider.Dispose();
    }
}
