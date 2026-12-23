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

}
