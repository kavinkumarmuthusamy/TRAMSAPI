using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Financials;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;
using TRAMSAPI.Infrastructure.Persistence;

namespace TRAMSAPI.Infrastructure.Repositories;

public partial class FinancialRepository
{
    // ── Reports ───────────────────────────────────────────────────────────────
    public async Task<DashboardSummaryDto> GetDashboardSummaryAsync(long tenantId, CancellationToken ct = default)
    {
        const string sql = @"
SELECT
    (SELECT COUNT(*)::bigint FROM trams.tb_trams_vehicle WHERE tenant_id = @tid AND is_delete = false) AS ""TotalVehicles"",
    (SELECT COUNT(*)::bigint FROM trams.tb_trams_driver_operator_detail WHERE tenant_id = @tid AND is_delete = false AND is_active = true) AS ""ActiveDrivers"",
    j.""TotalJobs"",
    j.""TotalJobAmount"",
    p.""TotalCollected"",
    p.""TotalDiscount"",
    (SELECT COALESCE(SUM(amount), 0) FROM trams.tb_trams_expense WHERE tenant_id = @tid AND is_delete = false) AS ""TotalExpenses"",
    (SELECT COUNT(*)::bigint FROM trams.tb_trams_vehicle_maintenance_record WHERE tenant_id = @tid AND is_delete = false) AS ""MaintenanceCount""
FROM (
    SELECT COUNT(*)::bigint AS ""TotalJobs"", COALESCE(SUM(total_amount), 0) AS ""TotalJobAmount""
    FROM trams.tb_trams_job
    WHERE tenant_id = @tid AND is_delete = false AND job_status != 4
) j
CROSS JOIN (
    SELECT COALESCE(SUM(p.collected_amount), 0) AS ""TotalCollected"", COALESCE(SUM(COALESCE(p.discount, 0)), 0) AS ""TotalDiscount""
    FROM trams.tb_trams_job_payment p
    INNER JOIN trams.tb_trams_job jb ON jb.job_id = p.job_id AND jb.tenant_id = p.tenant_id
    WHERE p.tenant_id = @tid AND p.is_delete = false AND jb.is_delete = false AND jb.job_status != 4
) p";

        var row = await _context.Database
            .SqlQueryRaw<DashboardSummaryRawRow>(sql, new NpgsqlParameter("tid", tenantId))
            .SingleAsync(ct);

        var pending = Math.Max(0m, row.TotalJobAmount - row.TotalCollected - row.TotalDiscount);

        return new DashboardSummaryDto
        {
            TotalVehicles = (int)row.TotalVehicles,
            ActiveDrivers = (int)row.ActiveDrivers,
            TotalJobs = (int)row.TotalJobs,
            TotalJobRevenue = row.TotalJobAmount,
            TotalCollectedPayments = row.TotalCollected,
            PendingReceivables = pending,
            TotalExpenses = row.TotalExpenses,
            MaintenanceRecordsCount = (int)row.MaintenanceCount,
            NetOperatingBalance = row.TotalCollected - row.TotalExpenses
        };
    }

