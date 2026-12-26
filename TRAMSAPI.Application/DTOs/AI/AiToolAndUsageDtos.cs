using System.ComponentModel.DataAnnotations;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.DTOs.AI;

public class AiMeterAnalyzeResponseDto
{
    public long MediaAssetId { get; set; }
    public string StorageUrl { get; set; } = string.Empty;
    public string MeterType { get; set; } = "unknown";
    public string? DocumentTitle { get; set; }
    public decimal? ReadingValue { get; set; }
    public string? Unit { get; set; }
    public double Confidence { get; set; }
    public string? VehicleHint { get; set; }
    public long? MatchedVehicleId { get; set; }
    public string? MatchedVehicleNumber { get; set; }
    public decimal? CurrentVehicleKilometers { get; set; }
    public decimal? BillAmount { get; set; }
    public decimal? SubtotalAmount { get; set; }
    public decimal? TaxAmount { get; set; }
    public string? VendorName { get; set; }
    public string? BillNumber { get; set; }
    public string? BillDate { get; set; }
    public string? PaymentMode { get; set; }
    public string? CategoryHint { get; set; }
    public decimal? FuelLiters { get; set; }
    public decimal? PricePerLiter { get; set; }
    public string? MaintenanceTypeHint { get; set; }
    public decimal? NextServiceReading { get; set; }
    public string? DriverName { get; set; }
    public string? LicenseNo { get; set; }
    public string? LicenseExpiryDate { get; set; }
    public List<string> LineItems { get; set; } = new();
    public string DetectedText { get; set; } = string.Empty;
    public List<string> Warnings { get; set; } = new();
    public bool InjectionDetected { get; set; }
    public bool RequiresReview { get; set; } = true;
    public string? FallbackNotice { get; set; }
    public string? ProviderKey { get; set; }
    public string? ModelName { get; set; }
}

public class AiMeterPrepareSaveRequestDto
{
    public long? ConversationId { get; set; }
    public long? MediaAssetId { get; set; }

    [Required]
    [StringLength(40)]
    public string TargetAction { get; set; } = "update_vehicle_meter_reading";

    public long? VehicleId { get; set; }
    public decimal? ReadingValue { get; set; }
    public long? MaintenanceTypeId { get; set; }
    public DateOnly? ServiceDate { get; set; }
    public decimal? NextServiceReading { get; set; }
    public string? Title { get; set; }
    public string? CategoryName { get; set; }
    public decimal? Amount { get; set; }
    public DateOnly? ExpenseDate { get; set; }
    public string? PaymentMode { get; set; }
    public string? VendorName { get; set; }
    public string? BillNumber { get; set; }
    public string? DriverName { get; set; }
    public string? PhoneNo { get; set; }
    public string? LicenseNo { get; set; }
    public DateOnly? LicenseExpiryDate { get; set; }
    public string? Notes { get; set; }
}

public class AiFeedbackCreateDto
{
    public long? ConversationId { get; set; }
    public long? MessageId { get; set; }

    [Range(-1, 1)]
    public int Rating { get; set; } = 1;

    [Required, StringLength(1000)]
    public string UserPrompt { get; set; } = string.Empty;

    [Required, StringLength(2000)]
    public string AssistantResponse { get; set; } = string.Empty;

    [StringLength(1500)]
    public string? CorrectedGuidance { get; set; }

    public bool SaveAsLocalSkill { get; set; }
}

public class AiFeedbackDto
{
    public long FeedbackId { get; set; }
    public long UserId { get; set; }
    public long? ConversationId { get; set; }
    public long? MessageId { get; set; }
    public int Rating { get; set; }
    public string UserPrompt { get; set; } = string.Empty;
    public string AssistantResponse { get; set; } = string.Empty;
    public string? CorrectedGuidance { get; set; }
    public AiFeedbackStatus ApprovalStatus { get; set; }
    public string ApprovalStatusLabel => ApprovalStatus.ToString();
    public long? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class AiUsageSummaryItemDto
{
    public string ProviderKey { get; set; } = string.Empty;
    public string ModelName { get; set; } = string.Empty;
    public int PromptTokens { get; set; }
    public int CompletionTokens { get; set; }
    public int TotalTokens { get; set; }
    public decimal EstimatedCostUsd { get; set; }
    public int LatencyMs { get; set; }
}

public class AiUsageBreakdownRowDto
{
    public string ProviderKey { get; set; } = string.Empty;
    public string ModelName { get; set; } = string.Empty;
    public string Purpose { get; set; } = string.Empty;
    public int RequestCount { get; set; }
    public long PromptTokens { get; set; }
    public long CompletionTokens { get; set; }
    public long TotalTokens { get; set; }
    public decimal TotalEstimatedCostUsd { get; set; }
    public double AvgLatencyMs { get; set; }
}

public class AiUsageReportDto
{
    public int TotalRequests { get; set; }
    public long TotalTokens { get; set; }
    public decimal TotalEstimatedCostUsd { get; set; }
    public List<AiUsageBreakdownRowDto> Breakdown { get; set; } = new();
}

public class AiAuditLogDto
{
    public long AiAuditLogId { get; set; }
    public long UserId { get; set; }
    public long? ConversationId { get; set; }
    public long? ProposalId { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string ToolName { get; set; } = string.Empty;
    public string MenuKey { get; set; } = string.Empty;
    public string RequiredAction { get; set; } = string.Empty;
    public string? TargetEntityType { get; set; }
    public long? TargetEntityId { get; set; }
    public string Outcome { get; set; } = string.Empty;
    public string? Detail { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class AiKeepAliveStatusDto
{
    public string ServiceUrl { get; set; } = string.Empty;
    public bool IsReachable { get; set; }
    public string Status { get; set; } = "Unknown";
    public int LatencyMs { get; set; }
    public int RagChunksLoaded { get; set; }
    public List<string> EnabledProviders { get; set; } = new();
    public bool FailoverEnabled { get; set; }
    public DateTime CheckedAtUtc { get; set; }
    public DateTime? NextScheduledCheckUtc { get; set; }
    public bool KeepAliveEnabled { get; set; }
    public int IntervalMinutes { get; set; }
    public string TriggerSource { get; set; } = "Unknown";
    public string? ActiveProviderKey { get; set; }
    public string? ActiveModelName { get; set; }
    public string? ProbeReply { get; set; }
    public string? FallbackNotice { get; set; }
    public string? Message { get; set; }
}

public class AiTrainingExampleCreateDto
{
    [Required, StringLength(600)]
    public string PromptExample { get; set; } = string.Empty;

    [Required, StringLength(1500)]
    public string GuidanceRule { get; set; } = string.Empty;
}
