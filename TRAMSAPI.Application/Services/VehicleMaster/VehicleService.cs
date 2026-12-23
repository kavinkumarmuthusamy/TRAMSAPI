using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Uploads;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Application.Services;

public class VehicleService : BaseService, IVehicleService
{
    private readonly IVehicleRepository _repository;
    private readonly ICloudinaryService _cloudinary;
    private readonly IMemoryCache _memoryCache;

    public VehicleService(
        IVehicleRepository repository,
        ICloudinaryService cloudinary,
        IMemoryCache memoryCache,
        ILogger<VehicleService> logger)
        : base(logger)
    {
        _repository = repository;
        _cloudinary = cloudinary;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<VehicleResponseDto>> CreateAsync(CreateVehicleDto dto, VehicleMediaFiles? files = null) =>
        ExecuteAsync(async () =>
        {
            var vehicleNumber = dto.VehicleNumber.Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(vehicleNumber))
                return ServiceResult<VehicleResponseDto>.BadRequest("Vehicle number is required.");

            var checks = await _repository.ValidateVehicleReferencesAsync(
                vehicleNumber,
                dto.VehicleTypeId,
                dto.VehicleBrandId,
                dto.FuelTypeId,
                dto.TenantId);

            if (checks.NumberExists)
                return ServiceResult<VehicleResponseDto>.Conflict($"Vehicle with number '{vehicleNumber}' already exists.");
            if (!checks.TypeExists)
                return ServiceResult<VehicleResponseDto>.NotFound($"Vehicle type with ID {dto.VehicleTypeId} not found.");
            if (!checks.BrandExists)
                return ServiceResult<VehicleResponseDto>.NotFound($"Vehicle brand with ID {dto.VehicleBrandId} not found.");
            if (!checks.FuelExists)
                return ServiceResult<VehicleResponseDto>.NotFound($"Fuel type with ID {dto.FuelTypeId} not found.");

            var uploadedUrls = new List<string>();
            try
            {
                var urls = await MediaUploadHelper.ResolveCreateUrlsBatchAsync(
                    _cloudinary,
                    dto.TenantId,
                    [
                        (files?.Image, dto.ImageUrl, "vehicles"),
                        (files?.RcBook, dto.RcBookUrl, "vehicle-documents"),
                        (files?.Insurance, dto.InsuranceUrl, "vehicle-documents"),
                        (files?.FitnessCert, dto.FitnessCertUrl, "vehicle-documents"),
                        (files?.Permit, dto.PermitUrl, "vehicle-documents")
                    ],
                    uploadedUrls);

                var entity = new Vehicle
                {
                    TenantId = dto.TenantId,
                    VehicleTypeId = dto.VehicleTypeId,
                    VehicleBrandId = dto.VehicleBrandId,
                    FuelTypeId = dto.FuelTypeId,
                    VehicleNumber = vehicleNumber,
                    ModelName = NormalizeOptional(dto.ModelName),
                    ManufacturingYear = dto.ManufacturingYear,
                    PurchaseDate = dto.PurchaseDate,
                    PurchasePrice = dto.PurchasePrice,
                    CurrentKilometers = dto.CurrentKilometers,
                    TopSpeed = dto.TopSpeed,
                    IsImplement = dto.IsImplement,
                    OwnershipType = dto.OwnershipType,
                    VehicleStatus = dto.VehicleStatus,
                    ImageUrl = urls[0],
                    RcBookUrl = urls[1],
                    InsuranceUrl = urls[2],
                    FitnessCertUrl = urls[3],
                    PermitUrl = urls[4],
                    Description = NormalizeOptional(dto.Description),
                    CreatedAt = DateTime.UtcNow,
                    CreatedBy = dto.CreatedBy
                };

                var created = await _repository.CreateAsync(entity);
                TramsCacheInvalidator.OnVehicleChanged(_memoryCache, dto.TenantId);
                return ServiceResult<VehicleResponseDto>.Created(MapToResponse(created, checks), "Vehicle created successfully.");
            }
            catch
            {
                await MediaUploadHelper.CleanupUrlsAsync(_cloudinary, uploadedUrls);
                throw;
            }
        }, "creating vehicle");

