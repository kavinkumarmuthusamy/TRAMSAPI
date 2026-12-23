using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using TRAMSAPI.Application.DTOs.Uploads;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Web.Common;

namespace TRAMSAPI.Web.Controllers.System;

[Route("api/uploads")]
public class UploadsController : ApiControllerBase
{
    private readonly ICloudinaryService _cloudinaryService;
    private readonly string _rootFolder;

    public UploadsController(
        ICloudinaryService cloudinaryService,
        IConfiguration configuration,
        ICurrentUser currentUser) : base(currentUser)
    {
        _cloudinaryService = cloudinaryService;
        var configuredRoot = configuration["CloudinarySettings:RootFolder"];
        _rootFolder = string.IsNullOrWhiteSpace(configuredRoot) ? "trams" : configuredRoot.Trim().Trim('/');
    }

    /// <summary>
    /// Uploads an image or PDF to Cloudinary under the caller's tenant-scoped folder.
    /// Sensitive folders (drivers, vehicle-documents, expenses, maintenance) are uploaded as authenticated (private).
    /// </summary>
    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public async Task<IActionResult> Upload(
        IFormFile file,
        [FromForm] string folder,
        [FromQuery] long? tenantId = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryResolveTenantId(tenantId, out var resolvedTenantId, out var error))
            return error!;

        if (file == null || file.Length == 0)
            return FailResponse(StatusCodes.Status400BadRequest, "Please select a valid file to upload.");

        await using var stream = file.OpenReadStream();
        var result = await _cloudinaryService.UploadAsync(
            stream,
            file.FileName,
            file.ContentType,
            file.Length,
            resolvedTenantId,
            folder,
            cancellationToken: cancellationToken);

        return OkResponse(result, "File uploaded successfully.");
    }

    /// <summary>
    /// Deletes a previously uploaded Cloudinary asset owned by the caller's tenant.
    /// Provide either publicId or url.
    /// </summary>
    [HttpDelete]
    public async Task<IActionResult> Delete(
        [FromBody] DeleteUploadRequestDto request,
        [FromQuery] long? tenantId = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryResolveTenantId(tenantId, out var resolvedTenantId, out var error))
            return error!;

        string? publicId = request.PublicId?.Trim();
        string? resourceType = request.ResourceType?.Trim();
        string? deliveryType = request.DeliveryType?.Trim();

        if (!string.IsNullOrWhiteSpace(request.Url))
        {
            var extracted = _cloudinaryService.TryExtractAssetInfoFromUrl(request.Url);
            if (string.IsNullOrWhiteSpace(publicId) && extracted == null)
                return FailResponse(StatusCodes.Status400BadRequest, "The provided URL is not a valid Cloudinary asset URL.");

            if (extracted != null)
            {
                publicId ??= extracted.PublicId;
                resourceType ??= extracted.ResourceType;
                deliveryType ??= extracted.DeliveryType;
            }
        }

        if (string.IsNullOrWhiteSpace(publicId))
            return FailResponse(StatusCodes.Status400BadRequest, "Provide either publicId or url to delete a file.");

        var expectedPrefix = $"{_rootFolder}/{resolvedTenantId}/";
        if (!IsDeveloper && !publicId.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return FailResponse(
                StatusCodes.Status403Forbidden,
                "You are not authorized to delete files belonging to another tenant.");
        }

        var deleted = await _cloudinaryService.DeleteByPublicIdAsync(publicId, resourceType, deliveryType, cancellationToken);
        return deleted
            ? OkResponse(true, "File deleted successfully.")
            : FailResponse(StatusCodes.Status404NotFound, "File not found or already deleted in Cloudinary.");
    }
}
