using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using TRAMSAPI.Application.Serialization;

namespace TRAMSAPI.Application.DTOs.VehicleMaintenanceRecords;

public class VehicleMaintenanceRecordDto
{
    public long VehicleMaintenanceRecordId { get; set; }
    public long TenantId { get; set; }
    public long? VehicleId { get; set; }
    public string? VehicleNumber { get; set; }
    public long? ImplementAssetId { get; set; }
    public string? ImplementCode { get; set; }
    public string? ImplementName { get; set; }
    public long MaintenanceTypeId { get; set; }
    public string? MaintenanceName { get; set; }
    public DateOnly ServiceDate { get; set; }
    public decimal? ServiceReading { get; set; }
    public string? ServicePerformedBy { get; set; }
    public string? ServiceProviderName { get; set; }
    public string? InvoiceUrl { get; set; }
    public string? Description { get; set; }
    public decimal? NextServiceReading { get; set; }

    [JsonConverter(typeof(DateTimeJsonConverter))]
    public DateTime CreatedAt { get; set; }

    public long CreatedBy { get; set; }
}

public class CreateVehicleMaintenanceRecordRequest
{
    public long TenantId { get; set; }

    public long? VehicleId { get; set; }

    public long? ImplementAssetId { get; set; }

    [Range(1, long.MaxValue, ErrorMessage = "MaintenanceTypeId must be a positive number.")]
    public long MaintenanceTypeId { get; set; }

    [Required(ErrorMessage = "ServiceDate is required.")]
    public DateOnly ServiceDate { get; set; }

    [Range(0, double.MaxValue, ErrorMessage = "ServiceReading cannot be negative.")]
    public decimal? ServiceReading { get; set; }

    [MaxLength(150, ErrorMessage = "ServicePerformedBy cannot exceed 150 characters.")]
    public string? ServicePerformedBy { get; set; }

    [MaxLength(150, ErrorMessage = "ServiceProviderName cannot exceed 150 characters.")]
    public string? ServiceProviderName { get; set; }

    [MaxLength(500, ErrorMessage = "InvoiceUrl cannot exceed 500 characters.")]
    public string? InvoiceUrl { get; set; }

    [MaxLength(500, ErrorMessage = "Description cannot exceed 500 characters.")]
    public string? Description { get; set; }

    [Range(0, double.MaxValue, ErrorMessage = "NextServiceReading cannot be negative.")]
    public decimal? NextServiceReading { get; set; }

    public long CreatedBy { get; set; }
}

public class UpdateVehicleMaintenanceRecordRequest
{
    public long? VehicleId { get; set; }

    public long? ImplementAssetId { get; set; }

    [Range(1, long.MaxValue, ErrorMessage = "MaintenanceTypeId must be a positive number.")]
    public long MaintenanceTypeId { get; set; }

    [Required(ErrorMessage = "ServiceDate is required.")]
    public DateOnly ServiceDate { get; set; }

    [Range(0, double.MaxValue, ErrorMessage = "ServiceReading cannot be negative.")]
    public decimal? ServiceReading { get; set; }

    [MaxLength(150, ErrorMessage = "ServicePerformedBy cannot exceed 150 characters.")]
    public string? ServicePerformedBy { get; set; }

    [MaxLength(150, ErrorMessage = "ServiceProviderName cannot exceed 150 characters.")]
    public string? ServiceProviderName { get; set; }

    [MaxLength(500, ErrorMessage = "InvoiceUrl cannot exceed 500 characters.")]
    public string? InvoiceUrl { get; set; }

    [MaxLength(500, ErrorMessage = "Description cannot exceed 500 characters.")]
    public string? Description { get; set; }

    [Range(0, double.MaxValue, ErrorMessage = "NextServiceReading cannot be negative.")]
    public decimal? NextServiceReading { get; set; }
}
