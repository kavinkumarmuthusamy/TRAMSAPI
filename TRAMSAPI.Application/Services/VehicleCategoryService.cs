using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public class VehicleCategoryService : BaseService, IVehicleCategoryService
{
    private const string CacheScope = "vehicle-categories";
    private const string DependentTypeCacheScope = "vehicle-types";

    private readonly IVehicleCategoryRepository _repository;
    private readonly IMemoryCache _memoryCache;

    public VehicleCategoryService(IVehicleCategoryRepository repository, IMemoryCache memoryCache, ILogger<VehicleCategoryService> logger)
        : base(logger)
    {
        _repository = repository;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<VehicleCategoryResponseDto>> CreateAsync(CreateVehicleCategoryDto dto) =>
        ExecuteAsync(async () =>
        {
            var categoryName = dto.CategoryName.Trim();
            if (string.IsNullOrWhiteSpace(categoryName))
                return ServiceResult<VehicleCategoryResponseDto>.BadRequest("Category name is required.");

            var targetTenantId = dto.TenantId ?? 0;

            if (await _repository.ExistsAsync(categoryName, targetTenantId))
                return ServiceResult<VehicleCategoryResponseDto>.Conflict($"Vehicle category '{categoryName}' already exists.");

            var entity = new VehicleCategory
            {
                TenantId = targetTenantId,
                CategoryName = categoryName,
                Description = NormalizeOptional(dto.Description),
                Status = VehicleMasterStatus.Active,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = dto.CreatedBy
            };

            var created = await _repository.CreateAsync(entity);
            TramsCacheInvalidator.OnVehicleMasterChanged(_memoryCache, targetTenantId, CacheScope);
            return ServiceResult<VehicleCategoryResponseDto>.Created(MapToResponse(created), "Vehicle category created successfully.");
        }, "creating vehicle category");

    public Task<ServiceResult<PagedResultDto<VehicleCategoryResponseDto>>> GetAllAsync(long tenantId, PaginationFilterDto? filter = null) =>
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
                    x.CategoryName.ToLowerInvariant().Contains(search) ||
                    (x.Description != null && x.Description.ToLowerInvariant().Contains(search))).ToList();
            }

            return ServiceResult<PagedResultDto<VehicleCategoryResponseDto>>.Ok(
                ToPagedResult(entities, effectiveFilter, MapToResponse));
        }, "retrieving vehicle categories");

    public Task<ServiceResult<VehicleCategoryResponseDto>> GetByIdAsync(long id, long tenantId) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repository.GetByIdAsync(id, tenantId);
            return entity == null
                ? ServiceResult<VehicleCategoryResponseDto>.NotFound($"Vehicle category with ID {id} not found.")
                : ServiceResult<VehicleCategoryResponseDto>.Ok(MapToResponse(entity));
        }, $"retrieving vehicle category {id}");

    public Task<ServiceResult<VehicleCategoryResponseDto>> UpdateAsync(long id, long tenantId, UpdateVehicleCategoryDto dto, bool isDeveloper = false) =>
        ExecuteAsync(async () =>
        {
            var categoryName = dto.CategoryName.Trim();
            if (string.IsNullOrWhiteSpace(categoryName))
                return ServiceResult<VehicleCategoryResponseDto>.BadRequest("Category name is required.");

            if (!Enum.IsDefined(dto.Status))
                return ServiceResult<VehicleCategoryResponseDto>.BadRequest("Status must be 0 (Inactive), 1 (Active), or 2 (Deleted).");

            var entity = await _repository.GetByIdAsync(id, tenantId);
            if (entity == null)
                return ServiceResult<VehicleCategoryResponseDto>.NotFound($"Vehicle category with ID {id} not found.");

            if (entity.TenantId == 0 && !isDeveloper)
                return ServiceResult<VehicleCategoryResponseDto>.Forbidden("Shared global master records (Tenant 0) can only be modified by system administrators.");

            if (await _repository.ExistsAsync(categoryName, tenantId, id))
                return ServiceResult<VehicleCategoryResponseDto>.Conflict($"Vehicle category '{categoryName}' already exists.");

            entity.CategoryName = categoryName;
            entity.Description = NormalizeOptional(dto.Description);
            entity.Status = dto.Status;
            if (dto.Status == VehicleMasterStatus.Deleted)
                entity.IsDelete = true;

            var updated = await _repository.UpdateAsync(entity);
            TramsCacheInvalidator.OnVehicleMasterChanged(_memoryCache, entity.TenantId, CacheScope);
            VersionedCacheHelper.InvalidateLookup(_memoryCache, entity.TenantId, DependentTypeCacheScope);
            return ServiceResult<VehicleCategoryResponseDto>.Ok(MapToResponse(updated), "Vehicle category updated successfully.");
        }, $"updating vehicle category {id}");

    public Task<ServiceResult<bool>> DeleteAsync(long id, long tenantId, bool isDeveloper = false) =>
        ExecuteAsync(async () =>
        {
            var existing = await _repository.GetByIdAsync(id, tenantId);
            if (existing == null)
                return ServiceResult<bool>.NotFound($"Vehicle category with ID {id} not found.");

            if (existing.TenantId == 0 && !isDeveloper)
                return ServiceResult<bool>.Forbidden("Shared global master records (Tenant 0) can only be deleted by system administrators.");

            var deleted = await _repository.DeleteAsync(id, existing.TenantId);
            if (deleted)
            {
                TramsCacheInvalidator.OnVehicleMasterChanged(_memoryCache, existing.TenantId, CacheScope);
                VersionedCacheHelper.InvalidateLookup(_memoryCache, existing.TenantId, DependentTypeCacheScope);
            }
            return deleted
                ? ServiceResult<bool>.Ok(true, "Vehicle category deleted successfully.")
                : ServiceResult<bool>.NotFound($"Vehicle category with ID {id} not found.");
        }, $"deleting vehicle category {id}");

    private static VehicleCategoryResponseDto MapToResponse(VehicleCategory entity) => new()
    {
        VehicleCategoryId = entity.VehicleCategoryId,
        TenantId = entity.TenantId,
        CategoryName = entity.CategoryName,
        Description = entity.Description,
        Status = entity.Status
    };
}
