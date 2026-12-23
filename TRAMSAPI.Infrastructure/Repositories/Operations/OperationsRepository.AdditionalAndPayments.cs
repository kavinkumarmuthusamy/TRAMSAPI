using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;
using TRAMSAPI.Infrastructure.Persistence;

namespace TRAMSAPI.Infrastructure.Repositories;

public partial class OperationsRepository
{
    // ── AdditionalJobs ────────────────────────────────────────────────────────
    public async Task<(IReadOnlyList<AdditionalJob> Items, int TotalCount)> GetPagedAdditionalJobsAsync(
        long tenantId,
        long? jobId,
        PaginationFilterDto filter,
        CancellationToken ct = default)
    {
        var query = _context.AdditionalJobs
            .AsNoTracking()
            .Where(a => a.TenantId == tenantId &&
                        a.Job != null &&
                        !a.Job.IsDelete &&
                        a.Job.JobStatus != JobStatusType.Cancelled &&
                        (!a.JobVehicleLogId.HasValue || (a.JobVehicleLog != null && !a.JobVehicleLog.IsDelete)));

        if (jobId.HasValue)
            query = query.Where(a => a.JobId == jobId.Value);

        if (filter.NormalizedSearch is { } s)
        {
            query = query.Where(a =>
                (a.Reason != null && a.Reason.ToLower().Contains(s)) ||
                (a.Job != null && a.Job.JobKey.ToLower().Contains(s)));
        }

        var pagedQuery = query
            .OrderByDescending(a => a.WaitingStartTime)
            .Skip((filter.NormalizedPageNumber - 1) * filter.NormalizedPageSize)
            .Take(filter.NormalizedPageSize)
            .Select(a => new AdditionalJob
            {
                WaitingId = a.WaitingId,
                TenantId = a.TenantId,
                JobId = a.JobId,
                JobVehicleLogId = a.JobVehicleLogId,
                WaitingStartTime = a.WaitingStartTime,
                WaitingEndTime = a.WaitingEndTime,
                Amount = a.Amount,
                Reason = a.Reason,
                CreatedAt = a.CreatedAt,
                Job = a.Job == null ? null : new Job { JobId = a.Job.JobId, JobKey = a.Job.JobKey },
                JobVehicleLog = a.JobVehicleLog == null ? null : new JobVehicleLog
                {
                    JobVehicleLogId = a.JobVehicleLog.JobVehicleLogId,
                    WorkDate = a.JobVehicleLog.WorkDate,
                    Vehicle = a.JobVehicleLog.Vehicle == null ? null : new Vehicle { VehicleNumber = a.JobVehicleLog.Vehicle.VehicleNumber }
                }
            });

        return await PagedQueryHelper.ExecutePagedAsync(query, pagedQuery, filter.NormalizedPageNumber, ct);
    }

    public Task<AdditionalJob?> GetAdditionalJobByIdAsync(long tenantId, long id, CancellationToken ct = default) =>
        _context.AdditionalJobs
            .Include(a => a.Job)
            .Include(a => a.JobVehicleLog)
                .ThenInclude(l => l!.Vehicle)
            .FirstOrDefaultAsync(a =>
                a.TenantId == tenantId &&
                a.WaitingId == id &&
                a.Job != null &&
                !a.Job.IsDelete, ct);

    public async Task<AdditionalJob> AddAdditionalJobAsync(AdditionalJob entity, CancellationToken ct = default)
    {
        await _context.AdditionalJobs.AddAsync(entity, ct);
        await _context.SaveChangesAsync(ct);
        return (await GetAdditionalJobByIdAsync(entity.TenantId, entity.WaitingId, ct))!;
    }

    public async Task UpdateAdditionalJobAsync(AdditionalJob entity, CancellationToken ct = default)
    {
        _context.AdditionalJobs.Update(entity);
        await _context.SaveChangesAsync(ct);
    }