    public Task<ServiceResult<PagedResultDto<VehicleResponseDto>>> GetAllAsync(long tenantId, PaginationFilterDto? filter = null) =>
        ExecuteAsync(async () =>
        {
            var effectiveFilter = filter ?? new PaginationFilterDto();
            var suffix = $"p{effectiveFilter.NormalizedPageNumber}:s{effectiveFilter.NormalizedPageSize}:q{effectiveFilter.NormalizedSearch}";

            var paged = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.Vehicles,
                tenantId,
                async () =>
                {
                    var (items, totalCount) = await _repository.GetPagedAsync(tenantId, effectiveFilter);
                    return PagedResultDto<VehicleResponseDto>.Create(
                        items.Select(v => MapToResponse(v)).ToList(),
                        totalCount,
                        effectiveFilter.NormalizedPageNumber,
                        effectiveFilter.NormalizedPageSize);
                },
                VersionedCacheHelper.ResolveQueryTtl(effectiveFilter.NormalizedSearch, VersionedCacheHelper.SignedReadTtl),
                suffix);

            return ServiceResult<PagedResultDto<VehicleResponseDto>>.Ok(paged);
        }, "retrieving vehicles");

    public Task<ServiceResult<VehicleResponseDto>> GetByIdAsync(long id, long tenantId) =>
        ExecuteAsync(async () =>
        {
            var dto = await VersionedCacheHelper.GetOrCreateNullableAsync(
                _memoryCache,
                CacheScopes.Vehicles,
                tenantId,
                async () =>
                {
                    var entity = await _repository.GetByIdAsync(id, tenantId, asNoTracking: true);
                    return entity == null ? null : MapToResponse(entity);
                },
                VersionedCacheHelper.SignedReadTtl,
                $"id:{id}");

            return dto == null
                ? ServiceResult<VehicleResponseDto>.NotFound($"Vehicle with ID {id} not found.")
                : ServiceResult<VehicleResponseDto>.Ok(dto);
        }, $"retrieving vehicle {id}");

    public Task<ServiceResult<VehicleResponseDto>> UpdateAsync(long id, long tenantId, UpdateVehicleDto dto, VehicleMediaFiles? files = null) =>
        ExecuteAsync(async () =>
        {
            var vehicleNumber = dto.VehicleNumber.Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(vehicleNumber))
                return ServiceResult<VehicleResponseDto>.BadRequest("Vehicle number is required.");

            var entity = await _repository.GetByIdAsync(id, tenantId, asNoTracking: false);
            if (entity == null)
                return ServiceResult<VehicleResponseDto>.NotFound($"Vehicle with ID {id} not found.");

            var checks = await _repository.ValidateVehicleReferencesAsync(
                vehicleNumber,
                dto.VehicleTypeId,
                dto.VehicleBrandId,
                dto.FuelTypeId,
                tenantId,
                excludeVehicleId: id);

            if (checks.NumberExists)
                return ServiceResult<VehicleResponseDto>.Conflict($"Vehicle with number '{vehicleNumber}' already exists.");
            if (!checks.TypeExists)
                return ServiceResult<VehicleResponseDto>.NotFound($"Vehicle type with ID {dto.VehicleTypeId} not found.");
            if (!checks.BrandExists)
                return ServiceResult<VehicleResponseDto>.NotFound($"Vehicle brand with ID {dto.VehicleBrandId} not found.");
            if (!checks.FuelExists)
                return ServiceResult<VehicleResponseDto>.NotFound($"Fuel type with ID {dto.FuelTypeId} not found.");

            var uploadedUrls = new List<string>();
            var urlsToDeleteOnSuccess = new List<string>();
            Vehicle updated;
            try
            {
                var urls = await MediaUploadHelper.ResolveUpdateUrlsBatchAsync(
                    _cloudinary,
                    tenantId,
                    [
                        (files?.Image, dto.ImageUrl, entity.ImageUrl, "vehicles"),
                        (files?.RcBook, dto.RcBookUrl, entity.RcBookUrl, "vehicle-documents"),
                        (files?.Insurance, dto.InsuranceUrl, entity.InsuranceUrl, "vehicle-documents"),
                        (files?.FitnessCert, dto.FitnessCertUrl, entity.FitnessCertUrl, "vehicle-documents"),
                        (files?.Permit, dto.PermitUrl, entity.PermitUrl, "vehicle-documents")
                    ],
                    uploadedUrls,
                    urlsToDeleteOnSuccess);

                entity.ImageUrl = urls[0];
                entity.RcBookUrl = urls[1];
                entity.InsuranceUrl = urls[2];
                entity.FitnessCertUrl = urls[3];
                entity.PermitUrl = urls[4];

                entity.VehicleTypeId = dto.VehicleTypeId;
                entity.VehicleBrandId = dto.VehicleBrandId;
                entity.FuelTypeId = dto.FuelTypeId;
                entity.VehicleNumber = vehicleNumber;
                entity.ModelName = NormalizeOptional(dto.ModelName);
                entity.ManufacturingYear = dto.ManufacturingYear;
                entity.PurchaseDate = dto.PurchaseDate;
                entity.PurchasePrice = dto.PurchasePrice;
                entity.CurrentKilometers = dto.CurrentKilometers;
                entity.TopSpeed = dto.TopSpeed;
                entity.IsImplement = dto.IsImplement;
                entity.OwnershipType = dto.OwnershipType;
                entity.VehicleStatus = dto.VehicleStatus;
                entity.Description = NormalizeOptional(dto.Description);
                entity.UpdatedAt = DateTime.UtcNow;
                entity.UpdatedBy = dto.UpdatedBy;

                updated = await _repository.UpdateAsync(entity);
                TramsCacheInvalidator.OnVehicleChanged(_memoryCache, tenantId);
            }
            catch
            {
                await MediaUploadHelper.CleanupUrlsAsync(_cloudinary, uploadedUrls);
                throw;
            }

            await MediaUploadHelper.CleanupUrlsAsync(_cloudinary, urlsToDeleteOnSuccess);
            return ServiceResult<VehicleResponseDto>.Ok(MapToResponse(updated, checks), "Vehicle updated successfully.");
        }, $"updating vehicle {id}");

    public Task<ServiceResult<bool>> DeleteAsync(long id, long tenantId) =>
        ExecuteAsync(async () =>
        {
            var deleted = await _repository.DeleteAsync(id, tenantId);
            if (deleted)
                TramsCacheInvalidator.OnVehicleChanged(_memoryCache, tenantId);
            return deleted
                ? ServiceResult<bool>.Ok(true, "Vehicle deleted successfully.")
                : ServiceResult<bool>.NotFound($"Vehicle with ID {id} not found.");
        }, $"deleting vehicle {id}");

    private VehicleResponseDto MapToResponse(Vehicle entity, VehicleReferenceValidationResult? resolved = null) => new()
    {
        VehicleId = entity.VehicleId,
        TenantId = entity.TenantId,
        VehicleTypeId = entity.VehicleTypeId,
        TypeName = resolved?.TypeName ?? entity.VehicleType?.TypeName,
        VehicleBrandId = entity.VehicleBrandId,
        BrandName = resolved?.BrandName ?? entity.Brand?.BrandName,
        FuelTypeId = entity.FuelTypeId,
        FuelName = resolved?.FuelName ?? entity.FuelType?.FuelName,
        VehicleNumber = entity.VehicleNumber,
        ModelName = entity.ModelName,
        ManufacturingYear = entity.ManufacturingYear,
        PurchaseDate = entity.PurchaseDate,
        PurchasePrice = entity.PurchasePrice,
        CurrentKilometers = entity.CurrentKilometers,
        TopSpeed = entity.TopSpeed,
        IsImplement = entity.IsImplement,
        OwnershipType = entity.OwnershipType,
        VehicleStatus = entity.VehicleStatus,
        ImageUrl = entity.ImageUrl,
        RcBookUrl = _cloudinary.GetAccessibleUrl(entity.RcBookUrl),
        InsuranceUrl = _cloudinary.GetAccessibleUrl(entity.InsuranceUrl),
        FitnessCertUrl = _cloudinary.GetAccessibleUrl(entity.FitnessCertUrl),
        PermitUrl = _cloudinary.GetAccessibleUrl(entity.PermitUrl),
        Description = entity.Description,
        CreatedAt = entity.CreatedAt,
        UpdatedAt = entity.UpdatedAt,
        UpdatedBy = entity.UpdatedBy
    };
}
