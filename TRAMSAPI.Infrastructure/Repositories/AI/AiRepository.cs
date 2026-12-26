using Microsoft.EntityFrameworkCore;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;
using TRAMSAPI.Infrastructure.Persistence;

namespace TRAMSAPI.Infrastructure.Repositories;

public partial class AiRepository : IAiRepository
{
    private readonly ApplicationDbContext _context;

    public AiRepository(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<string> GetCompanyNameAsync(long tenantId, CancellationToken ct = default)
    {
        if (tenantId == 0)
            return "All Organizations";

        return await _context.TenantMasters
            .AsNoTracking()
            .Where(t => t.TenantId == tenantId)
            .Select(t => t.BusinessName)
            .FirstOrDefaultAsync(ct) ?? $"Tenant #{tenantId}";
    }

    public async Task<IReadOnlyList<(long TenantId, string BusinessName)>> GetActiveTenantListAsync(CancellationToken ct = default)
    {
        var list = await _context.TenantMasters
            .AsNoTracking()
            .Where(t => t.IsActive && !t.IsDelete)
            .OrderBy(t => t.TenantId)
            .Take(50)
            .Select(t => new { t.TenantId, t.BusinessName })
            .ToListAsync(ct);

        return list.Select(t => (t.TenantId, t.BusinessName)).ToList();
    }

    public async Task<(string UserName, bool IsSystemUser, IReadOnlyList<(long RoleId, string RoleName)> Roles)?> GetActiveUserIdentityAsync(
        long tenantId,
        long userId,
        CancellationToken ct = default)
    {
        var user = await _context.Users
            .AsNoTracking()
            .Where(u => u.UserId == userId &&
                        u.IsActive &&
                        !u.IsDelete &&
                        u.Tenant != null &&
                        u.Tenant.IsActive &&
                        !u.Tenant.IsDelete)
            .Select(u => new
            {
                u.TenantId,
                u.Name,
                u.IsSystemUser,
                Roles = u.UserRoleMappings
                    .Where(m => m.IsActive && !m.IsDelete && m.Role != null && m.Role.IsActive && !m.Role.IsDelete)
                    .Select(m => new { m.RoleId, RoleName = m.Role!.RoleName })
                    .ToList()
            })
            .FirstOrDefaultAsync(ct);

        if (user == null) return null;

        if (user.TenantId != tenantId)
        {
            var isDeveloper = user.IsSystemUser ||
                              user.Roles.Any(r => string.Equals(r.RoleName, "Developer", StringComparison.OrdinalIgnoreCase));
            if (!isDeveloper)
                return null;

            if (tenantId > 0)
            {
                var targetExists = await _context.TenantMasters
                    .AsNoTracking()
                    .AnyAsync(t => t.TenantId == tenantId && t.IsActive && !t.IsDelete, ct);
                if (!targetExists)
                    return null;
            }
        }

        return (user.Name, user.IsSystemUser, user.Roles.Select(r => (r.RoleId, r.RoleName)).ToList());
    }

    public async Task<AiConversation> CreateConversationAsync(AiConversation entity, CancellationToken ct = default)
    {
        await _context.AiConversations.AddAsync(entity, ct);
        await _context.SaveChangesAsync(ct);
        return entity;
    }

    public Task<AiConversation?> GetConversationAsync(long tenantId, long userId, long conversationId, CancellationToken ct = default) =>
        _context.AiConversations
            .FirstOrDefaultAsync(c => c.ConversationId == conversationId && c.TenantId == tenantId && c.UserId == userId, ct);

    public async Task<IReadOnlyList<AiConversation>> ListConversationsAsync(long tenantId, long userId, int take = 30, CancellationToken ct = default) =>
        await _context.AiConversations
            .AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.UserId == userId)
            .OrderByDescending(c => c.UpdatedAt)
            .Take(take)
            .ToListAsync(ct);

    public async Task UpdateConversationAsync(AiConversation entity, CancellationToken ct = default)
    {
        _context.AiConversations.Update(entity);
        await _context.SaveChangesAsync(ct);
    }

    public async Task<bool> DeleteConversationAsync(long tenantId, long userId, long conversationId, CancellationToken ct = default)
    {
        var conv = await _context.AiConversations
            .FirstOrDefaultAsync(c => c.ConversationId == conversationId && c.TenantId == tenantId && c.UserId == userId, ct);
        if (conv == null) return false;
        conv.IsDelete = true;
        conv.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(ct);
        return true;
    }

    public async Task<AiMessage> AddMessageAsync(AiMessage entity, CancellationToken ct = default)
    {
        await _context.AiMessages.AddAsync(entity, ct);
        await _context.SaveChangesAsync(ct);
        return entity;
    }

    public async Task<IReadOnlyList<AiMessage>> GetRecentMessagesAsync(long tenantId, long userId, long conversationId, int limit = 20, CancellationToken ct = default)
    {
        var list = await _context.AiMessages
            .AsNoTracking()
            .Where(m => m.ConversationId == conversationId && m.TenantId == tenantId && m.UserId == userId)
            .OrderByDescending(m => m.CreatedAt)
            .Take(limit)
            .ToListAsync(ct);

        list.Reverse();
        return list;
    }

    public async Task AddUsageLogAsync(AiUsageLog entity, CancellationToken ct = default)
    {
        await _context.AiUsageLogs.AddAsync(entity, ct);
        await _context.SaveChangesAsync(ct);
    }

