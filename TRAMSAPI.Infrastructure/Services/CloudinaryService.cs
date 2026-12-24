using CloudinaryDotNet;
using CloudinaryDotNet.Actions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Exceptions;
using TRAMSAPI.Application.DTOs.Uploads;
using TRAMSAPI.Application.Interfaces;

namespace TRAMSAPI.Infrastructure.Services;

public class CloudinarySettings
{
    public const string SectionName = "CloudinarySettings";

    public string CloudName { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public string ApiSecret { get; set; } = string.Empty;
    public string RootFolder { get; set; } = "trams";
    public long MaxFileSizeBytes { get; set; } = 10 * 1024 * 1024; // 10 MB
    public int SignedUrlExpiryMinutes { get; set; } = 10;
}

public class CloudinaryService : ICloudinaryService
{
    private static readonly HashSet<string> AllowedImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp", ".gif"
    };

    private static readonly HashSet<string> AllowedRawExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf"
    };

    private static readonly HashSet<string> AllowedFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "users",
        "tenants",
        "drivers",
        "vehicles",
        "vehicle-documents",
        "implements",
        "expenses",
        "maintenance",
        "ai-uploads"
    };

    private static readonly HashSet<string> PrivateFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "drivers",
        "vehicle-documents",
        "expenses",
        "maintenance",
        "ai-uploads"
    };

    private sealed class CloudinaryOperationException : AppException
    {
        public CloudinaryOperationException(string message, int statusCode) : base(message, statusCode) { }
    }

    private readonly CloudinarySettings _settings;
    private readonly ILogger<CloudinaryService> _logger;
    private readonly Cloudinary? _cloudinary;

    public CloudinaryService(IConfiguration configuration, ILogger<CloudinaryService> logger)
    {
        _logger = logger;
        var section = configuration.GetSection(CloudinarySettings.SectionName);
        _settings = new CloudinarySettings
        {
            CloudName = section["CloudName"] ?? string.Empty,
            ApiKey = section["ApiKey"] ?? string.Empty,
            ApiSecret = section["ApiSecret"] ?? string.Empty,
            RootFolder = string.IsNullOrWhiteSpace(section["RootFolder"]) ? "trams" : section["RootFolder"]!,
            MaxFileSizeBytes = long.TryParse(section["MaxFileSizeBytes"], out var maxBytes) && maxBytes > 0
                ? maxBytes
                : 10 * 1024 * 1024,
            SignedUrlExpiryMinutes = int.TryParse(section["SignedUrlExpiryMinutes"], out var expiry) && expiry > 0
                ? expiry
                : 10
        };

        if (IsConfigured())
        {
            var account = new Account(_settings.CloudName, _settings.ApiKey, _settings.ApiSecret);
            _cloudinary = new Cloudinary(account)
            {
                Api = { Secure = true }
            };
        }
    }

    public bool IsPrivateFolder(string folder) =>
        !string.IsNullOrWhiteSpace(folder) && PrivateFolders.Contains(folder.Trim());

    public Task<UploadResultDto> UploadAsync(
        FileUploadInput file,
        long tenantId,
        string folder,
        bool? isPrivate = null,
        CancellationToken cancellationToken = default) =>
        UploadAsync(
            file.Stream,
            file.FileName,
            file.ContentType,
            file.Length,
            tenantId,
            folder,
            isPrivate,
            cancellationToken);

    public async Task<UploadResultDto> UploadAsync(
        Stream fileStream,
        string fileName,
        string contentType,
        long fileLength,
        long tenantId,
        string folder,
        bool? isPrivate = null,
        CancellationToken cancellationToken = default)
    {
        if (_cloudinary == null)
        {
            throw new CloudinaryOperationException(
                "Cloudinary is not configured. Set CloudinarySettings (CloudName, ApiKey, ApiSecret) in configuration or user secrets.",
                503);
        }

        if (fileLength <= 0)
        {
            throw new BadRequestException("Uploaded file is empty.");
        }

        if (fileLength > _settings.MaxFileSizeBytes)
        {
            var maxMb = _settings.MaxFileSizeBytes / (1024 * 1024);
            throw new BadRequestException($"File size exceeds the maximum allowed limit of {maxMb} MB.");
        }

        var normalizedFolder = (folder ?? string.Empty).Trim().ToLowerInvariant();
        if (!AllowedFolders.Contains(normalizedFolder))
        {
            throw new BadRequestException(
                $"Invalid folder '{folder}'. Allowed folders: {string.Join(", ", AllowedFolders.OrderBy(f => f))}.");
        }

        var extension = Path.GetExtension(fileName);
        var isImage = AllowedImageExtensions.Contains(extension);
        var isPdf = AllowedRawExtensions.Contains(extension);

        if (!isImage && !isPdf)
        {
            throw new BadRequestException(
                "Unsupported file type. Allowed formats: .jpg, .jpeg, .png, .webp, .gif, .pdf.");
        }

        // Sensitive folders are always stored as authenticated (private) unless explicitly noted otherwise.
        var usePrivate = isPrivate ?? PrivateFolders.Contains(normalizedFolder);
        var deliveryType = usePrivate ? "authenticated" : "upload";

        var root = string.IsNullOrWhiteSpace(_settings.RootFolder) ? "trams" : _settings.RootFolder.Trim().Trim('/');
        var targetFolder = $"{root}/{tenantId}/{normalizedFolder}";
        var fileDescription = new FileDescription(fileName, fileStream);

        UploadResult result;
        if (isImage)
        {
            var uploadParams = new ImageUploadParams
            {
                File = fileDescription,
                Folder = targetFolder,
                Type = deliveryType,
                UseFilename = false,
                UniqueFilename = true,
                Overwrite = false
            };
            result = await _cloudinary.UploadAsync(uploadParams, cancellationToken);
        }
        else
        {
            var uploadParams = new RawUploadParams
            {
                File = fileDescription,
                Folder = targetFolder,
                Type = deliveryType,
                UseFilename = false,
                UniqueFilename = true,
                Overwrite = false
            };
            result = await _cloudinary.UploadAsync(uploadParams, "raw", cancellationToken);
        }

        if (result.Error != null)
        {
            _logger.LogError("Cloudinary upload failed: {ErrorMessage}", result.Error.Message);
            throw new CloudinaryOperationException($"File upload failed: {result.Error.Message}", 502);
        }

        if (result.SecureUrl == null || string.IsNullOrWhiteSpace(result.PublicId))
        {
            throw new CloudinaryOperationException("Cloudinary did not return a valid URL for the uploaded file.", 502);
        }

        return new UploadResultDto
        {
            Url = result.SecureUrl.ToString(),
            PublicId = result.PublicId,
            ResourceType = isImage ? "image" : "raw",
            DeliveryType = deliveryType,
            IsPrivate = usePrivate,
            Format = result.Format ?? extension.TrimStart('.').ToLowerInvariant(),
            Bytes = result.Bytes
        };
    }

    public string? GetAccessibleUrl(string? storedUrl, int? expiryMinutes = null)
    {
        if (string.IsNullOrWhiteSpace(storedUrl) || _cloudinary == null)
        {
            return storedUrl;
        }

        var info = TryExtractAssetInfoFromUrl(storedUrl);
        if (info == null || !string.Equals(info.DeliveryType, "authenticated", StringComparison.OrdinalIgnoreCase))
        {
            return storedUrl;
        }

        var minutes = expiryMinutes is > 0 ? expiryMinutes.Value : _settings.SignedUrlExpiryMinutes;
        var expiresAt = DateTimeOffset.UtcNow.AddMinutes(minutes).ToUnixTimeSeconds();
        var format = string.Equals(info.ResourceType, "raw", StringComparison.OrdinalIgnoreCase)
            ? null
            : info.Format;

        return _cloudinary.DownloadPrivate(
            publicId: info.PublicId,
            attachment: false,
            format: format,
            type: info.DeliveryType,
            expiresAt: expiresAt,
            resourceType: info.ResourceType);
    }

    public async Task<bool> DeleteByPublicIdAsync(
        string publicId,
        string? resourceType = null,
        string? deliveryType = null,
        CancellationToken cancellationToken = default)
    {
        if (_cloudinary == null)
        {
            throw new CloudinaryOperationException(
                "Cloudinary is not configured. Set CloudinarySettings (CloudName, ApiKey, ApiSecret) in configuration or user secrets.",
                503);
        }

        if (string.IsNullOrWhiteSpace(publicId))
        {
            return false;
        }

        var parsedType = string.Equals(resourceType, "raw", StringComparison.OrdinalIgnoreCase)
            ? ResourceType.Raw
            : ResourceType.Image;

        var effectiveDeliveryType = string.IsNullOrWhiteSpace(deliveryType)
            ? "upload"
            : deliveryType.Trim().ToLowerInvariant();

        var deleteParams = new DeletionParams(publicId.Trim())
        {
            ResourceType = parsedType,
            Type = effectiveDeliveryType
        };

        var result = await _cloudinary.DestroyAsync(deleteParams);
        if (result.Error != null)
        {
            _logger.LogError("Cloudinary delete failed for {PublicId}: {ErrorMessage}", publicId, result.Error.Message);
            throw new CloudinaryOperationException($"File deletion failed: {result.Error.Message}", 502);
        }

        return string.Equals(result.Result, "ok", StringComparison.OrdinalIgnoreCase);
    }

    public async Task DeleteByUrlSafeAsync(string? url, CancellationToken cancellationToken = default)
    {
        if (_cloudinary == null || string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        var info = TryExtractAssetInfoFromUrl(url);
        if (info == null)
        {
            return;
        }

        try
        {
            await DeleteByPublicIdAsync(info.PublicId, info.ResourceType, info.DeliveryType, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Best-effort Cloudinary cleanup failed for URL {Url}", url);
        }
    }

    public CloudinaryAssetInfo? TryExtractAssetInfoFromUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            return null;
        }

        if (!uri.Host.Contains("cloudinary.com", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // Expected format: /{cloudName}/{resourceType}/{deliveryType}/[s--sig--/][v{digits}/]{publicId}[.{ext}]
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var deliveryIndex = Array.FindIndex(segments, s =>
            string.Equals(s, "upload", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(s, "authenticated", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(s, "private", StringComparison.OrdinalIgnoreCase));

        if (deliveryIndex < 1 || deliveryIndex + 1 >= segments.Length)
        {
            return null;
        }

        var resourceType = segments[deliveryIndex - 1].ToLowerInvariant();
        if (resourceType != "image" && resourceType != "raw" && resourceType != "video")
        {
            return null;
        }

        var deliveryType = segments[deliveryIndex].ToLowerInvariant();
        var idStart = deliveryIndex + 1;

        // Skip optional signature segment (s--xxxxx--)
        if (idStart < segments.Length && segments[idStart].StartsWith("s--", StringComparison.Ordinal) &&
            segments[idStart].EndsWith("--", StringComparison.Ordinal))
        {
            idStart++;
        }

        // Skip optional version segment (v1234567890)
        if (idStart < segments.Length && segments[idStart].Length > 1 && segments[idStart][0] == 'v' &&
            segments[idStart].Skip(1).All(char.IsDigit))
        {
            idStart++;
        }

        if (idStart >= segments.Length)
        {
            return null;
        }

        var publicIdWithExt = string.Join("/", segments.Skip(idStart));
        string? format = null;
        string publicId;

        if (resourceType == "raw")
        {
            publicId = publicIdWithExt;
            var ext = Path.GetExtension(publicIdWithExt);
            format = string.IsNullOrEmpty(ext) ? null : ext.TrimStart('.').ToLowerInvariant();
        }
        else
        {
            var lastSlash = publicIdWithExt.LastIndexOf('/');
            var lastDot = publicIdWithExt.LastIndexOf('.');
            if (lastDot > lastSlash)
            {
                publicId = publicIdWithExt[..lastDot];
                format = publicIdWithExt[(lastDot + 1)..].ToLowerInvariant();
            }
            else
            {
                publicId = publicIdWithExt;
            }
        }

        return string.IsNullOrWhiteSpace(publicId)
            ? null
            : new CloudinaryAssetInfo(publicId, resourceType, deliveryType, format);
    }

    private bool IsConfigured() =>
        !string.IsNullOrWhiteSpace(_settings.CloudName) &&
        !string.IsNullOrWhiteSpace(_settings.ApiKey) &&
        !string.IsNullOrWhiteSpace(_settings.ApiSecret) &&
        !_settings.CloudName.StartsWith("YOUR_", StringComparison.OrdinalIgnoreCase) &&
        !_settings.ApiKey.StartsWith("YOUR_", StringComparison.OrdinalIgnoreCase) &&
        !_settings.ApiSecret.StartsWith("YOUR_", StringComparison.OrdinalIgnoreCase);
}
