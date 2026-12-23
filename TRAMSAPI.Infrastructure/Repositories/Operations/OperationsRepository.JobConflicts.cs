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

}
