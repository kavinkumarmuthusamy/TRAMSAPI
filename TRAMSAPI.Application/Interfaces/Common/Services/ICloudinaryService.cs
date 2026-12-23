using TRAMSAPI.Application.DTOs.Uploads;

namespace TRAMSAPI.Application.Interfaces;

public interface ICloudinaryService
{
    /// <summary>
    /// Returns true if the given folder stores sensitive documents requiring authenticated (private) upload and expiring signed URLs.
    /// </summary>
    bool IsPrivateFolder(string folder);

    /// <summary>
    /// Validates and uploads an image or PDF to Cloudinary under a tenant-scoped folder.
    /// Sensitive folders are automatically uploaded as authenticated (private).
    /// </summary>
    Task<UploadResultDto> UploadAsync(
        Stream fileStream,
        string fileName,
        string contentType,
        long fileLength,
        long tenantId,
        string folder,
        bool? isPrivate = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Convenience overload accepting a <see cref="FileUploadInput"/>.
    /// </summary>
    Task<UploadResultDto> UploadAsync(
        FileUploadInput file,
        long tenantId,
        string folder,
        bool? isPrivate = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns a time-limited signed URL for authenticated (private) Cloudinary assets.
    /// Public URLs and non-Cloudinary URLs are returned unchanged.
    /// </summary>
    string? GetAccessibleUrl(string? storedUrl, int? expiryMinutes = null);

    /// <summary>
    /// Deletes an uploaded file from Cloudinary by its public ID, resource type, and delivery type.
    /// </summary>
    Task<bool> DeleteByPublicIdAsync(
        string publicId,
        string? resourceType = null,
        string? deliveryType = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes an uploaded file from Cloudinary given its stored URL. Safe no-op for null/non-Cloudinary URLs.
    /// </summary>
    Task DeleteByUrlSafeAsync(string? url, CancellationToken cancellationToken = default);

    /// <summary>
    /// Extracts the public ID, resource type, delivery type, and format from a Cloudinary URL.
    /// Returns null if the URL is not a valid Cloudinary delivery URL.
    /// </summary>
    CloudinaryAssetInfo? TryExtractAssetInfoFromUrl(string? url);
}
