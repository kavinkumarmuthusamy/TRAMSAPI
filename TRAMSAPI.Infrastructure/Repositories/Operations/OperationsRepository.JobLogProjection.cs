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
    private async Task<Dictionary<long, IReadOnlyList<JobVehicleLogDto>>> LoadVehicleLogDtosByJobIdsAsync(
        long tenantId,
        IReadOnlyCollection<long> jobIds,
        CancellationToken ct)
    {
        if (jobIds.Count == 0)
            return new Dictionary<long, IReadOnlyList<JobVehicleLogDto>>();

        var jobIdArray = jobIds.Distinct().ToArray();

        if (!_context.Database.IsRelational())
        {
            var inMemLogs = await _context.JobVehicleLogs
                .AsNoTracking()
                .Where(l => l.TenantId == tenantId && jobIdArray.Contains(l.JobId))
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
                    BillingItems = l.BillingItems.Select(b => new JobBillingItemDto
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
                    }).ToList(),
                    WaitingCharges = l.AdditionalJobs.Select(w => new JobWaitingChargeDto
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
                    }).ToList(),
                    CrewAssignments = l.CrewAssignments.Select(c => new JobCrewAssignmentDto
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
                    }).ToList()
                })
                .ToListAsync(ct);

            return inMemLogs
                .GroupBy(l => l.JobId)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<JobVehicleLogDto>)g.ToList());
        }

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
