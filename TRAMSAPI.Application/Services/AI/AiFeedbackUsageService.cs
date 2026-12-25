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
        CancellationToken ct = default)
    {
        var saved = await _aiRepo.AddFeedbackAsync(new AiFeedback
        {
            TenantId = tenantId,
            UserId = userId,
            ConversationId = request.ConversationId,
            MessageId = request.MessageId,
            Rating = request.Rating >= 0 ? 1 : -1,
            UserPrompt = request.UserPrompt.Trim(),
            AssistantResponse = request.AssistantResponse.Trim(),
            CorrectedGuidance = string.IsNullOrWhiteSpace(request.CorrectedGuidance) ? null : request.CorrectedGuidance.Trim(),
            ApprovalStatus = AiFeedbackStatus.Pending,
            CreatedAt = DateTime.UtcNow
        }, ct);

        return ServiceResult<AiFeedbackDto>.Created(Map(saved), "Feedback saved for review.");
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

        existing.ApprovalStatus = approve ? AiFeedbackStatus.Approved : AiFeedbackStatus.Rejected;
        existing.ApprovedBy = actorUserId;
        existing.ApprovedAt = DateTime.UtcNow;
        await _aiRepo.UpdateFeedbackAsync(existing, ct);

        return ServiceResult<AiFeedbackDto>.Ok(Map(existing), approve ? "Feedback approved for retrieval." : "Feedback rejected.");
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
