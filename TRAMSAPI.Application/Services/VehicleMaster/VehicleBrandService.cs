using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public class VehicleBrandService : BaseService, IVehicleBrandService
{
    private const string CacheScope = "vehicle-brands";

    private readonly IVehicleBrandRepository _repository;
    private readonly IMemoryCache _memoryCache;

    public VehicleBrandService(IVehicleBrandRepository repository, IMemoryCache memoryCache, ILogger<VehicleBrandService> logger)
        : base(logger)
    {
        _repository = repository;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<VehicleBrandResponseDto>> CreateAsync(CreateVehicleBrandDto dto) =>
        ExecuteAsync(async () =>
        {
            var brandName = dto.BrandName.Trim();
            if (string.IsNullOrWhiteSpace(brandName))
                return ServiceResult<VehicleBrandResponseDto>.BadRequest("Brand name is required.");

            var targetTenantId = dto.TenantId ?? 0;

            if (await _repository.ExistsAsync(brandName, targetTenantId))
                return ServiceResult<VehicleBrandResponseDto>.Conflict($"Vehicle brand '{brandName}' already exists.");

            var entity = new VehicleBrand
            {
                TenantId = targetTenantId,
                BrandName = brandName,
                Description = NormalizeOptional(dto.Description),
                Status = VehicleMasterStatus.Active,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = dto.CreatedBy
            };

            var created = await _repository.CreateAsync(entity);
            TramsCacheInvalidator.OnVehicleMasterChanged(_memoryCache, targetTenantId, CacheScope);
            return ServiceResult<VehicleBrandResponseDto>.Created(MapToResponse(created), "Vehicle brand created successfully.");
        }, "creating vehicle brand");

    public Task<ServiceResult<PagedResultDto<VehicleBrandResponseDto>>> GetAllAsync(long tenantId, PaginationFilterDto? filter = null) =>
        ExecuteAsync(async () =>
        {
            var effectiveFilter = filter ?? new PaginationFilterDto();
            var entities = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScope,
                tenantId,
                async () => (await _repository.GetAllAsync(tenantId)).ToList());

            if (effectiveFilter.NormalizedSearch is { } search)
            {
                entities = entities.Where(x =>
                    x.BrandName.ToLowerInvariant().Contains(search) ||
                    (x.Description != null && x.Description.ToLowerInvariant().Contains(search))).ToList();
            }

            return ServiceResult<PagedResultDto<VehicleBrandResponseDto>>.Ok(
                ToPagedResult(entities, effectiveFilter, MapToResponse));
        }, "retrieving vehicle brands");

    public Task<ServiceResult<VehicleBrandResponseDto>> GetByIdAsync(long id, long tenantId) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repository.GetByIdAsync(id, tenantId);
            return entity == null
                ? ServiceResult<VehicleBrandResponseDto>.NotFound($"Vehicle brand with ID {id} not found.")
                : ServiceResult<VehicleBrandResponseDto>.Ok(MapToResponse(entity));
        }, $"retrieving vehicle brand {id}");

    public Task<ServiceResult<VehicleBrandResponseDto>> UpdateAsync(long id, long tenantId, UpdateVehicleBrandDto dto, bool isDeveloper = false) =>
        ExecuteAsync(async () =>
        {
            var brandName = dto.BrandName.Trim();
            if (string.IsNullOrWhiteSpace(brandName))
                return ServiceResult<VehicleBrandResponseDto>.BadRequest("Brand name is required.");

            if (!Enum.IsDefined(dto.Status))
                return ServiceResult<VehicleBrandResponseDto>.BadRequest("Status must be 0 (Inactive), 1 (Active), or 2 (Deleted).");

            var entity = await _repository.GetByIdAsync(id, tenantId);
            if (entity == null)
                return ServiceResult<VehicleBrandResponseDto>.NotFound($"Vehicle brand with ID {id} not found.");

            if (entity.TenantId == 0 && !isDeveloper)
                return ServiceResult<VehicleBrandResponseDto>.Forbidden("Shared global master records (Tenant 0) can only be modified by system administrators.");

            if (await _repository.ExistsAsync(brandName, tenantId, id))
                return ServiceResult<VehicleBrandResponseDto>.Conflict($"Vehicle brand '{brandName}' already exists.");

            entity.BrandName = brandName;
            entity.Description = NormalizeOptional(dto.Description);
            entity.Status = dto.Status;
            if (dto.Status == VehicleMasterStatus.Deleted)
                entity.IsDelete = true;

            var updated = await _repository.UpdateAsync(entity);
            TramsCacheInvalidator.OnVehicleMasterChanged(_memoryCache, entity.TenantId, CacheScope);
            return ServiceResult<VehicleBrandResponseDto>.Ok(MapToResponse(updated), "Vehicle brand updated successfully.");
        }, $"updating vehicle brand {id}");

    public Task<ServiceResult<bool>> DeleteAsync(long id, long tenantId, bool isDeveloper = false) =>
        ExecuteAsync(async () =>
        {
            var existing = await _repository.GetByIdAsync(id, tenantId);
            if (existing == null)
                return ServiceResult<bool>.NotFound($"Vehicle brand with ID {id} not found.");

            if (existing.TenantId == 0 && !isDeveloper)
                return ServiceResult<bool>.Forbidden("Shared global master records (Tenant 0) can only be deleted by system administrators.");

            var deleted = await _repository.DeleteAsync(id, existing.TenantId);
            if (deleted)
                TramsCacheInvalidator.OnVehicleMasterChanged(_memoryCache, existing.TenantId, CacheScope);
            return deleted
                ? ServiceResult<bool>.Ok(true, "Vehicle brand deleted successfully.")
                : ServiceResult<bool>.NotFound($"Vehicle brand with ID {id} not found.");
        }, $"deleting vehicle brand {id}");

    private static VehicleBrandResponseDto MapToResponse(VehicleBrand entity) => new()
    {
        VehicleBrandId = entity.VehicleBrandId,
        TenantId = entity.TenantId,
        BrandName = entity.BrandName,
        Description = entity.Description,
        Status = entity.Status
    };
}