    // ── JobPayments ───────────────────────────────────────────────────────────
    public async Task<(IReadOnlyList<JobPayment> Items, int TotalCount)> GetPagedJobPaymentsAsync(
        long tenantId,
        JobPaymentFilterDto filter,
        CancellationToken ct = default)
    {
        var query = _context.JobPayments
            .AsNoTracking()
            .Where(p => p.TenantId == tenantId &&
                        p.Job != null &&
                        !p.Job.IsDelete &&
                        p.Job.JobStatus != JobStatusType.Cancelled);

        if (filter.JobId.HasValue)
            query = query.Where(p => p.JobId == filter.JobId.Value);

        if (filter.CustomerId.HasValue)
            query = query.Where(p => p.Job != null && p.Job.CustomerId == filter.CustomerId.Value);

        if (!string.IsNullOrWhiteSpace(filter.JobKey))
        {
            var jk = filter.JobKey.Trim().ToUpperInvariant();
            query = query.Where(p => p.JobKey.ToUpper() == jk);
        }

        if (filter.SettlementStatus.HasValue)
            query = query.Where(p => p.SettlementStatus == filter.SettlementStatus.Value);

        if (filter.NormalizedSearch is { } s)
        {
            query = query.Where(p =>
                p.JobKey.ToLower().Contains(s) ||
                (p.PaymentType != null && p.PaymentType.ToLower().Contains(s)) ||
                (p.Job != null && _context.Users.Any(u =>
                    u.TenantId == tenantId &&
                    u.UserId == p.Job.CustomerId &&
                    u.Name.ToLower().Contains(s))));
        }

        var pagedQuery = query
            .OrderByDescending(p => p.CreatedAt)
            .ThenByDescending(p => p.JobPaymentId)
            .Skip((filter.NormalizedPageNumber - 1) * filter.NormalizedPageSize)
            .Take(filter.NormalizedPageSize)
            .Select(p => new JobPayment
            {
                JobPaymentId = p.JobPaymentId,
                TenantId = p.TenantId,
                JobId = p.JobId,
                JobKey = p.JobKey,
                CollectedAmount = p.CollectedAmount,
                Discount = p.Discount,
                SettlementStatus = p.SettlementStatus,
                PaymentType = p.PaymentType,
                CreatedAt = p.CreatedAt,
                UpdatedAt = p.UpdatedAt,
                Job = p.Job == null ? null : new Job { JobId = p.Job.JobId, JobKey = p.Job.JobKey, CustomerId = p.Job.CustomerId, TotalAmount = p.Job.TotalAmount }
            });

        return await PagedQueryHelper.ExecutePagedAsync(query, pagedQuery, filter.NormalizedPageNumber, ct);
    }

    public Task<JobPayment?> GetJobPaymentByIdAsync(long tenantId, long id, CancellationToken ct = default) =>
        _context.JobPayments
            .Include(p => p.Job)
            .FirstOrDefaultAsync(p =>
                p.TenantId == tenantId &&
                p.JobPaymentId == id &&
                p.Job != null &&
                !p.Job.IsDelete, ct);

    public async Task<IReadOnlyList<Job>> GetJobsWithPaymentsByIdsAsync(
        long tenantId,
        IReadOnlyCollection<long> jobIds,
        CancellationToken ct = default)
    {
        var ids = jobIds.Distinct().ToList();
        return await _context.Jobs
            .AsNoTracking()
            .Include(j => j.JobPayments)
            .Where(j => j.TenantId == tenantId && ids.Contains(j.JobId))
            .ToListAsync(ct);
    }

    public async Task<JobPayment> AddJobPaymentAsync(JobPayment entity, CancellationToken ct = default)
    {
        await _context.JobPayments.AddAsync(entity, ct);
        await _context.SaveChangesAsync(ct);
        return (await GetJobPaymentByIdAsync(entity.TenantId, entity.JobPaymentId, ct))!;
    }

    public async Task AddJobPaymentsBatchAsync(IReadOnlyList<JobPayment> entities, CancellationToken ct = default)
    {
        if (entities.Count == 0) return;

        await _context.ExecuteInTransactionAsync(async token =>
        {
            await _context.JobPayments.AddRangeAsync(entities, token);
            await _context.SaveChangesAsync(token);
        }, ct);
    }

    public async Task UpdateJobPaymentAsync(JobPayment entity, CancellationToken ct = default)
    {
        _context.JobPayments.Update(entity);
        await _context.SaveChangesAsync(ct);
    }

}
