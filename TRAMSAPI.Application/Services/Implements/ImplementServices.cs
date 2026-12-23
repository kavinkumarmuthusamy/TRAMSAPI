using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Implements;
using TRAMSAPI.Application.DTOs.Uploads;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Application.Services;

public class ImplementationMasterService : BaseService, IImplementationMasterService
{
    private const string VehicleTypesScope = "vehicle-types";
    private const string MastersScope = "impl-masters";

    private readonly IImplementRepository _repo;
    private readonly IMemoryCache _memoryCache;

    public ImplementationMasterService(IImplementRepository repo, IMemoryCache memoryCache, ILogger<ImplementationMasterService> logger)
        : base(logger)
    {
        _repo = repo;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<PagedResultDto<ImplementationMasterDto>>> GetAllAsync(
        long tenantId,
        PaginationFilterDto filter,
        long? vehicleTypeId = null,
        bool? isActive = null,
        CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var (items, total) = await _repo.GetPagedMastersAsync(tenantId, filter, vehicleTypeId, isActive, ct);
            var typeNames = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                VehicleTypesScope,
                tenantId,
                () => _repo.GetVehicleTypeNamesAsync(tenantId, ct),
                suffix: "names");

            var dtos = items.Select(m => MapMaster(m, typeNames)).ToList();
            return ServiceResult<PagedResultDto<ImplementationMasterDto>>.Ok(
                PagedResultDto<ImplementationMasterDto>.Create(dtos, total, filter.NormalizedPageNumber, filter.NormalizedPageSize));
        }, "retrieving implementation masters");

    public Task<ServiceResult<ImplementationMasterDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetMasterByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<ImplementationMasterDto>.NotFound($"Implementation master {id} not found.");

            var typeNames = await _repo.GetVehicleTypeNamesAsync(tenantId, ct);
            return ServiceResult<ImplementationMasterDto>.Ok(MapMaster(entity, typeNames));
        }, $"retrieving implementation master {id}");

    public Task<ServiceResult<ImplementationMasterDto>> CreateAsync(
        long tenantId,
        long actorUserId,
        CreateImplementationMasterRequest request,
        CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var name = request.ImplementationName.Trim();
            if (await _repo.MasterNameExistsAsync(tenantId, name, ct: ct))
                return ServiceResult<ImplementationMasterDto>.Conflict($"Implementation '{name}' already exists.");

            if (request.VehicleTypeId.HasValue && !await _repo.VehicleTypeExistsAsync(tenantId, request.VehicleTypeId.Value, ct))
                return ServiceResult<ImplementationMasterDto>.NotFound($"Vehicle type {request.VehicleTypeId} not found.");

            var entity = new ImplementationMaster
            {
                TenantId = tenantId,
                VehicleTypeId = request.VehicleTypeId,
                ImplementationName = name,
                Description = NormalizeOptional(request.Description),
                IsActive = request.IsActive,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = actorUserId
            };

            var created = await _repo.AddMasterAsync(entity, ct);
            TramsCacheInvalidator.OnImplementMasterChanged(_memoryCache, tenantId);
            var typeNames = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache, VehicleTypesScope, tenantId, () => _repo.GetVehicleTypeNamesAsync(tenantId, ct), suffix: "names");
            return ServiceResult<ImplementationMasterDto>.Created(MapMaster(created, typeNames), "Implementation master created successfully.");
        }, "creating implementation master");

    public Task<ServiceResult<ImplementationMasterDto>> UpdateAsync(
        long tenantId,
        long id,
        UpdateImplementationMasterRequest request,
        bool isDeveloper = false,
        CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetMasterByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<ImplementationMasterDto>.NotFound($"Implementation master {id} not found.");

            if (entity.TenantId == 0 && !isDeveloper)
                return ServiceResult<ImplementationMasterDto>.Forbidden("Shared global master records (Tenant 0) can only be modified by system administrators.");

            var name = request.ImplementationName.Trim();
            if (await _repo.MasterNameExistsAsync(tenantId, name, excludeId: id, ct: ct))
                return ServiceResult<ImplementationMasterDto>.Conflict($"Implementation '{name}' already exists.");

            if (request.VehicleTypeId.HasValue && !await _repo.VehicleTypeExistsAsync(tenantId, request.VehicleTypeId.Value, ct))
                return ServiceResult<ImplementationMasterDto>.NotFound($"Vehicle type {request.VehicleTypeId} not found.");

            entity.VehicleTypeId = request.VehicleTypeId;
            entity.ImplementationName = name;
            entity.Description = NormalizeOptional(request.Description);
            entity.IsActive = request.IsActive;

            await _repo.UpdateMasterAsync(entity, ct);
            TramsCacheInvalidator.OnImplementMasterChanged(_memoryCache, entity.TenantId);
            if (entity.TenantId == 0 && tenantId > 0)
                TramsCacheInvalidator.OnImplementMasterChanged(_memoryCache, tenantId);
            var typeNames = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache, VehicleTypesScope, tenantId, () => _repo.GetVehicleTypeNamesAsync(tenantId, ct), suffix: "names");
            return ServiceResult<ImplementationMasterDto>.Ok(MapMaster(entity, typeNames), "Implementation master updated successfully.");
        }, $"updating implementation master {id}");

    public Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, bool isDeveloper = false, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetMasterByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<bool>.NotFound($"Implementation master {id} not found.");

            if (entity.TenantId == 0 && !isDeveloper)
                return ServiceResult<bool>.Forbidden("Shared global master records (Tenant 0) can only be deleted by system administrators.");

            entity.IsDelete = true;
            entity.IsActive = false;
            await _repo.UpdateMasterAsync(entity, ct);
            TramsCacheInvalidator.OnImplementMasterChanged(_memoryCache, entity.TenantId);
            if (entity.TenantId == 0 && tenantId > 0)
                TramsCacheInvalidator.OnImplementMasterChanged(_memoryCache, tenantId);
            return ServiceResult<bool>.Ok(true, "Implementation master deleted successfully.");
        }, $"deleting implementation master {id}");

    private static ImplementationMasterDto MapMaster(ImplementationMaster m, IReadOnlyDictionary<long, string> typeNames) => new()
    {
        ImplementationMasterId = m.ImplementationMasterId,
        TenantId = m.TenantId,
        VehicleTypeId = m.VehicleTypeId,
        TypeName = m.VehicleTypeId.HasValue && typeNames.TryGetValue(m.VehicleTypeId.Value, out var tname) ? tname : null,
        ImplementationName = m.ImplementationName,
        Description = m.Description,
        IsActive = m.IsActive,
        CreatedAt = m.CreatedAt,
        CreatedBy = m.CreatedBy
    };
}

