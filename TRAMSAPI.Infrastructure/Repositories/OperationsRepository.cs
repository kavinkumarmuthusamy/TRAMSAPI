using Microsoft.EntityFrameworkCore;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;
using TRAMSAPI.Infrastructure.Persistence;

namespace TRAMSAPI.Infrastructure.Repositories;

public class OperationsRepository : IOperationsRepository
{
    private readonly ApplicationDbContext _context;

    public OperationsRepository(ApplicationDbContext context)
    {
        _context = context;
    }

    // ── RateCards ─────────────────────────────────────────────────────────────
    public async Task<(IReadOnlyList<RateCard> Items, int TotalCount)> GetPagedRateCardsAsync(
        long tenantId,
        RateCardFilterDto filter,
        CancellationToken ct = default)
    {
        var query = _context.RateCards
            .AsNoTracking()
            .Where(r => r.TenantId == tenantId);

        if (filter.VehicleTypeId.HasValue)
            query = query.Where(r => r.VehicleTypeId == filter.VehicleTypeId.Value);

        if (filter.VehicleId.HasValue)
            query = query.Where(r => r.VehicleId == filter.VehicleId.Value);

        if (filter.ImplementMasterId.HasValue)
            query = query.Where(r => r.ImplementMasterId == filter.ImplementMasterId.Value);

        if (filter.ImplementAssetId.HasValue)
            query = query.Where(r => r.ImplementAssetId == filter.ImplementAssetId.Value);

        if (filter.CustomerId.HasValue)
            query = query.Where(r => r.CustomerId == filter.CustomerId.Value);

        if (filter.IsActive.HasValue)
            query = query.Where(r => r.IsActive == filter.IsActive.Value);

        if (filter.NormalizedSearch is { } s)
        {
            query = query.Where(r =>
                r.RateCardName.ToLower().Contains(s) ||
                (r.Description != null && r.Description.ToLower().Contains(s)) ||
                (r.VehicleType != null && r.VehicleType.TypeName.ToLower().Contains(s)) ||
                (r.Vehicle != null && r.Vehicle.VehicleNumber.ToLower().Contains(s)) ||
                (r.ImplementMaster != null && r.ImplementMaster.ImplementationName.ToLower().Contains(s)) ||
                (r.ImplementAsset != null && (r.ImplementAsset.ImplementCode.ToLower().Contains(s) ||
                                              (r.ImplementAsset.Name != null && r.ImplementAsset.Name.ToLower().Contains(s)))));
        }

        var pagedQuery = query
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.RateCardId)
            .Skip((filter.NormalizedPageNumber - 1) * filter.NormalizedPageSize)
            .Take(filter.NormalizedPageSize)
            .Select(r => new RateCard
            {
                RateCardId = r.RateCardId,
                TenantId = r.TenantId,
                RateCardName = r.RateCardName,
                VehicleTypeId = r.VehicleTypeId,
                VehicleId = r.VehicleId,
                ImplementMasterId = r.ImplementMasterId,
                ImplementAssetId = r.ImplementAssetId,
                CustomerId = r.CustomerId,
                WaitingChargePerHour = r.WaitingChargePerHour,
                IsActive = r.IsActive,
                Description = r.Description,
                CreatedAt = r.CreatedAt,
                UpdatedAt = r.UpdatedAt,
                VehicleType = r.VehicleType == null ? null : new VehicleType { VehicleTypeId = r.VehicleType.VehicleTypeId, TypeName = r.VehicleType.TypeName },
                Vehicle = r.Vehicle == null ? null : new Vehicle { VehicleId = r.Vehicle.VehicleId, VehicleNumber = r.Vehicle.VehicleNumber },
                ImplementMaster = r.ImplementMaster == null ? null : new ImplementationMaster
                {
                    ImplementationMasterId = r.ImplementMaster.ImplementationMasterId,
                    ImplementationName = r.ImplementMaster.ImplementationName
                },
                ImplementAsset = r.ImplementAsset == null ? null : new ImplementAsset
                {
                    ImplementAssetId = r.ImplementAsset.ImplementAssetId,
                    ImplementCode = r.ImplementAsset.ImplementCode,
                    Name = r.ImplementAsset.Name
                },
                Items = r.Items
                    .OrderBy(i => i.ChargeType)
                    .ThenBy(i => i.RateCardItemId)
                    .Select(i => new RateCardItem
                    {
                        RateCardItemId = i.RateCardItemId,
                        TenantId = i.TenantId,
                        RateCardId = i.RateCardId,
                        ChargeType = i.ChargeType,
                        UnitType = i.UnitType,
                        UnitRate = i.UnitRate,
                        MinUnits = i.MinUnits,
                        IsMandatory = i.IsMandatory
                    })
                    .ToList()
            });

