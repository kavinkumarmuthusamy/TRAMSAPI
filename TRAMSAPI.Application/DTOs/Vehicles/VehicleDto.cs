using System.ComponentModel.DataAnnotations;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.DTOs;

public class CreateVehicleDto
{
    public long TenantId { get; set; }

    [Range(1, long.MaxValue, ErrorMessage = "Vehicle type is required.")]
    public long VehicleTypeId { get; set; }

    [Range(1, long.MaxValue, ErrorMessage = "Vehicle brand is required.")]
    public long VehicleBrandId { get; set; }

    [Range(1, long.MaxValue, ErrorMessage = "Fuel type is required.")]
    public long FuelTypeId { get; set; }

    [Required(ErrorMessage = "Vehicle number is required.")]
    [MaxLength(50, ErrorMessage = "Vehicle number cannot exceed 50 characters.")]
    public string VehicleNumber { get; set; } = string.Empty;

    [MaxLength(100, ErrorMessage = "Model name cannot exceed 100 characters.")]
    public string? ModelName { get; set; }

    public int? ManufacturingYear { get; set; }
    public DateOnly? PurchaseDate { get; set; }

    [Range(0, double.MaxValue)]
    public decimal? PurchasePrice { get; set; }

    [Range(0, double.MaxValue)]
    public decimal? CurrentKilometers { get; set; }

    [Range(0, double.MaxValue)]
    public decimal? TopSpeed { get; set; }

    public bool IsImplement { get; set; }
    public OwnerShipType OwnershipType { get; set; } = OwnerShipType.Own;
    public Status VehicleStatus { get; set; } = Status.Active;

    [MaxLength(500)]
    public string? ImageUrl { get; set; }

    [MaxLength(500)]
    public string? RcBookUrl { get; set; }

    [MaxLength(500)]
    public string? InsuranceUrl { get; set; }

    [MaxLength(500)]
    public string? FitnessCertUrl { get; set; }

    [MaxLength(500)]
    public string? PermitUrl { get; set; }

    [MaxLength(500)]
    public string? Description { get; set; }

    public long CreatedBy { get; set; }
}

public class UpdateVehicleDto
{
    [Range(1, long.MaxValue, ErrorMessage = "Vehicle type is required.")]
    public long VehicleTypeId { get; set; }

    [Range(1, long.MaxValue, ErrorMessage = "Vehicle brand is required.")]
    public long VehicleBrandId { get; set; }

    [Range(1, long.MaxValue, ErrorMessage = "Fuel type is required.")]
    public long FuelTypeId { get; set; }

    [Required(ErrorMessage = "Vehicle number is required.")]
    [MaxLength(50, ErrorMessage = "Vehicle number cannot exceed 50 characters.")]
    public string VehicleNumber { get; set; } = string.Empty;

    [MaxLength(100, ErrorMessage = "Model name cannot exceed 100 characters.")]
    public string? ModelName { get; set; }

    public int? ManufacturingYear { get; set; }
    public DateOnly? PurchaseDate { get; set; }

    [Range(0, double.MaxValue)]
    public decimal? PurchasePrice { get; set; }

    [Range(0, double.MaxValue)]
    public decimal? CurrentKilometers { get; set; }

    [Range(0, double.MaxValue)]
    public decimal? TopSpeed { get; set; }

    public bool IsImplement { get; set; }
    public OwnerShipType OwnershipType { get; set; } = OwnerShipType.Own;
    public Status VehicleStatus { get; set; } = Status.Active;

    [MaxLength(500)]
    public string? ImageUrl { get; set; }

    [MaxLength(500)]
    public string? RcBookUrl { get; set; }

    [MaxLength(500)]
    public string? InsuranceUrl { get; set; }

    [MaxLength(500)]
    public string? FitnessCertUrl { get; set; }

    [MaxLength(500)]
    public string? PermitUrl { get; set; }

    [MaxLength(500)]
    public string? Description { get; set; }

    public long UpdatedBy { get; set; }
}

public class VehicleResponseDto
{
    public long VehicleId { get; set; }
    public long TenantId { get; set; }
    public long VehicleTypeId { get; set; }
    public string? TypeName { get; set; }
    public long VehicleBrandId { get; set; }
    public string? BrandName { get; set; }
    public long FuelTypeId { get; set; }
    public string? FuelName { get; set; }
    public string VehicleNumber { get; set; } = string.Empty;
    public string? ModelName { get; set; }
    public int? ManufacturingYear { get; set; }
    public DateOnly? PurchaseDate { get; set; }
    public decimal? PurchasePrice { get; set; }
    public decimal? CurrentKilometers { get; set; }
    public decimal? TopSpeed { get; set; }
    public bool IsImplement { get; set; }
    public OwnerShipType OwnershipType { get; set; }
    public string OwnershipTypeLabel => OwnershipType.ToString();
    public Status VehicleStatus { get; set; }
    public string VehicleStatusLabel => VehicleStatus.ToString();
    public string? ImageUrl { get; set; }
    public string? RcBookUrl { get; set; }
    public string? InsuranceUrl { get; set; }
    public string? FitnessCertUrl { get; set; }
    public string? PermitUrl { get; set; }
    public string? Description { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
}
