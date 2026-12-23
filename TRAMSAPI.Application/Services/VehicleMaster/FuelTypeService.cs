using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public class FuelTypeService : BaseService, IFuelTypeService
{
    private const string CacheScope = "fuel-types";

    private readonly IFuelTypeRepository _repository;
    private readonly IMemoryCache _memoryCache;

    public FuelTypeService(IFuelTypeRepository repository, IMemoryCache memoryCache, ILogger<FuelTypeService> logger)
        : base(logger)
    {
        _repository = repository;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<FuelTypeResponseDto>> CreateAsync(CreateFuelTypeDto dto) =>
        ExecuteAsync(async () =>
        {
            var fuelName = dto.FuelName.Trim();
            if (string.IsNullOrWhiteSpace(fuelName))
                return ServiceResult<FuelTypeResponseDto>.BadRequest("Fuel name is required.");

            var targetTenantId = dto.TenantId ?? 0;

            if (await _repository.ExistsAsync(fuelName, targetTenantId))
                return ServiceResult<FuelTypeResponseDto>.Conflict($"Fuel type '{fuelName}' already exists.");

            var entity = new FuelType
            {
                TenantId = targetTenantId,
                FuelName = fuelName,
                Status = VehicleMasterStatus.Active,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = dto.CreatedBy
            };

            var created = await _repository.CreateAsync(entity);
            TramsCacheInvalidator.OnVehicleMasterChanged(_memoryCache, targetTenantId, CacheScope);
            return ServiceResult<FuelTypeResponseDto>.Created(MapToResponse(created), "Fuel type created successfully.");
        }, "creating fuel type");

    public Task<ServiceResult<PagedResultDto<FuelTypeResponseDto>>> GetAllAsync(long tenantId, PaginationFilterDto? filter = null) =>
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
                entities = entities.Where(x => x.FuelName.ToLowerInvariant().Contains(search)).ToList();
            }

            return ServiceResult<PagedResultDto<FuelTypeResponseDto>>.Ok(
                ToPagedResult(entities, effectiveFilter, MapToResponse));
        }, "retrieving fuel types");

    public Task<ServiceResult<FuelTypeResponseDto>> GetByIdAsync(long id, long tenantId) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repository.GetByIdAsync(id, tenantId);
            return entity == null
                ? ServiceResult<FuelTypeResponseDto>.NotFound($"Fuel type with ID {id} not found.")
                : ServiceResult<FuelTypeResponseDto>.Ok(MapToResponse(entity));
        }, $"retrieving fuel type {id}");

    public Task<ServiceResult<FuelTypeResponseDto>> UpdateAsync(long id, long tenantId, UpdateFuelTypeDto dto, bool isDeveloper = false) =>
        ExecuteAsync(async () =>
        {
            var fuelName = dto.FuelName.Trim();
            if (string.IsNullOrWhiteSpace(fuelName))
                return ServiceResult<FuelTypeResponseDto>.BadRequest("Fuel name is required.");

            if (!Enum.IsDefined(dto.Status))
                return ServiceResult<FuelTypeResponseDto>.BadRequest("Status must be 0 (Inactive), 1 (Active), or 2 (Deleted).");

            var entity = await _repository.GetByIdAsync(id, tenantId);
            if (entity == null)
                return ServiceResult<FuelTypeResponseDto>.NotFound($"Fuel type with ID {id} not found.");

            if (entity.TenantId == 0 && !isDeveloper)
                return ServiceResult<FuelTypeResponseDto>.Forbidden("Shared global master records (Tenant 0) can only be modified by system administrators.");

            if (await _repository.ExistsAsync(fuelName, tenantId, id))
                return ServiceResult<FuelTypeResponseDto>.Conflict($"Fuel type '{fuelName}' already exists.");

            entity.FuelName = fuelName;
            entity.Status = dto.Status;
            if (dto.Status == VehicleMasterStatus.Deleted)
                entity.IsDelete = true;

            var updated = await _repository.UpdateAsync(entity);
            TramsCacheInvalidator.OnVehicleMasterChanged(_memoryCache, entity.TenantId, CacheScope);
            return ServiceResult<FuelTypeResponseDto>.Ok(MapToResponse(updated), "Fuel type updated successfully.");
        }, $"updating fuel type {id}");

    public Task<ServiceResult<bool>> DeleteAsync(long id, long tenantId, bool isDeveloper = false) =>
        ExecuteAsync(async () =>
        {
            var existing = await _repository.GetByIdAsync(id, tenantId);
            if (existing == null)
                return ServiceResult<bool>.NotFound($"Fuel type with ID {id} not found.");

            if (existing.TenantId == 0 && !isDeveloper)
                return ServiceResult<bool>.Forbidden("Shared global master records (Tenant 0) can only be deleted by system administrators.");

            var deleted = await _repository.DeleteAsync(id, existing.TenantId);
            if (deleted)
                TramsCacheInvalidator.OnVehicleMasterChanged(_memoryCache, existing.TenantId, CacheScope);
            return deleted
                ? ServiceResult<bool>.Ok(true, "Fuel type deleted successfully.")
                : ServiceResult<bool>.NotFound($"Fuel type with ID {id} not found.");
        }, $"deleting fuel type {id}");

    private static FuelTypeResponseDto MapToResponse(FuelType entity) => new()
    {
        FuelTypeId = entity.FuelTypeId,
        TenantId = entity.TenantId,
        FuelName = entity.FuelName,
        Status = entity.Status
    };
}
