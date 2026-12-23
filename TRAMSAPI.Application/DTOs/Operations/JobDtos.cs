using System.ComponentModel.DataAnnotations;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.DTOs.Operations;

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
