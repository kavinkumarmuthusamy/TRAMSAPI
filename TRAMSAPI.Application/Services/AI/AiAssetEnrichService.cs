using TRAMSAPI.Application.DTOs;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Implements;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public class AiAssetEnrichService : IAiAssetEnrichService
{
    private readonly IAiPermissionChecker _permChecker;
    private readonly IAiEngineClient _engineClient;
    private readonly IAiRepository _aiRepo;
    private readonly IVehicleService _vehicleService;
    private readonly IVehicleCategoryService _vehicleCategoryService;
    private readonly IVehicleTypeService _vehicleTypeService;
    private readonly IVehicleBrandService _vehicleBrandService;
    private readonly IFuelTypeService _fuelTypeService;
    private readonly IImplementationMasterService _implementMasterService;

    public AiAssetEnrichService(
        IAiPermissionChecker permChecker,
        IAiEngineClient engineClient,
        IAiRepository aiRepo,
        IVehicleService vehicleService,
        IVehicleCategoryService vehicleCategoryService,
        IVehicleTypeService vehicleTypeService,
        IVehicleBrandService vehicleBrandService,
        IFuelTypeService fuelTypeService,
        IImplementationMasterService implementMasterService)
    {
        _permChecker = permChecker;
        _engineClient = engineClient;
        _aiRepo = aiRepo;
        _vehicleService = vehicleService;
        _vehicleCategoryService = vehicleCategoryService;
        _vehicleTypeService = vehicleTypeService;
        _vehicleBrandService = vehicleBrandService;
        _fuelTypeService = fuelTypeService;
        _implementMasterService = implementMasterService;
    }

    public async Task<ServiceResult<AiAssetEnrichResponseDto>> EnrichAssetAsync(
        long tenantId,
        long userId,
        bool isSystemUser,
        IReadOnlyList<string> jwtRoles,
        AiAssetEnrichRequestDto request,
        CancellationToken ct = default)
    {
        var perms = await _permChecker.GetLivePermissionsAsync(tenantId, userId, isSystemUser, jwtRoles, ct);
        if (perms == null)
            return ServiceResult<AiAssetEnrichResponseDto>.Unauthorized("Account or organization is inactive.");

        if (!perms.HasPermission("vehicles", "View") &&
            !perms.HasPermission("vehicles", "Create") &&
            !perms.HasPermission("implements", "View") &&
            !perms.HasPermission("implements", "Create") &&
            !perms.HasPermission("ai_assistant", "View"))
        {
            return ServiceResult<AiAssetEnrichResponseDto>.Forbidden("You do not have permission to inspect or enrich fleet assets.");
        }

        var engineRes = await _engineClient.EnrichAssetAsync(new AiEngineAssetEnrichRequestDto
        {
            AssetKind = string.IsNullOrWhiteSpace(request.AssetKind) ? "auto" : request.AssetKind.Trim(),
            Query = request.Query,
            VehicleNumber = request.VehicleNumber,
            PlateColor = request.PlateColor,
            BrandName = request.BrandName,
            ModelName = request.ModelName,
            VehicleCategoryName = request.VehicleCategoryName,
            VehicleTypeName = request.VehicleTypeName,
            FuelName = request.FuelName,
            ImplementCategory = request.ImplementCategory,
            ImplementName = request.ImplementName,
            PreferredProvider = request.PreferredProvider,
            UseMultiAi = request.UseMultiAi
        }, ct);

        if (perms.TenantId > 0 && engineRes.Usage.TotalTokens > 0)
        {
            await _aiRepo.AddUsageLogAsync(new AiUsageLog
            {
                TenantId = perms.TenantId,
                UserId = perms.UserId,
                ProviderKey = engineRes.Usage.ProviderKey,
                ModelName = engineRes.Usage.ModelName,
                Purpose = AiTaskPurpose.Chat,
                PromptTokens = engineRes.Usage.PromptTokens,
                CompletionTokens = engineRes.Usage.CompletionTokens,
                TotalTokens = engineRes.Usage.TotalTokens,
                EstimatedCostUsd = engineRes.Usage.EstimatedCostUsd,
                LatencyMs = engineRes.Usage.LatencyMs,
                CreatedAt = DateTime.UtcNow
            }, ct);
        }

        // Resolve matching Tenant + Global dropdown IDs cleanly
        var masterTid = perms.TenantId > 0 ? perms.TenantId : tenantId;
        var catsTask = _vehicleCategoryService.GetAllAsync(masterTid, new PaginationFilterDto { TenantId = masterTid, PageSize = 100 });
        var typesTask = _vehicleTypeService.GetAllAsync(masterTid, new PaginationFilterDto { TenantId = masterTid, PageSize = 100 });
        var brandsTask = _vehicleBrandService.GetAllAsync(masterTid, new PaginationFilterDto { TenantId = masterTid, PageSize = 100 });
        var fuelsTask = _fuelTypeService.GetAllAsync(masterTid, new PaginationFilterDto { TenantId = masterTid, PageSize = 100 });
        var implMastersTask = _implementMasterService.GetAllAsync(masterTid, new PaginationFilterDto { TenantId = masterTid, PageSize = 100 }, null, true, ct);
        await Task.WhenAll(catsTask, typesTask, brandsTask, fuelsTask, implMastersTask);

        var cats = catsTask.Result.Data?.Items ?? Array.Empty<VehicleCategoryResponseDto>();
        var types = typesTask.Result.Data?.Items ?? Array.Empty<VehicleTypeResponseDto>();
        var brands = brandsTask.Result.Data?.Items ?? Array.Empty<VehicleBrandResponseDto>();
        var fuels = fuelsTask.Result.Data?.Items ?? Array.Empty<FuelTypeResponseDto>();
        var masters = implMastersTask.Result.Data?.Items ?? Array.Empty<ImplementationMasterDto>();

        var matchedType = !string.IsNullOrWhiteSpace(engineRes.VehicleTypeName)
            ? types.FirstOrDefault(t => AiAssetNameMatcher.MatchMasterName(t.TypeName, engineRes.VehicleTypeName!))
            : null;
        var matchedCat = matchedType != null
            ? cats.FirstOrDefault(c => c.VehicleCategoryId == matchedType.VehicleCategoryId)
            : (!string.IsNullOrWhiteSpace(engineRes.VehicleCategoryName)
                ? cats.FirstOrDefault(c => AiAssetNameMatcher.MatchMasterName(c.CategoryName, engineRes.VehicleCategoryName!))
                : null);
        var matchedBrand = !string.IsNullOrWhiteSpace(engineRes.BrandName)
            ? brands.FirstOrDefault(b => AiAssetNameMatcher.MatchMasterName(b.BrandName, engineRes.BrandName!))
            : null;
        var matchedFuel = !string.IsNullOrWhiteSpace(engineRes.FuelTypeName)
            ? fuels.FirstOrDefault(f => AiAssetNameMatcher.MatchMasterName(f.FuelName, engineRes.FuelTypeName!, AiAssetNameMatcher.FuelAliases))
            : null;
        var matchedMaster = !string.IsNullOrWhiteSpace(engineRes.ImplementCategory)
            ? masters.FirstOrDefault(m => AiAssetNameMatcher.MatchMasterName(m.ImplementationName, engineRes.ImplementCategory!, AiAssetNameMatcher.ImplementAliases))
            : null;

        long? existingVehicleId = null;
        string? existingVehicleSummary = null;
        var compactPlate = AiAssetNameMatcher.NormalizePlateCompact(engineRes.VehicleNumber ?? request.VehicleNumber);
        if (!string.IsNullOrWhiteSpace(compactPlate) && perms.TenantId > 0 && perms.HasPermission("vehicles", "View"))
        {
            var vehs = (await _vehicleService.GetAllAsync(perms.TenantId, new PaginationFilterDto
            {
                TenantId = perms.TenantId,
                Search = compactPlate,
                PageNumber = 1,
                PageSize = 20
            })).Data?.Items ?? Array.Empty<VehicleResponseDto>();
            var hit = vehs.FirstOrDefault(v =>
                string.Equals(AiAssetNameMatcher.NormalizePlateCompact(v.VehicleNumber), compactPlate, StringComparison.OrdinalIgnoreCase));
            if (hit != null)
            {
                existingVehicleId = hit.VehicleId;
                existingVehicleSummary = $"{hit.VehicleNumber} — {hit.BrandName} {hit.ModelName} ({hit.TypeName}, {hit.FuelName})".Replace("  ", " ").Trim();
            }
        }

        return ServiceResult<AiAssetEnrichResponseDto>.Ok(new AiAssetEnrichResponseDto
        {
            AssetKind = engineRes.AssetKind,
            VehicleNumber = string.IsNullOrWhiteSpace(engineRes.VehicleNumber) ? null : engineRes.VehicleNumber,
            RtoState = engineRes.RtoState,
            RtoOffice = engineRes.RtoOffice,
            PlateColor = engineRes.PlateColor,
            PlateSeriesType = engineRes.PlateSeriesType,
            BrandName = matchedBrand?.BrandName ?? engineRes.BrandName,
            MatchedVehicleBrandId = matchedBrand?.VehicleBrandId,
            ModelName = engineRes.ModelName,
            VehicleCategoryName = matchedCat?.CategoryName ?? engineRes.VehicleCategoryName,
            MatchedVehicleCategoryId = matchedCat?.VehicleCategoryId,
            VehicleTypeName = matchedType?.TypeName ?? engineRes.VehicleTypeName,
            MatchedVehicleTypeId = matchedType?.VehicleTypeId,
            FuelTypeName = matchedFuel?.FuelName ?? engineRes.FuelTypeName,
            MatchedFuelTypeId = matchedFuel?.FuelTypeId,
            FuelSignals = engineRes.FuelSignals,
            SupportsImplements = engineRes.SupportsImplements,
            RecommendedTopSpeed = engineRes.RecommendedTopSpeed,
            ManufacturingYearHint = engineRes.ManufacturingYearHint,
            OwnershipTypeHint = engineRes.OwnershipTypeHint,
            TypicalPowerOrCapacity = engineRes.TypicalPowerOrCapacity,
            ServiceIntervalHint = engineRes.ServiceIntervalHint,
            ImplementCategory = matchedMaster?.ImplementationName ?? engineRes.ImplementCategory,
            MatchedImplementationMasterId = matchedMaster?.ImplementationMasterId,
            ImplementName = engineRes.ImplementName,
            CompatibleVehicleType = engineRes.CompatibleVehicleType,
            Description = engineRes.Description,
            Confidence = engineRes.Confidence,
            ContributingProviders = engineRes.ContributingProviders,
            ConsensusNotes = engineRes.ConsensusNotes,
            MissingFields = engineRes.MissingFields,
            SuggestedPrompts = engineRes.SuggestedPrompts,
            CatalogImageUrl = engineRes.CatalogImageUrl,
            CatalogImageCandidates = engineRes.CatalogImageCandidates ?? new List<string>(),
            CatalogWithVehicleCandidates = engineRes.CatalogWithVehicleCandidates ?? new List<string>(),
            VinDecoded = engineRes.VinDecoded,
            KnowledgeSummary = engineRes.KnowledgeSummary,
            ExistingVehicleId = existingVehicleId,
            ExistingVehicleSummary = existingVehicleSummary,
            FallbackNotice = engineRes.FallbackNotice
        });
    }
}
