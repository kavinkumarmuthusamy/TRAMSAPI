using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using TRAMSAPI.Application.DTOs;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Expenses;
using TRAMSAPI.Application.DTOs.Identity;
using TRAMSAPI.Application.DTOs.Implements;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Application.DTOs.Uploads;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public class AiExcelImportService : IAiExcelImportService
{
    private const long MaxFileBytes = 5 * 1024 * 1024;
    private const int MaxBatchRows = 50;
    private static readonly Regex IndianMobileRegex = new(@"^[6-9]\d{9}$", RegexOptions.Compiled);
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".xlsx", ".xls", ".csv", ".tsv", ".txt", ".md", ".log", ".json", ".docx", ".pdf"
    };

    private static readonly Dictionary<string, (string MenuKey, string Label)> ModuleMeta = new(StringComparer.OrdinalIgnoreCase)
    {
        ["expenses"] = ("expenses", "Expenses"),
        ["vehicles"] = ("vehicles", "Vehicles"),
        ["implements"] = ("implements", "Implements"),
        ["clients"] = ("settings", "Clients / Customers"),
        ["drivers"] = ("settings", "Drivers / Operators"),
        ["rate_cards"] = ("rate_cards", "Rate Cards"),
        ["maintenance"] = ("maintenance", "Maintenance Records"),
    };

    private readonly IAiRepository _aiRepo;
    private readonly IAiPermissionChecker _permChecker;
    private readonly IAiEngineClient _engineClient;
    private readonly IExpenseCategoryService _expenseCategoryService;
    private readonly IVehicleService _vehicleService;
    private readonly IVehicleCategoryService _vehicleCategoryService;
    private readonly IVehicleTypeService _vehicleTypeService;
    private readonly IVehicleBrandService _vehicleBrandService;
    private readonly IFuelTypeService _fuelTypeService;
    private readonly IImplementationMasterService _implementMasterService;
    private readonly IImplementAssetService _implementAssetService;
    private readonly IMaintenanceTypeService _maintenanceTypeService;
    private readonly IRoleService _roleService;
    private readonly IJobService _jobService;
    private readonly int _expiryMinutes;

    public AiExcelImportService(
        IAiRepository aiRepo,
        IAiPermissionChecker permChecker,
        IAiEngineClient engineClient,
        IExpenseCategoryService expenseCategoryService,
        IVehicleService vehicleService,
        IVehicleCategoryService vehicleCategoryService,
        IVehicleTypeService vehicleTypeService,
        IVehicleBrandService vehicleBrandService,
        IFuelTypeService fuelTypeService,
        IImplementationMasterService implementMasterService,
        IImplementAssetService implementAssetService,
        IMaintenanceTypeService maintenanceTypeService,
        IRoleService roleService,
        IJobService jobService,
        IConfiguration configuration)
    {
        _aiRepo = aiRepo;
        _permChecker = permChecker;
        _engineClient = engineClient;
        _expenseCategoryService = expenseCategoryService;
        _vehicleService = vehicleService;
        _vehicleCategoryService = vehicleCategoryService;
        _vehicleTypeService = vehicleTypeService;
        _vehicleBrandService = vehicleBrandService;
        _fuelTypeService = fuelTypeService;
        _implementMasterService = implementMasterService;
        _implementAssetService = implementAssetService;
        _maintenanceTypeService = maintenanceTypeService;
        _roleService = roleService;
        _jobService = jobService;
        _expiryMinutes = int.TryParse(configuration["AiSettings:ProposalExpiryMinutes"], out var m) && m > 0 ? m : 10;
    }

    public async Task<ServiceResult<AiExcelAnalyzeResponseDto>> AnalyzeExcelAsync(
        long tenantId,
        long userId,
        bool isSystemUser,
        IReadOnlyList<string> jwtRoles,
        FileUploadInput? file,
        string? sheetName,
        string? targetModule,
        Dictionary<string, string>? columnMapping,
        string? rawText = null,
        string? fileName = null,
        CancellationToken ct = default)
    {
        var perms = await _permChecker.GetLivePermissionsAsync(tenantId, userId, isSystemUser, jwtRoles, ct);
        if (perms == null)
            return ServiceResult<AiExcelAnalyzeResponseDto>.Unauthorized("Account or organization is inactive.");

        var hasRawText = !string.IsNullOrWhiteSpace(rawText);
        if (file == null && !hasRawText)
            return ServiceResult<AiExcelAnalyzeResponseDto>.BadRequest("Upload a supported file (.xlsx, .csv, .tsv, .txt, .md, .log, .json, .docx, .pdf) or paste text notes.");

        if (hasRawText && rawText!.Length > 200_000)
            return ServiceResult<AiExcelAnalyzeResponseDto>.BadRequest("Pasted text must be 200,000 characters or fewer.");

        var effectiveFileName = !string.IsNullOrWhiteSpace(file?.FileName)
            ? file!.FileName
            : (!string.IsNullOrWhiteSpace(fileName) ? fileName!.Trim() : "pasted_notes.txt");

        string b64 = string.Empty;
        if (!hasRawText && file != null)
        {
            var ext = Path.GetExtension(effectiveFileName);
            if (!AllowedExtensions.Contains(ext))
                return ServiceResult<AiExcelAnalyzeResponseDto>.BadRequest("Upload .xlsx, .csv, .tsv, .txt, .md, .log, .json, .docx, or .pdf.");

            if (file.Length <= 0 || file.Length > MaxFileBytes)
                return ServiceResult<AiExcelAnalyzeResponseDto>.BadRequest("File must be between 1 byte and 5 MB.");

            using var ms = new MemoryStream();
            await file.Stream.CopyToAsync(ms, ct);
            b64 = Convert.ToBase64String(ms.ToArray());
        }

        var res = await _engineClient.AnalyzeExcelAsync(new AiEngineExcelAnalyzeRequestDto
        {
            FileName = effectiveFileName,
            FileBase64 = b64,
            RawText = hasRawText ? rawText!.Trim() : null,
            SheetName = string.IsNullOrWhiteSpace(sheetName) ? null : sheetName.Trim(),
            TargetModule = string.IsNullOrWhiteSpace(targetModule) ? null : targetModule.Trim().ToLowerInvariant(),
            ColumnMapping = columnMapping is { Count: > 0 } ? columnMapping : null
        }, ct);

        res.CanImportModule = perms.HasPermission(res.RequiredMenuKey, "Create");
        if (!res.CanImportModule)
        {
            res.Warnings.Add($"Your role does not have Create permission for {res.ModuleLabel}. Switch modules or ask an administrator for access.");
        }

        return ServiceResult<AiExcelAnalyzeResponseDto>.Ok(res);
    }

    public async Task<ServiceResult<AiActionProposalDto>> PrepareImportPreviewAsync(
        long tenantId,
        long userId,
        bool isSystemUser,
        IReadOnlyList<string> jwtRoles,
        AiExcelPrepareImportRequestDto request,
        CancellationToken ct = default)
    {
        var perms = await _permChecker.GetLivePermissionsAsync(tenantId, userId, isSystemUser, jwtRoles, ct);
        if (perms == null)
            return ServiceResult<AiActionProposalDto>.Unauthorized("Account or organization is inactive.");

        var modKey = (request.TargetModule ?? string.Empty).Trim().ToLowerInvariant();
        if (!ModuleMeta.TryGetValue(modKey, out var meta))
            return ServiceResult<AiActionProposalDto>.BadRequest($"Unsupported import module '{request.TargetModule}'.");

        if (!perms.HasPermission(meta.MenuKey, "Create"))
            return ServiceResult<AiActionProposalDto>.Forbidden($"Permission denied: your role lacks 'Create' access on '{meta.MenuKey}'.");

        if (request.Rows.Count == 0)
            return ServiceResult<AiActionProposalDto>.BadRequest("Select at least one valid row to import.");
        if (request.Rows.Count > MaxBatchRows)
            return ServiceResult<AiActionProposalDto>.BadRequest($"A maximum of {MaxBatchRows} rows can be imported per confirmation card.");

        var (normalizedRows, skippedNotes, err) = modKey switch
        {
            "expenses" => await BuildExpenseRowsAsync(perms, request.Rows, ct),
            "vehicles" => await BuildVehicleRowsAsync(perms, request.Rows, ct),
            "implements" => await BuildImplementRowsAsync(perms, request.Rows, ct),
            "clients" => await BuildUserRowsAsync(perms, request.Rows, isDriver: false, ct),
            "drivers" => await BuildUserRowsAsync(perms, request.Rows, isDriver: true, ct),
            "rate_cards" => await BuildRateCardRowsAsync(perms, request.Rows, ct),
            "maintenance" => await BuildMaintenanceRowsAsync(perms, request.Rows, ct),
            _ => (new List<Dictionary<string, object?>>(), new List<string>(), "Unsupported module.")
        };

        if (err != null)
            return ServiceResult<AiActionProposalDto>.BadRequest(err);
        if (normalizedRows.Count == 0)
            return ServiceResult<AiActionProposalDto>.BadRequest(
                skippedNotes.Count > 0
                    ? $"No valid rows left to import: {string.Join(" | ", skippedNotes.Take(4))}"
                    : "No valid rows left to import.");

        var conversationId = request.ConversationId ?? 0;
        if (conversationId <= 0)
        {
            var conv = await _aiRepo.CreateConversationAsync(new AiConversation
            {
                TenantId = tenantId,
                UserId = userId,
                Title = $"Excel Import · {meta.Label}",
                Language = "en",
                ProviderKey = "local-inbuilt",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            }, ct);
            conversationId = conv.ConversationId;
        }

        var changes = new List<AiFieldDiffDto>();
        foreach (var r in normalizedRows.Take(12))
        {
            var label = r.TryGetValue("_Label", out var lv) ? Convert.ToString(lv) ?? "Row" : "Row";
            var detail = r.TryGetValue("_Detail", out var dv) ? Convert.ToString(dv) ?? string.Empty : string.Empty;
            changes.Add(new AiFieldDiffDto { Field = label, Before = "-", After = detail });
        }
        if (normalizedRows.Count > 12)
        {
            changes.Add(new AiFieldDiffDto
            {
                Field = "More Rows",
                Before = "-",
                After = $"+{normalizedRows.Count - 12} additional valid row(s) included"
            });
        }
        if (skippedNotes.Count > 0)
        {
            changes.Add(new AiFieldDiffDto
            {
                Field = $"Skipped ({skippedNotes.Count})",
                Before = "-",
                After = string.Join("; ", skippedNotes.Take(3)) + (skippedNotes.Count > 3 ? "..." : "")
            });
        }

        var cleanItems = normalizedRows
            .Select(r => r.Where(kv => !kv.Key.StartsWith('_')).ToDictionary(kv => kv.Key, kv => kv.Value))
            .ToList();

        var summary = $"Import {cleanItems.Count} {meta.Label} row(s) from '{request.FileName}'"
                      + (skippedNotes.Count > 0 ? $" ({skippedNotes.Count} skipped)" : string.Empty);

        var payload = new
        {
            Module = modKey,
            FileName = request.FileName,
            SheetName = request.SheetName,
            Items = cleanItems
        };

        var payloadJson = JsonSerializer.Serialize(payload);
        const string toolName = "bulk_import_excel";
        const string targetEntity = "ExcelBulkImport";
        var payloadHash = AiSecurityHelper.ComputeSha256Hex($"{perms.TenantId}|{perms.UserId}|{toolName}|{targetEntity}||{payloadJson}");
        var rawToken = AiSecurityHelper.GenerateSecureToken();
        var tokenHash = AiSecurityHelper.ComputeSha256Hex(rawToken);
        var expiresAt = DateTime.UtcNow.AddMinutes(_expiryMinutes);
        var recordLabel = $"{meta.Label} ({cleanItems.Count} rows)";
        var previewMeta = JsonSerializer.Serialize(new { recordLabel, summary, changes });

        var proposal = await _aiRepo.AddProposalAsync(new AiActionProposal
        {
            ConversationId = conversationId,
            TenantId = perms.TenantId,
            UserId = perms.UserId,
            ToolName = toolName,
            MenuKey = meta.MenuKey,
            RequiredAction = "Create",
            TargetEntityType = targetEntity,
            TargetEntityId = null,
            TargetRecordVersion = "CREATE_NEW",
            PayloadJson = payloadJson,
            PayloadHash = payloadHash,
            PreviewJson = previewMeta,
            ConfirmationTokenHash = tokenHash,
            IsDestructive = false,
            Status = AiProposalStatus.Pending,
            ExpiresAt = expiresAt,
            CreatedAt = DateTime.UtcNow
        }, ct);

        await _aiRepo.AddAuditLogAsync(new AiAuditLog
        {
            TenantId = perms.TenantId,
            UserId = perms.UserId,
            ConversationId = conversationId,
            ProposalId = proposal.ProposalId,
            EventType = "ProposalCreated",
            ToolName = toolName,
            MenuKey = meta.MenuKey,
            RequiredAction = "Create",
            TargetEntityType = targetEntity,
            Outcome = "PendingConfirmation",
            Detail = summary,
            CreatedAt = DateTime.UtcNow
        }, ct);

        await _aiRepo.AddMessageAsync(new AiMessage
        {
            ConversationId = conversationId,
            TenantId = tenantId,
            UserId = userId,
            Role = "assistant",
            Content = $"Prepared review: {summary}",
            Language = "en",
            CreatedAt = DateTime.UtcNow
        }, ct);

        return ServiceResult<AiActionProposalDto>.Ok(new AiActionProposalDto
        {
            ProposalId = proposal.ProposalId,
            ConversationId = conversationId,
            CompanyName = perms.CompanyName,
            ToolName = toolName,
            MenuKey = meta.MenuKey,
            RequiredAction = "Create",
            TargetEntityType = targetEntity,
            RecordLabel = recordLabel,
            Summary = summary,
            IsDestructive = false,
            Status = AiProposalStatus.Pending,
            ConfirmationToken = rawToken,
            ExpiresAt = expiresAt,
            Changes = changes
        });
    }

    private async Task<(List<Dictionary<string, object?>>, List<string>, string?)> BuildExpenseRowsAsync(
        AiPermissionSnapshot perms, List<Dictionary<string, object?>> rawRows, CancellationToken ct)
    {
        var cats = (await _expenseCategoryService.GetAllAsync(new ExpenseCategoryFilterDto { TenantId = perms.TenantId, PageSize = 100 }))
            .Data?.Items ?? [];
        var vehicles = (await _vehicleService.GetAllAsync(perms.TenantId, new PaginationFilterDto { TenantId = perms.TenantId, PageSize = 150 }))
            .Data?.Items ?? [];
        var impls = (await _implementAssetService.GetAllAsync(perms.TenantId, new ImplementAssetFilterDto { TenantId = perms.TenantId, PageSize = 150 }, ct))
            .Data?.Items ?? [];

        if (cats.Count == 0)
            return ([], [], "No expense categories exist in your organization yet. Create at least one expense category first.");

        var defaultCat = cats.FirstOrDefault(c => c.CategoryName.Contains("general", StringComparison.OrdinalIgnoreCase)) ?? cats[0];
        var outRows = new List<Dictionary<string, object?>>();
        var skipped = new List<string>();

        for (var i = 0; i < rawRows.Count; i++)
        {
            var r = rawRows[i];
            var title = AiSecurityHelper.TryGetString(r, "title");
            var amount = AiSecurityHelper.TryGetDecimal(r, "amount");
            var date = AiSecurityHelper.TryGetDateOnly(r, "expenseDate") ?? DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5.5));
            if (string.IsNullOrWhiteSpace(title) || !amount.HasValue || amount.Value <= 0)
            {
                skipped.Add($"Row {i + 1}: Title and Amount > 0 required");
                continue;
            }

            var catName = AiSecurityHelper.TryGetString(r, "categoryName");
            var cat = !string.IsNullOrWhiteSpace(catName)
                ? AiFuzzyEntityMatcher.FilterAndRank(cats, catName, c => [c.CategoryName], 1).FirstOrDefault() ?? defaultCat
                : defaultCat;

            var vehHint = AiSecurityHelper.TryGetString(r, "vehicleNumber");
            var matchedVeh = !string.IsNullOrWhiteSpace(vehHint)
                ? AiFuzzyEntityMatcher.FilterAndRank(vehicles, vehHint, v => [v.VehicleNumber, v.BrandName, v.ModelName], 1).FirstOrDefault()
                : null;

            var impHint = AiSecurityHelper.TryGetString(r, "implementName");
            var matchedImp = matchedVeh == null && !string.IsNullOrWhiteSpace(impHint)
                ? AiFuzzyEntityMatcher.FilterAndRank(impls, impHint, im => [im.ImplementCode, im.Name, im.ImplementationName], 1).FirstOrDefault()
                : null;

            var mode = AiSecurityHelper.TryGetString(r, "paymentMode") ?? "Cash";
            var vendor = AiSecurityHelper.TryGetString(r, "vendorName");
            var billNo = AiSecurityHelper.TryGetString(r, "billNumber");
            var desc = AiSecurityHelper.TryGetString(r, "description");

            outRows.Add(new Dictionary<string, object?>
            {
                ["ExpenseCategoryId"] = cat.ExpenseCategoryId,
                ["IsForVehicle"] = matchedVeh != null,
                ["VehicleId"] = matchedVeh?.VehicleId,
                ["ImplementAssetId"] = matchedImp?.ImplementAssetId,
                ["ExpenseDate"] = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["Title"] = title.Trim(),
                ["Amount"] = amount.Value,
                ["PaymentMode"] = mode.Trim(),
                ["VendorName"] = vendor,
                ["BillNumber"] = billNo,
                ["Description"] = desc,
                ["_Label"] = $"Row #{i + 1}",
                ["_Detail"] = $"{date:yyyy-MM-dd} · {title.Trim()} · ₹{amount.Value:N2} · {cat.CategoryName}" + (matchedVeh != null ? $" · {matchedVeh.VehicleNumber}" : "")
            });
        }
        return (outRows, skipped, null);
    }

    private async Task<(List<Dictionary<string, object?>>, List<string>, string?)> BuildVehicleRowsAsync(
        AiPermissionSnapshot perms, List<Dictionary<string, object?>> rawRows, CancellationToken ct)
    {
        var existing = (await _vehicleService.GetAllAsync(perms.TenantId, new PaginationFilterDto { TenantId = perms.TenantId, PageSize = 200 }))
            .Data?.Items ?? [];
        var existingPlates = new HashSet<string>(existing.Select(v => AiAssetNameMatcher.NormalizePlateCompact(v.VehicleNumber)), StringComparer.OrdinalIgnoreCase);

        var cats = (await _vehicleCategoryService.GetAllAsync(perms.TenantId, new PaginationFilterDto { TenantId = perms.TenantId, PageSize = 100 })).Data?.Items ?? [];
        var types = (await _vehicleTypeService.GetAllAsync(perms.TenantId, new PaginationFilterDto { TenantId = perms.TenantId, PageSize = 100 })).Data?.Items ?? [];
        var brands = (await _vehicleBrandService.GetAllAsync(perms.TenantId, new PaginationFilterDto { TenantId = perms.TenantId, PageSize = 100 })).Data?.Items ?? [];
        var fuels = (await _fuelTypeService.GetAllAsync(perms.TenantId, new PaginationFilterDto { TenantId = perms.TenantId, PageSize = 100 })).Data?.Items ?? [];

        var outRows = new List<Dictionary<string, object?>>();
        var skipped = new List<string>();
        var batchPlates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < rawRows.Count; i++)
        {
            var r = rawRows[i];
            var plateRaw = AiSecurityHelper.TryGetString(r, "vehicleNumber");
            var brandRaw = AiSecurityHelper.TryGetString(r, "brandName");
            if (string.IsNullOrWhiteSpace(plateRaw) || string.IsNullOrWhiteSpace(brandRaw))
            {
                skipped.Add($"Row {i + 1}: Vehicle No. and Brand are required");
                continue;
            }

            var plateNorm = Regex.Replace(plateRaw.Trim(), @"\s+", " ").ToUpperInvariant();
            var plateCompact = AiAssetNameMatcher.NormalizePlateCompact(plateNorm);
            if (existingPlates.Contains(plateCompact) || !batchPlates.Add(plateCompact))
            {
                skipped.Add($"Row {i + 1}: Duplicate vehicle '{plateNorm}'");
                continue;
            }

            var catName = AiSecurityHelper.TryGetString(r, "categoryName") ?? AiSecurityHelper.TryGetString(r, "typeName") ?? "Tractor";
            var typeName = AiSecurityHelper.TryGetString(r, "typeName") ?? catName;
            var fuelName = AiSecurityHelper.TryGetString(r, "fuelName") ?? "Diesel";
            var modelName = AiSecurityHelper.TryGetString(r, "modelName");

            var mType = AiFuzzyEntityMatcher.FilterAndRank(types, typeName, t => [t.TypeName], 1).FirstOrDefault();
            var mCat = mType != null
                ? cats.FirstOrDefault(c => c.VehicleCategoryId == mType.VehicleCategoryId)
                : AiFuzzyEntityMatcher.FilterAndRank(cats, catName, c => [c.CategoryName], 1).FirstOrDefault();
            var mBrand = AiFuzzyEntityMatcher.FilterAndRank(brands, brandRaw, b => [b.BrandName], 1).FirstOrDefault();
            var mFuel = fuels.FirstOrDefault(f => AiAssetNameMatcher.MatchMasterName(f.FuelName, fuelName, AiAssetNameMatcher.FuelAliases))
                        ?? AiFuzzyEntityMatcher.FilterAndRank(fuels, fuelName, f => [f.FuelName], 1).FirstOrDefault();

            if (mCat == null && !perms.HasPermission("vehicle_categories", "Create"))
            {
                skipped.Add($"Row {i + 1}: Category '{catName}' not found");
                continue;
            }
            if (mType == null && !perms.HasPermission("vehicle_types", "Create"))
            {
                skipped.Add($"Row {i + 1}: Type '{typeName}' not found");
                continue;
            }
            if (mBrand == null && !perms.HasPermission("vehicle_brands", "Create"))
            {
                skipped.Add($"Row {i + 1}: Brand '{brandRaw}' not found");
                continue;
            }
            if (mFuel == null && !perms.HasPermission("fuel_types", "Create"))
            {
                skipped.Add($"Row {i + 1}: Fuel '{fuelName}' not found");
                continue;
            }

            var ow = Enum.TryParse<OwnerShipType>(AiSecurityHelper.TryGetString(r, "ownershipType"), true, out var owVal) ? owVal : OwnerShipType.Own;
            var st = Enum.TryParse<Status>(AiSecurityHelper.TryGetString(r, "vehicleStatus"), true, out var stVal) ? stVal : Status.Active;
            var plateSave = Regex.IsMatch(plateCompact, @"^(?:[A-Z]{2}\d{1,2}[A-Z]{0,3}\d{3,4}|\d{2}BH\d{4}[A-Z]{1,2})$") ? plateCompact : plateNorm;

            outRows.Add(new Dictionary<string, object?>
            {
                ["VehicleNumber"] = plateSave,
                ["VehicleCategoryId"] = mCat?.VehicleCategoryId,
                ["CategoryName"] = mCat?.CategoryName ?? catName,
                ["AutoCreateCategory"] = mCat == null,
                ["VehicleTypeId"] = mType?.VehicleTypeId,
                ["TypeName"] = mType?.TypeName ?? typeName,
                ["AutoCreateType"] = mType == null,
                ["VehicleBrandId"] = mBrand?.VehicleBrandId,
                ["BrandName"] = mBrand?.BrandName ?? brandRaw,
                ["AutoCreateBrand"] = mBrand == null,
                ["FuelTypeId"] = mFuel?.FuelTypeId,
                ["FuelName"] = mFuel?.FuelName ?? fuelName,
                ["AutoCreateFuel"] = mFuel == null,
                ["ModelName"] = modelName,
                ["ManufacturingYear"] = (int?)AiSecurityHelper.TryGetLong(r, "manufacturingYear"),
                ["CurrentKilometers"] = AiSecurityHelper.TryGetDecimal(r, "currentKilometers"),
                ["TopSpeed"] = AiSecurityHelper.TryGetDecimal(r, "topSpeed"),
                ["OwnershipType"] = (int)ow,
                ["VehicleStatus"] = (int)st,
                ["IsImplement"] = (mType?.TypeName ?? typeName).Contains("tractor", StringComparison.OrdinalIgnoreCase),
                ["Description"] = AiSecurityHelper.TryGetString(r, "description"),
                ["_Label"] = $"Row #{i + 1}",
                ["_Detail"] = $"{plateSave} · {mBrand?.BrandName ?? brandRaw} {modelName ?? ""} · {mType?.TypeName ?? typeName} · {mFuel?.FuelName ?? fuelName}".Trim()
            });
        }
        return (outRows, skipped, null);
    }

    private async Task<(List<Dictionary<string, object?>>, List<string>, string?)> BuildImplementRowsAsync(
        AiPermissionSnapshot perms, List<Dictionary<string, object?>> rawRows, CancellationToken ct)
    {
        var masters = (await _implementMasterService.GetAllAsync(perms.TenantId, new PaginationFilterDto { TenantId = perms.TenantId, PageSize = 150 }, null, true, ct))
            .Data?.Items ?? [];
        var types = (await _vehicleTypeService.GetAllAsync(perms.TenantId, new PaginationFilterDto { TenantId = perms.TenantId, PageSize = 100 }))
            .Data?.Items ?? [];

        var outRows = new List<Dictionary<string, object?>>();
        var skipped = new List<string>();
        var totalAssets = 0;

        for (var i = 0; i < rawRows.Count; i++)
        {
            var r = rawRows[i];
            var name = AiSecurityHelper.TryGetString(r, "implementName");
            var cat = AiSecurityHelper.TryGetString(r, "implementCategory") ?? name;
            if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(cat))
            {
                skipped.Add($"Row {i + 1}: Implement Name or Category required");
                continue;
            }
            var effName = string.IsNullOrWhiteSpace(name) ? cat! : name.Trim();
            var effCat = cat!.Trim();
            var count = (int)Math.Clamp(AiSecurityHelper.TryGetLong(r, "count") ?? 1, 1, 20);
            if (totalAssets + count > 50)
            {
                skipped.Add($"Row {i + 1}: Exceeds 50 total assets per batch");
                continue;
            }

            var matchedMaster = masters.FirstOrDefault(m => string.Equals(m.ImplementationName, effCat, StringComparison.OrdinalIgnoreCase))
                                ?? AiFuzzyEntityMatcher.FilterAndRank(masters, effCat, m => [m.ImplementationName], 1).FirstOrDefault();
            if (matchedMaster == null && !perms.HasPermission("implementation_masters", "Create"))
            {
                skipped.Add($"Row {i + 1}: Master '{effCat}' not found");
                continue;
            }

            var compatStr = AiSecurityHelper.TryGetString(r, "compatibleVehicleType") ?? "Tractor";
            var compatId = AiFuzzyEntityMatcher.FilterAndRank(types, compatStr, t => [t.TypeName], 1).FirstOrDefault()?.VehicleTypeId;
            var ow = Enum.TryParse<OwnerShipType>(AiSecurityHelper.TryGetString(r, "ownershipType"), true, out var owVal) ? owVal : OwnerShipType.Own;
            var st = Enum.TryParse<Status>(AiSecurityHelper.TryGetString(r, "status"), true, out var stVal) ? stVal : Status.Active;
            totalAssets += count;

            outRows.Add(new Dictionary<string, object?>
            {
                ["ImplementMasterId"] = matchedMaster?.ImplementationMasterId,
                ["ImplementCategory"] = matchedMaster?.ImplementationName ?? effCat,
                ["AutoCreateMaster"] = matchedMaster == null,
                ["CompatibleVehicleTypeId"] = compatId,
                ["Name"] = effName,
                ["Count"] = count,
                ["OwnershipType"] = (int)ow,
                ["Status"] = (int)st,
                ["Description"] = AiSecurityHelper.TryGetString(r, "description"),
                ["_Label"] = $"Row #{i + 1} (×{count})",
                ["_Detail"] = $"{effName} · {matchedMaster?.ImplementationName ?? $"{effCat} [new]"} · {ow}"
            });
        }
        return (outRows, skipped, null);
    }

    private async Task<(List<Dictionary<string, object?>>, List<string>, string?)> BuildUserRowsAsync(
        AiPermissionSnapshot perms, List<Dictionary<string, object?>> rawRows, bool isDriver, CancellationToken ct)
    {
        var roles = (await _roleService.GetAllAsync(perms.TenantId, new PaginationFilterDto { TenantId = perms.TenantId, PageSize = 100 }, ct))
            .Data?.Items ?? [];
        var targetRoleName = isDriver ? "Driver" : "Client";
        var matchedRole = roles.FirstOrDefault(r => r.RoleName.Contains(targetRoleName, StringComparison.OrdinalIgnoreCase))
                          ?? roles.FirstOrDefault(r => !isDriver && r.RoleName.Contains("Customer", StringComparison.OrdinalIgnoreCase));
        if (matchedRole == null)
            return ([], [], $"No '{targetRoleName}' role is configured in your organization.");

        var outRows = new List<Dictionary<string, object?>>();
        var skipped = new List<string>();
        var seenPhones = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < rawRows.Count; i++)
        {
            var r = rawRows[i];
            var name = AiSecurityHelper.TryGetString(r, "name");
            var rawPhone = AiSecurityHelper.TryGetString(r, "phoneNo") ?? string.Empty;
            var digits = Regex.Replace(rawPhone, @"\D", string.Empty);
            if (digits.Length == 12 && digits.StartsWith("91", StringComparison.Ordinal)) digits = digits[2..];
            else if (digits.Length == 11 && digits.StartsWith("0", StringComparison.Ordinal)) digits = digits[1..];

            if (string.IsNullOrWhiteSpace(name) || !IndianMobileRegex.IsMatch(digits))
            {
                skipped.Add($"Row {i + 1}: Name and valid 10-digit mobile required");
                continue;
            }
            if (!seenPhones.Add(digits))
            {
                skipped.Add($"Row {i + 1}: Duplicate phone '{digits}' in sheet");
                continue;
            }

            var email = AiSecurityHelper.TryGetString(r, "email");
            if (string.IsNullOrWhiteSpace(email))
            {
                email = $"{digits}@trams.local";
            }

            var rowObj = new Dictionary<string, object?>
            {
                ["Name"] = name.Trim(),
                ["PhoneNo"] = digits,
                ["Email"] = email.Trim(),
                ["AlternatePhoneNo"] = AiSecurityHelper.TryGetString(r, "alternatePhoneNo"),
                ["Address"] = AiSecurityHelper.TryGetString(r, "address"),
                ["RoleId"] = matchedRole.RoleId,
                ["CreateDriverProfile"] = isDriver,
                ["LicenseNo"] = AiSecurityHelper.TryGetString(r, "licenseNo"),
                ["LicenseExpiryDate"] = AiSecurityHelper.TryGetDateOnly(r, "licenseExpiryDate")?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["ExperienceYears"] = (int?)AiSecurityHelper.TryGetLong(r, "experienceYears"),
                ["Specialization"] = AiSecurityHelper.TryGetString(r, "specialization"),
                ["_Label"] = $"Row #{i + 1}",
                ["_Detail"] = $"{name.Trim()} · {digits} · {matchedRole.RoleName}" + (isDriver && !string.IsNullOrWhiteSpace(AiSecurityHelper.TryGetString(r, "licenseNo")) ? $" · DL: {AiSecurityHelper.TryGetString(r, "licenseNo")}" : "")
            };
            outRows.Add(rowObj);
        }
        return (outRows, skipped, null);
    }

    private async Task<(List<Dictionary<string, object?>>, List<string>, string?)> BuildRateCardRowsAsync(
        AiPermissionSnapshot perms, List<Dictionary<string, object?>> rawRows, CancellationToken ct)
    {
        var types = (await _vehicleTypeService.GetAllAsync(perms.TenantId, new PaginationFilterDto { TenantId = perms.TenantId, PageSize = 100 })).Data?.Items ?? [];
        var vehicles = (await _vehicleService.GetAllAsync(perms.TenantId, new PaginationFilterDto { TenantId = perms.TenantId, PageSize = 150 })).Data?.Items ?? [];
        var masters = (await _implementMasterService.GetAllAsync(perms.TenantId, new PaginationFilterDto { TenantId = perms.TenantId, PageSize = 150 }, null, true, ct)).Data?.Items ?? [];
        var impls = (await _implementAssetService.GetAllAsync(perms.TenantId, new ImplementAssetFilterDto { TenantId = perms.TenantId, PageSize = 150 }, ct)).Data?.Items ?? [];
        var customers = (await _jobService.GetCustomersAsync(perms.TenantId, new PaginationFilterDto { TenantId = perms.TenantId, PageSize = 150 }, ct)).Data?.Items ?? [];

        var outRows = new List<Dictionary<string, object?>>();
        var skipped = new List<string>();

        for (var i = 0; i < rawRows.Count; i++)
        {
            var r = rawRows[i];
            var unitStr = AiSecurityHelper.TryGetString(r, "unitType");
            var rate = AiSecurityHelper.TryGetDecimal(r, "ratePerUnit");
            if (string.IsNullOrWhiteSpace(unitStr) || !rate.HasValue || rate.Value <= 0)
            {
                skipped.Add($"Row {i + 1}: Unit Type and Rate > 0 required");
                continue;
            }
            if (!Enum.TryParse<UnitsType>(unitStr.Trim(), true, out var unitEnum))
            {
                unitEnum = unitStr.ToLowerInvariant() switch
                {
                    "hr" or "hrs" or "hour" or "hourly" => UnitsType.Hours,
                    "km" or "kms" or "kilometer" => UnitsType.Kilometers,
                    "day" or "daily" => UnitsType.Days,
                    _ => UnitsType.Hours
                };
            }

            var vTypeStr = AiSecurityHelper.TryGetString(r, "vehicleTypeName");
            var vNumStr = AiSecurityHelper.TryGetString(r, "vehicleNumber");
            var iCatStr = AiSecurityHelper.TryGetString(r, "implementCategory");
            var iNameStr = AiSecurityHelper.TryGetString(r, "implementName");
            var cNameStr = AiSecurityHelper.TryGetString(r, "customerName");

            var mType = !string.IsNullOrWhiteSpace(vTypeStr) ? AiFuzzyEntityMatcher.FilterAndRank(types, vTypeStr, t => [t.TypeName], 1).FirstOrDefault() : null;
            var mVeh = !string.IsNullOrWhiteSpace(vNumStr) ? AiFuzzyEntityMatcher.FilterAndRank(vehicles, vNumStr, v => [v.VehicleNumber, v.BrandName, v.ModelName], 1).FirstOrDefault() : null;
            var mMaster = !string.IsNullOrWhiteSpace(iCatStr) ? AiFuzzyEntityMatcher.FilterAndRank(masters, iCatStr, m => [m.ImplementationName], 1).FirstOrDefault() : null;
            var mImp = !string.IsNullOrWhiteSpace(iNameStr) ? AiFuzzyEntityMatcher.FilterAndRank(impls, iNameStr, im => [im.ImplementCode, im.Name, im.ImplementationName], 1).FirstOrDefault() : null;
            var mCust = !string.IsNullOrWhiteSpace(cNameStr) ? AiFuzzyEntityMatcher.FilterAndRank(customers, cNameStr, c => [c.Name, c.PhoneNo], 1).FirstOrDefault() : null;

            if (mType == null && mVeh == null && mMaster == null && mImp == null)
            {
                skipped.Add($"Row {i + 1}: Could not match Vehicle Type, Vehicle, Implement Category, or Implement");
                continue;
            }

            var parts = new[] { mVeh?.VehicleNumber ?? mType?.TypeName, mImp?.Name ?? mMaster?.ImplementationName }.Where(x => !string.IsNullOrWhiteSpace(x));
            var rcName = $"{string.Join(" · ", parts)} ({unitEnum})";
            if (mCust != null) rcName += $" — {mCust.Name}";

            outRows.Add(new Dictionary<string, object?>
            {
                ["RateCardName"] = rcName,
                ["VehicleTypeId"] = mType?.VehicleTypeId,
                ["VehicleId"] = mVeh?.VehicleId,
                ["ImplementMasterId"] = mMaster?.ImplementationMasterId,
                ["ImplementAssetId"] = mImp?.ImplementAssetId,
                ["CustomerId"] = mCust?.UserId,
                ["UnitType"] = (int)unitEnum,
                ["RatePerUnit"] = rate.Value,
                ["MinUnits"] = AiSecurityHelper.TryGetDecimal(r, "minUnits") ?? 0m,
                ["WaitingChargePerHour"] = AiSecurityHelper.TryGetDecimal(r, "waitingChargePerHour"),
                ["Description"] = AiSecurityHelper.TryGetString(r, "description"),
                ["_Label"] = $"Row #{i + 1}",
                ["_Detail"] = $"{rcName} · ₹{rate.Value:N2}/{unitEnum}" + (mCust == null ? " (General)" : "")
            });
        }
        return (outRows, skipped, null);
    }

    private async Task<(List<Dictionary<string, object?>>, List<string>, string?)> BuildMaintenanceRowsAsync(
        AiPermissionSnapshot perms, List<Dictionary<string, object?>> rawRows, CancellationToken ct)
    {
        var vehicles = (await _vehicleService.GetAllAsync(perms.TenantId, new PaginationFilterDto { TenantId = perms.TenantId, PageSize = 150 })).Data?.Items ?? [];
        var impls = (await _implementAssetService.GetAllAsync(perms.TenantId, new ImplementAssetFilterDto { TenantId = perms.TenantId, PageSize = 150 }, ct)).Data?.Items ?? [];
        var mTypes = (await _maintenanceTypeService.GetAllAsync(perms.TenantId, true, new PaginationFilterDto { TenantId = perms.TenantId, PageSize = 100 }, ct)).Data?.Items ?? [];

        if (mTypes.Count == 0)
            return ([], [], "No maintenance service types exist in your organization yet.");

        var outRows = new List<Dictionary<string, object?>>();
        var skipped = new List<string>();

        for (var i = 0; i < rawRows.Count; i++)
        {
            var r = rawRows[i];
            var vHint = AiSecurityHelper.TryGetString(r, "vehicleNumber");
            var iHint = AiSecurityHelper.TryGetString(r, "implementName");
            var mtHint = AiSecurityHelper.TryGetString(r, "maintenanceTypeName");
            var sDate = AiSecurityHelper.TryGetDateOnly(r, "serviceDate");

            var mVeh = !string.IsNullOrWhiteSpace(vHint) ? AiFuzzyEntityMatcher.FilterAndRank(vehicles, vHint, v => [v.VehicleNumber, v.BrandName, v.ModelName], 1).FirstOrDefault() : null;
            var mImp = mVeh == null && !string.IsNullOrWhiteSpace(iHint) ? AiFuzzyEntityMatcher.FilterAndRank(impls, iHint, im => [im.ImplementCode, im.Name, im.ImplementationName], 1).FirstOrDefault() : null;
            var mType = !string.IsNullOrWhiteSpace(mtHint) ? AiFuzzyEntityMatcher.FilterAndRank(mTypes, mtHint, mt => [mt.MaintenanceName], 1).FirstOrDefault() : null;

            if (mVeh == null && mImp == null)
            {
                skipped.Add($"Row {i + 1}: Matching Vehicle or Implement required");
                continue;
            }
            if (mType == null || !sDate.HasValue)
            {
                skipped.Add($"Row {i + 1}: Matching Service Type and valid Service Date required");
                continue;
            }

            var sRead = AiSecurityHelper.TryGetDecimal(r, "serviceReading");
            var nRead = AiSecurityHelper.TryGetDecimal(r, "nextServiceReading");
            if (sRead.HasValue && nRead.HasValue && nRead.Value < sRead.Value)
            {
                skipped.Add($"Row {i + 1}: Next reading ({nRead.Value}) cannot be less than service reading ({sRead.Value})");
                continue;
            }

            outRows.Add(new Dictionary<string, object?>
            {
                ["VehicleId"] = mVeh?.VehicleId,
                ["ImplementAssetId"] = mImp?.ImplementAssetId,
                ["MaintenanceTypeId"] = mType.MaintenanceTypeId,
                ["ServiceDate"] = sDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["ServiceReading"] = sRead,
                ["NextServiceReading"] = nRead,
                ["ServicePerformedBy"] = AiSecurityHelper.TryGetString(r, "servicePerformedBy"),
                ["ServiceProviderName"] = AiSecurityHelper.TryGetString(r, "serviceProviderName"),
                ["Description"] = AiSecurityHelper.TryGetString(r, "description"),
                ["_Label"] = $"Row #{i + 1}",
                ["_Detail"] = $"{mVeh?.VehicleNumber ?? mImp?.ImplementCode} · {mType.MaintenanceName} · {sDate.Value:yyyy-MM-dd}" + (sRead.HasValue ? $" · {sRead.Value:0.##}" : "")
            });
        }
        return (outRows, skipped, null);
    }
}
