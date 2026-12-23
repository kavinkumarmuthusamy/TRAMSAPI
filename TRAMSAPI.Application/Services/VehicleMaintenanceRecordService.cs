using Microsoft.Extensions.Logging;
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

    public VehicleMaintenanceRecordService(
        IVehicleMaintenanceRecordRepository repository,
        ICloudinaryService cloudinary,
        ILogger<VehicleMaintenanceRecordService> logger) : base(logger)
    {
        _repository = repository;
        _cloudinary = cloudinary;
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
            var items = await _repository.GetAllAsync(
                tenantId,
                vehicleId,
                implementAssetId,
                maintenanceTypeId,
                fromDate,
                toDate,
                cancellationToken);

            if (effectiveFilter.NormalizedSearch is { } search)
            {
                items = items.Where(x =>
                    (x.Vehicle?.VehicleNumber != null && x.Vehicle.VehicleNumber.ToLowerInvariant().Contains(search)) ||
                    (x.ImplementAsset?.ImplementCode != null && x.ImplementAsset.ImplementCode.ToLowerInvariant().Contains(search)) ||
                    (x.ImplementAsset?.Name != null && x.ImplementAsset.Name.ToLowerInvariant().Contains(search)) ||
                    (x.MaintenanceType?.MaintenanceName != null && x.MaintenanceType.MaintenanceName.ToLowerInvariant().Contains(search)) ||
                    (x.ServiceProviderName != null && x.ServiceProviderName.ToLowerInvariant().Contains(search)) ||
                    (x.ServicePerformedBy != null && x.ServicePerformedBy.ToLowerInvariant().Contains(search)) ||
                    (x.Description != null && x.Description.ToLowerInvariant().Contains(search))).ToList();
            }

            return ServiceResult<PagedResultDto<VehicleMaintenanceRecordDto>>.Ok(
                ToPagedResult(items, effectiveFilter, MapToDto));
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
            var entity = await _repository.GetByIdAsync(id, trackChanges: false, cancellationToken);
            if (entity is null)
            {
                return ServiceResult<VehicleMaintenanceRecordDto>.NotFound(
                    $"Vehicle maintenance record with ID {id} was not found.");
            }

            return ServiceResult<VehicleMaintenanceRecordDto>.Ok(MapToDto(entity));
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
            var validationError = await ValidateRecordAsync(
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
            var loaded = await _repository.GetByIdAsync(created.VehicleMaintenanceRecordId, trackChanges: false, cancellationToken) ?? created;
            return ServiceResult<VehicleMaintenanceRecordDto>.Created(
                MapToDto(loaded),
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
        CancellationToken cancellationToken = default)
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

            var validationError = await ValidateRecordAsync(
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
            await MediaUploadHelper.CleanupUrlsAsync(_cloudinary, urlsToDeleteOnSuccess, cancellationToken);

            var updated = await _repository.GetByIdAsync(id, trackChanges: false, cancellationToken) ?? entity;
            return ServiceResult<VehicleMaintenanceRecordDto>.Ok(
                MapToDto(updated),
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

    public async Task<ServiceResult<object?>> DeleteAsync(long id, CancellationToken cancellationToken = default)
    {
        try
        {
            var entity = await _repository.GetByIdAsync(id, trackChanges: true, cancellationToken);
            if (entity is null)
            {
                return ServiceResult<object?>.NotFound(
                    $"Vehicle maintenance record with ID {id} was not found.");
            }

            if (await _repository.HasExpensesAsync(id, cancellationToken))
            {
                return ServiceResult<object?>.Conflict(
                    $"Cannot delete vehicle maintenance record {id} because it is referenced by existing expenses.");
            }

            await _repository.DeleteAsync(entity, cancellationToken);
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

    private async Task<string?> ValidateRecordAsync(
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
            return "VehicleId must be a positive number.";
        }

        if (implementAssetId.HasValue && implementAssetId.Value <= 0)
        {
            return "ImplementAssetId must be a positive number.";
        }

        if (vehicleId.HasValue && implementAssetId.HasValue)
        {
            return "A maintenance record cannot be linked to both a Vehicle and an Implement Asset simultaneously.";
        }

        if (!vehicleId.HasValue && !implementAssetId.HasValue)
        {
            return "Select either a Vehicle or an Implement Asset.";
        }

        if (serviceReading.HasValue && nextServiceReading.HasValue && nextServiceReading.Value < serviceReading.Value)
        {
            return "NextServiceReading cannot be less than ServiceReading.";
        }

        if (vehicleId.HasValue && !await _repository.VehicleExistsAsync(vehicleId.Value, tenantId, cancellationToken))
        {
            return $"Vehicle {vehicleId.Value} was not found for tenant {tenantId}.";
        }

        if (implementAssetId.HasValue && !await _repository.ImplementAssetExistsAsync(implementAssetId.Value, tenantId, cancellationToken))
        {
            return $"Implement asset {implementAssetId.Value} was not found for tenant {tenantId}.";
        }

        if (!await _repository.MaintenanceTypeExistsAsync(maintenanceTypeId, tenantId, cancellationToken))
        {
            return $"MaintenanceType {maintenanceTypeId} was not found for tenant {tenantId}.";
        }

        return null;
    }

    private VehicleMaintenanceRecordDto MapToDto(VehicleMaintenanceRecord entity) => new()
    {
        VehicleMaintenanceRecordId = entity.VehicleMaintenanceRecordId,
        TenantId = entity.TenantId,
        VehicleId = entity.VehicleId,
        VehicleNumber = entity.Vehicle?.VehicleNumber,
        ImplementAssetId = entity.ImplementAssetId,
        ImplementCode = entity.ImplementAsset?.ImplementCode,
        ImplementName = entity.ImplementAsset?.Name,
        MaintenanceTypeId = entity.MaintenanceTypeId,
        MaintenanceName = entity.MaintenanceType?.MaintenanceName,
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
