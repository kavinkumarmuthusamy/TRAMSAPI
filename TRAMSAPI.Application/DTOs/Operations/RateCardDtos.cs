using System.ComponentModel.DataAnnotations;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.DTOs.Operations;

public class RateCardFilterDto : PaginationFilterDto
{
    public long? VehicleTypeId { get; set; }
    public long? VehicleId { get; set; }
    public long? ImplementMasterId { get; set; }
    public long? ImplementAssetId { get; set; }
    public long? CustomerId { get; set; }
    public bool? IsActive { get; set; }
}

public class RateCardItemDto
{
    public long RateCardItemId { get; set; }
    public long TenantId { get; set; }
    public long RateCardId { get; set; }
    public ChargeType ChargeType { get; set; }
    public string ChargeTypeLabel => ChargeType.ToString();
    public UnitsType UnitType { get; set; }
    public string UnitTypeLabel => UnitType.ToString();
    public decimal UnitRate { get; set; }
    public decimal? MinUnits { get; set; }
    public bool IsMandatory { get; set; }
}

public class UpsertRateCardItemRequest
{
    public long? RateCardItemId { get; set; }
    public ChargeType ChargeType { get; set; } = ChargeType.Base_Vehicle_Charge;
    public UnitsType UnitType { get; set; } = UnitsType.Hours;

    [Range(typeof(decimal), "0", "999999999999.99")]
    public decimal UnitRate { get; set; }

    [Range(typeof(decimal), "0", "999999999999.99")]
    public decimal? MinUnits { get; set; } = 0m;

    public bool IsMandatory { get; set; } = true;
}

public class RateCardDto
{
    public long RateCardId { get; set; }
    public long TenantId { get; set; }
    public string RateCardName { get; set; } = string.Empty;
    public long? VehicleTypeId { get; set; }
    public string? VehicleTypeName { get; set; }
    public long? VehicleId { get; set; }
    public string? VehicleNumber { get; set; }
    public long? ImplementMasterId { get; set; }
    public string? ImplementationName { get; set; }
    public long? ImplementAssetId { get; set; }
    public string? ImplementCode { get; set; }
    public string? ImplementName { get; set; }
    public long? CustomerId { get; set; }
    public string? CustomerName { get; set; }
    public decimal? WaitingChargePerHour { get; set; }
    public bool IsActive { get; set; }
    public string? Description { get; set; }
    public IReadOnlyList<RateCardItemDto> Items { get; set; } = Array.Empty<RateCardItemDto>();
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

internal static class RateCardTargetValidation
{
    public static IEnumerable<ValidationResult> Validate(
        long? vehicleTypeId,
        long? vehicleId,
        long? implementMasterId,
        long? implementAssetId,
        IReadOnlyList<UpsertRateCardItemRequest>? items)
    {
        if (!vehicleTypeId.HasValue && !vehicleId.HasValue && !implementMasterId.HasValue && !implementAssetId.HasValue)
        {
            yield return new ValidationResult(
                "Select a Vehicle Type, Vehicle, Implement Master, or Implement Asset.",
                new[]
                {
                    nameof(CreateRateCardRequest.VehicleTypeId),
                    nameof(CreateRateCardRequest.VehicleId),
                    nameof(CreateRateCardRequest.ImplementMasterId),
                    nameof(CreateRateCardRequest.ImplementAssetId)
                });
        }

        if (vehicleId.HasValue && implementAssetId.HasValue)
        {
            yield return new ValidationResult(
                "A Rate Card cannot target both a specific Vehicle and an Implement Asset simultaneously.",
                new[] { nameof(CreateRateCardRequest.VehicleId), nameof(CreateRateCardRequest.ImplementAssetId) });
        }

        if (implementMasterId.HasValue && (vehicleTypeId.HasValue || vehicleId.HasValue || implementAssetId.HasValue))
        {
            yield return new ValidationResult(
                "A Rate Card targeting an Implement Master cannot also target a Vehicle Type, Vehicle, or Implement Asset.",
                new[] { nameof(CreateRateCardRequest.ImplementMasterId) });
        }

        if (vehicleTypeId is <= 0)
            yield return new ValidationResult("VehicleTypeId must be greater than 0.", new[] { nameof(CreateRateCardRequest.VehicleTypeId) });

        if (vehicleId is <= 0)
            yield return new ValidationResult("VehicleId must be greater than 0.", new[] { nameof(CreateRateCardRequest.VehicleId) });

        if (implementMasterId is <= 0)
            yield return new ValidationResult("ImplementMasterId must be greater than 0.", new[] { nameof(CreateRateCardRequest.ImplementMasterId) });

        if (implementAssetId is <= 0)
            yield return new ValidationResult("ImplementAssetId must be greater than 0.", new[] { nameof(CreateRateCardRequest.ImplementAssetId) });

        if (items == null || items.Count == 0)
        {
            yield return new ValidationResult("Add at least one rate card unit item.", new[] { nameof(CreateRateCardRequest.Items) });
        }
    }
}

public class CreateRateCardRequest : IValidatableObject
{
    public long TenantId { get; set; }

    [Required, MaxLength(150)]
    public string RateCardName { get; set; } = string.Empty;

    [Range(1, long.MaxValue)]
    public long? VehicleTypeId { get; set; }

    [Range(1, long.MaxValue)]
    public long? VehicleId { get; set; }

    [Range(1, long.MaxValue)]
    public long? ImplementMasterId { get; set; }

    [Range(1, long.MaxValue)]
    public long? ImplementAssetId { get; set; }

    [Range(1, long.MaxValue)]
    public long? CustomerId { get; set; }

    [Range(typeof(decimal), "0", "999999999999.99")]
    public decimal? WaitingChargePerHour { get; set; }

    public bool IsActive { get; set; } = true;

    [MaxLength(500)]
    public string? Description { get; set; }

    [Required, MinLength(1)]
    public List<UpsertRateCardItemRequest> Items { get; set; } = new();

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        RateCardTargetValidation.Validate(VehicleTypeId, VehicleId, ImplementMasterId, ImplementAssetId, Items);
}

public class UpdateRateCardRequest : IValidatableObject
{
    [Required, MaxLength(150)]
    public string RateCardName { get; set; } = string.Empty;

    [Range(1, long.MaxValue)]
    public long? VehicleTypeId { get; set; }

    [Range(1, long.MaxValue)]
    public long? VehicleId { get; set; }

    [Range(1, long.MaxValue)]
    public long? ImplementMasterId { get; set; }

    [Range(1, long.MaxValue)]
    public long? ImplementAssetId { get; set; }

    [Range(1, long.MaxValue)]
    public long? CustomerId { get; set; }

    [Range(typeof(decimal), "0", "999999999999.99")]
    public decimal? WaitingChargePerHour { get; set; }

    public bool IsActive { get; set; } = true;

    [MaxLength(500)]
    public string? Description { get; set; }

    [Required, MinLength(1)]
    public List<UpsertRateCardItemRequest> Items { get; set; } = new();

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        RateCardTargetValidation.Validate(VehicleTypeId, VehicleId, ImplementMasterId, ImplementAssetId, Items);
}