        return await PagedQueryHelper.ExecutePagedAsync(query, pagedQuery, filter.NormalizedPageNumber, ct);
    }

    public Task<RateCard?> GetRateCardByIdAsync(long tenantId, long id, bool asNoTracking = false, CancellationToken ct = default)
    {
        var query = _context.RateCards.AsQueryable();
        if (asNoTracking)
            query = query.AsNoTracking();

        return query
            .Include(r => r.VehicleType)
            .Include(r => r.Vehicle)
            .Include(r => r.ImplementMaster)
            .Include(r => r.ImplementAsset)
            .Include(r => r.Items)
            .FirstOrDefaultAsync(r => r.TenantId == tenantId && r.RateCardId == id, ct);
    }

    public async Task<RateCard> AddRateCardAsync(RateCard entity, CancellationToken ct = default)
    {
        await _context.RateCards.AddAsync(entity, ct);
        await _context.SaveChangesAsync(ct);
        return (await GetRateCardByIdAsync(entity.TenantId, entity.RateCardId, asNoTracking: true, ct))!;
    }

    public async Task UpdateRateCardAsync(RateCard entity, IReadOnlyList<RateCardItem>? replaceItems = null, CancellationToken ct = default)
    {
        if (replaceItems != null)
        {
            await _context.ExecuteInTransactionAsync(async token =>
            {
                foreach (var oldItem in entity.Items.ToList())
                {
                    oldItem.IsDelete = true;
                }

                foreach (var newItem in replaceItems)
                {
                    entity.Items.Add(newItem);
                }

                await _context.SaveChangesAsync(token);
            }, ct);
            return;
        }

        _context.RateCards.Update(entity);
        await _context.SaveChangesAsync(ct);
    }

    // ── Jobs & Multi-Vehicle Logs ─────────────────────────────────────────────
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

    private async Task<Dictionary<long, IReadOnlyList<JobVehicleLogDto>>> LoadVehicleLogDtosByJobIdsAsync(
        long tenantId,
        IReadOnlyCollection<long> jobIds,
        CancellationToken ct)
    {
        var logs = await _context.JobVehicleLogs
            .AsNoTracking()
            .Where(l => l.TenantId == tenantId && jobIds.Contains(l.JobId))
            .OrderBy(l => l.WorkDate)
            .ThenBy(l => l.JobVehicleLogId)
            .Select(l => new JobVehicleLogDto
            {
                JobVehicleLogId = l.JobVehicleLogId,
                TenantId = l.TenantId,
                JobId = l.JobId,
                WorkDate = l.WorkDate,
                VehicleId = l.VehicleId,
                VehicleNumber = l.Vehicle != null ? l.Vehicle.VehicleNumber : null,
                ImplementAssetId = l.ImplementAssetId,
                ImplementCode = l.ImplementAsset != null ? l.ImplementAsset.ImplementCode : null,
                ImplementName = l.ImplementAsset != null ? l.ImplementAsset.Name : null,
                RateCardId = l.RateCardId,
                RateCardName = l.RateCard != null ? l.RateCard.RateCardName : null,
                StartReading = l.StartReading,
                EndReading = l.EndReading,
                StartTime = l.StartTime,
                EndTime = l.EndTime,
                LineTotalAmount = l.LineTotalAmount,
                Remarks = l.Remarks,
                CreatedAt = l.CreatedAt,
                BillingItems = l.BillingItems
                    .OrderBy(b => b.JobBillingItemId)
                    .Select(b => new JobBillingItemDto
                    {
                        JobBillingItemId = b.JobBillingItemId,
                        TenantId = b.TenantId,
                        JobVehicleLogId = b.JobVehicleLogId,
                        ChargeType = b.ChargeType,
                        UnitType = b.UnitType,
                        Quantity = b.Quantity,
                        RatePerUnit = b.RatePerUnit,
                        Amount = b.Amount,
                        Description = b.Description
                    })
                    .ToList(),
                WaitingCharges = l.AdditionalJobs
                    .OrderBy(w => w.WaitingStartTime)
                    .ThenBy(w => w.WaitingId)
                    .Select(w => new JobWaitingChargeDto
                    {
                        WaitingId = w.WaitingId,
                        TenantId = w.TenantId,
                        JobId = w.JobId,
                        JobVehicleLogId = w.JobVehicleLogId,
                        WaitingStartTime = w.WaitingStartTime,
                        WaitingEndTime = w.WaitingEndTime,
                        Amount = w.Amount,
                        Reason = w.Reason,
                        CreatedAt = w.CreatedAt
                    })
                    .ToList(),
                CrewAssignments = l.CrewAssignments
                    .OrderBy(c => c.RoleId)
                    .ThenBy(c => c.JobCrewId)
                    .Select(c => new JobCrewAssignmentDto
                    {
                        JobCrewId = c.JobCrewId,
                        TenantId = c.TenantId,
                        JobVehicleLogId = c.JobVehicleLogId,
                        UserId = c.UserId,
                        UserName = c.User != null ? c.User.Name : null,
                        RoleId = c.RoleId,
                        RoleName = c.Role != null ? c.Role.RoleName : null,
                        SalaryConfigId = c.SalaryConfigId,
                        EarnedAmount = c.EarnedAmount,
                        BataAllowance = c.BataAllowance,
                        IsSettled = c.IsSettled,
                        CreatedAt = c.CreatedAt
                    })
                    .ToList()
            })
            .ToListAsync(ct);

        return logs
            .GroupBy(l => l.JobId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<JobVehicleLogDto>)g.ToList());
    }

    private static JobDto BuildJobDto(JobHeaderProjection h, IReadOnlyList<JobVehicleLogDto> logs)
    {
        var vehicles = logs
            .Select(l => string.IsNullOrWhiteSpace(l.ImplementCode)
                ? (l.VehicleNumber ?? $"Vehicle #{l.VehicleId}")
                : $"{l.VehicleNumber ?? $"Vehicle #{l.VehicleId}"} + {l.ImplementCode}")
            .Distinct()
            .ToList();

        var crew = logs
            .SelectMany(l => l.CrewAssignments)
            .Select(c => $"{c.UserName ?? $"User #{c.UserId}"} ({c.RoleName ?? $"Role #{c.RoleId}"})")
            .Distinct()
            .ToList();

        return new JobDto
        {
            JobId = h.JobId,
            TenantId = h.TenantId,
            JobKey = h.JobKey,
            CustomerId = h.CustomerId,
            CustomerName = h.CustomerName,
            JobStartDate = h.JobStartDate,
            JobEndDate = h.JobEndDate,
            WorkLocation = h.WorkLocation,
            JobStatus = h.JobStatus,
            SubtotalAmount = h.SubtotalAmount,
            AdditionalAmount = h.AdditionalAmount,
            TotalAmount = h.TotalAmount,
            PaidAmount = h.PaidAmount,
            BalanceAmount = Math.Max(0m, h.TotalAmount - h.PaidAmount - h.DiscountAmount),
            Notes = h.Notes,
            VehicleSummary = vehicles.Count > 0 ? string.Join(", ", vehicles) : null,
            CrewSummary = crew.Count > 0 ? string.Join(", ", crew) : null,
            VehicleLogs = logs,
            CreatedAt = h.CreatedAt,
            UpdatedAt = h.UpdatedAt
        };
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

    public async Task<(bool VehicleConflict, bool ImplementConflict)> GetInProgressAssetConflictAsync(
        long tenantId,
        long vehicleId,
        long? implementAssetId,
        DateTime? startTimeUtc,
        DateTime? endTimeUtc,
        long? excludeJobId = null,
        CancellationToken ct = default)
    {
        var query = _context.JobVehicleLogs
            .AsNoTracking()
            .Where(l => l.TenantId == tenantId &&
                        l.Job != null &&
                        l.Job.JobStatus == JobStatusType.In_Progress);

        if (excludeJobId.HasValue)
            query = query.Where(l => l.JobId != excludeJobId.Value);

        if (startTimeUtc.HasValue && endTimeUtc.HasValue)
        {
            query = query.Where(l =>
                !l.StartTime.HasValue ||
                !l.EndTime.HasValue ||
                (l.StartTime.Value < endTimeUtc.Value && l.EndTime.Value > startTimeUtc.Value));
        }

        if (await query.AnyAsync(l => l.VehicleId == vehicleId, ct))
            return (true, false);

        var implementConflict = implementAssetId.HasValue &&
            await query.AnyAsync(l => l.ImplementAssetId == implementAssetId.Value, ct);

        return (false, implementConflict);
    }

    public Task<string?> GetScheduledVehicleConflictJobKeyAsync(
        long tenantId,
        long vehicleId,
        DateOnly workDate,
        long? excludeJobId = null,
        CancellationToken ct = default)
    {
        var query = _context.JobVehicleLogs
            .AsNoTracking()
            .Where(l => l.TenantId == tenantId &&
                        l.VehicleId == vehicleId &&
                        l.WorkDate == workDate &&
                        l.Job != null &&
                        (l.Job.JobStatus == JobStatusType.Scheduled || l.Job.JobStatus == JobStatusType.In_Progress));

        if (excludeJobId.HasValue)
            query = query.Where(l => l.JobId != excludeJobId.Value);

        return query
            .OrderByDescending(l => l.JobId)
            .Select(l => l.Job!.JobKey)
            .FirstOrDefaultAsync(ct);
    }

    public async Task SyncAssetAssignedStatusesAsync(
        long tenantId,
        IReadOnlyCollection<long> vehicleIds,
        IReadOnlyCollection<long> implementAssetIds,
        CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var distinctVehicleIds = vehicleIds.Where(id => id > 0).Distinct().ToList();
        if (distinctVehicleIds.Count > 0)
        {
            var activeInProgressVehicleIds = (await _context.JobVehicleLogs
                .AsNoTracking()
                .Where(l => l.TenantId == tenantId &&
                            distinctVehicleIds.Contains(l.VehicleId) &&
                            l.Job != null &&
                            l.Job.JobStatus == JobStatusType.In_Progress)
                .Select(l => l.VehicleId)
                .Distinct()
                .ToListAsync(ct)).ToHashSet();

            var vehicles = await _context.Vehicles
                .Where(v => v.TenantId == tenantId && distinctVehicleIds.Contains(v.VehicleId))
                .ToListAsync(ct);

            foreach (var v in vehicles)
            {
                if (v.VehicleStatus == Status.Inactive || v.VehicleStatus == Status.Maintenance)
                    continue;

                var shouldBeAssigned = activeInProgressVehicleIds.Contains(v.VehicleId);
                if (shouldBeAssigned && v.VehicleStatus != Status.Assigned)
                {
                    v.VehicleStatus = Status.Assigned;
                    v.UpdatedAt = now;
                }
                else if (!shouldBeAssigned && v.VehicleStatus == Status.Assigned)
                {
                    v.VehicleStatus = Status.Available;
                    v.UpdatedAt = now;
                }
            }
        }

        var distinctImplIds = implementAssetIds.Where(id => id > 0).Distinct().ToList();
        if (distinctImplIds.Count > 0)
        {
            var activeInProgressImplIds = (await _context.JobVehicleLogs
                .AsNoTracking()
                .Where(l => l.TenantId == tenantId &&
                            l.ImplementAssetId.HasValue &&
                            distinctImplIds.Contains(l.ImplementAssetId.Value) &&
                            l.Job != null &&
                            l.Job.JobStatus == JobStatusType.In_Progress)
                .Select(l => l.ImplementAssetId!.Value)
                .Distinct()
                .ToListAsync(ct)).ToHashSet();

            var assets = await _context.ImplementAssets
                .Where(a => a.TenantId == tenantId && distinctImplIds.Contains(a.ImplementAssetId))
                .ToListAsync(ct);

            foreach (var a in assets)
            {
                if (a.Status == Status.Inactive || a.Status == Status.Maintenance)
                    continue;

                var shouldBeAssigned = activeInProgressImplIds.Contains(a.ImplementAssetId);
                if (shouldBeAssigned && a.Status != Status.Assigned)
                {
                    a.Status = Status.Assigned;
                }
                else if (!shouldBeAssigned && a.Status == Status.Assigned)
                {
                    a.Status = Status.Available;
                }
            }
        }

        await _context.SaveChangesAsync(ct);
    }

    public async Task<Job> AddJobAsync(Job entity, CancellationToken ct = default)
    {
        await _context.ExecuteInTransactionAsync(async token =>
        {
            entity.JobId = 0;
            entity.JobKey = await _context.GenerateNextJobKeyAsync(entity.TenantId, token);
            await _context.Jobs.AddAsync(entity, token);
            await _context.SaveChangesAsync(token);
        }, ct);

        return entity;
    }

    public async Task UpdateJobAsync(Job entity, IReadOnlyList<JobVehicleLog>? newLogs = null, CancellationToken ct = default)
    {
        if (newLogs != null)
        {
            await _context.ExecuteInTransactionAsync(async token =>
            {
                var existingLogsById = entity.VehicleLogs
                    .Where(l => l.JobVehicleLogId > 0)
                    .ToDictionary(l => l.JobVehicleLogId);

                var keptLogIds = new HashSet<long>();

                foreach (var incomingLog in newLogs)
                {
                    if (incomingLog.JobVehicleLogId > 0 && existingLogsById.TryGetValue(incomingLog.JobVehicleLogId, out var existingLog))
                    {
                        keptLogIds.Add(existingLog.JobVehicleLogId);

                        existingLog.WorkDate = incomingLog.WorkDate;
                        existingLog.VehicleId = incomingLog.VehicleId;
                        existingLog.ImplementAssetId = incomingLog.ImplementAssetId;
                        existingLog.RateCardId = incomingLog.RateCardId;
                        existingLog.StartReading = incomingLog.StartReading;
                        existingLog.EndReading = incomingLog.EndReading;
                        existingLog.StartTime = incomingLog.StartTime;
                        existingLog.EndTime = incomingLog.EndTime;
                        existingLog.LineTotalAmount = incomingLog.LineTotalAmount;
                        existingLog.Remarks = incomingLog.Remarks;

                        // Diff BillingItems
                        var existingBillingById = existingLog.BillingItems
                            .Where(b => b.JobBillingItemId > 0)
                            .ToDictionary(b => b.JobBillingItemId);
                        var keptBillingIds = new HashSet<long>();

                        foreach (var incomingBi in incomingLog.BillingItems)
                        {
                            if (incomingBi.JobBillingItemId > 0 && existingBillingById.TryGetValue(incomingBi.JobBillingItemId, out var existingBi))
                            {
                                keptBillingIds.Add(existingBi.JobBillingItemId);
                                existingBi.ChargeType = incomingBi.ChargeType;
                                existingBi.UnitType = incomingBi.UnitType;
                                existingBi.Quantity = incomingBi.Quantity;
                                existingBi.RatePerUnit = incomingBi.RatePerUnit;
                                existingBi.Amount = incomingBi.Amount;
                                existingBi.Description = incomingBi.Description;
                            }
                            else
                            {
                                incomingBi.JobBillingItemId = 0;
                                incomingBi.JobVehicleLogId = existingLog.JobVehicleLogId;
                                existingLog.BillingItems.Add(incomingBi);
                            }
                        }

                        foreach (var oldBi in existingLog.BillingItems.Where(b => b.JobBillingItemId > 0 && !keptBillingIds.Contains(b.JobBillingItemId)))
                        {
                            oldBi.IsDelete = true;
                        }

                        // Diff CrewAssignments (preserve IsSettled)
                        var existingCrewById = existingLog.CrewAssignments
                            .Where(c => c.JobCrewId > 0)
                            .ToDictionary(c => c.JobCrewId);
                        var keptCrewIds = new HashSet<long>();

                        foreach (var incomingCrew in incomingLog.CrewAssignments)
                        {
                            if (incomingCrew.JobCrewId > 0 && existingCrewById.TryGetValue(incomingCrew.JobCrewId, out var existingCrew))
                            {
                                keptCrewIds.Add(existingCrew.JobCrewId);
                                if (!existingCrew.IsSettled)
                                {
                                    existingCrew.UserId = incomingCrew.UserId;
                                    existingCrew.RoleId = incomingCrew.RoleId;
                                    existingCrew.SalaryConfigId = incomingCrew.SalaryConfigId;
                                    existingCrew.EarnedAmount = incomingCrew.EarnedAmount;
                                    existingCrew.BataAllowance = incomingCrew.BataAllowance;
                                }
                            }
                            else
                            {
                                incomingCrew.JobCrewId = 0;
                                incomingCrew.JobVehicleLogId = existingLog.JobVehicleLogId;
                                existingLog.CrewAssignments.Add(incomingCrew);
                            }
                        }

                        foreach (var oldCrew in existingLog.CrewAssignments.Where(c => c.JobCrewId > 0 && !keptCrewIds.Contains(c.JobCrewId)))
                        {
                            if (!oldCrew.IsSettled)
                            {
                                oldCrew.IsDelete = true;
                            }
                        }

                        // Diff AdditionalJobs (Waiting Charges)
                        var existingWaitingById = existingLog.AdditionalJobs
                            .Where(w => w.WaitingId > 0)
                            .ToDictionary(w => w.WaitingId);
                        var keptWaitingIds = new HashSet<long>();

                        foreach (var incomingWaiting in incomingLog.AdditionalJobs)
                        {
                            if (incomingWaiting.WaitingId > 0 && existingWaitingById.TryGetValue(incomingWaiting.WaitingId, out var existingWaiting))
                            {
                                keptWaitingIds.Add(existingWaiting.WaitingId);
                                existingWaiting.WaitingStartTime = incomingWaiting.WaitingStartTime;
                                existingWaiting.WaitingEndTime = incomingWaiting.WaitingEndTime;
                                existingWaiting.Amount = incomingWaiting.Amount;
                                existingWaiting.Reason = incomingWaiting.Reason;
                            }
                            else
                            {
                                incomingWaiting.WaitingId = 0;
                                incomingWaiting.JobId = entity.JobId;
                                incomingWaiting.JobVehicleLogId = existingLog.JobVehicleLogId;
                                existingLog.AdditionalJobs.Add(incomingWaiting);
                            }
                        }

                        foreach (var oldWaiting in existingLog.AdditionalJobs.Where(w => w.WaitingId > 0 && !keptWaitingIds.Contains(w.WaitingId)))
                        {
                            oldWaiting.IsDelete = true;
                        }
                    }
                    else
                    {
                        incomingLog.JobVehicleLogId = 0;
                        incomingLog.JobId = entity.JobId;
                        foreach (var bi in incomingLog.BillingItems) bi.JobBillingItemId = 0;
                        foreach (var ca in incomingLog.CrewAssignments) ca.JobCrewId = 0;
                        foreach (var wa in incomingLog.AdditionalJobs)
                        {
                            wa.WaitingId = 0;
                            wa.JobId = entity.JobId;
                        }
                        entity.VehicleLogs.Add(incomingLog);
                    }
                }

                foreach (var oldLog in existingLogsById.Values.Where(l => !keptLogIds.Contains(l.JobVehicleLogId)))
                {
                    oldLog.IsDelete = true;
                    foreach (var bi in oldLog.BillingItems) bi.IsDelete = true;
                    foreach (var ca in oldLog.CrewAssignments) ca.IsDelete = true;
                    foreach (var wa in oldLog.AdditionalJobs) wa.IsDelete = true;
                }

                await _context.SaveChangesAsync(token);
            }, ct);
            return;
        }

        _context.Jobs.Update(entity);
        await _context.SaveChangesAsync(ct);
    }

    public async Task SoftDeleteJobAsync(Job entity, CancellationToken ct = default)
    {
        entity.IsDelete = true;
        foreach (var log in entity.VehicleLogs)
        {
            log.IsDelete = true;
            foreach (var bi in log.BillingItems) bi.IsDelete = true;
            foreach (var ca in log.CrewAssignments) ca.IsDelete = true;
        }

        foreach (var add in entity.AdditionalJobs)
        {
            add.IsDelete = true;
        }

        _context.Jobs.Update(entity);
        await _context.SaveChangesAsync(ct);
    }

    public async Task RecalculateJobTotalsAsync(long tenantId, long jobId, CancellationToken ct = default)
    {
        var job = await _context.Jobs.FirstOrDefaultAsync(j => j.TenantId == tenantId && j.JobId == jobId, ct);
        if (job == null) return;

        var subtotal = await _context.JobVehicleLogs
            .Where(l => l.TenantId == tenantId && l.JobId == jobId)
            .SumAsync(l => (decimal?)l.LineTotalAmount, ct) ?? 0m;

        var additional = await _context.AdditionalJobs
            .Where(a => a.TenantId == tenantId && a.JobId == jobId)
            .SumAsync(a => (decimal?)a.Amount, ct) ?? 0m;

        job.SubtotalAmount = subtotal;
        job.AdditionalAmount = additional;
        job.TotalAmount = subtotal + additional;
        job.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync(ct);
    }

    // ── AdditionalJobs ────────────────────────────────────────────────────────
    public async Task<(IReadOnlyList<AdditionalJob> Items, int TotalCount)> GetPagedAdditionalJobsAsync(
        long tenantId,
        long? jobId,
        PaginationFilterDto filter,
        CancellationToken ct = default)
    {
        var query = _context.AdditionalJobs
            .AsNoTracking()
            .Include(a => a.Job)
            .Include(a => a.JobVehicleLog)
                .ThenInclude(l => l!.Vehicle)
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
            .Include(p => p.Job)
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

    // ── Dropdowns & Validation Lookups ────────────────────────────────────────
    public async Task<(IReadOnlyList<User> Items, int TotalCount)> GetPagedCustomersAsync(
        long tenantId,
        PaginationFilterDto filter,
        CancellationToken ct = default)
    {
        var query = ActiveCustomersQuery(tenantId);

        if (filter.NormalizedSearch is { } s)
        {
            query = query.Where(u =>
                u.Name.ToLower().Contains(s) ||
                (u.Email != null && u.Email.ToLower().Contains(s)) ||
                u.PhoneNo.ToLower().Contains(s));
        }

        var pagedQuery = query
            .OrderBy(u => u.Name)
            .Skip((filter.NormalizedPageNumber - 1) * filter.NormalizedPageSize)
            .Take(filter.NormalizedPageSize)
            .Select(u => new User
            {
                UserId = u.UserId,
                Name = u.Name,
                Email = u.Email,
                PhoneNo = u.PhoneNo
            });

        return await PagedQueryHelper.ExecutePagedAsync(query, pagedQuery, filter.NormalizedPageNumber, ct);
    }

    public async Task<IReadOnlyList<CrewCandidateDropdownDto>> GetCrewCandidatesAsync(
        long tenantId,
        string? search = null,
        CancellationToken ct = default)
    {
        var query = _context.Users
            .AsNoTracking()
            .Where(u => u.TenantId == tenantId && u.IsActive && !u.IsSystemUser);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLowerInvariant();
            query = query.Where(u => u.Name.ToLower().Contains(s) || u.PhoneNo.ToLower().Contains(s));
        }

        var rows = await query
            .OrderBy(u => u.Name)
            .Select(u => new
            {
                u.UserId,
                u.Name,
                u.PhoneNo,
                HasDriverProfile = _context.DriverOperatorDetails.Any(d => d.TenantId == tenantId && d.UserId == u.UserId && d.IsActive),
                Roles = u.UserRoleMappings
                    .Where(m => m.TenantId == tenantId && m.IsActive && m.Role != null && m.Role.IsActive)
                    .Select(m => new
                    {
                        m.Role!.RoleId,
                        m.Role.RoleName,
                        m.Role.IsSystemRole
                    })
                    .ToList()
            })
            .ToListAsync(ct);

        return rows
            .Where(r => r.HasDriverProfile || !r.Roles.All(rn => rn.RoleName.Contains("customer", StringComparison.OrdinalIgnoreCase) || rn.RoleName.Contains("client", StringComparison.OrdinalIgnoreCase)))
            .Select(r =>
            {
                var (suggestedRoleId, suggestedRoleName) = InferCrewRole(
                    r.Roles.Select(x => (x.RoleId, x.RoleName, x.IsSystemRole)).ToList(),
                    r.HasDriverProfile);

                return new CrewCandidateDropdownDto
                {
                    UserId = r.UserId,
                    Name = r.Name,
                    PhoneNo = r.PhoneNo,
                    Roles = r.Roles.Select(x => x.RoleName).ToList(),
                    HasDriverProfile = r.HasDriverProfile,
                    SuggestedRoleId = suggestedRoleId,
                    SuggestedRoleName = suggestedRoleName
                };
            })
            .ToList();
    }

    private static (long RoleId, string RoleName) InferCrewRole(
        IReadOnlyList<(long RoleId, string RoleName, bool IsSystemRole)> roles,
        bool hasDriverProfile)
    {
        foreach (var keyword in new[] { "operator", "helper", "conductor", "loader", "driver" })
        {
            var match = roles.FirstOrDefault(r => !r.IsSystemRole && r.RoleName.Contains(keyword, StringComparison.OrdinalIgnoreCase));
            if (match.RoleId > 0)
                return (match.RoleId, match.RoleName);
        }

        var customStaffRole = roles.FirstOrDefault(r =>
            !r.IsSystemRole &&
            !r.RoleName.Equals("Developer", StringComparison.OrdinalIgnoreCase) &&
            !r.RoleName.Equals("Owner", StringComparison.OrdinalIgnoreCase) &&
            !r.RoleName.Contains("customer", StringComparison.OrdinalIgnoreCase) &&
            !r.RoleName.Contains("client", StringComparison.OrdinalIgnoreCase));

        if (customStaffRole.RoleId > 0)
            return (customStaffRole.RoleId, customStaffRole.RoleName);

        return hasDriverProfile
            ? (4L, "Driver")
            : (6L, "Helper");
    }

    public async Task<Dictionary<long, string>> GetCustomerNamesAsync(
        long tenantId,
        IReadOnlyCollection<long> customerIds,
        CancellationToken ct = default)
    {
        if (customerIds.Count == 0)
            return new Dictionary<long, string>();

        var distinctIds = customerIds.Distinct().ToList();
        return await _context.Users
            .AsNoTracking()
            .Where(u => u.TenantId == tenantId && distinctIds.Contains(u.UserId))
            .Select(u => new { u.UserId, u.Name })
            .ToDictionaryAsync(u => u.UserId, u => u.Name, ct);
    }

    public Task<Vehicle?> GetVehicleByIdAsync(long tenantId, long vehicleId, CancellationToken ct = default) =>
        _context.Vehicles.AsNoTracking().FirstOrDefaultAsync(v => v.TenantId == tenantId && v.VehicleId == vehicleId, ct);

    public async Task<Dictionary<long, Vehicle>> GetVehiclesByIdsAsync(long tenantId, IReadOnlyCollection<long> vehicleIds, CancellationToken ct = default)
    {
        var ids = vehicleIds.Distinct().ToList();
        return await _context.Vehicles
            .AsNoTracking()
            .Where(v => v.TenantId == tenantId && ids.Contains(v.VehicleId))
            .ToDictionaryAsync(v => v.VehicleId, ct);
    }

    public async Task<Dictionary<long, ImplementAsset>> GetImplementAssetsByIdsAsync(long tenantId, IReadOnlyCollection<long> implementAssetIds, CancellationToken ct = default)
    {
        var ids = implementAssetIds.Distinct().ToList();
        return await _context.ImplementAssets
            .AsNoTracking()
            .Where(i => i.TenantId == tenantId && ids.Contains(i.ImplementAssetId))
            .ToDictionaryAsync(i => i.ImplementAssetId, ct);
    }

    public async Task<HashSet<long>> GetCompatibleImplementIdsAsync(long tenantId, long vehicleTypeId, IReadOnlyCollection<long> implementAssetIds, CancellationToken ct = default)
    {
        var ids = implementAssetIds.Distinct().ToList();
        var allowed = await _context.ImplementAssets
            .AsNoTracking()
            .Where(a => a.TenantId == tenantId && ids.Contains(a.ImplementAssetId) &&
                        (!a.ImplementMasterId.HasValue || _context.ImplementationMasters.Any(m =>
                            (m.TenantId == tenantId || m.TenantId == 0) &&
                            m.ImplementationMasterId == a.ImplementMasterId.Value &&
                            m.IsActive &&
                            (!m.VehicleTypeId.HasValue || m.VehicleTypeId.Value == vehicleTypeId))))
            .Select(a => a.ImplementAssetId)
            .ToListAsync(ct);

        return allowed.ToHashSet();
    }

    public Task<ImplementAsset?> GetImplementAssetByIdAsync(long tenantId, long implementAssetId, CancellationToken ct = default) =>
        _context.ImplementAssets.AsNoTracking().FirstOrDefaultAsync(i => i.TenantId == tenantId && i.ImplementAssetId == implementAssetId, ct);

    public async Task<IReadOnlyList<JobImplementOptionDto>> GetCompatibleImplementsAsync(
        long tenantId,
        long vehicleTypeId,
        CancellationToken ct = default)
    {
        return await _context.ImplementAssets
            .AsNoTracking()
            .Where(a =>
                a.TenantId == tenantId &&
                a.Status != Status.Inactive &&
                a.Status != Status.Maintenance &&
                (!a.ImplementMasterId.HasValue ||
                 _context.ImplementationMasters.Any(m =>
                     (m.TenantId == tenantId || m.TenantId == 0) &&
                     m.ImplementationMasterId == a.ImplementMasterId.Value &&
                     m.IsActive &&
                     (!m.VehicleTypeId.HasValue || m.VehicleTypeId.Value == vehicleTypeId))))
            .OrderBy(a => a.ImplementCode)
            .Select(a => new JobImplementOptionDto
            {
                ImplementAssetId = a.ImplementAssetId,
                ImplementCode = a.ImplementCode,
                Name = a.Name,
                ImplementMasterId = a.ImplementMasterId,
                ImplementationName = a.ImplementMasterId.HasValue
                    ? _context.ImplementationMasters
                        .Where(m => (m.TenantId == tenantId || m.TenantId == 0) && m.ImplementationMasterId == a.ImplementMasterId.Value)
                        .Select(m => m.ImplementationName)
                        .FirstOrDefault()
                    : null,
                Status = a.Status
            })
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<RateCard>> GetRateCardsForVehicleSetupAsync(
        long tenantId,
        long vehicleId,
        long vehicleTypeId,
        long? implementAssetId,
        long? implementMasterId = null,
        long? customerId = null,
        CancellationToken ct = default)
    {
        var cards = await _context.RateCards
            .AsNoTracking()
            .Include(r => r.VehicleType)
            .Include(r => r.Vehicle)
            .Include(r => r.ImplementMaster)
            .Include(r => r.ImplementAsset)
            .Include(r => r.Items)
            .Where(r => r.TenantId == tenantId &&
                        r.IsActive &&
                        (!customerId.HasValue ? r.CustomerId == null : (!r.CustomerId.HasValue || r.CustomerId == customerId.Value)) &&
                        ((implementAssetId.HasValue && r.ImplementAssetId == implementAssetId.Value) ||
                         (implementMasterId.HasValue && r.ImplementMasterId == implementMasterId.Value && r.ImplementAssetId == null) ||
                         (r.VehicleId == vehicleId && r.ImplementAssetId == null && r.ImplementMasterId == null) ||
                         (r.VehicleTypeId == vehicleTypeId && r.VehicleId == null && r.ImplementAssetId == null && r.ImplementMasterId == null)))
            .ToListAsync(ct);

        if (implementAssetId.HasValue)
        {
            var implementAssetCards = cards
                .Where(r => r.ImplementAssetId == implementAssetId.Value)
                .ToList();

            if (implementAssetCards.Count > 0)
            {
                return implementAssetCards
                    .OrderByDescending(r => customerId.HasValue && r.CustomerId == customerId.Value ? 1 : 0)
                    .ThenByDescending(r => r.CreatedAt)
                    .ToList();
            }

            if (implementMasterId.HasValue)
            {
                var implementMasterCards = cards
                    .Where(r => r.ImplementMasterId == implementMasterId.Value && r.ImplementAssetId == null)
                    .ToList();

                if (implementMasterCards.Count > 0)
                {
                    return implementMasterCards
                        .OrderByDescending(r => customerId.HasValue && r.CustomerId == customerId.Value ? 1 : 0)
                        .ThenByDescending(r => r.CreatedAt)
                        .ToList();
                }
            }
        }

        return cards
            .Where(r => r.ImplementAssetId == null && r.ImplementMasterId == null)
            .OrderByDescending(r => customerId.HasValue && r.CustomerId == customerId.Value ? 1 : 0)
            .ThenByDescending(r => r.VehicleId == vehicleId ? 2 : 1)
            .ThenByDescending(r => r.CreatedAt)
            .ToList();
    }

    public async Task<Dictionary<long, RateCard>> GetRateCardsByIdsAsync(long tenantId, IReadOnlyCollection<long> rateCardIds, CancellationToken ct = default)
    {
        var ids = rateCardIds.Distinct().ToList();
        return await _context.RateCards
            .AsNoTracking()
            .Include(r => r.Items)
            .Where(r => r.TenantId == tenantId && ids.Contains(r.RateCardId))
            .ToDictionaryAsync(r => r.RateCardId, ct);
    }

    public async Task<decimal?> GetLastJobEndReadingAsync(
        long tenantId,
        long vehicleId,
        long? implementAssetId,
        CancellationToken ct = default)
    {
        var query = _context.JobVehicleLogs
            .AsNoTracking()
            .Where(l => l.TenantId == tenantId &&
                        l.EndReading.HasValue &&
                        l.Job != null &&
                        !l.Job.IsDelete &&
                        l.Job.JobStatus != JobStatusType.Cancelled);

        query = implementAssetId.HasValue
            ? query.Where(l => l.ImplementAssetId == implementAssetId.Value)
            : query.Where(l => l.VehicleId == vehicleId && l.ImplementAssetId == null);

        return await query
            .OrderByDescending(l => l.WorkDate)
            .ThenByDescending(l => l.CreatedAt)
            .ThenByDescending(l => l.JobVehicleLogId)
            .Select(l => l.EndReading)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<HashSet<long>> GetActiveUserIdsAsync(long tenantId, IReadOnlyCollection<long> userIds, CancellationToken ct = default)
    {
        var ids = userIds.Distinct().ToList();
        var valid = await _context.Users
            .AsNoTracking()
            .Where(u => u.TenantId == tenantId && ids.Contains(u.UserId) && u.IsActive)
            .Select(u => u.UserId)
            .ToListAsync(ct);

        return valid.ToHashSet();
    }

    public async Task<HashSet<long>> GetValidCrewRoleIdsAsync(long tenantId, IReadOnlyCollection<long> roleIds, CancellationToken ct = default)
    {
        var ids = roleIds.Distinct().ToList();
        var valid = await _context.Roles
            .AsNoTracking()
            .Where(r => (r.TenantId == tenantId || r.TenantId == 0) &&
                        ids.Contains(r.RoleId) &&
                        r.IsActive &&
                        !r.IsSystemRole &&
                        r.RoleName.ToLower() != "developer")
            .Select(r => r.RoleId)
            .ToListAsync(ct);

        return valid.ToHashSet();
    }

    public async Task<IReadOnlyList<SalaryConfig>> GetActiveSalaryConfigsForCrewResolutionAsync(
        long tenantId,
        IReadOnlyCollection<long> userIds,
        CancellationToken ct = default)
    {
        var ids = userIds.Distinct().ToList();
        return await _context.SalaryConfigs
            .AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.IsActive && (!c.UserId.HasValue || ids.Contains(c.UserId.Value)))
            .ToListAsync(ct);
    }

    public async Task UpdateVehicleKilometersBatchAsync(
        long tenantId,
        IReadOnlyDictionary<long, decimal> maxKilometersByVehicle,
        CancellationToken ct = default)
    {
        if (maxKilometersByVehicle.Count == 0) return;

        var ids = maxKilometersByVehicle.Keys.ToList();
        var vehicles = await _context.Vehicles
            .Where(v => v.TenantId == tenantId && ids.Contains(v.VehicleId))
            .ToListAsync(ct);

        var updatedAny = false;
        var now = DateTime.UtcNow;
        foreach (var vehicle in vehicles)
        {
            if (maxKilometersByVehicle.TryGetValue(vehicle.VehicleId, out var km) &&
                (!vehicle.CurrentKilometers.HasValue || km > vehicle.CurrentKilometers.Value))
            {
                vehicle.CurrentKilometers = km;
                vehicle.UpdatedAt = now;
                updatedAny = true;
            }
        }

        if (updatedAny)
            await _context.SaveChangesAsync(ct);
    }

    public Task<bool> VehicleTypeExistsAsync(long tenantId, long vehicleTypeId, CancellationToken ct = default) =>
        _context.VehicleTypes.AnyAsync(t =>
            (t.TenantId == tenantId || t.TenantId == 0) &&
            t.VehicleTypeId == vehicleTypeId &&
            t.Status != VehicleMasterStatus.Deleted, ct);

    public Task<bool> VehicleExistsAsync(long tenantId, long vehicleId, CancellationToken ct = default) =>
        _context.Vehicles.AnyAsync(v => v.TenantId == tenantId && v.VehicleId == vehicleId, ct);

    public Task<bool> ImplementMasterExistsAsync(long tenantId, long implementMasterId, CancellationToken ct = default) =>
        _context.ImplementationMasters.AnyAsync(m => (m.TenantId == tenantId || m.TenantId == 0) && m.ImplementationMasterId == implementMasterId, ct);

    public Task<bool> ImplementAssetExistsAsync(long tenantId, long implementAssetId, CancellationToken ct = default) =>
        _context.ImplementAssets.AnyAsync(i => i.TenantId == tenantId && i.ImplementAssetId == implementAssetId, ct);

    public Task<bool> UserExistsAsync(long tenantId, long userId, CancellationToken ct = default) =>
        _context.Users.AnyAsync(u => u.TenantId == tenantId && u.UserId == userId, ct);

    public Task<bool> CustomerExistsAsync(long tenantId, long customerId, CancellationToken ct = default) =>
        ActiveCustomersQuery(tenantId).AnyAsync(u => u.UserId == customerId, ct);

    private IQueryable<User> ActiveCustomersQuery(long tenantId) =>
        _context.Users
            .AsNoTracking()
            .Where(u => u.TenantId == tenantId &&
                        u.IsActive &&
                        u.UserRoleMappings.Any(m =>
                            m.TenantId == tenantId &&
                            m.IsActive &&
                            m.Role != null &&
                            m.Role.IsActive &&
                            (m.Role.RoleName.ToLower().Contains("customer") ||
                             m.Role.RoleName.ToLower().Contains("client"))));

    private sealed class JobHeaderProjection
    {
        public long JobId { get; init; }
        public long TenantId { get; init; }
        public string JobKey { get; init; } = string.Empty;
        public long CustomerId { get; init; }
        public string? CustomerName { get; init; }
        public DateOnly JobStartDate { get; init; }
        public DateOnly? JobEndDate { get; init; }
        public string? WorkLocation { get; init; }
        public JobStatusType JobStatus { get; init; }
        public decimal SubtotalAmount { get; init; }
        public decimal AdditionalAmount { get; init; }
        public decimal TotalAmount { get; init; }
        public decimal PaidAmount { get; init; }
        public decimal DiscountAmount { get; init; }
        public string? Notes { get; init; }
        public DateTime CreatedAt { get; init; }
        public DateTime? UpdatedAt { get; init; }
    }
}
