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
    private IQueryable<Job> BuildFilteredJobsQuery(long tenantId, JobFilterDto filter)
    {
        var query = _context.Jobs
            .AsNoTracking()
            .Where(j => j.TenantId == tenantId);

        if (filter.VehicleId.HasValue)
            query = query.Where(j => j.VehicleLogs.Any(l => l.VehicleId == filter.VehicleId.Value));

        if (filter.ImplementAssetId.HasValue)
            query = query.Where(j => j.VehicleLogs.Any(l => l.ImplementAssetId == filter.ImplementAssetId.Value));

        if (filter.DriverId.HasValue)
            query = query.Where(j => j.VehicleLogs.Any(l => l.CrewAssignments.Any(c => c.UserId == filter.DriverId.Value)));

        if (filter.CustomerId.HasValue)
            query = query.Where(j => j.CustomerId == filter.CustomerId.Value);

        if (filter.JobStatus.HasValue)
            query = query.Where(j => j.JobStatus == filter.JobStatus.Value);

        if (filter.FromDate.HasValue)
        {
            var fromDate = DateOnly.FromDateTime(filter.FromDate.Value);
            query = query.Where(j => j.JobStartDate >= fromDate);
        }

        if (filter.ToDate.HasValue)
        {
            var toDate = DateOnly.FromDateTime(filter.ToDate.Value);
            query = query.Where(j => j.JobStartDate <= toDate);
        }

        if (filter.NormalizedSearch is { } s)
        {
            query = query.Where(j =>
                j.JobKey.ToLower().Contains(s) ||
                (j.WorkLocation != null && j.WorkLocation.ToLower().Contains(s)) ||
                (j.Notes != null && j.Notes.ToLower().Contains(s)) ||
                j.VehicleLogs.Any(l =>
                    (l.Vehicle != null && l.Vehicle.VehicleNumber.ToLower().Contains(s)) ||
                    (l.ImplementAsset != null && (l.ImplementAsset.ImplementCode.ToLower().Contains(s) ||
                                                  (l.ImplementAsset.Name != null && l.ImplementAsset.Name.ToLower().Contains(s)))) ||
                    l.CrewAssignments.Any(c => c.User != null && c.User.Name.ToLower().Contains(s))) ||
                _context.Users.Any(u =>
                    u.TenantId == tenantId &&
                    u.UserId == j.CustomerId &&
                    u.Name.ToLower().Contains(s)));
        }

        return query;
    }

    public async Task<(IReadOnlyList<JobDto> Items, int TotalCount)> GetPagedJobDtosAsync(
        long tenantId,
        JobFilterDto filter,
        CancellationToken ct = default)
    {
        var query = BuildFilteredJobsQuery(tenantId, filter);

        var pagedHeadersQuery = query
            .OrderByDescending(j => j.JobStartDate)
            .ThenByDescending(j => j.JobId)
            .Skip((filter.NormalizedPageNumber - 1) * filter.NormalizedPageSize)
            .Take(filter.NormalizedPageSize)
            .Select(j => new JobHeaderProjection
            {
                JobId = j.JobId,
                TenantId = j.TenantId,
                JobKey = j.JobKey,
                CustomerId = j.CustomerId,
                CustomerName = _context.Users
                    .Where(u => u.TenantId == tenantId && u.UserId == j.CustomerId)
                    .Select(u => u.Name)
                    .FirstOrDefault(),
                JobStartDate = j.JobStartDate,
                JobEndDate = j.JobEndDate,
                WorkLocation = j.WorkLocation,
                JobStatus = j.JobStatus,
                SubtotalAmount = j.SubtotalAmount,
                AdditionalAmount = j.AdditionalAmount,
                TotalAmount = j.TotalAmount,
                PaidAmount = j.JobPayments.Sum(p => (decimal?)p.CollectedAmount) ?? 0m,
                DiscountAmount = j.JobPayments.Sum(p => p.Discount ?? 0m),
                Notes = j.Notes,
                CreatedAt = j.CreatedAt,
                UpdatedAt = j.UpdatedAt
            });

        var (headers, total) = await PagedQueryHelper.ExecutePagedAsync(query, pagedHeadersQuery, filter.NormalizedPageNumber, ct);
        if (headers.Count == 0)
            return (Array.Empty<JobDto>(), total);

        var jobIds = headers.Select(h => h.JobId).ToList();
        var logsByJob = await LoadVehicleLogDtosByJobIdsAsync(tenantId, jobIds, ct);

        var dtos = headers.Select(h => BuildJobDto(h, logsByJob.GetValueOrDefault(h.JobId) ?? Array.Empty<JobVehicleLogDto>())).ToList();
        return (dtos, total);
    }

    public async Task<JobDto?> GetJobDtoByIdAsync(long tenantId, long id, CancellationToken ct = default)
    {
        var header = await _context.Jobs
            .AsNoTracking()
            .Where(j => j.TenantId == tenantId && j.JobId == id)
            .Select(j => new JobHeaderProjection
            {
                JobId = j.JobId,
                TenantId = j.TenantId,
                JobKey = j.JobKey,
                CustomerId = j.CustomerId,
                CustomerName = _context.Users
                    .Where(u => u.TenantId == tenantId && u.UserId == j.CustomerId)
                    .Select(u => u.Name)
                    .FirstOrDefault(),
                JobStartDate = j.JobStartDate,
                JobEndDate = j.JobEndDate,
                WorkLocation = j.WorkLocation,
                JobStatus = j.JobStatus,
                SubtotalAmount = j.SubtotalAmount,
                AdditionalAmount = j.AdditionalAmount,
                TotalAmount = j.TotalAmount,
                PaidAmount = j.JobPayments.Sum(p => (decimal?)p.CollectedAmount) ?? 0m,
                DiscountAmount = j.JobPayments.Sum(p => p.Discount ?? 0m),
                Notes = j.Notes,
                CreatedAt = j.CreatedAt,
                UpdatedAt = j.UpdatedAt
            })
            .FirstOrDefaultAsync(ct);

        if (header == null)
            return null;

        var logsByJob = await LoadVehicleLogDtosByJobIdsAsync(tenantId, [id], ct);
        return BuildJobDto(header, logsByJob.GetValueOrDefault(id) ?? Array.Empty<JobVehicleLogDto>());
    }

    public Task<Job?> GetJobByIdAsync(long tenantId, long id, bool asNoTracking = false, CancellationToken ct = default)
    {
        var query = _context.Jobs.AsQueryable();
        if (asNoTracking)
            query = query.AsNoTracking();

        return query
            .Include(j => j.VehicleLogs)
                .ThenInclude(l => l.BillingItems)
            .Include(j => j.VehicleLogs)
                .ThenInclude(l => l.CrewAssignments)
            .Include(j => j.VehicleLogs)
                .ThenInclude(l => l.AdditionalJobs)
            .Include(j => j.AdditionalJobs)
            .FirstOrDefaultAsync(j => j.TenantId == tenantId && j.JobId == id, ct);
    }

    public Task<Job?> GetJobByKeyAsync(long tenantId, string jobKey, CancellationToken ct = default)
    {
        var norm = jobKey.Trim().ToUpperInvariant();
        return _context.Jobs
            .AsNoTracking()
            .FirstOrDefaultAsync(j => j.TenantId == tenantId && j.JobKey.ToUpper() == norm, ct);
    }

    public Task<bool> JobExistsAsync(long tenantId, long jobId, CancellationToken ct = default) =>
        _context.Jobs.AnyAsync(j => j.TenantId == tenantId && j.JobId == jobId, ct);

    public Task<bool> JobVehicleLogBelongsToJobAsync(long tenantId, long jobId, long jobVehicleLogId, CancellationToken ct = default) =>
        _context.JobVehicleLogs.AnyAsync(l => l.TenantId == tenantId && l.JobId == jobId && l.JobVehicleLogId == jobVehicleLogId, ct);

    public async Task<HashSet<long>> GetActiveAdditionalLogIdsAsync(long tenantId, long jobId, CancellationToken ct = default)
    {
        var ids = await _context.AdditionalJobs
            .AsNoTracking()
            .Where(a => a.TenantId == tenantId && a.JobId == jobId && a.JobVehicleLogId.HasValue)
            .Select(a => a.JobVehicleLogId!.Value)
            .Distinct()
            .ToListAsync(ct);

        return ids.ToHashSet();
    }

    public async Task<(decimal Collected, decimal Discount, int ActiveCount)> GetActiveJobPaymentTotalsAsync(
        long tenantId,
        long jobId,
        long? excludePaymentId = null,
        CancellationToken ct = default)
    {
        var query = _context.JobPayments
            .AsNoTracking()
            .Where(p => p.TenantId == tenantId && p.JobId == jobId);

        if (excludePaymentId.HasValue)
            query = query.Where(p => p.JobPaymentId != excludePaymentId.Value);

        var rows = await query
            .Select(p => new { p.CollectedAmount, Discount = p.Discount ?? 0m })
            .ToListAsync(ct);

        return (rows.Sum(r => r.CollectedAmount), rows.Sum(r => r.Discount), rows.Count);
    }

    public Task<bool> HasActiveAmountTallyForJobAsync(long tenantId, long jobId, CancellationToken ct = default) =>
        _context.AmountTallies.AnyAsync(t =>
            t.TenantId == tenantId &&
            t.JobCrewId.HasValue &&
            t.JobCrewAssignment != null &&
            t.JobCrewAssignment.JobVehicleLog != null &&
            t.JobCrewAssignment.JobVehicleLog.JobId == jobId, ct);

    public Task<RateCard?> GetJobVehicleLogRateCardAsync(long tenantId, long jobId, long jobVehicleLogId, CancellationToken ct = default) =>
        _context.JobVehicleLogs
            .AsNoTracking()
            .Where(l => l.TenantId == tenantId && l.JobId == jobId && l.JobVehicleLogId == jobVehicleLogId && l.RateCard != null)
            .Select(l => l.RateCard!)
            .FirstOrDefaultAsync(ct);

}
