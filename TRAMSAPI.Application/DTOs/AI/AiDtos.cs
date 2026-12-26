using System.ComponentModel.DataAnnotations;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.DTOs.AI;

public class AiProviderInfoDto
{
    public string ProviderKey { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string ModelName { get; set; } = string.Empty;
    public bool Enabled { get; set; }
    public bool SupportsVision { get; set; }
    public bool SupportsTools { get; set; }
    public string? Reason { get; set; }
}

public class AiChatRequestDto
{
    public long? ConversationId { get; set; }

    [Required(ErrorMessage = "Message is required.")]
    [StringLength(2000, MinimumLength = 1, ErrorMessage = "Message must be between 1 and 2000 characters.")]
    public string Message { get; set; } = string.Empty;

    [StringLength(20)]
    public string Language { get; set; } = "auto";

    [StringLength(40)]
    public string? PreferredProvider { get; set; }

    public long? MediaAssetId { get; set; }

    public bool UseRag { get; set; } = true;

    public bool? AllowFailover { get; set; }
}

public class AiClarificationOptionDto
{
    public string Label { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public Dictionary<string, object?> Metadata { get; set; } = new();
}

public class AiRagCitationDto
{
    public string SourceFile { get; set; } = string.Empty;
    public string Section { get; set; } = string.Empty;
    public string Snippet { get; set; } = string.Empty;
    public double Score { get; set; }
}

public class AiFieldDiffDto
{
    public string Field { get; set; } = string.Empty;
    public string? Before { get; set; }
    public string? After { get; set; }
}

public class AiEditableFieldDto
{
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string InputType { get; set; } = "text";
    public string? Value { get; set; }
    public List<string>? Options { get; set; }
}

public class AiActionProposalDto
{
    public long ProposalId { get; set; }
    public long ConversationId { get; set; }
    public string CompanyName { get; set; } = string.Empty;
    public string ToolName { get; set; } = string.Empty;
    public string MenuKey { get; set; } = string.Empty;
    public string RequiredAction { get; set; } = string.Empty;
    public string TargetEntityType { get; set; } = string.Empty;
    public long? TargetEntityId { get; set; }
    public string RecordLabel { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public bool IsDestructive { get; set; }
    public AiProposalStatus Status { get; set; }
    public string StatusLabel => Status.ToString();
    public string? ConfirmationToken { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? ExecutedAt { get; set; }
    public List<AiFieldDiffDto> Changes { get; set; } = new();
    public List<AiEditableFieldDto> EditableFields { get; set; } = new();
    public string? ErrorMessage { get; set; }
}

public class AiChatResponseDto
{
    public long ConversationId { get; set; }
    public long MessageId { get; set; }
    public string Status { get; set; } = "final_answer";
    public string Reply { get; set; } = string.Empty;
    public string DetectedLanguage { get; set; } = "en";
    public string ProviderKey { get; set; } = "gemini";
    public string ModelName { get; set; } = string.Empty;
    public AiActionProposalDto? ProposedAction { get; set; }
    public List<AiClarificationOptionDto> ClarificationOptions { get; set; } = new();
    public List<AiRagCitationDto> Citations { get; set; } = new();
    public AiUsageSummaryItemDto? Usage { get; set; }
    public string? InjectionWarning { get; set; }
    public string? FallbackNotice { get; set; }
}

public class ConfirmAiActionRequestDto
{
    [Required(ErrorMessage = "Confirmation token is required.")]
    [StringLength(200)]
    public string ConfirmationToken { get; set; } = string.Empty;
}

public class ReviseAiActionRequestDto
{
    [Required(ErrorMessage = "Updated arguments are required.")]
    public Dictionary<string, object?> UpdatedArguments { get; set; } = new();
}

public class AiConfirmActionResponseDto
{
    public long ProposalId { get; set; }
    public AiProposalStatus Status { get; set; }
    public string Message { get; set; } = string.Empty;
    public string? TargetEntityType { get; set; }
    public long? TargetEntityId { get; set; }
    public long? AuditLogId { get; set; }
    public object? UpdatedRecord { get; set; }
}

public class AiConversationDto
{
    public long ConversationId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Language { get; set; } = "auto";
    public string ProviderKey { get; set; } = "gemini";
    public string ModelName { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class AiMessageDto
{
    public long MessageId { get; set; }
    public long ConversationId { get; set; }
    public string Role { get; set; } = "user";
    public string Content { get; set; } = string.Empty;
    public string Language { get; set; } = "en";
    public string? ProviderKey { get; set; }
    public string? ModelName { get; set; }
    public DateTime CreatedAt { get; set; }
}
