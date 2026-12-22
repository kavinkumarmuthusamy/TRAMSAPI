using System.ComponentModel.DataAnnotations;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.DTOs.Operations;

// ── Rate Cards ────────────────────────────────────────────────────────────────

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

// ── Jobs, Vehicle Logs, Billing Items & Crew Assignments ──────────────────────

public class JobFilterDto : PaginationFilterDto
{
    public long? VehicleId { get; set; }
    public long? ImplementAssetId { get; set; }
    public long? DriverId { get; set; }
    public long? CustomerId { get; set; }
    public JobStatusType? JobStatus { get; set; }
    public DateTime? FromDate { get; set; }
    public DateTime? ToDate { get; set; }
}

public class JobBillingItemDto
{
    public long JobBillingItemId { get; set; }
    public long TenantId { get; set; }
    public long JobVehicleLogId { get; set; }
    public ChargeType ChargeType { get; set; }
    public string ChargeTypeLabel => ChargeType.ToString();
    public UnitsType UnitType { get; set; }
    public string UnitTypeLabel => UnitType.ToString();
    public decimal Quantity { get; set; }
    public decimal RatePerUnit { get; set; }
    public decimal Amount { get; set; }
    public string? Description { get; set; }
}

public class UpsertJobBillingItemRequest
{
    public long? JobBillingItemId { get; set; }
    public ChargeType ChargeType { get; set; } = ChargeType.Base_Vehicle_Charge;
    public UnitsType UnitType { get; set; } = UnitsType.Hours;

    [Range(typeof(decimal), "0", "999999999999.99")]
    public decimal Quantity { get; set; }

    [Range(typeof(decimal), "0", "999999999999.99")]
    public decimal RatePerUnit { get; set; }

    [MaxLength(255)]
    public string? Description { get; set; }
}

