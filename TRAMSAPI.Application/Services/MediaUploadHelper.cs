using TRAMSAPI.Application.Common.Caching;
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

    public static async Task<string?[]> ResolveCreateUrlsBatchAsync(
        ICloudinaryService cloudinary,
        long tenantId,
        IReadOnlyList<(FileUploadInput? File, string? FallbackUrl, string Folder)> items,
        List<string> uploadedUrls,
        CancellationToken ct = default)
    {
        var tasks = items.Select(async item =>
        {
            if (item.File is { Length: > 0 })
            {
                var upload = await cloudinary.UploadAsync(item.File, tenantId, item.Folder, cancellationToken: ct);
                return (Url: (string?)upload.Url, Uploaded: true);
            }

            return (Url: string.IsNullOrWhiteSpace(item.FallbackUrl) ? null : item.FallbackUrl.Trim(), Uploaded: false);
        }).ToArray();

        var results = await Task.WhenAll(tasks);
        var urls = new string?[results.Length];
        for (var i = 0; i < results.Length; i++)
        {
            urls[i] = results[i].Url;
            if (results[i].Uploaded && !string.IsNullOrWhiteSpace(results[i].Url))
            {
                uploadedUrls.Add(results[i].Url!);
            }
        }

        return urls;
    }

    public static async Task<string?[]> ResolveUpdateUrlsBatchAsync(
        ICloudinaryService cloudinary,
        long tenantId,
        IReadOnlyList<(FileUploadInput? File, string? IncomingUrl, string? ExistingUrl, string Folder)> items,
        List<string> uploadedUrls,
        List<string> urlsToDeleteOnSuccess,
        CancellationToken ct = default)
    {
        var tasks = items.Select(async item =>
        {
            if (item.File is { Length: > 0 })
            {
                var upload = await cloudinary.UploadAsync(item.File, tenantId, item.Folder, cancellationToken: ct);
                var toDelete = !string.IsNullOrWhiteSpace(item.ExistingUrl) &&
                               !string.Equals(item.ExistingUrl, upload.Url, StringComparison.OrdinalIgnoreCase)
                    ? item.ExistingUrl
                    : null;
                return (FinalUrl: (string?)upload.Url, UploadedUrl: (string?)upload.Url, DeleteUrl: toDelete);
            }

            if (item.IncomingUrl == null)
            {
                return (FinalUrl: item.ExistingUrl, UploadedUrl: (string?)null, DeleteUrl: (string?)null);
            }

            var normalized = string.IsNullOrWhiteSpace(item.IncomingUrl) ? null : item.IncomingUrl.Trim();
            var staleUrl = !string.IsNullOrWhiteSpace(item.ExistingUrl) &&
                           !string.Equals(item.ExistingUrl, normalized, StringComparison.OrdinalIgnoreCase)
                ? item.ExistingUrl
                : null;
            return (FinalUrl: normalized, UploadedUrl: (string?)null, DeleteUrl: staleUrl);
        }).ToArray();

        var results = await Task.WhenAll(tasks);
        var urls = new string?[results.Length];
        for (var i = 0; i < results.Length; i++)
        {
            urls[i] = results[i].FinalUrl;
            if (!string.IsNullOrWhiteSpace(results[i].UploadedUrl))
            {
                uploadedUrls.Add(results[i].UploadedUrl!);
            }
            if (!string.IsNullOrWhiteSpace(results[i].DeleteUrl))
            {
                urlsToDeleteOnSuccess.Add(results[i].DeleteUrl!);
            }
        }

        return urls;
    }

    public static Task CleanupUrlsAsync(
        ICloudinaryService cloudinary,
        IEnumerable<string> urls,
        CancellationToken ct = default)
    {
        var distinct = urls
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (distinct.Length == 0)
        {
            return Task.CompletedTask;
        }

        if (TramsEventBusHooks.TryDispatchMediaCleanup(distinct))
        {
            return Task.CompletedTask;
        }

        if (distinct.Length == 1)
        {
            return cloudinary.DeleteByUrlSafeAsync(distinct[0], ct);
        }

        return Task.WhenAll(distinct.Select(url => cloudinary.DeleteByUrlSafeAsync(url, ct)));
    }
}
