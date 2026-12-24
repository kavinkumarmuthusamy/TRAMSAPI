using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Infrastructure.Persistence.Configurations;

public class AiConversationConfiguration : IEntityTypeConfiguration<AiConversation>
{
    public void Configure(EntityTypeBuilder<AiConversation> builder)
    {
        builder.ToTable("tb_trams_ai_conversation");
        builder.HasKey(e => e.ConversationId);
        builder.Property(e => e.ConversationId).HasColumnName("conversation_id").ValueGeneratedOnAdd();
        builder.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(e => e.UserId).HasColumnName("user_id").IsRequired();
        builder.Property(e => e.Title).HasColumnName("title").HasMaxLength(150).IsRequired();
        builder.Property(e => e.Language).HasColumnName("language").HasMaxLength(20).IsRequired();
        builder.Property(e => e.ProviderKey).HasColumnName("provider_key").HasMaxLength(40).IsRequired();
        builder.Property(e => e.ModelName).HasColumnName("model_name").HasMaxLength(100).IsRequired();
        builder.Property(e => e.IsDelete).HasColumnName("is_delete").HasDefaultValue(false).IsRequired();
        builder.Property(e => e.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(e => e.UpdatedAt).HasColumnName("updated_at").IsRequired();
        builder.HasIndex(e => new { e.TenantId, e.UserId, e.UpdatedAt });
        builder.HasQueryFilter(e => !e.IsDelete);
    }
}

public class AiMessageConfiguration : IEntityTypeConfiguration<AiMessage>
{
    public void Configure(EntityTypeBuilder<AiMessage> builder)
    {
        builder.ToTable("tb_trams_ai_message");
        builder.HasKey(e => e.MessageId);
        builder.Property(e => e.MessageId).HasColumnName("message_id").ValueGeneratedOnAdd();
        builder.Property(e => e.ConversationId).HasColumnName("conversation_id").IsRequired();
        builder.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(e => e.UserId).HasColumnName("user_id").IsRequired();
        builder.Property(e => e.Role).HasColumnName("role").HasMaxLength(20).IsRequired();
        builder.Property(e => e.Content).HasColumnName("content").HasMaxLength(4000).IsRequired();
        builder.Property(e => e.Language).HasColumnName("language").HasMaxLength(20).IsRequired();
        builder.Property(e => e.ProviderKey).HasColumnName("provider_key").HasMaxLength(40);
        builder.Property(e => e.ModelName).HasColumnName("model_name").HasMaxLength(100);
        builder.Property(e => e.MetadataJson).HasColumnName("metadata_json").HasMaxLength(2000);
        builder.Property(e => e.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.HasIndex(e => new { e.ConversationId, e.CreatedAt });
        builder.HasOne(e => e.Conversation).WithMany(c => c.Messages).HasForeignKey(e => e.ConversationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasQueryFilter(e => !e.Conversation!.IsDelete);
    }
}

public class AiActionProposalConfiguration : IEntityTypeConfiguration<AiActionProposal>
{
    public void Configure(EntityTypeBuilder<AiActionProposal> builder)
    {
        builder.ToTable("tb_trams_ai_action_proposal");
        builder.HasKey(e => e.ProposalId);
        builder.Property(e => e.ProposalId).HasColumnName("proposal_id").ValueGeneratedOnAdd();
        builder.Property(e => e.ConversationId).HasColumnName("conversation_id").IsRequired();
        builder.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(e => e.UserId).HasColumnName("user_id").IsRequired();
        builder.Property(e => e.ToolName).HasColumnName("tool_name").HasMaxLength(80).IsRequired();
        builder.Property(e => e.MenuKey).HasColumnName("menu_key").HasMaxLength(80).IsRequired();
        builder.Property(e => e.RequiredAction).HasColumnName("required_action").HasMaxLength(40).IsRequired();
        builder.Property(e => e.TargetEntityType).HasColumnName("target_entity_type").HasMaxLength(60).IsRequired();
        builder.Property(e => e.TargetEntityId).HasColumnName("target_entity_id");
        builder.Property(e => e.TargetRecordVersion).HasColumnName("target_record_version").HasMaxLength(128).IsRequired();
        builder.Property(e => e.PayloadJson).HasColumnName("payload_json").HasMaxLength(4000).IsRequired();
        builder.Property(e => e.PayloadHash).HasColumnName("payload_hash").HasMaxLength(128).IsRequired();
        builder.Property(e => e.PreviewJson).HasColumnName("preview_json").HasMaxLength(4000).IsRequired();
        builder.Property(e => e.ConfirmationTokenHash).HasColumnName("confirmation_token_hash").HasMaxLength(128).IsRequired();
        builder.Property(e => e.IsDestructive).HasColumnName("is_destructive").HasDefaultValue(false);
        builder.Property(e => e.Status).HasColumnName("status").HasConversion<int>().IsRequired();
        builder.Property(e => e.ExpiresAt).HasColumnName("expires_at").IsRequired();
        builder.Property(e => e.ExecutedAt).HasColumnName("executed_at");
        builder.Property(e => e.ErrorMessage).HasColumnName("error_message").HasMaxLength(500);
        builder.Property(e => e.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.HasIndex(e => new { e.TenantId, e.UserId, e.Status });
        builder.HasOne(e => e.Conversation).WithMany(c => c.Proposals).HasForeignKey(e => e.ConversationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasQueryFilter(e => !e.Conversation!.IsDelete);
    }
}

public class AiFeedbackConfiguration : IEntityTypeConfiguration<AiFeedback>
{
    public void Configure(EntityTypeBuilder<AiFeedback> builder)
    {
        builder.ToTable("tb_trams_ai_feedback");
        builder.HasKey(e => e.FeedbackId);
        builder.Property(e => e.FeedbackId).HasColumnName("feedback_id").ValueGeneratedOnAdd();
        builder.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(e => e.UserId).HasColumnName("user_id").IsRequired();
        builder.Property(e => e.ConversationId).HasColumnName("conversation_id");
        builder.Property(e => e.MessageId).HasColumnName("message_id");
        builder.Property(e => e.Rating).HasColumnName("rating").IsRequired();
        builder.Property(e => e.UserPrompt).HasColumnName("user_prompt").HasMaxLength(1000).IsRequired();
        builder.Property(e => e.AssistantResponse).HasColumnName("assistant_response").HasMaxLength(2000).IsRequired();
        builder.Property(e => e.CorrectedGuidance).HasColumnName("corrected_guidance").HasMaxLength(1500);
        builder.Property(e => e.ApprovalStatus).HasColumnName("approval_status").HasConversion<int>().IsRequired();
        builder.Property(e => e.ApprovedBy).HasColumnName("approved_by");
        builder.Property(e => e.ApprovedAt).HasColumnName("approved_at");
        builder.Property(e => e.IsDelete).HasColumnName("is_delete").HasDefaultValue(false).IsRequired();
        builder.Property(e => e.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.HasIndex(e => new { e.TenantId, e.ApprovalStatus, e.CreatedAt });
        builder.HasQueryFilter(e => !e.IsDelete);
    }
}

public class AiUsageLogConfiguration : IEntityTypeConfiguration<AiUsageLog>
{
    public void Configure(EntityTypeBuilder<AiUsageLog> builder)
    {
        builder.ToTable("tb_trams_ai_usage_log");
        builder.HasKey(e => e.UsageLogId);
        builder.Property(e => e.UsageLogId).HasColumnName("usage_log_id").ValueGeneratedOnAdd();
        builder.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(e => e.UserId).HasColumnName("user_id").IsRequired();
        builder.Property(e => e.ConversationId).HasColumnName("conversation_id");
        builder.Property(e => e.Purpose).HasColumnName("purpose").HasConversion<int>().IsRequired();
        builder.Property(e => e.ProviderKey).HasColumnName("provider_key").HasMaxLength(40).IsRequired();
        builder.Property(e => e.ModelName).HasColumnName("model_name").HasMaxLength(100).IsRequired();
        builder.Property(e => e.PromptTokens).HasColumnName("prompt_tokens");
        builder.Property(e => e.CompletionTokens).HasColumnName("completion_tokens");
        builder.Property(e => e.TotalTokens).HasColumnName("total_tokens");
        builder.Property(e => e.EstimatedCostUsd).HasColumnName("estimated_cost_usd").HasColumnType("numeric(12,6)");
        builder.Property(e => e.LatencyMs).HasColumnName("latency_ms");
        builder.Property(e => e.Succeeded).HasColumnName("succeeded");
        builder.Property(e => e.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.HasIndex(e => new { e.TenantId, e.CreatedAt });
    }
}

public class AiAuditLogConfiguration : IEntityTypeConfiguration<AiAuditLog>
{
    public void Configure(EntityTypeBuilder<AiAuditLog> builder)
    {
        builder.ToTable("tb_trams_ai_audit_log");
        builder.HasKey(e => e.AiAuditLogId);
        builder.Property(e => e.AiAuditLogId).HasColumnName("ai_audit_log_id").ValueGeneratedOnAdd();
        builder.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(e => e.UserId).HasColumnName("user_id").IsRequired();
        builder.Property(e => e.ConversationId).HasColumnName("conversation_id");
        builder.Property(e => e.ProposalId).HasColumnName("proposal_id");
        builder.Property(e => e.EventType).HasColumnName("event_type").HasMaxLength(60).IsRequired();
        builder.Property(e => e.ToolName).HasColumnName("tool_name").HasMaxLength(80).IsRequired();
        builder.Property(e => e.MenuKey).HasColumnName("menu_key").HasMaxLength(80).IsRequired();
        builder.Property(e => e.RequiredAction).HasColumnName("required_action").HasMaxLength(40).IsRequired();
        builder.Property(e => e.TargetEntityType).HasColumnName("target_entity_type").HasMaxLength(60);
        builder.Property(e => e.TargetEntityId).HasColumnName("target_entity_id");
        builder.Property(e => e.Outcome).HasColumnName("outcome").HasMaxLength(60).IsRequired();
        builder.Property(e => e.Detail).HasColumnName("detail").HasMaxLength(500);
        builder.Property(e => e.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.HasIndex(e => new { e.TenantId, e.CreatedAt });
    }
}

public class AiMediaAssetConfiguration : IEntityTypeConfiguration<AiMediaAsset>
{
    public void Configure(EntityTypeBuilder<AiMediaAsset> builder)
    {
        builder.ToTable("tb_trams_ai_media_asset");
        builder.HasKey(e => e.MediaAssetId);
        builder.Property(e => e.MediaAssetId).HasColumnName("media_asset_id").ValueGeneratedOnAdd();
        builder.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(e => e.UserId).HasColumnName("user_id").IsRequired();
        builder.Property(e => e.ConversationId).HasColumnName("conversation_id");
        builder.Property(e => e.AssetKind).HasColumnName("asset_kind").HasConversion<int>().IsRequired();
        builder.Property(e => e.StorageUrl).HasColumnName("storage_url").HasMaxLength(600).IsRequired();
        builder.Property(e => e.PublicId).HasColumnName("public_id").HasMaxLength(300);
        builder.Property(e => e.FileName).HasColumnName("file_name").HasMaxLength(200).IsRequired();
        builder.Property(e => e.ContentType).HasColumnName("content_type").HasMaxLength(80).IsRequired();
        builder.Property(e => e.FileSizeBytes).HasColumnName("file_size_bytes");
        builder.Property(e => e.ExtractionJson).HasColumnName("extraction_json").HasMaxLength(2000);
        builder.Property(e => e.InjectionDetected).HasColumnName("injection_detected").HasDefaultValue(false);
        builder.Property(e => e.IsDelete).HasColumnName("is_delete").HasDefaultValue(false).IsRequired();
        builder.Property(e => e.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(e => e.ExpiresAt).HasColumnName("expires_at").IsRequired();
        builder.HasIndex(e => new { e.TenantId, e.UserId, e.CreatedAt });
        builder.HasQueryFilter(e => !e.IsDelete);
    }
}
