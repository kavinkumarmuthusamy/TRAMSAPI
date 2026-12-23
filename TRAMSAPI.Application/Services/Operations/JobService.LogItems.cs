using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Application.Services;

public partial class JobService
{
    private static (ServiceResult<JobDto>? Error, List<JobBillingItem>? Items, decimal LineTotal) BuildBillingItems(
        long tenantId,
        int logNum,
        UpsertJobVehicleLogRequest logReq,
        JobVehicleLog? matchedExistingLog,
        RateCard? selectedRateCard)
    {
        if (logReq.BillingItems == null || logReq.BillingItems.Count == 0)
            return (ServiceResult<JobDto>.BadRequest($"Vehicle log #{logNum} must contain at least one billing item."), null, 0m);

        var existingBillingById = matchedExistingLog?.BillingItems.ToDictionary(b => b.JobBillingItemId) ?? new Dictionary<long, JobBillingItem>();
        var seenBillingIds = new HashSet<long>();
        var billingItems = new List<JobBillingItem>(logReq.BillingItems.Count);

        foreach (var b in logReq.BillingItems)
        {
            if (b.JobBillingItemId.HasValue)
            {
                if (matchedExistingLog == null || !existingBillingById.ContainsKey(b.JobBillingItemId.Value))
                    return (ServiceResult<JobDto>.BadRequest($"Vehicle log #{logNum}: Billing item {b.JobBillingItemId.Value} does not belong to this vehicle log."), null, 0m);
                if (!seenBillingIds.Add(b.JobBillingItemId.Value))
                    return (ServiceResult<JobDto>.BadRequest($"Vehicle log #{logNum}: Duplicate JobBillingItemId {b.JobBillingItemId.Value}."), null, 0m);
            }

            if (selectedRateCard != null)
            {
                var matchingRateItem = selectedRateCard.Items.FirstOrDefault(ri => !ri.IsDelete && ri.ChargeType == b.ChargeType && ri.UnitType == b.UnitType);
                if (matchingRateItem is { IsMandatory: true, MinUnits: > 0 } && b.Quantity < matchingRateItem.MinUnits.Value)
                    return (ServiceResult<JobDto>.BadRequest($"Vehicle log #{logNum}: {b.ChargeType} ({b.UnitType}) requires at least {matchingRateItem.MinUnits.Value} minimum units."), null, 0m);
            }

            var lineAmt = Math.Round(b.Quantity * b.RatePerUnit, 2, MidpointRounding.AwayFromZero);
            billingItems.Add(new JobBillingItem
            {
                JobBillingItemId = b.JobBillingItemId ?? 0,
                TenantId = tenantId,
                ChargeType = b.ChargeType,
                UnitType = b.UnitType,
                Quantity = b.Quantity,
                RatePerUnit = b.RatePerUnit,
                Amount = lineAmt,
                Description = NormalizeOptional(b.Description)
            });
        }

        var lineTotal = billingItems.Sum(b => b.Amount);

        if (selectedRateCard != null)
        {
            var mandatoryGroups = selectedRateCard.Items
                .Where(ri => !ri.IsDelete && ri.IsMandatory)
                .GroupBy(ri => ri.ChargeType);

            foreach (var group in mandatoryGroups)
            {
                var satisfied = billingItems.Any(b =>
                    b.ChargeType == group.Key &&
                    group.Any(ri => ri.UnitType == b.UnitType));

                if (!satisfied)
                {
                    return (ServiceResult<JobDto>.BadRequest(
                        $"Vehicle log #{logNum}: Rate card '{selectedRateCard.RateCardName}' requires a mandatory {group.Key} billing item."),
                        null, 0m);
                }
            }
        }

        return (null, billingItems, lineTotal);
    }

