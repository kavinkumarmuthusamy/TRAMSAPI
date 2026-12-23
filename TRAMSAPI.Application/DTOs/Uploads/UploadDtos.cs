namespace TRAMSAPI.Application.DTOs.Uploads;

public class UploadResultDto
{
    public string Url { get; set; } = string.Empty;
    public string PublicId { get; set; } = string.Empty;
    public string ResourceType { get; set; } = string.Empty;
    public string DeliveryType { get; set; } = "upload";
    public bool IsPrivate { get; set; }
    public string? Format { get; set; }
    public long Bytes { get; set; }
}

public class DeleteUploadRequestDto
{
    public string? PublicId { get; set; }
    public string? Url { get; set; }
    public string? ResourceType { get; set; }
    public string? DeliveryType { get; set; }
}

public sealed class FileUploadInput
{
    public required Stream Stream { get; init; }
    public required string FileName { get; init; }
    public required string ContentType { get; init; }
    public required long Length { get; init; }
}

public sealed record CloudinaryAssetInfo(
    string PublicId,
    string ResourceType,
    string DeliveryType,
    string? Format);

public sealed record VehicleMediaFiles(
    FileUploadInput? Image = null,
    FileUploadInput? RcBook = null,
    FileUploadInput? Insurance = null,
    FileUploadInput? FitnessCert = null,
    FileUploadInput? Permit = null);

public sealed record DriverMediaFiles(
    FileUploadInput? LicenseFront = null,
    FileUploadInput? LicenseBack = null);
