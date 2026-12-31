using TRAMSAPI.Application.DTOs;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Implements;
using TRAMSAPI.Application.DTOs.Uploads;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public partial class AiWriteConfirmationService
{
    private static readonly HttpClient AssetMediaFetchClient = new() { Timeout = TimeSpan.FromSeconds(20) };

    private async Task<(FileUploadInput? File, string? FallbackUrl, MemoryStream? BackingStream)> ResolvePermanentAssetPhotoAsync(
        AiPermissionSnapshot perms,
        long? mediaAssetId,
        string? externalImageUrl,
        string defaultFileName,
        CancellationToken ct)
    {
        if (mediaAssetId.HasValue && mediaAssetId.Value > 0)
        {
            var media = await _aiRepo.GetMediaAssetAsync(perms.TenantId, perms.UserId, mediaAssetId.Value, ct);
            if (media == null || string.IsNullOrWhiteSpace(media.StorageUrl))
                return (null, null, null);

            var signedOrRawUrl = _cloudinary.GetAccessibleUrl(media.StorageUrl, expiryMinutes: 5) ?? media.StorageUrl;
            if (!Uri.TryCreate(signedOrRawUrl, UriKind.Absolute, out var uri) ||
                uri.Scheme != Uri.UriSchemeHttps ||
                !uri.Host.EndsWith(".cloudinary.com", StringComparison.OrdinalIgnoreCase) ||
                uri.AbsolutePath.StartsWith("/demo/", StringComparison.OrdinalIgnoreCase))
            {
                return (null, media.StorageUrl, null);
            }

            try
            {
                var bytes = await AssetMediaFetchClient.GetByteArrayAsync(uri, ct);
                if (bytes.Length == 0 || bytes.Length > 10 * 1024 * 1024)
                    return (null, media.StorageUrl, null);

                var ms = new MemoryStream(bytes, writable: false);
                var isPng = string.Equals(media.ContentType, "image/png", StringComparison.OrdinalIgnoreCase) ||
                            media.FileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
                var fname = string.IsNullOrWhiteSpace(media.FileName) ? defaultFileName : media.FileName;
                var contentType = isPng ? "image/png" : "image/jpeg";
                if (isPng && !fname.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                    fname = Path.ChangeExtension(fname, ".png");

                return (new FileUploadInput
                {
                    FileName = fname,
                    ContentType = contentType,
                    Length = bytes.LongLength,
                    Stream = ms
                }, null, ms);
            }
            catch
            {
                return (null, media.StorageUrl, null);
            }
        }

        if (AiSecurityHelper.TryNormalizeSafePublicImageUrl(externalImageUrl, out var extUri) && extUri != null)
        {
            var safeUrlStr = extUri.ToString();
            try
            {
                if (!await AiSecurityHelper.IsPublicRemoteHostAsync(extUri, ct))
                    return (null, null, null);

                using var req = new HttpRequestMessage(HttpMethod.Get, extUri);
                req.Headers.TryAddWithoutValidation("User-Agent", "TRAMS-Catalog/1.0 (+https://trams.app)");
                using var resp = await AssetMediaFetchClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                if (!resp.IsSuccessStatusCode)
                    return (null, safeUrlStr, null);

                var mediaType = resp.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() ?? string.Empty;
                if (!mediaType.StartsWith("image/", StringComparison.Ordinal) || mediaType.Contains("svg", StringComparison.Ordinal))
                    return (null, safeUrlStr, null);

                var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
                if (bytes.Length == 0 || bytes.Length > 8 * 1024 * 1024)
                    return (null, safeUrlStr, null);

                var ms = new MemoryStream(bytes, writable: false);
                var ext = mediaType.Contains("png", StringComparison.Ordinal) ? ".png" : mediaType.Contains("webp", StringComparison.Ordinal) ? ".webp" : ".jpg";
                var fname = Path.ChangeExtension(defaultFileName, ext);
                return (new FileUploadInput
                {
                    FileName = fname,
                    ContentType = mediaType,
                    Length = bytes.LongLength,
                    Stream = ms
                }, null, ms);
            }
            catch
            {
                return (null, safeUrlStr, null);
            }
        }

        return (null, null, null);
    }

    private async Task<ExecutionOutcome> ExecuteAssetOnboardingToolThroughServicesAsync(
        AiPermissionSnapshot perms,
        string toolName,
        Dictionary<string, object?> args,
        CancellationToken ct)
    {
        switch (toolName.ToLowerInvariant())
        {
            case "create_vehicle":
            {
                var catId = AiSecurityHelper.TryGetLong(args, "VehicleCategoryId");
                if ((!catId.HasValue || catId.Value <= 0) && AiSecurityHelper.TryGetBool(args, "AutoCreateCategory") == true)
                {
                    if (!perms.HasPermission("vehicle_categories", "Create"))
                        return new(false, ServiceErrorType.Forbidden, "Permission denied: missing 'vehicle_categories:Create'.", null, null, null);
                    var catRes = await _vehicleCategoryService.CreateAsync(new CreateVehicleCategoryDto
                    {
                        TenantId = perms.TenantId,
                        CategoryName = AiSecurityHelper.TryGetString(args, "CategoryName") ?? "Tractor",
                        CreatedBy = perms.UserId
                    });
                    if (!catRes.Success || catRes.Data == null)
                        return new(false, catRes.ErrorType, catRes.Message ?? "Unable to create vehicle category.", null, null, catRes.Errors);
                    catId = catRes.Data.VehicleCategoryId;
                }

                var typeId = AiSecurityHelper.TryGetLong(args, "VehicleTypeId");
                if ((!typeId.HasValue || typeId.Value <= 0) && AiSecurityHelper.TryGetBool(args, "AutoCreateType") == true)
                {
                    if (!perms.HasPermission("vehicle_types", "Create"))
                        return new(false, ServiceErrorType.Forbidden, "Permission denied: missing 'vehicle_types:Create'.", null, null, null);
                    if (!catId.HasValue || catId.Value <= 0)
                        return new(false, ServiceErrorType.Validation, "Vehicle category is required before creating vehicle type.", null, null, null);

                    var typeRes = await _vehicleTypeService.CreateAsync(new CreateVehicleTypeDto
                    {
                        TenantId = perms.TenantId,
                        VehicleCategoryId = catId.Value,
                        TypeName = AiSecurityHelper.TryGetString(args, "TypeName") ?? "Tractor",
                        CreatedBy = perms.UserId
                    });
                    if (!typeRes.Success || typeRes.Data == null)
                        return new(false, typeRes.ErrorType, typeRes.Message ?? "Unable to create vehicle type.", null, null, typeRes.Errors);
                    typeId = typeRes.Data.VehicleTypeId;
                }

                var brandId = AiSecurityHelper.TryGetLong(args, "VehicleBrandId");
                if ((!brandId.HasValue || brandId.Value <= 0) && AiSecurityHelper.TryGetBool(args, "AutoCreateBrand") == true)
                {
                    if (!perms.HasPermission("vehicle_brands", "Create"))
                        return new(false, ServiceErrorType.Forbidden, "Permission denied: missing 'vehicle_brands:Create'.", null, null, null);
                    var brandRes = await _vehicleBrandService.CreateAsync(new CreateVehicleBrandDto
                    {
                        TenantId = perms.TenantId,
                        BrandName = AiSecurityHelper.TryGetString(args, "BrandName") ?? "Other",
                        CreatedBy = perms.UserId
                    });
                    if (!brandRes.Success || brandRes.Data == null)
                        return new(false, brandRes.ErrorType, brandRes.Message ?? "Unable to create vehicle brand.", null, null, brandRes.Errors);
                    brandId = brandRes.Data.VehicleBrandId;
                }

                var fuelId = AiSecurityHelper.TryGetLong(args, "FuelTypeId");
                if ((!fuelId.HasValue || fuelId.Value <= 0) && AiSecurityHelper.TryGetBool(args, "AutoCreateFuel") == true)
                {
                    if (!perms.HasPermission("fuel_types", "Create"))
                        return new(false, ServiceErrorType.Forbidden, "Permission denied: missing 'fuel_types:Create'.", null, null, null);
                    var fuelRes = await _fuelTypeService.CreateAsync(new CreateFuelTypeDto
                    {
                        TenantId = perms.TenantId,
                        FuelName = AiSecurityHelper.TryGetString(args, "FuelName") ?? "Diesel",
                        CreatedBy = perms.UserId
                    });
                    if (!fuelRes.Success || fuelRes.Data == null)
                        return new(false, fuelRes.ErrorType, fuelRes.Message ?? "Unable to create fuel type.", null, null, fuelRes.Errors);
                    fuelId = fuelRes.Data.FuelTypeId;
                }

                var mediaId = AiSecurityHelper.TryGetLong(args, "ImageMediaAssetId");
                var extImgUrl = AiSecurityHelper.TryGetString(args, "ImageUrl");
                var (photoInput, fallbackUrl, backingStream) = await ResolvePermanentAssetPhotoAsync(perms, mediaId, extImgUrl, "vehicle-photo.jpg", ct);
                using (backingStream)
                {
                    var owInt = (int)(AiSecurityHelper.TryGetLong(args, "OwnershipType") ?? (long)OwnerShipType.Own);
                    var stInt = (int)(AiSecurityHelper.TryGetLong(args, "VehicleStatus") ?? (long)Status.Active);
                    var dto = new CreateVehicleDto
                    {
                        TenantId = perms.TenantId,
                        VehicleTypeId = typeId ?? 0,
                        VehicleBrandId = brandId ?? 0,
                        FuelTypeId = fuelId ?? 0,
                        VehicleNumber = AiSecurityHelper.TryGetString(args, "VehicleNumber") ?? string.Empty,
                        ModelName = AiSecurityHelper.TryGetString(args, "ModelName"),
                        ManufacturingYear = (int?)AiSecurityHelper.TryGetLong(args, "ManufacturingYear"),
                        CurrentKilometers = AiSecurityHelper.TryGetDecimal(args, "CurrentKilometers"),
                        TopSpeed = AiSecurityHelper.TryGetDecimal(args, "TopSpeed"),
                        IsImplement = AiSecurityHelper.TryGetBool(args, "IsImplement") ?? false,
                        OwnershipType = Enum.IsDefined(typeof(OwnerShipType), owInt) ? (OwnerShipType)owInt : OwnerShipType.Own,
                        VehicleStatus = Enum.IsDefined(typeof(Status), stInt) ? (Status)stInt : Status.Active,
                        ImageUrl = photoInput == null ? fallbackUrl : null,
                        Description = AiSecurityHelper.TryGetString(args, "Description"),
                        CreatedBy = perms.UserId
                    };

                    var files = photoInput != null ? new VehicleMediaFiles(Image: photoInput) : null;
                    var r = await _vehicleService.CreateAsync(dto, files);
                    return new(r.Success, r.ErrorType, r.Message, r.Data?.VehicleId, r.Data, r.Errors);
                }
            }

            case "create_implement":
            {
                var masterId = AiSecurityHelper.TryGetLong(args, "ImplementMasterId");
                if ((!masterId.HasValue || masterId.Value <= 0) && AiSecurityHelper.TryGetBool(args, "AutoCreateMaster") == true)
                {
                    if (!perms.HasPermission("implementation_masters", "Create"))
                        return new(false, ServiceErrorType.Forbidden, "Permission denied: missing 'implementation_masters:Create'.", null, null, null);
                    var masterRes = await _implementMasterService.CreateAsync(perms.TenantId, perms.UserId, new CreateImplementationMasterRequest
                    {
                        TenantId = perms.TenantId,
                        VehicleTypeId = AiSecurityHelper.TryGetLong(args, "CompatibleVehicleTypeId"),
                        ImplementationName = AiSecurityHelper.TryGetString(args, "ImplementCategory") ?? "Implement",
                        IsActive = true
                    }, ct);
                    if (!masterRes.Success || masterRes.Data == null)
                        return new(false, masterRes.ErrorType, masterRes.Message ?? "Unable to create implementation master.", null, null, masterRes.Errors);
                    masterId = masterRes.Data.ImplementationMasterId;
                }

                var mediaId = AiSecurityHelper.TryGetLong(args, "ImageMediaAssetId");
                var extImgUrl = AiSecurityHelper.TryGetString(args, "ImageUrl");
                var (photoInput, fallbackUrl, backingStream) = await ResolvePermanentAssetPhotoAsync(perms, mediaId, extImgUrl, "implement-photo.jpg", ct);
                using (backingStream)
                {
                    var owInt = (int)(AiSecurityHelper.TryGetLong(args, "OwnershipType") ?? (long)OwnerShipType.Own);
                    var stInt = (int)(AiSecurityHelper.TryGetLong(args, "Status") ?? (long)Status.Active);
                    var r = await _implementAssetService.CreateAsync(perms.TenantId, perms.UserId, new CreateImplementAssetRequest
                    {
                        TenantId = perms.TenantId,
                        ImplementMasterId = masterId,
                        Name = AiSecurityHelper.TryGetString(args, "Name"),
                        OwnershipType = Enum.IsDefined(typeof(OwnerShipType), owInt) ? (OwnerShipType)owInt : OwnerShipType.Own,
                        Status = Enum.IsDefined(typeof(Status), stInt) ? (Status)stInt : Status.Active,
                        ImageUrl = photoInput == null ? fallbackUrl : null,
                        Description = AiSecurityHelper.TryGetString(args, "Description")
                    }, photoInput, ct);
                    return new(r.Success, r.ErrorType, r.Message, r.Data?.ImplementAssetId, r.Data, r.Errors);
                }
            }

            default:
                return new(false, ServiceErrorType.Validation, $"Unsupported tool '{toolName}'.", null, null, null);
        }
    }
}