public class ImplementAssetService : BaseService, IImplementAssetService
{
    private const string MastersScope = "impl-masters";

    private readonly IImplementRepository _repo;
    private readonly IMemoryCache _memoryCache;
    private readonly ICloudinaryService _cloudinary;

    public ImplementAssetService(
        IImplementRepository repo,
        IMemoryCache memoryCache,
        ICloudinaryService cloudinary,
        ILogger<ImplementAssetService> logger)
        : base(logger)
    {
        _repo = repo;
        _memoryCache = memoryCache;
        _cloudinary = cloudinary;
    }

    public Task<ServiceResult<PagedResultDto<ImplementAssetDto>>> GetAllAsync(
        long tenantId,
        ImplementAssetFilterDto filter,
        CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var suffix = $"m{filter.ImplementMasterId}:st{filter.Status}:o{filter.OwnershipType}:p{filter.NormalizedPageNumber}:s{filter.NormalizedPageSize}:q{filter.NormalizedSearch}";
            var paged = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.ImplementAssets,
                tenantId,
                async () =>
                {
                    var (items, total) = await _repo.GetPagedAssetsAsync(tenantId, filter, ct);
                    var masterNames = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                        _memoryCache, MastersScope, tenantId, () => _repo.GetMasterNamesAsync(tenantId, ct), suffix: "names");

                    var dtos = items.Select(a => MapAsset(a, masterNames)).ToList();
                    return PagedResultDto<ImplementAssetDto>.Create(dtos, total, filter.NormalizedPageNumber, filter.NormalizedPageSize);
                },
                VersionedCacheHelper.ResolveQueryTtl(filter.NormalizedSearch),
                suffix);

            return ServiceResult<PagedResultDto<ImplementAssetDto>>.Ok(paged);
        }, "retrieving implement assets");

    public Task<ServiceResult<ImplementAssetDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var dto = await VersionedCacheHelper.GetOrCreateNullableAsync(
                _memoryCache,
                CacheScopes.ImplementAssets,
                tenantId,
                async () =>
                {
                    var entity = await _repo.GetAssetByIdAsync(tenantId, id, ct);
                    if (entity == null)
                        return null;

                    var masterNames = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                        _memoryCache, MastersScope, tenantId, () => _repo.GetMasterNamesAsync(tenantId, ct), suffix: "names");
                    return MapAsset(entity, masterNames);
                },
                VersionedCacheHelper.DefaultReadTtl,
                $"id:{id}");

            return dto == null
                ? ServiceResult<ImplementAssetDto>.NotFound($"Implement asset {id} not found.")
                : ServiceResult<ImplementAssetDto>.Ok(dto);
        }, $"retrieving implement asset {id}");

    public Task<ServiceResult<string>> GetNextCodeAsync(long tenantId, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var nextCode = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.ImplementAssets,
                tenantId,
                () => _repo.GetNextImplementCodeAsync(tenantId, ct),
                VersionedCacheHelper.DefaultReadTtl,
                "next-code");
            return ServiceResult<string>.Ok(nextCode);
        }, "retrieving next implement code");

    public Task<ServiceResult<ImplementAssetDto>> CreateAsync(
        long tenantId,
        long actorUserId,
        CreateImplementAssetRequest request,
        FileUploadInput? imageFile = null,
        CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var masterNames = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache, MastersScope, tenantId, () => _repo.GetMasterNamesAsync(tenantId, ct), suffix: "names");

            if (request.ImplementMasterId.HasValue && !masterNames.ContainsKey(request.ImplementMasterId.Value))
            {
                return ServiceResult<ImplementAssetDto>.NotFound($"Implementation master {request.ImplementMasterId} not found.");
            }

            var uploadedUrls = new List<string>();
            try
            {
                var imageUrl = await MediaUploadHelper.ResolveCreateUrlAsync(
                    _cloudinary, imageFile, request.ImageUrl, tenantId, "implements", uploadedUrls, ct);

                var entity = new ImplementAsset
                {
                    TenantId = tenantId,
                    ImplementMasterId = request.ImplementMasterId,
                    Name = NormalizeOptional(request.Name),
                    OwnershipType = request.OwnershipType,
                    Status = request.Status,
                    ImageUrl = imageUrl,
                    Description = NormalizeOptional(request.Description),
                    CreatedAt = DateTime.UtcNow,
                    CreatedBy = actorUserId
                };

                var created = await _repo.AddAssetAsync(entity, ct);
                TramsCacheInvalidator.OnImplementAssetChanged(_memoryCache, tenantId);
                return ServiceResult<ImplementAssetDto>.Created(MapAsset(created, masterNames), "Implement asset created successfully.");
            }
            catch
            {
                await MediaUploadHelper.CleanupUrlsAsync(_cloudinary, uploadedUrls, ct);
                throw;
            }
        }, "creating implement asset");

    public Task<ServiceResult<ImplementAssetDto>> UpdateAsync(
        long tenantId,
        long id,
        UpdateImplementAssetRequest request,
        FileUploadInput? imageFile = null,
        CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetAssetByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<ImplementAssetDto>.NotFound($"Implement asset {id} not found.");

            var masterNames = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache, MastersScope, tenantId, () => _repo.GetMasterNamesAsync(tenantId, ct), suffix: "names");

            if (request.ImplementMasterId.HasValue && !masterNames.ContainsKey(request.ImplementMasterId.Value))
            {
                return ServiceResult<ImplementAssetDto>.NotFound($"Implementation master {request.ImplementMasterId} not found.");
            }

            var uploadedUrls = new List<string>();
            var urlsToDeleteOnSuccess = new List<string>();
            try
            {
                entity.ImageUrl = await MediaUploadHelper.ResolveUpdateUrlAsync(
                    _cloudinary, imageFile, request.ImageUrl, entity.ImageUrl, tenantId, "implements", uploadedUrls, urlsToDeleteOnSuccess, ct);
                entity.ImplementMasterId = request.ImplementMasterId;
                entity.Name = NormalizeOptional(request.Name);
                entity.OwnershipType = request.OwnershipType;
                entity.Status = request.Status;
                entity.Description = NormalizeOptional(request.Description);

                await _repo.UpdateAssetAsync(entity, ct);
                TramsCacheInvalidator.OnImplementAssetChanged(_memoryCache, tenantId);
            }
            catch
            {
                await MediaUploadHelper.CleanupUrlsAsync(_cloudinary, uploadedUrls, ct);
                throw;
            }

            await MediaUploadHelper.CleanupUrlsAsync(_cloudinary, urlsToDeleteOnSuccess, ct);
            return ServiceResult<ImplementAssetDto>.Ok(MapAsset(entity, masterNames), "Implement asset updated successfully.");
        }, $"updating implement asset {id}");

    public Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetAssetByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<bool>.NotFound($"Implement asset {id} not found.");

            entity.IsDelete = true;
            await _repo.UpdateAssetAsync(entity, ct);
            TramsCacheInvalidator.OnImplementAssetChanged(_memoryCache, tenantId);
            return ServiceResult<bool>.Ok(true, "Implement asset deleted successfully.");
        }, $"deleting implement asset {id}");

    private static ImplementAssetDto MapAsset(ImplementAsset a, IReadOnlyDictionary<long, string> masterNames) => new()
    {
        ImplementAssetId = a.ImplementAssetId,
        TenantId = a.TenantId,
        ImplementMasterId = a.ImplementMasterId,
        ImplementationName = a.ImplementMasterId.HasValue && masterNames.TryGetValue(a.ImplementMasterId.Value, out var name) ? name : null,
        ImplementCode = a.ImplementCode,
        Name = a.Name,
        OwnershipType = a.OwnershipType,
        Status = a.Status,
        ImageUrl = a.ImageUrl,
        Description = a.Description,
        CreatedAt = a.CreatedAt,
        CreatedBy = a.CreatedBy
    };
}
