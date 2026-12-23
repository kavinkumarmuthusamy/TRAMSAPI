using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Uploads;
using TRAMSAPI.Application.DTOs.VehicleMaintenanceRecords;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Application.Services;

/// <summary>
/// Business logic service managing <see cref="VehicleMaintenanceRecord"/> operations.
/// </summary>
public class VehicleMaintenanceRecordService : BaseService, IVehicleMaintenanceRecordService
{
    private readonly IVehicleMaintenanceRecordRepository _repository;
    private readonly ICloudinaryService _cloudinary;
    private readonly IMemoryCache _memoryCache;

    public VehicleMaintenanceRecordService(
        IVehicleMaintenanceRecordRepository repository,
        ICloudinaryService cloudinary,
        IMemoryCache memoryCache,
        ILogger<VehicleMaintenanceRecordService> logger) : base(logger)
    {
        _repository = repository;
        _cloudinary = cloudinary;
        _memoryCache = memoryCache;
    }

    public async Task<ServiceResult<PagedResultDto<VehicleMaintenanceRecordDto>>> GetAllAsync(
        long tenantId,
        long? vehicleId = null,
        long? implementAssetId = null,
        long? maintenanceTypeId = null,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        PaginationFilterDto? filter = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (fromDate.HasValue && toDate.HasValue && fromDate.Value > toDate.Value)
            {
                return ServiceResult<PagedResultDto<VehicleMaintenanceRecordDto>>.BadRequest(
                    "fromDate cannot be later than toDate.");
            }

            var effectiveFilter = filter ?? new PaginationFilterDto();
            var suffix = $"v{vehicleId}:i{implementAssetId}:m{maintenanceTypeId}:f{fromDate}:t{toDate}:p{effectiveFilter.NormalizedPageNumber}:s{effectiveFilter.NormalizedPageSize}:q{effectiveFilter.NormalizedSearch}";

            var paged = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.MaintenanceRecords,
                tenantId,
                async () =>
                {
                    var (items, totalCount) = await _repository.GetPagedAsync(
                        tenantId,
                        vehicleId,
                        implementAssetId,
                        maintenanceTypeId,
                        fromDate,
                        toDate,
                        effectiveFilter,
                        cancellationToken);

                    return PagedResultDto<VehicleMaintenanceRecordDto>.Create(
                        items.Select(x => MapToDto(x)).ToList(),
                        totalCount,
                        effectiveFilter.NormalizedPageNumber,
                        effectiveFilter.NormalizedPageSize);
                },
                VersionedCacheHelper.ResolveQueryTtl(effectiveFilter.NormalizedSearch, VersionedCacheHelper.SignedReadTtl),
                suffix);

