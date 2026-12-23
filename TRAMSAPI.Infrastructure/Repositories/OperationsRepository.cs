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
        if (jobIds.Count == 0)
            return new Dictionary<long, IReadOnlyList<JobVehicleLogDto>>();

        var jobIdArray = jobIds.Distinct().ToArray();
        var logs = new List<JobVehicleLogDto>();
        var billingByLog = new Dictionary<long, List<JobBillingItemDto>>();
        var waitingByLog = new Dictionary<long, List<JobWaitingChargeDto>>();
        var crewByLog = new Dictionary<long, List<JobCrewAssignmentDto>>();

        var conn = (NpgsqlConnection)_context.Database.GetDbConnection();
        var shouldClose = conn.State != ConnectionState.Open;
        if (shouldClose)
            await conn.OpenAsync(ct);

        try
        {
            await using var batch = conn.CreateBatch();
            batch.Transaction = _context.Database.CurrentTransaction?.GetDbTransaction() as NpgsqlTransaction;

            var cmdLogs = batch.CreateBatchCommand();
            cmdLogs.CommandText = @"
SELECT l.job_vehicle_log_id, l.tenant_id, l.job_id, l.work_date, l.vehicle_id,
       v.vehicle_number, l.implement_asset_id, ia.implement_code, ia.name,
       l.rate_card_id, rc.rate_card_name, l.start_reading, l.end_reading,
       l.start_time, l.end_time, l.line_total_amount, l.remarks, l.created_at
FROM trams.tb_trams_job_vehicle_log l
LEFT JOIN trams.tb_trams_vehicle v ON v.vehicle_id = l.vehicle_id AND v.is_delete = false
LEFT JOIN trams.tb_trams_implement_asset ia ON ia.implement_asset_id = l.implement_asset_id AND ia.is_delete = false
LEFT JOIN trams.tb_trams_rate_card rc ON rc.rate_card_id = l.rate_card_id AND rc.is_delete = false
WHERE l.tenant_id = @tid AND l.is_delete = false AND l.job_id = ANY(@jobIds)
ORDER BY l.work_date, l.job_vehicle_log_id;";
            cmdLogs.Parameters.AddWithValue("tid", tenantId);
            cmdLogs.Parameters.AddWithValue("jobIds", jobIdArray);
            batch.BatchCommands.Add(cmdLogs);

            var cmdBilling = batch.CreateBatchCommand();
            cmdBilling.CommandText = @"
SELECT bi.job_billing_item_id, bi.tenant_id, bi.job_vehicle_log_id,
       bi.charge_type, bi.unit_type, bi.quantity, bi.rate_per_unit,
       bi.amount, bi.description
FROM trams.tb_trams_job_billing_item bi
INNER JOIN trams.tb_trams_job_vehicle_log l ON l.job_vehicle_log_id = bi.job_vehicle_log_id
WHERE bi.tenant_id = @tid AND bi.is_delete = false
  AND l.tenant_id = @tid AND l.is_delete = false AND l.job_id = ANY(@jobIds)
ORDER BY bi.job_billing_item_id;";
            cmdBilling.Parameters.AddWithValue("tid", tenantId);
            cmdBilling.Parameters.AddWithValue("jobIds", jobIdArray);
            batch.BatchCommands.Add(cmdBilling);

            var cmdWaiting = batch.CreateBatchCommand();
            cmdWaiting.CommandText = @"
SELECT aj.waiting_id, aj.tenant_id, aj.job_id, aj.job_vehicle_log_id,
       aj.waiting_start_time, aj.waiting_end_time, aj.amount, aj.reason, aj.created_at
FROM trams.tb_trams_additional_job aj
INNER JOIN trams.tb_trams_job_vehicle_log l ON l.job_vehicle_log_id = aj.job_vehicle_log_id
WHERE aj.tenant_id = @tid AND aj.is_delete = false
  AND l.tenant_id = @tid AND l.is_delete = false AND l.job_id = ANY(@jobIds)
ORDER BY aj.waiting_start_time, aj.waiting_id;";
            cmdWaiting.Parameters.AddWithValue("tid", tenantId);
            cmdWaiting.Parameters.AddWithValue("jobIds", jobIdArray);
            batch.BatchCommands.Add(cmdWaiting);

            var cmdCrew = batch.CreateBatchCommand();
            cmdCrew.CommandText = @"
SELECT ca.job_crew_id, ca.tenant_id, ca.job_vehicle_log_id,
       ca.user_id, u.name, ca.role_id, r.role_name,
       ca.salary_config_id, ca.earned_amount, ca.bata_allowance,
       ca.is_settled, ca.created_at
FROM trams.tb_trams_job_crew_assignment ca
INNER JOIN trams.tb_trams_job_vehicle_log l ON l.job_vehicle_log_id = ca.job_vehicle_log_id
LEFT JOIN trams.tb_trams_user u ON u.user_id = ca.user_id AND u.is_delete = false
LEFT JOIN trams.tb_trams_role r ON r.role_id = ca.role_id AND r.is_delete = false
WHERE ca.tenant_id = @tid AND ca.is_delete = false
  AND l.tenant_id = @tid AND l.is_delete = false AND l.job_id = ANY(@jobIds)
ORDER BY ca.role_id, ca.job_crew_id;";
            cmdCrew.Parameters.AddWithValue("tid", tenantId);
            cmdCrew.Parameters.AddWithValue("jobIds", jobIdArray);
            batch.BatchCommands.Add(cmdCrew);

            await using var reader = await batch.ExecuteReaderAsync(ct);

            while (await reader.ReadAsync(ct))
            {
                logs.Add(new JobVehicleLogDto
                {
                    JobVehicleLogId = reader.GetInt64(0),
                    TenantId = reader.GetInt64(1),
                    JobId = reader.GetInt64(2),
                    WorkDate = reader.GetFieldValue<DateOnly>(3),
                    VehicleId = reader.GetInt64(4),
                    VehicleNumber = await reader.IsDBNullAsync(5, ct) ? null : reader.GetString(5),
                    ImplementAssetId = await reader.IsDBNullAsync(6, ct) ? null : reader.GetInt64(6),
                    ImplementCode = await reader.IsDBNullAsync(7, ct) ? null : reader.GetString(7),
                    ImplementName = await reader.IsDBNullAsync(8, ct) ? null : reader.GetString(8),
                    RateCardId = await reader.IsDBNullAsync(9, ct) ? null : reader.GetInt64(9),
                    RateCardName = await reader.IsDBNullAsync(10, ct) ? null : reader.GetString(10),
                    StartReading = await reader.IsDBNullAsync(11, ct) ? null : reader.GetDecimal(11),
                    EndReading = await reader.IsDBNullAsync(12, ct) ? null : reader.GetDecimal(12),
                    StartTime = await reader.IsDBNullAsync(13, ct) ? null : reader.GetDateTime(13),
                    EndTime = await reader.IsDBNullAsync(14, ct) ? null : reader.GetDateTime(14),
                    LineTotalAmount = reader.GetDecimal(15),
                    Remarks = await reader.IsDBNullAsync(16, ct) ? null : reader.GetString(16),
                    CreatedAt = reader.GetDateTime(17)
                });
            }

            if (await reader.NextResultAsync(ct))
            {
                while (await reader.ReadAsync(ct))
                {
                    var logId = reader.GetInt64(2);
                    if (!billingByLog.TryGetValue(logId, out var list))
                    {
                        list = new List<JobBillingItemDto>();
                        billingByLog[logId] = list;
                    }

                    list.Add(new JobBillingItemDto
                    {
                        JobBillingItemId = reader.GetInt64(0),
                        TenantId = reader.GetInt64(1),
                        JobVehicleLogId = logId,
                        ChargeType = (ChargeType)reader.GetInt32(3),
                        UnitType = (UnitsType)reader.GetInt32(4),
                        Quantity = reader.GetDecimal(5),
                        RatePerUnit = reader.GetDecimal(6),
                        Amount = reader.GetDecimal(7),
                        Description = await reader.IsDBNullAsync(8, ct) ? null : reader.GetString(8)
                    });
                }
            }

            if (await reader.NextResultAsync(ct))
            {
                while (await reader.ReadAsync(ct))
                {
                    var logId = reader.GetInt64(3);
                    if (!waitingByLog.TryGetValue(logId, out var list))
                    {
                        list = new List<JobWaitingChargeDto>();
                        waitingByLog[logId] = list;
                    }

                    list.Add(new JobWaitingChargeDto
                    {
                        WaitingId = reader.GetInt64(0),
                        TenantId = reader.GetInt64(1),
                        JobId = reader.GetInt64(2),
                        JobVehicleLogId = logId,
                        WaitingStartTime = reader.GetDateTime(4),
                        WaitingEndTime = reader.GetDateTime(5),
                        Amount = reader.GetDecimal(6),
                        Reason = await reader.IsDBNullAsync(7, ct) ? null : reader.GetString(7),
                        CreatedAt = reader.GetDateTime(8)
                    });
                }
            }

            if (await reader.NextResultAsync(ct))
            {
                while (await reader.ReadAsync(ct))
                {
                    var logId = reader.GetInt64(2);
                    if (!crewByLog.TryGetValue(logId, out var list))
                    {
                        list = new List<JobCrewAssignmentDto>();
                        crewByLog[logId] = list;
                    }

                    list.Add(new JobCrewAssignmentDto
                    {
                        JobCrewId = reader.GetInt64(0),
                        TenantId = reader.GetInt64(1),
                        JobVehicleLogId = logId,
                        UserId = reader.GetInt64(3),
                        UserName = await reader.IsDBNullAsync(4, ct) ? null : reader.GetString(4),
                        RoleId = reader.GetInt64(5),
                        RoleName = await reader.IsDBNullAsync(6, ct) ? null : reader.GetString(6),
                        SalaryConfigId = await reader.IsDBNullAsync(7, ct) ? null : reader.GetInt64(7),
                        EarnedAmount = reader.GetDecimal(8),
                        BataAllowance = await reader.IsDBNullAsync(9, ct) ? null : reader.GetDecimal(9),
                        IsSettled = reader.GetBoolean(10),
                        CreatedAt = reader.GetDateTime(11)
                    });
                }
            }
        }
        finally
        {
            if (shouldClose)
                await conn.CloseAsync();
        }

        foreach (var log in logs)
        {
            if (billingByLog.TryGetValue(log.JobVehicleLogId, out var billing))
                log.BillingItems = billing;
            if (waitingByLog.TryGetValue(log.JobVehicleLogId, out var waiting))
                log.WaitingCharges = waiting;
            if (crewByLog.TryGetValue(log.JobVehicleLogId, out var crew))
                log.CrewAssignments = crew;
        }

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

    public async Task<IReadOnlyList<(long VehicleId, long? ImplementAssetId, DateTime? StartTime, DateTime? EndTime)>> GetInProgressAssetLogsAsync(
        long tenantId,
        IReadOnlyCollection<long> vehicleIds,
        IReadOnlyCollection<long> implementAssetIds,
        long? excludeJobId = null,
        CancellationToken ct = default)
    {
        var vIds = vehicleIds.Where(id => id > 0).Distinct().ToList();
        var iIds = implementAssetIds.Where(id => id > 0).Distinct().ToList();
        if (vIds.Count == 0 && iIds.Count == 0)
            return Array.Empty<(long, long?, DateTime?, DateTime?)>();

        var query = _context.JobVehicleLogs
            .AsNoTracking()
            .Where(l => l.TenantId == tenantId &&
                        l.Job != null &&
                        l.Job.JobStatus == JobStatusType.In_Progress &&
                        (vIds.Contains(l.VehicleId) ||
                         (l.ImplementAssetId.HasValue && iIds.Contains(l.ImplementAssetId.Value))));

        if (excludeJobId.HasValue)
            query = query.Where(l => l.JobId != excludeJobId.Value);

        var rows = await query
            .Select(l => new { l.VehicleId, l.ImplementAssetId, l.StartTime, l.EndTime })
            .ToListAsync(ct);

        return rows.Select(r => (r.VehicleId, r.ImplementAssetId, r.StartTime, r.EndTime)).ToList();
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

    public async Task<Dictionary<(long VehicleId, DateOnly WorkDate), string>> GetScheduledVehicleConflictsBatchAsync(
        long tenantId,
        IReadOnlyCollection<long> vehicleIds,
        IReadOnlyCollection<DateOnly> workDates,
        long? excludeJobId = null,
        CancellationToken ct = default)
    {
        var vIds = vehicleIds.Where(id => id > 0).Distinct().ToList();
        var dates = workDates.Distinct().ToList();
        var result = new Dictionary<(long VehicleId, DateOnly WorkDate), string>();
        if (vIds.Count == 0 || dates.Count == 0)
            return result;

        var query = _context.JobVehicleLogs
            .AsNoTracking()
            .Where(l => l.TenantId == tenantId &&
                        vIds.Contains(l.VehicleId) &&
                        dates.Contains(l.WorkDate) &&
                        l.Job != null &&
                        (l.Job.JobStatus == JobStatusType.Scheduled || l.Job.JobStatus == JobStatusType.In_Progress));

        if (excludeJobId.HasValue)
            query = query.Where(l => l.JobId != excludeJobId.Value);

        var rows = await query
            .OrderByDescending(l => l.JobId)
            .Select(l => new { l.VehicleId, l.WorkDate, l.Job!.JobKey })
            .ToListAsync(ct);

        foreach (var row in rows)
        {
            result.TryAdd((row.VehicleId, row.WorkDate), row.JobKey);
        }

        return result;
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

    public async Task<Dictionary<long, HashSet<long>>> GetCompatibleImplementIdsByVehicleTypesAsync(
        long tenantId,
        IReadOnlyCollection<long> vehicleTypeIds,
        IReadOnlyCollection<long> implementAssetIds,
        CancellationToken ct = default)
    {
        var vtIds = vehicleTypeIds.Where(id => id > 0).Distinct().ToList();
        var ids = implementAssetIds.Where(id => id > 0).Distinct().ToList();
        var result = vtIds.ToDictionary(vt => vt, _ => new HashSet<long>());
        if (vtIds.Count == 0 || ids.Count == 0)
            return result;

        var rows = await _context.ImplementAssets
            .AsNoTracking()
            .Where(a => a.TenantId == tenantId && ids.Contains(a.ImplementAssetId))
            .Select(a => new
            {
                a.ImplementAssetId,
                HasImplementMaster = a.ImplementMasterId.HasValue,
                ActiveMaster = a.ImplementMasterId.HasValue
                    ? _context.ImplementationMasters
                        .Where(m => (m.TenantId == tenantId || m.TenantId == 0) &&
                                    m.ImplementationMasterId == a.ImplementMasterId.Value &&
                                    m.IsActive)
                        .Select(m => new { m.VehicleTypeId })
                        .FirstOrDefault()
                    : null
            })
            .ToListAsync(ct);

        foreach (var row in rows)
        {
            if (!row.HasImplementMaster)
            {
                foreach (var vtId in vtIds)
                    result[vtId].Add(row.ImplementAssetId);
            }
            else if (row.ActiveMaster != null)
            {
                if (!row.ActiveMaster.VehicleTypeId.HasValue)
                {
                    foreach (var vtId in vtIds)
                        result[vtId].Add(row.ImplementAssetId);
                }
                else if (result.TryGetValue(row.ActiveMaster.VehicleTypeId.Value, out var set))
                {
                    set.Add(row.ImplementAssetId);
                }
            }
        }

        return result;
    }

    public async Task<RateCardReferenceValidationResult> ValidateRateCardReferencesAsync(
        long tenantId,
        long? vehicleTypeId,
        long? vehicleId,
        long? implementMasterId,
        long? implementAssetId,
        long? customerId,
        CancellationToken ct = default)
    {
        var check = await _context.TablesList
            .AsNoTracking()
            .Select(_ => new
            {
                VehicleTypeExists = !vehicleTypeId.HasValue || _context.VehicleTypes.Any(t =>
                    (t.TenantId == tenantId || t.TenantId == 0) &&
                    t.VehicleTypeId == vehicleTypeId.Value &&
                    t.Status != VehicleMasterStatus.Deleted),
                VehicleExists = !vehicleId.HasValue || _context.Vehicles.Any(v =>
                    v.TenantId == tenantId && v.VehicleId == vehicleId.Value),
                ImplementMasterExists = !implementMasterId.HasValue || _context.ImplementationMasters.Any(m =>
                    (m.TenantId == tenantId || m.TenantId == 0) && m.ImplementationMasterId == implementMasterId.Value),
                ImplementAssetExists = !implementAssetId.HasValue || _context.ImplementAssets.Any(i =>
                    i.TenantId == tenantId && i.ImplementAssetId == implementAssetId.Value),
                CustomerExists = !customerId.HasValue || _context.Users.Any(u =>
                    u.TenantId == tenantId &&
                    u.UserId == customerId.Value &&
                    u.IsActive &&
                    u.UserRoleMappings.Any(m =>
                        m.TenantId == tenantId &&
                        m.IsActive &&
                        m.Role != null &&
                        m.Role.IsActive &&
                        (m.Role.RoleName.ToLower().Contains("customer") ||
                         m.Role.RoleName.ToLower().Contains("client"))))
            })
            .FirstAsync(ct);

        return new RateCardReferenceValidationResult(
            check.VehicleTypeExists,
            check.VehicleExists,
            check.ImplementMasterExists,
            check.ImplementAssetExists,
            check.CustomerExists);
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
