using System.Globalization;
using System.Text.Json;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public partial class AiWritePreviewService
{
    private async Task<AiWritePreviewOutcome> PrepareUpdateJobAsync(
        AiPermissionSnapshot permissions, long convId, AiToolDescriptor tool, Dictionary<string, object?> args, CancellationToken ct)
    {
        var jobId = AiSecurityHelper.TryGetLong(args, "jobId");
        var jobKey = AiSecurityHelper.TryGetString(args, "jobKey");
        var customerName = AiSecurityHelper.TryGetString(args, "customerName");
        var newStartDateArg = AiSecurityHelper.TryGetDateOnly(args, "jobStartDate");
        var newEndDateArg = AiSecurityHelper.TryGetDateOnly(args, "jobEndDate");
        var addDays = AiSecurityHelper.TryGetLong(args, "addDays");
        var workLocationArg = AiSecurityHelper.TryGetString(args, "workLocation");
        var statusStr = AiSecurityHelper.TryGetString(args, "jobStatus");
        var unitStr = AiSecurityHelper.TryGetString(args, "unitType");
        var quantityArg = AiSecurityHelper.TryGetDecimal(args, "quantity");
        var rateArg = AiSecurityHelper.TryGetDecimal(args, "ratePerUnit");
        var vehicleNumberArg = AiSecurityHelper.TryGetString(args, "vehicleNumber");
        var implementNameArg = AiSecurityHelper.TryGetString(args, "implementName");
        var crewNameArg = AiSecurityHelper.TryGetString(args, "crewName");
        var startReadingArg = AiSecurityHelper.TryGetDecimal(args, "startReading");
        var endReadingArg = AiSecurityHelper.TryGetDecimal(args, "endReading");
        var notesArg = AiSecurityHelper.TryGetString(args, "notes");

        var explicitDates = new List<DateOnly>();
        if (args.TryGetValue("workDates", out var rawDates) && rawDates is JsonElement je && je.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in je.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && DateOnly.TryParse(item.GetString(), CultureInfo.InvariantCulture, out var parsedD))
                    explicitDates.Add(parsedD);
            }
        }

        if (ValidateLength(workLocationArg, 255, "Work location") is { } wlErr)
            return ValidationError(wlErr);
        if (ValidateLength(notesArg, 1000, "Job notes") is { } nErr)
            return ValidationError(nErr);
        if (addDays is < 1 or > 31)
            return ValidationError("Additional days (`addDays`) must be between 1 and 31.");
        if (quantityArg is <= 0m)
            return ValidationError("Quantity must be greater than 0.");
        if (rateArg is < 0m)
            return ValidationError("Rate per unit cannot be negative.");
        if (startReadingArg is < 0m || endReadingArg is < 0m)
            return ValidationError("Start reading and End reading cannot be negative.");
        if (startReadingArg.HasValue && endReadingArg.HasValue && endReadingArg.Value < startReadingArg.Value)
            return ValidationError($"End reading ({endReadingArg.Value:0.##}) cannot be less than Start reading ({startReadingArg.Value:0.##}).");

        JobStatusType? requestedStatus = null;
        if (!string.IsNullOrWhiteSpace(statusStr))
        {
            if (!TryParseStrictEnum<JobStatusType>(statusStr, JobStatusType.Scheduled, out var parsedSt))
                return ValidationError("Invalid job status. Use Scheduled, In_Progress, Completed, or Cancelled.");
            requestedStatus = parsedSt;
        }

        UnitsType? requestedUnit = null;
        if (!string.IsNullOrWhiteSpace(unitStr))
        {
            if (!TryParseStrictEnum<UnitsType>(unitStr, UnitsType.Hours, out var parsedUnit))
                return ValidationError("Invalid unit type. Use Hours, Days, Kilometers, Trip, Load, Acre, Ton, Bag, Feet, or Fixed.");
            requestedUnit = parsedUnit;
        }

        if (!jobId.HasValue)
        {
            var search = !string.IsNullOrWhiteSpace(jobKey) ? jobKey.Trim() : customerName?.Trim();
            if (string.IsNullOrWhiteSpace(search))
                return new AiWritePreviewOutcome(false, false, true, "Which Job Order (e.g. JOB-0005) or Customer should be updated?", null, new());

            var found = await _jobService.GetAllAsync(permissions.TenantId, new JobFilterDto
            {
                TenantId = permissions.TenantId, Search = search, PageSize = 8
            }, ct);
            var matches = (found.Data?.Items ?? Array.Empty<JobDto>()).ToList();
            if (matches.Count == 0)
                return ValidationError($"No job order found matching '{search}'.");
            if (!string.IsNullOrWhiteSpace(jobKey))
            {
                var exact = matches.FirstOrDefault(j => string.Equals(j.JobKey, jobKey.Trim(), StringComparison.OrdinalIgnoreCase));
                if (exact != null) jobId = exact.JobId;
            }
            if (!jobId.HasValue && matches.Count > 1)
            {
                return new AiWritePreviewOutcome(false, false, true, "Multiple matching jobs found. Select the job to update:", null,
                    matches.Select(j => new AiClarificationOptionDto
                    {
                        Label = $"{j.JobKey} — {j.CustomerName ?? "Client"} ({j.JobStartDate:yyyy-MM-dd}, {j.JobStatusLabel})",
                        Value = $"Update jobId {j.JobId} ({j.JobKey})"
                    }).ToList());
            }
            jobId ??= matches[0].JobId;
        }

        var jobRes = await _jobService.GetByIdAsync(permissions.TenantId, jobId.Value, ct);
        if (!jobRes.Success || jobRes.Data == null)
            return ValidationError($"Job #{jobId.Value} was not found.");

        var job = jobRes.Data;
        if (job.JobStatus == JobStatusType.Cancelled)
            return ValidationError($"Cancelled job {job.JobKey} cannot be modified.");

        var targetStatus = requestedStatus ?? job.JobStatus;
        if (targetStatus == JobStatusType.Cancelled)
        {
            if (job.PaidAmount > 0m)
                return ValidationError($"Cannot cancel job {job.JobKey} because payments have already been recorded.");
            if (job.VehicleLogs.SelectMany(l => l.CrewAssignments).Any(c => c.IsSettled))
                return ValidationError($"Cannot cancel job {job.JobKey} because crew wages have already been settled.");
        }

        var templateLog = job.VehicleLogs.LastOrDefault();
        if (templateLog == null)
            return ValidationError($"Job {job.JobKey} has no vehicle logs to update.");

        var existingDates = job.VehicleLogs.Select(l => l.WorkDate).ToHashSet();
        var effectiveStartDate = newStartDateArg ?? job.JobStartDate;
        var currentMaxDate = job.VehicleLogs.Max(l => l.WorkDate);
        var effectiveEndDate = newEndDateArg ?? job.JobEndDate;

        var datesToAdd = new List<DateOnly>();
        if (addDays.HasValue)
        {
            var baseLast = effectiveEndDate ?? currentMaxDate;
            for (var d = 1; d <= addDays.Value; d++)
            {
                var candidate = baseLast.AddDays(d);
                if (!existingDates.Contains(candidate) && !datesToAdd.Contains(candidate))
                    datesToAdd.Add(candidate);
            }
            effectiveEndDate = baseLast.AddDays((int)addDays.Value);
        }

        if (newEndDateArg.HasValue)
        {
            if (newEndDateArg.Value < effectiveStartDate)
                return ValidationError("JobEndDate cannot be earlier than JobStartDate.");

            if (newEndDateArg.Value > currentMaxDate)
            {
                var span = newEndDateArg.Value.DayNumber - currentMaxDate.DayNumber;
                if (span > 31)
                    return ValidationError("Extending a job via AI is limited to 31 added days at a time.");
                for (var d = 1; d <= span; d++)
                {
                    var candidate = currentMaxDate.AddDays(d);
                    if (!existingDates.Contains(candidate) && !datesToAdd.Contains(candidate))
                        datesToAdd.Add(candidate);
                }
            }
        }

        foreach (var d in explicitDates.OrderBy(x => x))
        {
            if (!existingDates.Contains(d) && !datesToAdd.Contains(d))
                datesToAdd.Add(d);
        }

        if (datesToAdd.Count > 31)
            return ValidationError("Cannot add more than 31 daily logs in a single update.");

        if (datesToAdd.Count > 0)
        {
            var maxAdded = datesToAdd.Max();
            var minAdded = datesToAdd.Min();
            if (!effectiveEndDate.HasValue || maxAdded > effectiveEndDate.Value)
                effectiveEndDate = maxAdded;
            if (minAdded < effectiveStartDate)
                effectiveStartDate = minAdded;
        }

        if (effectiveEndDate.HasValue && effectiveEndDate.Value < effectiveStartDate)
            return ValidationError("JobEndDate cannot be earlier than JobStartDate.");

        long? overrideVehicleId = null;
        string? overrideVehicleNum = null;
        if (!string.IsNullOrWhiteSpace(vehicleNumberArg))
        {
            var (vId, vLabel, vIssue) = await ResolveVehicleAsync(
                permissions.TenantId, null, vehicleNumberArg, $"Update {job.JobKey}", ct);
            if (vIssue != null) return vIssue;
            overrideVehicleId = vId;
            overrideVehicleNum = vLabel;
        }

        var logVehicleId = overrideVehicleId ?? templateLog.VehicleId;
        if (datesToAdd.Count > 0 || overrideVehicleId.HasValue)
        {
            var vehCheck = await _vehicleService.GetByIdAsync(logVehicleId, permissions.TenantId);
            if (vehCheck.Success && vehCheck.Data != null &&
                (vehCheck.Data.VehicleStatus == Status.Inactive || vehCheck.Data.VehicleStatus == Status.Maintenance))
            {
                return ValidationError($"Vehicle {vehCheck.Data.VehicleNumber} is currently {vehCheck.Data.VehicleStatus}.");
            }
        }

        long? overrideImplementId = templateLog.ImplementAssetId;
        if (!string.IsNullOrWhiteSpace(implementNameArg))
        {
            var (impId, _, impIssue) = await ResolveImplementAssetAsync(
                permissions.TenantId, null, implementNameArg, $"Update {job.JobKey}", ct);
            if (impIssue != null) return impIssue;
            overrideImplementId = impId;
        }

        if (targetStatus == JobStatusType.Scheduled)
        {
            var today = IstToday();
            foreach (var d in datesToAdd)
            {
                if (d < today)
                    return ValidationError($"Cannot schedule added date {d:yyyy-MM-dd} earlier than today.");
            }
            if (datesToAdd.Count > 0)
            {
                var conflictRes = await _jobService.GetAllAsync(permissions.TenantId, new JobFilterDto
                {
                    TenantId = permissions.TenantId,
                    VehicleId = logVehicleId,
                    FromDate = datesToAdd.Min().ToDateTime(TimeOnly.MinValue),
                    ToDate = datesToAdd.Max().ToDateTime(TimeOnly.MinValue),
                    PageSize = 40
                }, ct);
                foreach (var d in datesToAdd)
                {
                    var conflict = (conflictRes.Data?.Items ?? Array.Empty<JobDto>()).FirstOrDefault(j =>
                        j.JobId != job.JobId &&
                        j.JobStatus is JobStatusType.Scheduled or JobStatusType.In_Progress &&
                        j.VehicleLogs.Any(vl => vl.VehicleId == logVehicleId && vl.WorkDate == d));
                    if (conflict != null)
                        return ValidationError($"Vehicle {overrideVehicleNum ?? templateLog.VehicleNumber ?? $"#{logVehicleId}"} is already scheduled on {d:yyyy-MM-dd} ({conflict.JobKey}).");
                }
            }
        }

        var finalStartReading = startReadingArg ?? templateLog.StartReading;
        var finalEndReading = endReadingArg ?? templateLog.EndReading;
        if (finalStartReading.HasValue && finalEndReading.HasValue && finalEndReading.Value < finalStartReading.Value)
            return ValidationError($"End reading ({finalEndReading.Value:0.##}) cannot be less than Start reading ({finalStartReading.Value:0.##}).");

        if (targetStatus == JobStatusType.Completed && datesToAdd.Count == 0 && !endReadingArg.HasValue &&
            job.VehicleLogs.Any(l => l.StartReading.HasValue && !l.EndReading.HasValue && !(l.StartTime.HasValue && l.EndTime.HasValue)))
        {
            return ValidationError($"Cannot mark {job.JobKey} Completed because a vehicle log has Start Reading without End Reading. Include endReading to complete.");
        }

        long? overrideCrewId = null;
        long? overrideCrewRoleId = null;
        if (!string.IsNullOrWhiteSpace(crewNameArg))
        {
            var crewRes = await _jobService.GetCrewCandidatesAsync(permissions.TenantId, crewNameArg, ct);
            var matches = crewRes.Data ?? Array.Empty<CrewCandidateDropdownDto>();
            if (matches.Count > 1)
            {
                return new AiWritePreviewOutcome(false, false, true, "Multiple drivers matched. Select the crew member:", null,
                    matches.Select(c => new AiClarificationOptionDto { Label = c.Name, Value = $"Assign crewUserId {c.UserId} to {job.JobKey}" }).ToList());
            }
            if (matches.Count == 1)
            {
                overrideCrewId = matches[0].UserId;
                overrideCrewRoleId = matches[0].SuggestedRoleId > 0 ? matches[0].SuggestedRoleId : 4L;
            }
        }

        var templateBill = templateLog.BillingItems.FirstOrDefault();
        var addedUnit = requestedUnit ?? templateBill?.UnitType ?? UnitsType.Hours;
        var addedQty = quantityArg ?? templateBill?.Quantity ?? 1m;
        var addedRate = rateArg ?? templateBill?.RatePerUnit ?? 0m;
        var addedPerDayAmt = Math.Round(addedQty * addedRate, 2, MidpointRounding.AwayFromZero);

        var existingUpdatedTotal = job.SubtotalAmount + job.AdditionalAmount;
        if (quantityArg.HasValue || rateArg.HasValue || requestedUnit.HasValue)
        {
            var updatedFirstAmt = Math.Round((quantityArg ?? templateBill?.Quantity ?? 1m) * (rateArg ?? templateBill?.RatePerUnit ?? 0m), 2, MidpointRounding.AwayFromZero);
            var templateFirstAmt = templateBill?.Amount ?? 0m;
            existingUpdatedTotal = existingUpdatedTotal - templateFirstAmt + updatedFirstAmt;
        }
        var projectedTotal = existingUpdatedTotal + (datesToAdd.Count * addedPerDayAmt);

        var payload = new
        {
            JobId = job.JobId,
            JobStartDate = effectiveStartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            JobEndDate = effectiveEndDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            WorkLocation = workLocationArg ?? job.WorkLocation,
            JobStatus = (int)targetStatus,
            Notes = notesArg ?? job.Notes,
            AddedWorkDates = datesToAdd.Select(d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).ToList(),
            TemplateVehicleId = logVehicleId,
            TemplateImplementAssetId = overrideImplementId,
            TemplateRateCardId = templateLog.RateCardId,
            UnitType = requestedUnit.HasValue ? (int?)requestedUnit.Value : null,
            AddedUnitType = (int)addedUnit,
            Quantity = quantityArg,
            AddedQuantity = addedQty,
            RatePerUnit = rateArg,
            AddedRatePerUnit = addedRate,
            StartReading = startReadingArg,
            EndReading = endReadingArg,
            OverrideCrewUserId = overrideCrewId,
            OverrideCrewRoleId = overrideCrewRoleId
        };

        var changes = new List<AiFieldDiffDto>();
        if (effectiveStartDate != job.JobStartDate)
            changes.Add(new() { Field = "Start Date", Before = job.JobStartDate.ToString("yyyy-MM-dd"), After = effectiveStartDate.ToString("yyyy-MM-dd") });
        if (effectiveEndDate != job.JobEndDate)
            changes.Add(new() { Field = "End Date", Before = job.JobEndDate?.ToString("yyyy-MM-dd") ?? job.JobStartDate.ToString("yyyy-MM-dd"), After = effectiveEndDate?.ToString("yyyy-MM-dd") ?? "-" });
        if (datesToAdd.Count > 0)
            changes.Add(new() { Field = "Added Days", Before = $"{job.VehicleLogs.Count} day(s)", After = $"+{datesToAdd.Count} day(s): {string.Join(", ", datesToAdd.Select(d => d.ToString("dd MMM")))}" });
        if (targetStatus != job.JobStatus)
            changes.Add(new() { Field = "Status", Before = job.JobStatusLabel, After = targetStatus.ToString() });
        if (!string.IsNullOrWhiteSpace(workLocationArg) && !string.Equals(workLocationArg, job.WorkLocation, StringComparison.Ordinal))
            changes.Add(new() { Field = "Location", Before = job.WorkLocation ?? "-", After = workLocationArg });
        if (startReadingArg.HasValue || endReadingArg.HasValue)
            changes.Add(new() { Field = "Readings", Before = $"{templateLog.StartReading?.ToString("0.##") ?? "-"} → {templateLog.EndReading?.ToString("0.##") ?? "-"}", After = $"{finalStartReading?.ToString("0.##") ?? "-"} → {finalEndReading?.ToString("0.##") ?? "-"}" });
        if (projectedTotal != job.TotalAmount)
            changes.Add(new() { Field = "Estimated Total", Before = $"₹{job.TotalAmount:N2}", After = $"₹{projectedTotal:N2}" });
        if (changes.Count == 0)
            changes.Add(new() { Field = "Job Details", Before = job.JobKey, After = notesArg ?? "Updated notes/schedule" });

        return await PersistProposalAsync(
            permissions, convId, tool, "Job", job.JobId, job.JobKey,
            $"Update {job.JobKey} ({job.CustomerName ?? "Client"}): {(datesToAdd.Count > 0 ? $"+{datesToAdd.Count} day(s), " : string.Empty)}Total ₹{projectedTotal:N2} ({targetStatus})",
            payload, changes, ct);
    }
}