            return ServiceResult<PagedResultDto<VehicleMaintenanceRecordDto>>.Ok(paged);
        }
        catch (Exception ex)
        {
            return HandleException<PagedResultDto<VehicleMaintenanceRecordDto>>(
                ex,
                "retrieving vehicle maintenance records",
                cancellationToken);
        }
    }

    public async Task<ServiceResult<VehicleMaintenanceRecordDto>> GetByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        try
        {
            var dto = await VersionedCacheHelper.GetOrCreateNullableAsync(
                _memoryCache,
                CacheScopes.MaintenanceRecords,
                0,
                async () =>
                {
                    var entity = await _repository.GetByIdAsync(id, trackChanges: false, cancellationToken);
                    return entity is null ? null : MapToDto(entity);
                },
                VersionedCacheHelper.SignedReadTtl,
                $"id:{id}");

            if (dto is null)
            {
                return ServiceResult<VehicleMaintenanceRecordDto>.NotFound(
                    $"Vehicle maintenance record with ID {id} was not found.");
            }

            return ServiceResult<VehicleMaintenanceRecordDto>.Ok(dto);
        }
        catch (Exception ex)
        {
            return HandleException<VehicleMaintenanceRecordDto>(
                ex,
                $"retrieving vehicle maintenance record {id}",
                cancellationToken);
        }
    }

    public async Task<ServiceResult<VehicleMaintenanceRecordDto>> CreateAsync(
        CreateVehicleMaintenanceRecordRequest request,
        FileUploadInput? invoiceFile = null,
        CancellationToken cancellationToken = default)
    {
        var uploadedUrls = new List<string>();
        try
        {
            var (validationError, resolved) = await ValidateRecordAsync(
                request.TenantId,
                request.VehicleId,
                request.ImplementAssetId,
                request.MaintenanceTypeId,
                request.ServiceReading,
                request.NextServiceReading,
                cancellationToken);

            if (validationError is not null)
            {
                return ServiceResult<VehicleMaintenanceRecordDto>.BadRequest(validationError);
            }

            var invoiceUrl = await MediaUploadHelper.ResolveCreateUrlAsync(
                _cloudinary, invoiceFile, request.InvoiceUrl, request.TenantId, "maintenance", uploadedUrls, cancellationToken);

            var entity = new VehicleMaintenanceRecord
            {
                TenantId = request.TenantId,
                VehicleId = request.VehicleId,
                ImplementAssetId = request.VehicleId.HasValue ? null : request.ImplementAssetId,
                MaintenanceTypeId = request.MaintenanceTypeId,
                ServiceDate = request.ServiceDate,
                ServiceReading = request.ServiceReading,
                ServicePerformedBy = NormalizeOptional(request.ServicePerformedBy),
                ServiceProviderName = NormalizeOptional(request.ServiceProviderName),
                InvoiceUrl = invoiceUrl,
                Description = NormalizeOptional(request.Description),
                NextServiceReading = request.NextServiceReading,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = request.CreatedBy
            };

            var created = await _repository.AddAsync(entity, cancellationToken);
            InvalidateMaintenanceCaches(created.TenantId);
            return ServiceResult<VehicleMaintenanceRecordDto>.Created(
                MapToDto(created, resolved),
                "Vehicle maintenance record created successfully.");
        }
        catch (Exception ex)
        {
            await MediaUploadHelper.CleanupUrlsAsync(_cloudinary, uploadedUrls, cancellationToken);
            return HandleException<VehicleMaintenanceRecordDto>(
                ex,
                "creating vehicle maintenance record",
                cancellationToken);
        }
    }

    public async Task<ServiceResult<VehicleMaintenanceRecordDto>> UpdateAsync(
        long id,
        UpdateVehicleMaintenanceRecordRequest request,
        FileUploadInput? invoiceFile = null,
        CancellationToken cancellationToken = default,
        long? expectedTenantId = null)
    {
        var uploadedUrls = new List<string>();
        var urlsToDeleteOnSuccess = new List<string>();
        try
        {
            var entity = await _repository.GetByIdAsync(id, trackChanges: true, cancellationToken);
            if (entity is null)
            {
                return ServiceResult<VehicleMaintenanceRecordDto>.NotFound(
                    $"Vehicle maintenance record with ID {id} was not found.");
            }

            if (expectedTenantId.HasValue && entity.TenantId != expectedTenantId.Value)
            {
                return ServiceResult<VehicleMaintenanceRecordDto>.Forbidden(
                    "You are not authorized to access records for this tenant.");
            }

            var (validationError, resolved) = await ValidateRecordAsync(
                entity.TenantId,
                request.VehicleId,
                request.ImplementAssetId,
                request.MaintenanceTypeId,
                request.ServiceReading,
                request.NextServiceReading,
                cancellationToken);

            if (validationError is not null)
            {
                return ServiceResult<VehicleMaintenanceRecordDto>.BadRequest(validationError);
            }

            entity.InvoiceUrl = await MediaUploadHelper.ResolveUpdateUrlAsync(
                _cloudinary, invoiceFile, request.InvoiceUrl, entity.InvoiceUrl, entity.TenantId, "maintenance", uploadedUrls, urlsToDeleteOnSuccess, cancellationToken);
            entity.VehicleId = request.VehicleId;
            entity.ImplementAssetId = request.VehicleId.HasValue ? null : request.ImplementAssetId;
            entity.MaintenanceTypeId = request.MaintenanceTypeId;
            entity.ServiceDate = request.ServiceDate;
            entity.ServiceReading = request.ServiceReading;
            entity.ServicePerformedBy = NormalizeOptional(request.ServicePerformedBy);
            entity.ServiceProviderName = NormalizeOptional(request.ServiceProviderName);
            entity.Description = NormalizeOptional(request.Description);
            entity.NextServiceReading = request.NextServiceReading;

            await _repository.UpdateAsync(entity, cancellationToken);
            InvalidateMaintenanceCaches(entity.TenantId);
            await MediaUploadHelper.CleanupUrlsAsync(_cloudinary, urlsToDeleteOnSuccess, cancellationToken);

            return ServiceResult<VehicleMaintenanceRecordDto>.Ok(
                MapToDto(entity, resolved),
                "Vehicle maintenance record updated successfully.");
        }
        catch (Exception ex)
        {
            await MediaUploadHelper.CleanupUrlsAsync(_cloudinary, uploadedUrls, cancellationToken);
            return HandleException<VehicleMaintenanceRecordDto>(
                ex,
                $"updating vehicle maintenance record {id}",
                cancellationToken);
        }
    }

    public async Task<ServiceResult<object?>> DeleteAsync(long id, CancellationToken cancellationToken = default, long? expectedTenantId = null)
    {
        try
        {
            var entity = await _repository.GetByIdAsync(id, trackChanges: true, cancellationToken);
            if (entity is null)
            {
                return ServiceResult<object?>.NotFound(
                    $"Vehicle maintenance record with ID {id} was not found.");
            }

            if (expectedTenantId.HasValue && entity.TenantId != expectedTenantId.Value)
            {
                return ServiceResult<object?>.Forbidden(
                    "You are not authorized to access records for this tenant.");
            }

            if (await _repository.HasExpensesAsync(id, cancellationToken))
            {
                return ServiceResult<object?>.Conflict(
                    $"Cannot delete vehicle maintenance record {id} because it is referenced by existing expenses.");
            }

            await _repository.DeleteAsync(entity, cancellationToken);
            InvalidateMaintenanceCaches(entity.TenantId);
            return ServiceResult<object?>.Ok(null, "Vehicle maintenance record deleted successfully.");
        }
        catch (Exception ex)
        {
            return HandleException<object?>(
                ex,
                $"deleting vehicle maintenance record {id}",
                cancellationToken);
        }
    }

    private void InvalidateMaintenanceCaches(long tenantId)
    {
        VersionedCacheHelper.InvalidateLookup(_memoryCache, 0, CacheScopes.MaintenanceRecords);
        TramsCacheInvalidator.OnMaintenanceRecordChanged(_memoryCache, tenantId);
    }

    private async Task<(string? Error, MaintenanceReferenceValidationResult? Resolved)> ValidateRecordAsync(
        long tenantId,
        long? vehicleId,
        long? implementAssetId,
        long maintenanceTypeId,
        decimal? serviceReading,
        decimal? nextServiceReading,
        CancellationToken cancellationToken)
    {
        if (vehicleId.HasValue && vehicleId.Value <= 0)
        {
            return ("VehicleId must be a positive number.", null);
        }

        if (implementAssetId.HasValue && implementAssetId.Value <= 0)
        {
            return ("ImplementAssetId must be a positive number.", null);
        }

        if (vehicleId.HasValue && implementAssetId.HasValue)
        {
            return ("A maintenance record cannot be linked to both a Vehicle and an Implement Asset simultaneously.", null);
        }

        if (!vehicleId.HasValue && !implementAssetId.HasValue)
        {
            return ("Select either a Vehicle or an Implement Asset.", null);
        }

        if (serviceReading.HasValue && nextServiceReading.HasValue && nextServiceReading.Value < serviceReading.Value)
        {
            return ("NextServiceReading cannot be less than ServiceReading.", null);
        }

        var refs = await _repository.ValidateReferencesAsync(
            tenantId,
            vehicleId,
            implementAssetId,
            maintenanceTypeId,
            cancellationToken);

        if (vehicleId.HasValue && !refs.VehicleExists)
        {
            return ($"Vehicle {vehicleId.Value} was not found for tenant {tenantId}.", null);
        }

        if (implementAssetId.HasValue && !refs.ImplementExists)
        {
            return ($"Implement asset {implementAssetId.Value} was not found for tenant {tenantId}.", null);
        }

        if (!refs.MaintenanceTypeExists)
        {
            return ($"MaintenanceType {maintenanceTypeId} was not found for tenant {tenantId}.", null);
        }

        return (null, refs);
    }

    private VehicleMaintenanceRecordDto MapToDto(
        VehicleMaintenanceRecord entity,
        MaintenanceReferenceValidationResult? resolved = null) => new()
    {
        VehicleMaintenanceRecordId = entity.VehicleMaintenanceRecordId,
        TenantId = entity.TenantId,
        VehicleId = entity.VehicleId,
        VehicleNumber = resolved?.VehicleNumber ?? entity.Vehicle?.VehicleNumber,
        ImplementAssetId = entity.ImplementAssetId,
        ImplementCode = resolved?.ImplementCode ?? entity.ImplementAsset?.ImplementCode,
        ImplementName = resolved?.ImplementName ?? entity.ImplementAsset?.Name,
        MaintenanceTypeId = entity.MaintenanceTypeId,
        MaintenanceName = resolved?.MaintenanceName ?? entity.MaintenanceType?.MaintenanceName,
        ServiceDate = entity.ServiceDate,
        ServiceReading = entity.ServiceReading,
        ServicePerformedBy = entity.ServicePerformedBy,
        ServiceProviderName = entity.ServiceProviderName,
        InvoiceUrl = _cloudinary.GetAccessibleUrl(entity.InvoiceUrl),
        Description = entity.Description,
        NextServiceReading = entity.NextServiceReading,
        CreatedAt = entity.CreatedAt,
        CreatedBy = entity.CreatedBy
    };
}