    private static (ServiceResult<JobDto>? Error, List<JobCrewAssignment>? Crew) BuildCrewAssignments(
        long tenantId,
        long actorUserId,
        DateTime now,
        int logNum,
        UpsertJobVehicleLogRequest logReq,
        JobVehicleLog? matchedExistingLog,
        Vehicle vehicle,
        HashSet<long> activeUsers,
        HashSet<long> validCrewRoles,
        IReadOnlyList<SalaryConfig> salaryConfigs,
        List<JobBillingItem> billingItems,
        decimal lineTotal)
    {
        var existingCrewById = matchedExistingLog?.CrewAssignments.ToDictionary(c => c.JobCrewId) ?? new Dictionary<long, JobCrewAssignment>();
        var seenCrewIds = new HashSet<long>();
        var seenCrewRoleKeys = new HashSet<(long UserId, long RoleId)>();

        var crewEntities = new List<JobCrewAssignment>(logReq.CrewAssignments.Count);
        foreach (var c in logReq.CrewAssignments)
        {
            if (c.JobCrewId.HasValue)
            {
                if (matchedExistingLog == null || !existingCrewById.ContainsKey(c.JobCrewId.Value))
                    return (ServiceResult<JobDto>.BadRequest($"Vehicle log #{logNum}: Crew assignment {c.JobCrewId.Value} does not belong to this vehicle log."), null);
                if (!seenCrewIds.Add(c.JobCrewId.Value))
                    return (ServiceResult<JobDto>.BadRequest($"Vehicle log #{logNum}: Duplicate JobCrewId {c.JobCrewId.Value}."), null);
            }

            if (!seenCrewRoleKeys.Add((c.UserId, c.RoleId)))
                return (ServiceResult<JobDto>.BadRequest($"Vehicle log #{logNum}: Duplicate crew assignment for user {c.UserId} with role {c.RoleId}."), null);

            if (!activeUsers.Contains(c.UserId))
                return (ServiceResult<JobDto>.NotFound($"Crew user {c.UserId} not found or inactive (log #{logNum})."), null);

            JobCrewAssignment? existingCrew = null;
            if (c.JobCrewId.HasValue)
                existingCrewById.TryGetValue(c.JobCrewId.Value, out existingCrew);

            var keepingSettledCrewRole = existingCrew is { IsSettled: true } && existingCrew.RoleId == c.RoleId;
            if (!keepingSettledCrewRole && !validCrewRoles.Contains(c.RoleId))
                return (ServiceResult<JobDto>.NotFound($"Crew role {c.RoleId} not found or inactive (log #{logNum})."), null);

            var resolved = SalaryRuleResolver.Resolve(
                salaryConfigs,
                c.UserId,
                c.RoleId,
                vehicle.VehicleId,
                vehicle.VehicleTypeId,
                logReq.ImplementAssetId,
                logReq.WorkDate);

            long? salaryConfigId = c.SalaryConfigId ?? (resolved.Matched ? resolved.SalaryConfigId : null);
            decimal bataAllowance = Math.Round(c.BataAllowance ?? (resolved.Matched ? resolved.DefaultBata : 0m), 2, MidpointRounding.AwayFromZero);

            decimal earnedAmount;
            if (c.EarnedAmount.HasValue)
            {
                earnedAmount = Math.Round(c.EarnedAmount.Value, 2, MidpointRounding.AwayFromZero);
            }
            else if (resolved.Matched)
            {
                var workedUnits = SalaryRuleResolver.InferWorkedUnitsIfNeeded(resolved.SalaryBasis, 0m, billingItems);
                earnedAmount = SalaryRuleResolver.CalculateEarnedAmount(resolved.SalaryBasis, resolved.RateApplied, workedUnits, lineTotal);
            }
            else
            {
                earnedAmount = 0m;
            }

            if (existingCrew is { IsSettled: true })
            {
                if (existingCrew.UserId != c.UserId ||
                    existingCrew.RoleId != c.RoleId ||
                    (c.EarnedAmount.HasValue && earnedAmount != existingCrew.EarnedAmount) ||
                    (c.BataAllowance.HasValue && bataAllowance != (existingCrew.BataAllowance ?? 0m)))
                {
                    return (ServiceResult<JobDto>.Conflict($"Vehicle log #{logNum}: Crew assignment #{existingCrew.JobCrewId} is already settled and cannot change staff or wage amounts."), null);
                }
            }

            crewEntities.Add(new JobCrewAssignment
            {
                JobCrewId = c.JobCrewId ?? 0,
                TenantId = tenantId,
                UserId = c.UserId,
                RoleId = c.RoleId,
                SalaryConfigId = existingCrew?.IsSettled == true ? existingCrew.SalaryConfigId : salaryConfigId,
                EarnedAmount = existingCrew?.IsSettled == true ? existingCrew.EarnedAmount : earnedAmount,
                BataAllowance = existingCrew?.IsSettled == true ? existingCrew.BataAllowance : bataAllowance,
                IsSettled = existingCrew?.IsSettled ?? false,
                CreatedAt = existingCrew?.CreatedAt ?? now,
                CreatedBy = existingCrew?.CreatedBy ?? actorUserId
            });
        }

        if (matchedExistingLog != null)
        {
            var settledOmitted = matchedExistingLog.CrewAssignments.FirstOrDefault(oldCrew => oldCrew.IsSettled && !seenCrewIds.Contains(oldCrew.JobCrewId));
            if (settledOmitted != null)
                return (ServiceResult<JobDto>.Conflict($"Vehicle log #{logNum}: Cannot remove crew assignment #{settledOmitted.JobCrewId} because it has already been settled."), null);
        }

        return (null, crewEntities);
    }

