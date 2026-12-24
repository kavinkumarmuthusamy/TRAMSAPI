using TRAMSAPI.Domain.Common;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Domain.Entities;

public class AiConversation : ISoftDeletable
{
    public long ConversationId { get; set; }
    public long TenantId { get; set; }
    public long UserId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Language { get; set; } = "auto";
    public string ProviderKey { get; set; } = "gemini";
    public string ModelName { get; set; } = string.Empty;
    public bool IsDelete { get; set; } = false;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public virtual ICollection<AiMessage> Messages { get; set; } = new List<AiMessage>();
    public virtual ICollection<AiActionProposal> Proposals { get; set; } = new List<AiActionProposal>();
}

public class AiMessage
{
    public long MessageId { get; set; }
    public long ConversationId { get; set; }
    public long TenantId { get; set; }
    public long UserId { get; set; }
    public string Role { get; set; } = "user";
    public string Content { get; set; } = string.Empty;
    public string Language { get; set; } = "en";
    public string? ProviderKey { get; set; }
    public string? ModelName { get; set; }
    public string? MetadataJson { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public virtual AiConversation? Conversation { get; set; }
}

public class AiActionProposal
{
    public long ProposalId { get; set; }
    public long ConversationId { get; set; }
    public long TenantId { get; set; }
    public long UserId { get; set; }
    public string ToolName { get; set; } = string.Empty;
    public string MenuKey { get; set; } = string.Empty;
    public string RequiredAction { get; set; } = string.Empty;
    public string TargetEntityType { get; set; } = string.Empty;
    public long? TargetEntityId { get; set; }
    public string TargetRecordVersion { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = "{}";
    public string PayloadHash { get; set; } = string.Empty;
    public string PreviewJson { get; set; } = "{}";
    public string ConfirmationTokenHash { get; set; } = string.Empty;
    public bool IsDestructive { get; set; }
    public AiProposalStatus Status { get; set; } = AiProposalStatus.Pending;
    public DateTime ExpiresAt { get; set; }
    public DateTime? ExecutedAt { get; set; }
    public string? ErrorMessage { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public virtual AiConversation? Conversation { get; set; }
}

public class AiFeedback : ISoftDeletable
{
    public long FeedbackId { get; set; }
    public long TenantId { get; set; }
    public long UserId { get; set; }
    public long? ConversationId { get; set; }
    public long? MessageId { get; set; }
    public int Rating { get; set; }
    public string UserPrompt { get; set; } = string.Empty;
    public string AssistantResponse { get; set; } = string.Empty;
    public string? CorrectedGuidance { get; set; }
    public AiFeedbackStatus ApprovalStatus { get; set; } = AiFeedbackStatus.Pending;
    public long? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public bool IsDelete { get; set; } = false;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class AiUsageLog
{
    public long UsageLogId { get; set; }
    public long TenantId { get; set; }
    public long UserId { get; set; }
    public long? ConversationId { get; set; }
    public AiTaskPurpose Purpose { get; set; } = AiTaskPurpose.Chat;
    public string ProviderKey { get; set; } = "gemini";
    public string ModelName { get; set; } = string.Empty;
    public int PromptTokens { get; set; }
    public int CompletionTokens { get; set; }
    public int TotalTokens { get; set; }
    public decimal EstimatedCostUsd { get; set; }
    public int LatencyMs { get; set; }
    public bool Succeeded { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class AiAuditLog
{
    public long AiAuditLogId { get; set; }
    public long TenantId { get; set; }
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
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class AiMediaAsset : ISoftDeletable
{
    public long MediaAssetId { get; set; }
    public long TenantId { get; set; }
    public long UserId { get; set; }
    public long? ConversationId { get; set; }
    public AiMediaAssetKind AssetKind { get; set; } = AiMediaAssetKind.MeterPhoto;
    public string StorageUrl { get; set; } = string.Empty;
    public string? PublicId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public string? ExtractionJson { get; set; }
    public bool InjectionDetected { get; set; }
    public bool IsDelete { get; set; } = false;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
}
