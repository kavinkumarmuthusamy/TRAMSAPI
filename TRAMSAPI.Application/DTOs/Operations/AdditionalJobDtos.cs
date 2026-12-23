using System.ComponentModel.DataAnnotations;

namespace TRAMSAPI.Application.DTOs.Operations;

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
