using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.MaintenanceTypes;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Application.Services;

/// <summary>
/// Business logic service managing <see cref="MaintenanceType"/> operations.
/// </summary>
public class MaintenanceTypeService : BaseService, IMaintenanceTypeService
{
    private const string CacheScope = "maintenance-types";

    private readonly IMaintenanceTypeRepository _repository;
    private readonly IMemoryCache _memoryCache;

    public MaintenanceTypeService(
        IMaintenanceTypeRepository repository,
        IMemoryCache memoryCache,
        ILogger<MaintenanceTypeService> logger) : base(logger)
    {
        _repository = repository;
        _memoryCache = memoryCache;
    }

    public async Task<ServiceResult<PagedResultDto<MaintenanceTypeDto>>> GetAllAsync(
        long tenantId,
        bool? isActive = null,
        PaginationFilterDto? filter = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var effectiveFilter = filter ?? new PaginationFilterDto();
            var allItems = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScope,
                tenantId,
                () => _repository.GetAllAsync(tenantId, null, cancellationToken));

            IEnumerable<MaintenanceType> filtered = allItems;
            if (isActive.HasValue)
                filtered = filtered.Where(x => x.IsActive == isActive.Value);

            if (effectiveFilter.NormalizedSearch is { } search)
            {
                filtered = filtered.Where(x =>
                    x.MaintenanceName.ToLowerInvariant().Contains(search) ||
                    (x.Description != null && x.Description.ToLowerInvariant().Contains(search)));
            }

            return ServiceResult<PagedResultDto<MaintenanceTypeDto>>.Ok(
                ToPagedResult(filtered.ToList(), effectiveFilter, MapToDto));
        }
        catch (Exception ex)
        {
            return HandleException<PagedResultDto<MaintenanceTypeDto>>(ex, "retrieving maintenance types", cancellationToken);
        }
    }

    public async Task<ServiceResult<MaintenanceTypeDto>> GetByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        try
        {
            var entity = await _repository.GetByIdAsync(id, cancellationToken);
            if (entity is null)
            {
                return ServiceResult<MaintenanceTypeDto>.NotFound($"Maintenance type with ID {id} was not found.");
            }

            return ServiceResult<MaintenanceTypeDto>.Ok(MapToDto(entity));
        }
        catch (Exception ex)
        {
            return HandleException<MaintenanceTypeDto>(ex, $"retrieving maintenance type {id}", cancellationToken);
        }
    }

    public async Task<ServiceResult<MaintenanceTypeDto>> CreateAsync(
        CreateMaintenanceTypeRequest request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var normalizedName = request.MaintenanceName.Trim();
            if (string.IsNullOrWhiteSpace(normalizedName))
            {
                return ServiceResult<MaintenanceTypeDto>.BadRequest("MaintenanceName cannot be empty.");
            }

            var targetTenantId = request.TenantId ?? 0;

            if (!await _repository.TenantExistsAsync(targetTenantId, cancellationToken))
            {
                return ServiceResult<MaintenanceTypeDto>.BadRequest($"Tenant {targetTenantId} was not found.");
            }

            if (await _repository.ExistsByNameAsync(targetTenantId, normalizedName, cancellationToken: cancellationToken))
            {
                return ServiceResult<MaintenanceTypeDto>.Conflict(
                    $"Maintenance type '{normalizedName}' already exists for tenant {targetTenantId}.");
            }

            var entity = new MaintenanceType
            {
                TenantId = targetTenantId,
                MaintenanceName = normalizedName,
                Description = NormalizeOptional(request.Description),
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = request.CreatedBy
            };

            var created = await _repository.AddAsync(entity, cancellationToken);
            TramsCacheInvalidator.OnMaintenanceTypeChanged(_memoryCache, targetTenantId);
            return ServiceResult<MaintenanceTypeDto>.Created(MapToDto(created), "Maintenance type created successfully.");
        }
        catch (Exception ex)
        {
            return HandleException<MaintenanceTypeDto>(ex, "creating maintenance type", cancellationToken);
        }
    }

    public async Task<ServiceResult<MaintenanceTypeDto>> UpdateAsync(
        long id,
        UpdateMaintenanceTypeRequest request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var entity = await _repository.GetByIdAsync(id, cancellationToken);
            if (entity is null)
            {
                return ServiceResult<MaintenanceTypeDto>.NotFound($"Maintenance type with ID {id} was not found.");
            }

            var normalizedName = request.MaintenanceName.Trim();
            if (string.IsNullOrWhiteSpace(normalizedName))
            {
                return ServiceResult<MaintenanceTypeDto>.BadRequest("MaintenanceName cannot be empty.");
            }

            if (await _repository.ExistsByNameAsync(entity.TenantId, normalizedName, excludeId: id, cancellationToken: cancellationToken))
            {
                return ServiceResult<MaintenanceTypeDto>.Conflict(
                    $"Maintenance type '{normalizedName}' already exists for tenant {entity.TenantId}.");
            }

            entity.MaintenanceName = normalizedName;
            entity.Description = NormalizeOptional(request.Description);
            entity.IsActive = request.IsActive;

            await _repository.UpdateAsync(entity, cancellationToken);
            TramsCacheInvalidator.OnMaintenanceTypeChanged(_memoryCache, entity.TenantId);
            return ServiceResult<MaintenanceTypeDto>.Ok(MapToDto(entity), "Maintenance type updated successfully.");
        }
        catch (Exception ex)
        {
            return HandleException<MaintenanceTypeDto>(ex, $"updating maintenance type {id}", cancellationToken);
        }
    }

    public async Task<ServiceResult<object?>> DeleteAsync(long id, CancellationToken cancellationToken = default)
    {
        try
        {
            var entity = await _repository.GetByIdAsync(id, cancellationToken);
            if (entity is null)
            {
                return ServiceResult<object?>.NotFound($"Maintenance type with ID {id} was not found.");
            }

            if (await _repository.HasMaintenanceRecordsAsync(id, cancellationToken))
            {
                return ServiceResult<object?>.Conflict(
                    $"Cannot delete maintenance type {id} because it is referenced by existing vehicle maintenance records.");
            }

            await _repository.DeleteAsync(entity, cancellationToken);
            TramsCacheInvalidator.OnMaintenanceTypeChanged(_memoryCache, entity.TenantId);
            return ServiceResult<object?>.Ok(null, "Maintenance type deleted successfully.");
        }
        catch (Exception ex)
        {
            return HandleException<object?>(ex, $"deleting maintenance type {id}", cancellationToken);
        }
    }

    private static MaintenanceTypeDto MapToDto(MaintenanceType entity) => new()
    {
        MaintenanceTypeId = entity.MaintenanceTypeId,
        TenantId = entity.TenantId,
        MaintenanceName = entity.MaintenanceName,
        Description = entity.Description,
        IsActive = entity.IsActive,
        CreatedAt = entity.CreatedAt,
        CreatedBy = entity.CreatedBy
    };
}