    public async Task<AiUsageReportDto> GetUsageReportAsync(long tenantId, int days = 30, CancellationToken ct = default)
    {
        var cutoff = DateTime.UtcNow.AddDays(-days);
        var rows = await _context.AiUsageLogs
            .AsNoTracking()
            .Where(u => (tenantId == 0 || u.TenantId == tenantId) && u.CreatedAt >= cutoff)
            .GroupBy(u => new { u.ProviderKey, u.ModelName, u.Purpose })
            .Select(g => new AiUsageBreakdownRowDto
            {
                ProviderKey = g.Key.ProviderKey,
                ModelName = g.Key.ModelName,
                Purpose = g.Key.Purpose.ToString(),
                RequestCount = g.Count(),
                PromptTokens = g.Sum(x => (long)x.PromptTokens),
                CompletionTokens = g.Sum(x => (long)x.CompletionTokens),
                TotalTokens = g.Sum(x => (long)x.TotalTokens),
                TotalEstimatedCostUsd = g.Sum(x => x.EstimatedCostUsd),
                AvgLatencyMs = g.Average(x => (double)x.LatencyMs)
            })
            .OrderByDescending(r => r.TotalTokens)
            .ToListAsync(ct);

        return new AiUsageReportDto
        {
            TotalRequests = rows.Sum(r => r.RequestCount),
            TotalTokens = rows.Sum(r => r.TotalTokens),
            TotalEstimatedCostUsd = rows.Sum(r => r.TotalEstimatedCostUsd),
            Breakdown = rows
        };
    }

    public async Task<AiAuditLog> AddAuditLogAsync(AiAuditLog entity, CancellationToken ct = default)
    {
        await _context.AiAuditLogs.AddAsync(entity, ct);
        await _context.SaveChangesAsync(ct);
        return entity;
    }

    public async Task<IReadOnlyList<AiAuditLogDto>> GetAuditLogsAsync(long tenantId, int take = 50, CancellationToken ct = default) =>
        await _context.AiAuditLogs
            .AsNoTracking()
            .Where(a => tenantId == 0 || a.TenantId == tenantId)
            .OrderByDescending(a => a.CreatedAt)
            .Take(take)
            .Select(a => new AiAuditLogDto
            {
                AiAuditLogId = a.AiAuditLogId,
                UserId = a.UserId,
                ConversationId = a.ConversationId,
                ProposalId = a.ProposalId,
                EventType = a.EventType,
                ToolName = a.ToolName,
                MenuKey = a.MenuKey,
                RequiredAction = a.RequiredAction,
                TargetEntityType = a.TargetEntityType,
                TargetEntityId = a.TargetEntityId,
                Outcome = a.Outcome,
                Detail = a.Detail,
                CreatedAt = a.CreatedAt
            })
            .ToListAsync(ct);

    public async Task<AiMediaAsset> AddMediaAssetAsync(AiMediaAsset entity, CancellationToken ct = default)
    {
        await _context.AiMediaAssets.AddAsync(entity, ct);
        await _context.SaveChangesAsync(ct);
        return entity;
    }

    public Task<AiMediaAsset?> GetMediaAssetAsync(long tenantId, long userId, long mediaAssetId, CancellationToken ct = default) =>
        _context.AiMediaAssets
            .AsNoTracking()
            .FirstOrDefaultAsync(m => m.MediaAssetId == mediaAssetId && m.TenantId == tenantId && m.UserId == userId, ct);

    public async Task UpdateMediaAssetExtractionAsync(long mediaAssetId, string extractionJson, bool injectionDetected, CancellationToken ct = default)
    {
        var media = await _context.AiMediaAssets.FirstOrDefaultAsync(m => m.MediaAssetId == mediaAssetId, ct);
        if (media == null) return;
        media.ExtractionJson = extractionJson.Length > 2000 ? extractionJson[..2000] : extractionJson;
        media.InjectionDetected = injectionDetected;
        await _context.SaveChangesAsync(ct);
    }

    public Task<AiMessage?> GetMessageByIdAsync(long tenantId, long userId, long messageId, CancellationToken ct = default) =>
        _context.AiMessages
            .AsNoTracking()
            .FirstOrDefaultAsync(m => m.MessageId == messageId && m.TenantId == tenantId && m.UserId == userId, ct);

    public async Task<AiFeedback> AddFeedbackAsync(AiFeedback entity, CancellationToken ct = default)
    {
        await _context.AiFeedbacks.AddAsync(entity, ct);
        await _context.SaveChangesAsync(ct);
        return entity;
    }

    public Task<AiFeedback?> GetFeedbackByIdAsync(long tenantId, long feedbackId, CancellationToken ct = default) =>
        _context.AiFeedbacks.FirstOrDefaultAsync(f => f.FeedbackId == feedbackId && f.TenantId == tenantId, ct);

    public async Task UpdateFeedbackAsync(AiFeedback entity, CancellationToken ct = default)
    {
        _context.AiFeedbacks.Update(entity);
        await _context.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<AiFeedbackDto>> ListFeedbackAsync(long tenantId, int take = 50, CancellationToken ct = default) =>
        await _context.AiFeedbacks
            .AsNoTracking()
            .Where(f => tenantId == 0 || f.TenantId == tenantId)
            .OrderByDescending(f => f.CreatedAt)
            .Take(take)
            .Select(f => new AiFeedbackDto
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
            })
            .ToListAsync(ct);

    public async Task<IReadOnlyList<AiEngineFeedbackHintDto>> GetApprovedFeedbackHintsAsync(long tenantId, int take = 10, CancellationToken ct = default) =>
        await _context.AiFeedbacks
            .AsNoTracking()
            .Where(f => f.TenantId == tenantId && f.ApprovalStatus == AiFeedbackStatus.Approved && f.CorrectedGuidance != null)
            .OrderByDescending(f => f.ApprovedAt ?? f.CreatedAt)
            .Take(take)
            .Select(f => new AiEngineFeedbackHintDto
            {
                PromptExample = f.UserPrompt,
                CorrectedGuidance = f.CorrectedGuidance!
            })
            .ToListAsync(ct);
}
