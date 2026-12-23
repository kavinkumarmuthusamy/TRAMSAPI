using System.ComponentModel.DataAnnotations;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.DTOs.Operations;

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