    private static (ServiceResult<JobDto>? Error, List<AdditionalJob>? WaitingCharges) BuildWaitingCharges(
        long tenantId,
        long actorUserId,
        DateTime now,
        int logNum,
        Job? existingJob,
        JobVehicleLog? matchedExistingLog,
        UpsertJobVehicleLogRequest logReq,
        RateCard? selectedRateCard)
    {
        var existingWaitingById = matchedExistingLog?.AdditionalJobs
            .Where(w => !w.IsDelete)
            .ToDictionary(w => w.WaitingId) ?? new Dictionary<long, AdditionalJob>();
        var seenWaitingIds = new HashSet<long>();
        var waitingEntities = new List<AdditionalJob>(logReq.WaitingCharges?.Count ?? 0);

        if (logReq.WaitingCharges == null)
            return (null, waitingEntities);

        for (var wIdx = 0; wIdx < logReq.WaitingCharges.Count; wIdx++)
        {
            var wReq = logReq.WaitingCharges[wIdx];
            var wNum = wIdx + 1;

            if (wReq.WaitingId.HasValue)
            {
                if (matchedExistingLog == null || !existingWaitingById.ContainsKey(wReq.WaitingId.Value))
                    return (ServiceResult<JobDto>.BadRequest($"Vehicle log #{logNum}: Waiting charge {wReq.WaitingId.Value} does not belong to this vehicle log."), null);
                if (!seenWaitingIds.Add(wReq.WaitingId.Value))
                    return (ServiceResult<JobDto>.BadRequest($"Vehicle log #{logNum}: Duplicate WaitingId {wReq.WaitingId.Value}."), null);
            }

            if (wReq.WaitingEndTime < wReq.WaitingStartTime)
                return (ServiceResult<JobDto>.BadRequest($"Vehicle log #{logNum}, Waiting #{wNum}: WaitingEndTime cannot be earlier than WaitingStartTime."), null);

            decimal waitingAmount;
            if (wReq.Amount.HasValue)
            {
                waitingAmount = Math.Round(wReq.Amount.Value, 2, MidpointRounding.AwayFromZero);
            }
            else if (selectedRateCard?.WaitingChargePerHour is > 0)
            {
                var hours = (decimal)(wReq.WaitingEndTime - wReq.WaitingStartTime).TotalHours;
                waitingAmount = Math.Round(hours * selectedRateCard.WaitingChargePerHour.Value, 2, MidpointRounding.AwayFromZero);
            }
            else
            {
                return (ServiceResult<JobDto>.BadRequest($"Vehicle log #{logNum}, Waiting #{wNum}: Amount is required when WaitingChargePerHour is not configured on the rate card."), null);
            }

            AdditionalJob? existingWaiting = null;
            if (wReq.WaitingId.HasValue)
                existingWaitingById.TryGetValue(wReq.WaitingId.Value, out existingWaiting);

            waitingEntities.Add(new AdditionalJob
            {
                WaitingId = wReq.WaitingId ?? 0,
                TenantId = tenantId,
                JobId = existingJob?.JobId ?? 0,
                JobVehicleLogId = matchedExistingLog?.JobVehicleLogId,
                WaitingStartTime = wReq.WaitingStartTime.ToUniversalTime(),
                WaitingEndTime = wReq.WaitingEndTime.ToUniversalTime(),
                Amount = waitingAmount,
                Reason = NormalizeOptional(wReq.Reason),
                CreatedAt = existingWaiting?.CreatedAt ?? now,
                CreatedBy = existingWaiting?.CreatedBy ?? actorUserId
            });
        }

        return (null, waitingEntities);
    }
}