    public async Task<PagedResultDto<FinancialReportRowDto>> GetFinancialReportAsync(
        long tenantId,
        ReportFilterDto filter,
        CancellationToken ct = default)
    {
        var jobsQuery = _context.Jobs
            .AsNoTracking()
            .Where(j => j.TenantId == tenantId && j.JobStatus != JobStatusType.Cancelled);

        if (filter.FromDate.HasValue)
            jobsQuery = jobsQuery.Where(j => j.JobStartDate >= filter.FromDate.Value);

        if (filter.ToDate.HasValue)
            jobsQuery = jobsQuery.Where(j => j.JobStartDate <= filter.ToDate.Value);

        if (filter.NormalizedSearch is { } s)
        {
            jobsQuery = jobsQuery.Where(j =>
                j.JobKey.ToLower().Contains(s) ||
                j.VehicleLogs.Any(l =>
                    (l.Vehicle != null && l.Vehicle.VehicleNumber.ToLower().Contains(s)) ||
                    l.CrewAssignments.Any(c => c.User != null && c.User.Name.ToLower().Contains(s))));
        }

        var pageQuery = jobsQuery
            .OrderByDescending(j => j.JobStartDate)
            .ThenByDescending(j => j.JobId)
            .Skip((filter.NormalizedPageNumber - 1) * filter.NormalizedPageSize)
            .Take(filter.NormalizedPageSize)
            .Select(j => new FinancialReportProjection
            {
                JobId = j.JobId,
                JobKey = j.JobKey,
                JobDate = j.JobStartDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
                JobAmount = j.SubtotalAmount,
                WaitingCharges = j.AdditionalAmount
            });

        var (projected, totalCount) = await PagedQueryHelper.ExecutePagedAsync(
            jobsQuery,
            pageQuery,
            filter.NormalizedPageNumber,
            ct);

        if (projected.Count == 0)
            return PagedResultDto<FinancialReportRowDto>.Create(Array.Empty<FinancialReportRowDto>(), totalCount, filter.NormalizedPageNumber, filter.NormalizedPageSize);

        var jobIds = projected.Select(p => p.JobId).ToArray();
        var vehiclesByJob = new Dictionary<long, List<string>>();
        var crewByJob = new Dictionary<long, List<string>>();
        var paymentsByJob = new Dictionary<long, (decimal Collected, decimal Discount, bool HasFullyPaid)>();

        var conn = (NpgsqlConnection)_context.Database.GetDbConnection();
        var shouldClose = conn.State != ConnectionState.Open;
        if (shouldClose)
            await conn.OpenAsync(ct);

        try
        {
            await using var batch = conn.CreateBatch();
            batch.Transaction = _context.Database.CurrentTransaction?.GetDbTransaction() as NpgsqlTransaction;

            var cmdVehicles = batch.CreateBatchCommand();
            cmdVehicles.CommandText = @"
SELECT DISTINCT l.job_id, v.vehicle_number
FROM trams.tb_trams_job_vehicle_log l
INNER JOIN trams.tb_trams_vehicle v ON v.vehicle_id = l.vehicle_id
WHERE l.tenant_id = @tid AND l.is_delete = false AND v.is_delete = false AND l.job_id = ANY(@jobIds)
ORDER BY l.job_id, v.vehicle_number;";
            cmdVehicles.Parameters.AddWithValue("tid", tenantId);
            cmdVehicles.Parameters.AddWithValue("jobIds", jobIds);
            batch.BatchCommands.Add(cmdVehicles);

            var cmdCrew = batch.CreateBatchCommand();
            cmdCrew.CommandText = @"
SELECT DISTINCT l.job_id, u.name
FROM trams.tb_trams_job_crew_assignment c
INNER JOIN trams.tb_trams_job_vehicle_log l ON l.job_vehicle_log_id = c.job_vehicle_log_id
INNER JOIN trams.tb_trams_user u ON u.user_id = c.user_id
WHERE c.tenant_id = @tid AND c.is_delete = false AND l.is_delete = false AND u.is_delete = false AND l.job_id = ANY(@jobIds)
ORDER BY l.job_id, u.name;";
            cmdCrew.Parameters.AddWithValue("tid", tenantId);
            cmdCrew.Parameters.AddWithValue("jobIds", jobIds);
            batch.BatchCommands.Add(cmdCrew);

            var cmdPayments = batch.CreateBatchCommand();
            cmdPayments.CommandText = @"
SELECT job_id,
       COALESCE(SUM(collected_amount), 0),
       COALESCE(SUM(COALESCE(discount, 0)), 0),
       COALESCE(BOOL_OR(settlement_status = 1), false)
FROM trams.tb_trams_job_payment
WHERE tenant_id = @tid AND is_delete = false AND job_id = ANY(@jobIds)
GROUP BY job_id;";
            cmdPayments.Parameters.AddWithValue("tid", tenantId);
            cmdPayments.Parameters.AddWithValue("jobIds", jobIds);
            batch.BatchCommands.Add(cmdPayments);

            await using var reader = await batch.ExecuteReaderAsync(ct);

            while (await reader.ReadAsync(ct))
            {
                var jId = reader.GetInt64(0);
                var vn = reader.GetString(1);
                if (!vehiclesByJob.TryGetValue(jId, out var list))
                {
                    list = new List<string>();
                    vehiclesByJob[jId] = list;
                }
                list.Add(vn);
            }

            if (await reader.NextResultAsync(ct))
            {
                while (await reader.ReadAsync(ct))
                {
                    var jId = reader.GetInt64(0);
                    var name = reader.GetString(1);
                    if (!crewByJob.TryGetValue(jId, out var list))
                    {
                        list = new List<string>();
                        crewByJob[jId] = list;
                    }
                    list.Add(name);
                }
            }

            if (await reader.NextResultAsync(ct))
            {
                while (await reader.ReadAsync(ct))
                {
                    paymentsByJob[reader.GetInt64(0)] = (
                        reader.GetDecimal(1),
                        reader.GetDecimal(2),
                        reader.GetBoolean(3));
                }
            }
        }
        finally
        {
            if (shouldClose)
                await conn.CloseAsync();
        }

        var rows = projected.Select(item =>
        {
            paymentsByJob.TryGetValue(item.JobId, out var pay);
            var gross = item.JobAmount + item.WaitingCharges;
            var balance = Math.Max(0m, gross - pay.Collected - pay.Discount);
            var status = pay.HasFullyPaid || (gross > 0 && balance == 0)
                ? "Fully Paid"
                : pay.Collected > 0
                    ? "Partially Paid"
                    : "Pending";

            return new FinancialReportRowDto
            {
                JobKey = item.JobKey,
                JobDate = item.JobDate,
                VehicleNumber = vehiclesByJob.TryGetValue(item.JobId, out var vns) && vns.Count > 0 ? string.Join(", ", vns) : null,
                DriverName = crewByJob.TryGetValue(item.JobId, out var cns) && cns.Count > 0 ? string.Join(", ", cns) : null,
                JobAmount = item.JobAmount,
                WaitingCharges = item.WaitingCharges,
                CollectedAmount = pay.Collected,
                Discount = pay.Discount,
                BalanceAmount = balance,
                SettlementStatus = status
            };
        }).ToList();

        return PagedResultDto<FinancialReportRowDto>.Create(rows, totalCount, filter.NormalizedPageNumber, filter.NormalizedPageSize);
    }

    private sealed class DashboardSummaryRawRow
    {
        public long TotalVehicles { get; set; }
        public long ActiveDrivers { get; set; }
        public long TotalJobs { get; set; }
        public decimal TotalJobAmount { get; set; }
        public decimal TotalCollected { get; set; }
        public decimal TotalDiscount { get; set; }
        public decimal TotalExpenses { get; set; }
        public long MaintenanceCount { get; set; }
    }

    private sealed class FinancialReportProjection
    {
        public long JobId { get; init; }
        public required string JobKey { get; init; }
        public DateTime JobDate { get; init; }
        public decimal JobAmount { get; init; }
        public decimal WaitingCharges { get; init; }
    }

}
