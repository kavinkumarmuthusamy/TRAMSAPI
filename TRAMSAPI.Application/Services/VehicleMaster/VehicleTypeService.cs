using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public class VehicleTypeService : BaseService, IVehicleTypeService
{
    private const string CacheScope = "vehicle-types";

    private readonly IVehicleTypeRepository _repository;
    private readonly IMemoryCache _memoryCache;

    public VehicleTypeService(IVehicleTypeRepository repository, IMemoryCache memoryCache, ILogger<VehicleTypeService> logger)
        : base(logger)
    {
        _repository = repository;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<VehicleTypeResponseDto>> CreateAsync(CreateVehicleTypeDto dto) =>
        ExecuteAsync(async () =>
        {
            var typeName = dto.TypeName.Trim();
            if (string.IsNullOrWhiteSpace(typeName))
                return ServiceResult<VehicleTypeResponseDto>.BadRequest("Type name is required.");

            var targetTenantId = dto.TenantId ?? 0;

            if (!await _repository.CategoryExistsAsync(dto.VehicleCategoryId, targetTenantId))
                return ServiceResult<VehicleTypeResponseDto>.NotFound($"Vehicle category with ID {dto.VehicleCategoryId} not found.");

            if (await _repository.ExistsAsync(typeName, targetTenantId))
                return ServiceResult<VehicleTypeResponseDto>.Conflict($"Vehicle type '{typeName}' already exists.");

            var entity = new VehicleType
            {
                TenantId = targetTenantId,
                VehicleCategoryId = dto.VehicleCategoryId,
                TypeName = typeName,
                Description = NormalizeOptional(dto.Description),
                Status = VehicleMasterStatus.Active,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = dto.CreatedBy
            };

            var created = await _repository.CreateAsync(entity);
            TramsCacheInvalidator.OnVehicleMasterChanged(_memoryCache, targetTenantId, CacheScope);
            var loaded = await _repository.GetByIdAsync(created.VehicleTypeId, targetTenantId) ?? created;
            return ServiceResult<VehicleTypeResponseDto>.Created(MapToResponse(loaded), "Vehicle type created successfully.");
        }, "creating vehicle type");

    public Task<ServiceResult<PagedResultDto<VehicleTypeResponseDto>>> GetAllAsync(long tenantId, PaginationFilterDto? filter = null) =>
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
                    x.TypeName.ToLowerInvariant().Contains(search) ||
                    (x.Category?.CategoryName != null && x.Category.CategoryName.ToLowerInvariant().Contains(search)) ||
                    (x.Description != null && x.Description.ToLowerInvariant().Contains(search))).ToList();
            }

            return ServiceResult<PagedResultDto<VehicleTypeResponseDto>>.Ok(
                ToPagedResult(entities, effectiveFilter, MapToResponse));
        }, "retrieving vehicle types");

    public Task<ServiceResult<VehicleTypeResponseDto>> GetByIdAsync(long id, long tenantId) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repository.GetByIdAsync(id, tenantId);
            return entity == null
                ? ServiceResult<VehicleTypeResponseDto>.NotFound($"Vehicle type with ID {id} not found.")
                : ServiceResult<VehicleTypeResponseDto>.Ok(MapToResponse(entity));
        }, $"retrieving vehicle type {id}");

    public Task<ServiceResult<VehicleTypeResponseDto>> UpdateAsync(long id, long tenantId, UpdateVehicleTypeDto dto, bool isDeveloper = false) =>
        ExecuteAsync(async () =>
        {
            var typeName = dto.TypeName.Trim();
            if (string.IsNullOrWhiteSpace(typeName))
                return ServiceResult<VehicleTypeResponseDto>.BadRequest("Type name is required.");

            if (!Enum.IsDefined(dto.Status))
                return ServiceResult<VehicleTypeResponseDto>.BadRequest("Status must be 0 (Inactive), 1 (Active), or 2 (Deleted).");

            var entity = await _repository.GetByIdAsync(id, tenantId);
            if (entity == null)
                return ServiceResult<VehicleTypeResponseDto>.NotFound($"Vehicle type with ID {id} not found.");

            if (entity.TenantId == 0 && !isDeveloper)
                return ServiceResult<VehicleTypeResponseDto>.Forbidden("Shared global master records (Tenant 0) can only be modified by system administrators.");

            if (!await _repository.CategoryExistsAsync(dto.VehicleCategoryId, tenantId))
                return ServiceResult<VehicleTypeResponseDto>.NotFound($"Vehicle category with ID {dto.VehicleCategoryId} not found.");

            if (await _repository.ExistsAsync(typeName, tenantId, id))
                return ServiceResult<VehicleTypeResponseDto>.Conflict($"Vehicle type '{typeName}' already exists.");

            entity.VehicleCategoryId = dto.VehicleCategoryId;
            entity.TypeName = typeName;
            entity.Description = NormalizeOptional(dto.Description);
            entity.Status = dto.Status;
            if (dto.Status == VehicleMasterStatus.Deleted)
                entity.IsDelete = true;

            await _repository.UpdateAsync(entity);
            TramsCacheInvalidator.OnVehicleMasterChanged(_memoryCache, entity.TenantId, CacheScope);
            var loaded = await _repository.GetByIdAsync(id, tenantId) ?? entity;
            return ServiceResult<VehicleTypeResponseDto>.Ok(MapToResponse(loaded), "Vehicle type updated successfully.");
        }, $"updating vehicle type {id}");

    public Task<ServiceResult<bool>> DeleteAsync(long id, long tenantId, bool isDeveloper = false) =>
        ExecuteAsync(async () =>
        {
            var existing = await _repository.GetByIdAsync(id, tenantId);
            if (existing == null)
                return ServiceResult<bool>.NotFound($"Vehicle type with ID {id} not found.");

            if (existing.TenantId == 0 && !isDeveloper)
                return ServiceResult<bool>.Forbidden("Shared global master records (Tenant 0) can only be deleted by system administrators.");

            var deleted = await _repository.DeleteAsync(id, existing.TenantId);
            if (deleted)
                TramsCacheInvalidator.OnVehicleMasterChanged(_memoryCache, existing.TenantId, CacheScope);
            return deleted
                ? ServiceResult<bool>.Ok(true, "Vehicle type deleted successfully.")
                : ServiceResult<bool>.NotFound($"Vehicle type with ID {id} not found.");
        }, $"deleting vehicle type {id}");

    private static VehicleTypeResponseDto MapToResponse(VehicleType entity) => new()
    {
        VehicleTypeId = entity.VehicleTypeId,
        TenantId = entity.TenantId,
        VehicleCategoryId = entity.VehicleCategoryId,
        CategoryName = entity.Category?.CategoryName,
        TypeName = entity.TypeName,
        Description = entity.Description,
        Status = entity.Status
    };
}
