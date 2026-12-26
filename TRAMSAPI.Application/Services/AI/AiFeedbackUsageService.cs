using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public class AiFeedbackUsageService : IAiFeedbackUsageService
{
    private readonly IAiRepository _aiRepo;
    private readonly IAiPermissionChecker _permChecker;

    public AiFeedbackUsageService(IAiRepository aiRepo, IAiPermissionChecker permChecker)
    {
        _aiRepo = aiRepo;
        _permChecker = permChecker;
    }

    public async Task<ServiceResult<AiFeedbackDto>> SubmitFeedbackAsync(
        long tenantId,
        long userId,
        AiFeedbackCreateDto request,
        CancellationToken ct = default,
        bool isSystemUser = false,
        IReadOnlyList<string>? jwtRoles = null)
    {
        var rating = request.Rating >= 0 ? 1 : -1;
        var guidance = string.IsNullOrWhiteSpace(request.CorrectedGuidance) ? null : request.CorrectedGuidance.Trim();

        if (rating > 0 && string.IsNullOrWhiteSpace(guidance) && request.MessageId.HasValue && request.MessageId.Value > 0)
        {
            var msg = await _aiRepo.GetMessageByIdAsync(tenantId, userId, request.MessageId.Value, ct);
            guidance = AiChatService.TryExtractGuidanceFromMessageMetadata(
                msg?.MetadataJson,
                msg?.Content ?? request.AssistantResponse,
                allowStaticQaFallback: request.SaveAsLocalSkill);
        }
        else if (rating > 0 && string.IsNullOrWhiteSpace(guidance) && request.SaveAsLocalSkill)
        {
            guidance = AiChatService.TryExtractGuidanceFromMessageMetadata(
                null,
                request.AssistantResponse,
                allowStaticQaFallback: true);
        }

        var status = AiFeedbackStatus.Pending;
        long? approvedBy = null;
        DateTime? approvedAt = null;
        var responseMessage = "Feedback saved for review.";

        if (request.SaveAsLocalSkill && rating > 0 && !string.IsNullOrWhiteSpace(guidance))
        {
            var perms = await _permChecker.GetLivePermissionsAsync(
                tenantId, userId, isSystemUser, jwtRoles ?? Array.Empty<string>(), ct);
            if (perms != null && (perms.HasPermission("ai_usage", "Edit") || perms.HasPermission("settings", "Edit")))
            {
                status = AiFeedbackStatus.Approved;
                approvedBy = userId;
                approvedAt = DateTime.UtcNow;
                responseMessage = "Confirmed & saved to Local AI (0 external tokens on future matches).";
            }
            else
            {
                responseMessage = "Saved as pending for administrator approval before local AI activation.";
            }
        }

        var saved = await _aiRepo.AddFeedbackAsync(new AiFeedback
        {
            TenantId = tenantId,
            UserId = userId,
            ConversationId = request.ConversationId,
            MessageId = request.MessageId,
            Rating = rating,
            UserPrompt = request.UserPrompt.Trim(),
            AssistantResponse = request.AssistantResponse.Trim(),
            CorrectedGuidance = guidance,
            ApprovalStatus = status,
            ApprovedBy = approvedBy,
            ApprovedAt = approvedAt,
            CreatedAt = DateTime.UtcNow
        }, ct);

        return ServiceResult<AiFeedbackDto>.Created(Map(saved), responseMessage);
    }

    public async Task<ServiceResult<AiFeedbackDto>> CreateTrainingExampleAsync(
        long tenantId,
        long actorUserId,
        bool isSystemUser,
        IReadOnlyList<string> jwtRoles,
        AiTrainingExampleCreateDto request,
        CancellationToken ct = default)
    {
        var perms = await _permChecker.GetLivePermissionsAsync(tenantId, actorUserId, isSystemUser, jwtRoles, ct);
        if (perms == null || (!perms.HasPermission("ai_usage", "Edit") && !perms.HasPermission("settings", "Edit")))
        {
            return ServiceResult<AiFeedbackDto>.Forbidden("You do not have permission to add AI training rules.");
        }

        var prompt = request.PromptExample.Trim();
        var rule = request.GuidanceRule.Trim();
        var saved = await _aiRepo.AddFeedbackAsync(new AiFeedback
        {
            TenantId = tenantId,
            UserId = actorUserId,
            Rating = 1,
            UserPrompt = prompt,
            AssistantResponse = "Admin-trained company entry rule",
            CorrectedGuidance = rule,
            ApprovalStatus = AiFeedbackStatus.Approved,
            ApprovedBy = actorUserId,
            ApprovedAt = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow
        }, ct);

        return ServiceResult<AiFeedbackDto>.Created(Map(saved), "AI training rule saved and activated for future chats.");
    }

    public async Task<ServiceResult<AiFeedbackDto>> ReviewFeedbackAsync(
        long tenantId,
        long actorUserId,
        bool isSystemUser,
        IReadOnlyList<string> jwtRoles,
        long feedbackId,
        bool approve,
        CancellationToken ct = default)
    {
        var perms = await _permChecker.GetLivePermissionsAsync(tenantId, actorUserId, isSystemUser, jwtRoles, ct);
        if (perms == null || (!perms.HasPermission("ai_usage", "Edit") && !perms.HasPermission("settings", "Edit")))
        {
            return ServiceResult<AiFeedbackDto>.Forbidden("You do not have permission to approve or reject AI feedback.");
        }

        var existing = await _aiRepo.GetFeedbackByIdAsync(tenantId, feedbackId, ct);
        if (existing == null)
            return ServiceResult<AiFeedbackDto>.NotFound("Feedback entry not found.");

        if (approve && existing.Rating > 0 && string.IsNullOrWhiteSpace(existing.CorrectedGuidance))
        {
            AiMessage? msg = existing.MessageId.HasValue && existing.MessageId.Value > 0
                ? await _aiRepo.GetMessageByIdAsync(tenantId, existing.UserId, existing.MessageId.Value, ct)
                : null;
            existing.CorrectedGuidance = AiChatService.TryExtractGuidanceFromMessageMetadata(
                msg?.MetadataJson,
                msg?.Content ?? existing.AssistantResponse,
                allowStaticQaFallback: true);
        }

        existing.ApprovalStatus = approve ? AiFeedbackStatus.Approved : AiFeedbackStatus.Rejected;
        existing.ApprovedBy = actorUserId;
        existing.ApprovedAt = DateTime.UtcNow;
        await _aiRepo.UpdateFeedbackAsync(existing, ct);

        return ServiceResult<AiFeedbackDto>.Ok(Map(existing), approve ? "Feedback approved for local AI reuse." : "Feedback rejected.");
    }

    public async Task<ServiceResult<IReadOnlyList<AiFeedbackDto>>> ListFeedbackAsync(long tenantId, CancellationToken ct = default)
    {
        var list = await _aiRepo.ListFeedbackAsync(tenantId, 50, ct);
        return ServiceResult<IReadOnlyList<AiFeedbackDto>>.Ok(list);
    }

    public async Task<ServiceResult<AiUsageReportDto>> GetUsageReportAsync(long tenantId, int days, CancellationToken ct = default)
    {
        var safeDays = Math.Clamp(days, 1, 365);
        var report = await _aiRepo.GetUsageReportAsync(tenantId, safeDays, ct);
        return ServiceResult<AiUsageReportDto>.Ok(report);
    }

    public async Task<ServiceResult<IReadOnlyList<AiAuditLogDto>>> GetAuditLogsAsync(long tenantId, CancellationToken ct = default)
    {
        var logs = await _aiRepo.GetAuditLogsAsync(tenantId, 60, ct);
        return ServiceResult<IReadOnlyList<AiAuditLogDto>>.Ok(logs);
    }

    private static AiFeedbackDto Map(AiFeedback f) => new()
    {
        FeedbackId = f.FeedbackId,
        UserId = f.UserId,
        ConversationId = f.ConversationId,
        MessageId = f.MessageId,
        Rating = f.Rating,
        UserPrompt = f.UserPrompt,
        AssistantResponse = f.AssistantResponse,
        CorrectedGuidance = f.CorrectedGuidance,
        ApprovalStatus = f.ApprovalStatus,
        ApprovedBy = f.ApprovedBy,
        ApprovedAt = f.ApprovedAt,
        CreatedAt = f.CreatedAt
    };
}