public class JobCrewAssignmentDto
{
    public long JobCrewId { get; set; }
    public long TenantId { get; set; }
    public long JobVehicleLogId { get; set; }
    public long UserId { get; set; }
    public string? UserName { get; set; }
    public long RoleId { get; set; }
    public string? RoleName { get; set; }
    public long? SalaryConfigId { get; set; }
    public decimal EarnedAmount { get; set; }
    public decimal? BataAllowance { get; set; }
    public bool IsSettled { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class UpsertJobCrewAssignmentRequest
{
    public long? JobCrewId { get; set; }

    [Range(1, long.MaxValue)]
    public long UserId { get; set; }

    [Range(1, long.MaxValue)]
    public long RoleId { get; set; } = 4L;

    public long? SalaryConfigId { get; set; }

    [Range(typeof(decimal), "0", "999999999999.99")]
    public decimal? EarnedAmount { get; set; }

    [Range(typeof(decimal), "0", "999999999999.99")]
    public decimal? BataAllowance { get; set; }
}

public class JobWaitingChargeDto
{
    public long WaitingId { get; set; }
    public long TenantId { get; set; }
    public long JobId { get; set; }
    public long? JobVehicleLogId { get; set; }
    public DateTime WaitingStartTime { get; set; }
    public DateTime WaitingEndTime { get; set; }
    public decimal Amount { get; set; }
    public string? Reason { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class UpsertJobWaitingChargeRequest
{
    public long? WaitingId { get; set; }
    public DateTime WaitingStartTime { get; set; }
    public DateTime WaitingEndTime { get; set; }

    [Range(typeof(decimal), "0", "999999999999.99")]
    public decimal? Amount { get; set; }

    [MaxLength(255)]
    public string? Reason { get; set; }
}

public class JobVehicleLogDto
{
    public long JobVehicleLogId { get; set; }
    public long TenantId { get; set; }
    public long JobId { get; set; }
    public DateOnly WorkDate { get; set; }
    public long VehicleId { get; set; }
    public string? VehicleNumber { get; set; }
    public long? ImplementAssetId { get; set; }
    public string? ImplementCode { get; set; }
    public string? ImplementName { get; set; }
    public long? RateCardId { get; set; }
    public string? RateCardName { get; set; }
    public decimal? StartReading { get; set; }
    public decimal? EndReading { get; set; }
    public DateTime? StartTime { get; set; }
    public DateTime? EndTime { get; set; }
    public decimal LineTotalAmount { get; set; }
    public string? Remarks { get; set; }
    public IReadOnlyList<JobBillingItemDto> BillingItems { get; set; } = Array.Empty<JobBillingItemDto>();
    public IReadOnlyList<JobWaitingChargeDto> WaitingCharges { get; set; } = Array.Empty<JobWaitingChargeDto>();
    public IReadOnlyList<JobCrewAssignmentDto> CrewAssignments { get; set; } = Array.Empty<JobCrewAssignmentDto>();
    public DateTime CreatedAt { get; set; }
}

public class UpsertJobVehicleLogRequest
{
    public long? JobVehicleLogId { get; set; }

    public DateOnly WorkDate { get; set; }

    [Range(1, long.MaxValue)]
    public long VehicleId { get; set; }

    [Range(1, long.MaxValue)]
    public long? ImplementAssetId { get; set; }

    [Range(1, long.MaxValue)]
    public long? RateCardId { get; set; }

    [Range(typeof(decimal), "0", "999999999999.99")]
    public decimal? StartReading { get; set; }

    [Range(typeof(decimal), "0", "999999999999.99")]
    public decimal? EndReading { get; set; }

    public DateTime? StartTime { get; set; }
    public DateTime? EndTime { get; set; }

    [MaxLength(500)]
    public string? Remarks { get; set; }

    [Required, MinLength(1)]
    public List<UpsertJobBillingItemRequest> BillingItems { get; set; } = new();

    public List<UpsertJobWaitingChargeRequest> WaitingCharges { get; set; } = new();

    public List<UpsertJobCrewAssignmentRequest> CrewAssignments { get; set; } = new();
}

public class JobDto
{
    public long JobId { get; set; }
    public long TenantId { get; set; }
    public string JobKey { get; set; } = string.Empty;
    public long CustomerId { get; set; }
    public string? CustomerName { get; set; }
    public DateOnly JobStartDate { get; set; }
    public DateOnly? JobEndDate { get; set; }
    public string? WorkLocation { get; set; }
    public JobStatusType JobStatus { get; set; }
    public string JobStatusLabel => JobStatus.ToString();
    public decimal SubtotalAmount { get; set; }
    public decimal AdditionalAmount { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal BalanceAmount { get; set; }
    public string? Notes { get; set; }
    public string? VehicleSummary { get; set; }
    public string? CrewSummary { get; set; }
    public IReadOnlyList<JobVehicleLogDto> VehicleLogs { get; set; } = Array.Empty<JobVehicleLogDto>();
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public class JobImplementOptionDto
{
    public long ImplementAssetId { get; set; }
    public string ImplementCode { get; set; } = string.Empty;
    public string? Name { get; set; }
    public long? ImplementMasterId { get; set; }
    public string? ImplementationName { get; set; }
    public Status Status { get; set; }
    public string StatusLabel => Status.ToString();
}

public class JobVehicleSetupDto
{
    public long VehicleId { get; set; }
    public string VehicleNumber { get; set; } = string.Empty;
    public long VehicleTypeId { get; set; }
    public bool IsImplement { get; set; }
    public decimal? CurrentKilometers { get; set; }
    public decimal? LastEndReading { get; set; }
    public long? SelectedImplementAssetId { get; set; }
    public IReadOnlyList<JobImplementOptionDto> Implements { get; set; } = Array.Empty<JobImplementOptionDto>();
    public IReadOnlyList<RateCardDto> RateCards { get; set; } = Array.Empty<RateCardDto>();
}

public class CustomerDropdownDto
{
    public long UserId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string PhoneNo { get; set; } = string.Empty;
}

public class CrewCandidateDropdownDto
{
    public long UserId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string PhoneNo { get; set; } = string.Empty;
    public IReadOnlyList<string> Roles { get; set; } = Array.Empty<string>();
    public bool HasDriverProfile { get; set; }
    public long SuggestedRoleId { get; set; }
    public string SuggestedRoleName { get; set; } = string.Empty;
}

public class CreateJobRequest : IValidatableObject
{
    public long TenantId { get; set; }

    [Range(1, long.MaxValue)]
    public long CustomerId { get; set; }

    public DateOnly JobStartDate { get; set; }
    public DateOnly? JobEndDate { get; set; }

    [MaxLength(255)]
    public string? WorkLocation { get; set; }

    public JobStatusType JobStatus { get; set; } = JobStatusType.Scheduled;

    [MaxLength(500)]
    public string? Notes { get; set; }

    [Required, MinLength(1)]
    public List<UpsertJobVehicleLogRequest> VehicleLogs { get; set; } = new();

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (JobEndDate.HasValue && JobEndDate.Value < JobStartDate)
            yield return new ValidationResult("JobEndDate cannot be earlier than JobStartDate.", new[] { nameof(JobEndDate) });
    }
}

public class UpdateJobRequest : IValidatableObject
{
    [Range(1, long.MaxValue)]
    public long CustomerId { get; set; }

    public DateOnly JobStartDate { get; set; }
    public DateOnly? JobEndDate { get; set; }

    [MaxLength(255)]
    public string? WorkLocation { get; set; }

    public JobStatusType JobStatus { get; set; } = JobStatusType.Scheduled;

    [MaxLength(500)]
    public string? Notes { get; set; }

    [Required, MinLength(1)]
    public List<UpsertJobVehicleLogRequest> VehicleLogs { get; set; } = new();

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (JobEndDate.HasValue && JobEndDate.Value < JobStartDate)
            yield return new ValidationResult("JobEndDate cannot be earlier than JobStartDate.", new[] { nameof(JobEndDate) });
    }
}

// ── Additional Jobs (Waiting Charges) ─────────────────────────────────────────

public class AdditionalJobDto
{
    public long WaitingId { get; set; }
    public long TenantId { get; set; }
    public long JobId { get; set; }
    public string? JobKey { get; set; }
    public long? JobVehicleLogId { get; set; }
    public string? VehicleNumber { get; set; }
    public DateOnly? WorkDate { get; set; }
    public DateTime WaitingStartTime { get; set; }
    public DateTime WaitingEndTime { get; set; }
    public decimal Amount { get; set; }
    public string? Reason { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class CreateAdditionalJobRequest
{
    public long TenantId { get; set; }

    [Range(1, long.MaxValue)]
    public long JobId { get; set; }

    [Range(1, long.MaxValue)]
    public long? JobVehicleLogId { get; set; }

    public DateTime WaitingStartTime { get; set; }
    public DateTime WaitingEndTime { get; set; }

    [Range(typeof(decimal), "0", "999999999999.99")]
    public decimal? Amount { get; set; }

    [MaxLength(255)]
    public string? Reason { get; set; }
}

public class UpdateAdditionalJobRequest
{
    [Range(1, long.MaxValue)]
    public long? JobVehicleLogId { get; set; }

    public DateTime WaitingStartTime { get; set; }
    public DateTime WaitingEndTime { get; set; }

    [Range(typeof(decimal), "0", "999999999999.99")]
    public decimal? Amount { get; set; }

    [MaxLength(255)]
    public string? Reason { get; set; }
}

// ── Job Payments ──────────────────────────────────────────────────────────────

public class JobPaymentFilterDto : PaginationFilterDto
{
    public long? JobId { get; set; }
    public long? CustomerId { get; set; }
    public string? JobKey { get; set; }
    public SettlementType? SettlementStatus { get; set; }
}

public class JobPaymentDto
{
    public long JobPaymentId { get; set; }
    public long TenantId { get; set; }
    public long JobId { get; set; }
    public string JobKey { get; set; } = string.Empty;
    public long? CustomerId { get; set; }
    public string? CustomerName { get; set; }
    public decimal? JobTotalAmount { get; set; }
    public decimal CollectedAmount { get; set; }
    public decimal? Discount { get; set; }
    public SettlementType? SettlementStatus { get; set; }
    public string? SettlementStatusLabel => SettlementStatus?.ToString();
    public string? PaymentType { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public class CreateJobPaymentRequest : IValidatableObject
{
    public long TenantId { get; set; }

    [Range(1, long.MaxValue)]
    public long? JobId { get; set; }

    [MaxLength(100)]
    public string? JobKey { get; set; }

    [Range(typeof(decimal), "0", "999999999999.99")]
    public decimal CollectedAmount { get; set; }

    [Range(typeof(decimal), "0", "999999999999.99")]
    public decimal? Discount { get; set; }

    public SettlementType? SettlementStatus { get; set; } = SettlementType.Partially_Paid;

    [MaxLength(50)]
    public string? PaymentType { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!JobId.HasValue && string.IsNullOrWhiteSpace(JobKey))
            yield return new ValidationResult("Specify either JobId or JobKey.", new[] { nameof(JobId), nameof(JobKey) });
    }
}

public class UpdateJobPaymentRequest : IValidatableObject
{
    [Range(1, long.MaxValue)]
    public long? JobId { get; set; }

    [MaxLength(100)]
    public string? JobKey { get; set; }

    [Range(typeof(decimal), "0", "999999999999.99")]
    public decimal CollectedAmount { get; set; }

    [Range(typeof(decimal), "0", "999999999999.99")]
    public decimal? Discount { get; set; }

    public SettlementType? SettlementStatus { get; set; }

    [MaxLength(50)]
    public string? PaymentType { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!JobId.HasValue && string.IsNullOrWhiteSpace(JobKey))
            yield return new ValidationResult("Specify either JobId or JobKey.", new[] { nameof(JobId), nameof(JobKey) });
    }
}

public class CreateClientBatchJobPaymentRequest : IValidatableObject
{
    public long TenantId { get; set; }

    [Range(1, long.MaxValue, ErrorMessage = "CustomerId must be a positive number.")]
    public long CustomerId { get; set; }

    [Required(ErrorMessage = "Select at least one job to pay.")]
    public List<long> JobIds { get; set; } = new();

    [Range(typeof(decimal), "0", "999999999999.99")]
    public decimal CollectedAmount { get; set; }

    [Range(typeof(decimal), "0", "999999999999.99")]
    public decimal? Discount { get; set; }

    [MaxLength(50)]
    public string? PaymentType { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (JobIds == null || JobIds.Count == 0 || JobIds.All(id => id <= 0))
            yield return new ValidationResult("Select at least one valid job.", new[] { nameof(JobIds) });

        if (CollectedAmount + (Discount ?? 0m) <= 0m)
            yield return new ValidationResult("CollectedAmount or Discount must be greater than zero.", new[] { nameof(CollectedAmount), nameof(Discount) });
    }
}
