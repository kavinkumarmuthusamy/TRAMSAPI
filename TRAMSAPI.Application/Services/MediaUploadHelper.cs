using TRAMSAPI.Application.DTOs.Uploads;
using TRAMSAPI.Application.Interfaces;

namespace TRAMSAPI.Application.Services;

internal static class MediaUploadHelper
{
    public static async Task<string?> ResolveCreateUrlAsync(
        ICloudinaryService cloudinary,
        FileUploadInput? file,
        string? fallbackUrl,
        long tenantId,
        string folder,
        List<string> uploadedUrls,
        CancellationToken ct = default)
    {
        if (file is { Length: > 0 })
        {
            var upload = await cloudinary.UploadAsync(file, tenantId, folder, cancellationToken: ct);
            uploadedUrls.Add(upload.Url);
            return upload.Url;
        }

        return string.IsNullOrWhiteSpace(fallbackUrl) ? null : fallbackUrl.Trim();
    }

    public static async Task<string?> ResolveUpdateUrlAsync(
        ICloudinaryService cloudinary,
        FileUploadInput? file,
        string? incomingUrl,
        string? existingUrl,
        long tenantId,
        string folder,
        List<string> uploadedUrls,
        List<string> urlsToDeleteOnSuccess,
        CancellationToken ct = default)
    {
        if (file is { Length: > 0 })
        {
            var upload = await cloudinary.UploadAsync(file, tenantId, folder, cancellationToken: ct);
            uploadedUrls.Add(upload.Url);

            if (!string.IsNullOrWhiteSpace(existingUrl) &&
                !string.Equals(existingUrl, upload.Url, StringComparison.OrdinalIgnoreCase))
            {
                urlsToDeleteOnSuccess.Add(existingUrl);
            }

            return upload.Url;
        }

        // Preserve existing stored URL when form update omits the URL string field.
        if (incomingUrl == null)
        {
            return existingUrl;
        }

        var normalized = string.IsNullOrWhiteSpace(incomingUrl) ? null : incomingUrl.Trim();
        if (!string.IsNullOrWhiteSpace(existingUrl) &&
            !string.Equals(existingUrl, normalized, StringComparison.OrdinalIgnoreCase))
        {
            urlsToDeleteOnSuccess.Add(existingUrl);
        }

        return normalized;
    }

    public static async Task CleanupUrlsAsync(
        ICloudinaryService cloudinary,
        IEnumerable<string> urls,
        CancellationToken ct = default)
    {
        foreach (var url in urls.Where(u => !string.IsNullOrWhiteSpace(u)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            await cloudinary.DeleteByUrlSafeAsync(url, ct);
        }
    }
}
