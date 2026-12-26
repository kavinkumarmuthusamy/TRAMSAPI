using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Infrastructure.Repositories;

public partial class AiRepository
{
    public async Task<AiActionProposal> AddProposalAsync(AiActionProposal entity, CancellationToken ct = default)
    {
        await _context.AiActionProposals.AddAsync(entity, ct);
        await _context.SaveChangesAsync(ct);
        return entity;
    }

    public Task<AiActionProposal?> GetProposalAsync(long tenantId, long userId, long proposalId, CancellationToken ct = default) =>
        _context.AiActionProposals
            .FirstOrDefaultAsync(p => p.ProposalId == proposalId && p.TenantId == tenantId && p.UserId == userId, ct);

    public async Task<bool> TryClaimProposalForExecutionAsync(long proposalId, long tenantId, long userId, CancellationToken ct = default)
    {
        if (_context.Database.IsRelational())
        {
            var rows = await _context.AiActionProposals
                .Where(p => p.ProposalId == proposalId &&
                            p.TenantId == tenantId &&
                            p.UserId == userId &&
                            p.Status == AiProposalStatus.Pending)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(p => p.Status, AiProposalStatus.Executing),
                    ct);
            return rows == 1;
        }

        // Fallback for non-relational providers (e.g., EF Core InMemory unit tests)
        var proposal = await _context.AiActionProposals
            .FirstOrDefaultAsync(p => p.ProposalId == proposalId && p.TenantId == tenantId && p.UserId == userId, ct);
        if (proposal == null || proposal.Status != AiProposalStatus.Pending)
            return false;

        proposal.Status = AiProposalStatus.Executing;
        await _context.SaveChangesAsync(ct);
        return true;
    }

    public async Task UpdateProposalOutcomeAsync(long proposalId, AiProposalStatus status, DateTime? executedAt, string? errorMessage, CancellationToken ct = default)
    {
        var proposal = await _context.AiActionProposals.FirstOrDefaultAsync(p => p.ProposalId == proposalId, ct);
        if (proposal == null) return;

        proposal.Status = status;
        proposal.ExecutedAt = executedAt;
        proposal.ErrorMessage = errorMessage != null && errorMessage.Length > 500 ? errorMessage[..500] : errorMessage;
        await _context.SaveChangesAsync(ct);
    }

    public async Task UpdateProposalPreviewMetadataAsync(long proposalId, string previewJson, CancellationToken ct = default)
    {
        var proposal = await _context.AiActionProposals.FirstOrDefaultAsync(p => p.ProposalId == proposalId, ct);
        if (proposal == null) return;

        proposal.PreviewJson = previewJson;
        await _context.SaveChangesAsync(ct);
    }

    public async Task<string?> ComputeTargetEntityVersionAsync(
        long tenantId,
        string targetEntityType,
        long? targetEntityId,
        CancellationToken ct = default)
    {
        if (!targetEntityId.HasValue || targetEntityId.Value <= 0)
            return null;

        var id = targetEntityId.Value;
        string? rawFingerprint = null;

        switch (targetEntityType.Trim().ToLowerInvariant())
        {
            case "expense":
            {
                var exp = await _context.Expenses
                    .AsNoTracking()
                    .Where(e => e.ExpenseId == id && e.TenantId == tenantId)
                    .Select(e => new
                    {
                        e.ExpenseId,
                        e.ExpenseCategoryId,
                        e.VehicleId,
                        e.ImplementAssetId,
                        e.ExpenseDate,
                        e.Title,
                        e.Amount,
                        e.PaymentMode,
                        e.VendorName,
                        e.BillNumber,
                        e.Description,
                        e.IsDelete
                    })
                    .FirstOrDefaultAsync(ct);
                if (exp != null && !exp.IsDelete)
                {
                    rawFingerprint = string.Join("|",
                        exp.ExpenseId, exp.ExpenseCategoryId, exp.VehicleId, exp.ImplementAssetId,
                        exp.ExpenseDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        exp.Title, exp.Amount.ToString("0.00", CultureInfo.InvariantCulture),
                        exp.PaymentMode, exp.VendorName, exp.BillNumber, exp.Description);
                }
                break;
            }

            case "vehicle":
            {
                var v = await _context.Vehicles
                    .AsNoTracking()
                    .Where(x => x.VehicleId == id && x.TenantId == tenantId)
                    .Select(x => new
                    {
                        x.VehicleId,
                        x.VehicleNumber,
                        x.CurrentKilometers,
                        x.VehicleStatus,
                        x.UpdatedAt,
                        x.IsDelete
                    })
                    .FirstOrDefaultAsync(ct);
                if (v != null && !v.IsDelete)
                {
                    rawFingerprint = string.Join("|",
                        v.VehicleId, v.VehicleNumber,
                        v.CurrentKilometers?.ToString("0.00", CultureInfo.InvariantCulture),
                        (int)v.VehicleStatus, v.UpdatedAt?.Ticks);
                }
                break;
            }

            case "job":
            {
                var j = await _context.Jobs
                    .AsNoTracking()
                    .Where(x => x.JobId == id && x.TenantId == tenantId)
                    .Select(x => new
                    {
                        x.JobId,
                        x.JobStatus,
                        x.TotalAmount,
                        x.UpdatedAt,
                        x.IsDelete
                    })
                    .FirstOrDefaultAsync(ct);
                if (j != null && !j.IsDelete)
                {
                    rawFingerprint = string.Join("|",
                        j.JobId, (int)j.JobStatus,
                        j.TotalAmount.ToString("0.00", CultureInfo.InvariantCulture),
                        j.UpdatedAt?.Ticks);
                }
                break;
            }
        }

        if (rawFingerprint == null) return null;
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawFingerprint))).ToLowerInvariant();
    }

    public async Task<int> PurgeExpiredAiDataAsync(DateTime nowUtc, int retentionDays, CancellationToken ct = default)
    {
        var count = 0;
        var expiredProposals = await _context.AiActionProposals
            .Where(p => p.Status == AiProposalStatus.Pending && p.ExpiresAt <= nowUtc)
            .ToListAsync(ct);

        foreach (var prop in expiredProposals)
        {
            prop.Status = AiProposalStatus.Expired;
            prop.ErrorMessage = "Expired by retention policy.";
            count++;
        }

        var cutoff = nowUtc.AddDays(-Math.Max(7, retentionDays));
        var oldMedia = await _context.AiMediaAssets
            .Where(m => m.ExpiresAt <= nowUtc || m.CreatedAt < cutoff)
            .ToListAsync(ct);

        foreach (var media in oldMedia)
        {
            media.IsDelete = true;
            count++;
        }

        var oldConvs = await _context.AiConversations
            .Where(c => c.UpdatedAt < cutoff)
            .ToListAsync(ct);

        foreach (var conv in oldConvs)
        {
            conv.IsDelete = true;
            count++;
        }

        if (count > 0)
            await _context.SaveChangesAsync(ct);

        return count;
    }
}
