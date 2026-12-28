using System.Globalization;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public partial class AiWritePreviewService
{
    private async Task<AiWritePreviewOutcome> PrepareCreateJobAsync(
        AiPermissionSnapshot permissions, long convId, AiToolDescriptor tool, Dictionary<string, object?> args, CancellationToken ct)
    {
        var customerId = AiSecurityHelper.TryGetLong(args, "customerId");
        var customerName = AiSecurityHelper.TryGetString(args, "customerName");
        var vehicleIdArg = AiSecurityHelper.TryGetLong(args, "vehicleId");
        var vehicleNumberArg = AiSecurityHelper.TryGetString(args, "vehicleNumber");
        var jobStartDate = AiSecurityHelper.TryGetDateOnly(args, "jobStartDate") ?? IstToday();
        var jobEndDateArg = AiSecurityHelper.TryGetDateOnly(args, "jobEndDate");
        var numberOfDaysArg = AiSecurityHelper.TryGetLong(args, "numberOfDays");
        var workLocation = AiSecurityHelper.TryGetString(args, "workLocation");
        var unitStr = AiSecurityHelper.TryGetString(args, "unitType");
        var quantity = AiSecurityHelper.TryGetDecimal(args, "quantity");
        var ratePerUnit = AiSecurityHelper.TryGetDecimal(args, "ratePerUnit");
        var implementAssetId = AiSecurityHelper.TryGetLong(args, "implementAssetId");
        var initialImplementAssetId = implementAssetId;
        var implementName = AiSecurityHelper.TryGetString(args, "implementName");
        var crewUserId = AiSecurityHelper.TryGetLong(args, "crewUserId");
        var crewName = AiSecurityHelper.TryGetString(args, "crewName");
        var startReading = AiSecurityHelper.TryGetDecimal(args, "startReading");
        var endReading = AiSecurityHelper.TryGetDecimal(args, "endReading");
        var statusStr = AiSecurityHelper.TryGetString(args, "jobStatus");
        var notes = AiSecurityHelper.TryGetString(args, "notes");

        if (ValidateLength(workLocation, 255, "Work location") is { } wlErr)
            return ValidationError(wlErr);
        if (ValidateLength(notes, 1000, "Job notes") is { } jnErr)
            return ValidationError(jnErr);
        if (startReading is < 0m || endReading is < 0m)
            return ValidationError("Start reading and End reading cannot be negative.");
        if (startReading.HasValue && endReading.HasValue && endReading.Value < startReading.Value)
            return ValidationError($"End reading ({endReading.Value:0.##}) cannot be less than Start reading ({startReading.Value:0.##}).");
        if (!TryParseStrictEnum<JobStatusType>(statusStr, JobStatusType.Scheduled, out var jobStatus))
            return ValidationError("Invalid job status. Use Scheduled, In_Progress, or Completed.");
        if (jobStatus == JobStatusType.Cancelled)
            return ValidationError("New jobs cannot be created directly as Cancelled.");
        if (jobStatus == JobStatusType.Completed && startReading.HasValue && !endReading.HasValue)
            return ValidationError("End reading is required when creating a Completed job with a Start reading.");
        if (jobStatus == JobStatusType.Scheduled && jobStartDate < IstToday())
            return ValidationError("Scheduled Date cannot be earlier than today.");

        if (jobEndDateArg.HasValue && jobEndDateArg.Value < jobStartDate)
            return ValidationError("JobEndDate cannot be earlier than JobStartDate.");
        if (numberOfDaysArg is < 1 or > 31)
            return ValidationError("Number of days (`numberOfDays`) must be between 1 and 31.");

        var effectiveEndDate = jobEndDateArg ?? (numberOfDaysArg.HasValue ? jobStartDate.AddDays((int)numberOfDaysArg.Value - 1) : jobStartDate);
        var dayCount = effectiveEndDate.DayNumber - jobStartDate.DayNumber + 1;
        if (dayCount > 31)
            return ValidationError("Multi-day job creation via AI is limited to 31 days at a time.");

        var resolvedCustomerLabel = customerName;
        if (!customerId.HasValue || customerId.Value <= 0)
        {
            if (string.IsNullOrWhiteSpace(customerName))
                return new AiWritePreviewOutcome(false, false, true, "Which customer / client is this rental job for?", null, new());

            var custRes = await _jobService.GetCustomersAsync(permissions.TenantId, new PaginationFilterDto
            {
                TenantId = permissions.TenantId,
                Search = customerName,
                PageSize = 8
            }, ct);
            var matches = custRes.Data?.Items ?? Array.Empty<CustomerDropdownDto>();
            if (matches.Count == 0)
                return new AiWritePreviewOutcome(false, false, false,
                    $"No active customer found matching '{customerName}'. Please add the client first (e.g., 'Add client {customerName} 9876543210').", null, new());
            if (matches.Count > 1)
            {
                return new AiWritePreviewOutcome(false, false, true, "Multiple customers matched. Select the exact customer:", null,
                    matches.Select(c => new AiClarificationOptionDto { Label = $"{c.Name} ({c.PhoneNo})", Value = $"Use customerId {c.UserId} ({c.Name})" }).ToList());
            }
            customerId = matches[0].UserId;
            resolvedCustomerLabel = matches[0].Name;
        }
        else if (string.IsNullOrWhiteSpace(resolvedCustomerLabel))
        {
            resolvedCustomerLabel = $"Customer #{customerId.Value}";
        }

        var (vehicleId, resolvedVehicleNum, vehIssue) = await ResolveVehicleAsync(
            permissions.TenantId, vehicleIdArg, vehicleNumberArg, $"Create job for {resolvedCustomerLabel}", ct);
        if (vehIssue != null)
            return vehIssue;
        if (!vehicleId.HasValue)
            return new AiWritePreviewOutcome(false, false, true, "Which tractor / vehicle is assigned to this job?", null, new());

        var setupRes = await _jobService.GetVehicleSetupAsync(permissions.TenantId, vehicleId.Value, implementAssetId, customerId, ct);
        if (!setupRes.Success || setupRes.Data == null)
            return new AiWritePreviewOutcome(false, false, false, setupRes.Message ?? "Unable to load vehicle setup.", null, new());

        var setup = setupRes.Data;
        var resolvedVehicleLabel = setup.VehicleNumber;

        var vehDetailsRes = await _vehicleService.GetByIdAsync(setup.VehicleId, permissions.TenantId);
        if (vehDetailsRes.Success && vehDetailsRes.Data != null &&
            (vehDetailsRes.Data.VehicleStatus == Status.Inactive || vehDetailsRes.Data.VehicleStatus == Status.Maintenance))
        {
            return ValidationError($"Vehicle {resolvedVehicleLabel} is currently {vehDetailsRes.Data.VehicleStatus} and cannot be assigned to a job.");
        }

        if (jobStatus == JobStatusType.Scheduled)
        {
            var existingOnRange = await _jobService.GetAllAsync(permissions.TenantId, new JobFilterDto
            {
                TenantId = permissions.TenantId,
                VehicleId = setup.VehicleId,
                FromDate = jobStartDate.ToDateTime(TimeOnly.MinValue),
                ToDate = effectiveEndDate.ToDateTime(TimeOnly.MinValue),
                PageSize = 40
            }, ct);
            for (var d = 0; d < dayCount; d++)
            {
                var checkDate = jobStartDate.AddDays(d);
                var conflict = (existingOnRange.Data?.Items ?? Array.Empty<JobDto>()).FirstOrDefault(j =>
                    j.JobStatus is JobStatusType.Scheduled or JobStatusType.In_Progress &&
                    j.VehicleLogs.Any(vl => vl.VehicleId == setup.VehicleId && vl.WorkDate == checkDate));
                if (conflict != null)
                    return ValidationError($"Vehicle {resolvedVehicleLabel} is already scheduled on {checkDate:yyyy-MM-dd} ({conflict.JobKey}).");
            }
        }

        string? resolvedImplementLabel = null;
        if (setup.IsImplement && !implementAssetId.HasValue)
        {
            var avail = setup.Implements.Where(i => i.Status == Status.Active || i.Status == Status.Available).ToList();
            if (!string.IsNullOrWhiteSpace(implementName))
            {
                var impMatches = setup.Implements
                    .Where(i => (i.Name?.Contains(implementName, StringComparison.OrdinalIgnoreCase) ?? false)
                                || (i.ImplementationName?.Contains(implementName, StringComparison.OrdinalIgnoreCase) ?? false)
                                || i.ImplementCode.Contains(implementName, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (impMatches.Count == 1)
                {
                    implementAssetId = impMatches[0].ImplementAssetId;
                    resolvedImplementLabel = impMatches[0].Name ?? impMatches[0].ImplementCode;
                }
                else if (impMatches.Count > 1)
                {
                    return new AiWritePreviewOutcome(false, false, true, "Multiple implements matched. Select one:", null,
                        impMatches.Select(i => new AiClarificationOptionDto { Label = $"{i.ImplementCode} ({i.Name ?? i.ImplementationName})", Value = $"Use implementAssetId {i.ImplementAssetId}" }).ToList());
                }
                else
                {
                    return avail.Count > 0
                        ? new AiWritePreviewOutcome(false, false, true, $"No compatible active implement matching '{implementName}' was found for {resolvedVehicleLabel}. Pick an available implement:", null,
                            avail.Select(i => new AiClarificationOptionDto { Label = $"{i.ImplementCode} ({i.Name ?? i.ImplementationName})", Value = $"Use implementAssetId {i.ImplementAssetId}" }).ToList())
                        : ValidationError($"No compatible active implement matching '{implementName}' was found for {resolvedVehicleLabel}.");
                }
            }
            else if (avail.Count == 1)
            {
                implementAssetId = avail[0].ImplementAssetId;
                resolvedImplementLabel = avail[0].Name ?? avail[0].ImplementCode;
            }
            else
            {
                return avail.Count > 0
                    ? new AiWritePreviewOutcome(false, false, true, $"Vehicle {resolvedVehicleLabel} requires an implement. Pick one:", null,
                        avail.Select(i => new AiClarificationOptionDto { Label = $"{i.ImplementCode} ({i.Name ?? i.ImplementationName})", Value = $"Use implementAssetId {i.ImplementAssetId}" }).ToList())
                    : new AiWritePreviewOutcome(false, false, false, $"Vehicle {resolvedVehicleLabel} requires a compatible implement, and none are active/available.", null, new());
            }
        }
        else if (!setup.IsImplement)
        {
            implementAssetId = null;
        }

        if (!initialImplementAssetId.HasValue && implementAssetId.HasValue)
        {
            var refreshedSetup = await _jobService.GetVehicleSetupAsync(permissions.TenantId, vehicleId.Value, implementAssetId, customerId, ct);
            if (refreshedSetup.Success && refreshedSetup.Data != null)
                setup = refreshedSetup.Data;
        }

        if (!TryParseStrictEnum<UnitsType>(unitStr, UnitsType.Hours, out var unitType))
            return ValidationError("Invalid unit type. Use Hours, Days, Kilometers, Trip, Load, Acre, Ton, Bag, Feet, or Fixed.");

        if ((quantity == null || quantity.Value <= 0) &&
            startReading.HasValue && endReading.HasValue && endReading.Value > startReading.Value &&
            unitType is UnitsType.Hours or UnitsType.Kilometers)
        {
            quantity = endReading.Value - startReading.Value;
        }

        var unitMatchedRate = setup.RateCards
            .SelectMany(rc => rc.Items.Select(item => new { rc.RateCardId, item }))
            .FirstOrDefault(x => x.item.UnitType == unitType);
        var matchingRate = unitMatchedRate
            ?? (string.IsNullOrWhiteSpace(unitStr)
                ? setup.RateCards.SelectMany(rc => rc.Items.Select(item => new { rc.RateCardId, item })).FirstOrDefault()
                : null);

        long? rateCardId = null;
        if (ratePerUnit.HasValue && ratePerUnit.Value < 0m)
            return ValidationError("Rate per unit cannot be negative.");

        if ((!ratePerUnit.HasValue || ratePerUnit.Value <= 0) && matchingRate != null)
        {
            rateCardId = matchingRate.RateCardId;
            ratePerUnit = matchingRate.item.UnitRate;
            if (string.IsNullOrWhiteSpace(unitStr))
                unitType = matchingRate.item.UnitType;
        }
        else if (matchingRate != null && matchingRate.item.UnitType == unitType && ratePerUnit == matchingRate.item.UnitRate)
        {
            rateCardId = matchingRate.RateCardId;
        }

        var targetDesc = string.IsNullOrWhiteSpace(resolvedImplementLabel)
            ? resolvedVehicleLabel
            : $"{resolvedVehicleLabel} + {resolvedImplementLabel}";

        if (quantity == null || quantity.Value <= 0)
        {
            var missingRateHint = (ratePerUnit == null || ratePerUnit.Value <= 0) && matchingRate == null
                ? " No matching rate card was found, so also share the rate/amount per unit or add a rate card first."
                : string.Empty;
            return new AiWritePreviewOutcome(false, false, true,
                $"To create a job for {resolvedCustomerLabel} on {targetDesc}, specify the worked quantity (e.g. 4 Hours, 1 Trip, 3 Acres).{missingRateHint}",
                null, new());
        }

        if (ratePerUnit == null || ratePerUnit.Value <= 0)
        {
            var availRateUnits = setup.RateCards
                .SelectMany(rc => rc.Items.Select(i => $"{i.UnitType}: ₹{i.UnitRate:N2}"))
                .Distinct()
                .ToList();
            var rateReason = availRateUnits.Count > 0
                ? $"{targetDesc} only has rate cards for [{string.Join(", ", availRateUnits)}], not {unitType}."
                : $"No rate card is configured for {targetDesc} ({unitType}).";

            var clarifyOpts = new List<AiClarificationOptionDto>();
            if (permissions.HasPermission("rate_cards", "Create"))
            {
                var rcPrompt = string.IsNullOrWhiteSpace(resolvedImplementLabel)
                    ? $"Add rate card {resolvedVehicleLabel} {unitType}"
                    : $"Add rate card {resolvedVehicleLabel} {resolvedImplementLabel} {unitType}";
                clarifyOpts.Add(new AiClarificationOptionDto
                {
                    Label = $"Add Rate Card first ({targetDesc} · {unitType})",
                    Value = rcPrompt
                });
            }

            return new AiWritePreviewOutcome(
                false, false, true,
                $"{rateReason} Before creating this job for {resolvedCustomerLabel} ({quantity.Value:0.##} {unitType}), please enter the rate/amount per {unitType} (e.g. 1500) OR add a Rate Card first:",
                null,
                clarifyOpts);
        }

        if (rateCardId.HasValue && matchingRate is { item: { IsMandatory: true, MinUnits: > 0 } } &&
            quantity.Value < matchingRate.item.MinUnits.Value)
        {
            return ValidationError($"Quantity ({quantity.Value:0.##}) cannot be less than the mandatory minimum {matchingRate.item.MinUnits.Value:0.##} {matchingRate.item.UnitType} on the matched rate card.");
        }

        long crewRoleId = 4;
        string? resolvedCrewLabel = null;
        if ((!crewUserId.HasValue || crewUserId.Value <= 0) && !string.IsNullOrWhiteSpace(crewName))
        {
            var crewRes = await _jobService.GetCrewCandidatesAsync(permissions.TenantId, crewName, ct);
            var matches = crewRes.Data ?? Array.Empty<CrewCandidateDropdownDto>();
            if (matches.Count > 1)
            {
                return new AiWritePreviewOutcome(false, false, true, "Multiple drivers matched. Select the driver:", null,
                    matches.Select(c => new AiClarificationOptionDto { Label = c.Name, Value = $"Assign crewUserId {c.UserId} ({c.Name})" }).ToList());
            }
            if (matches.Count == 1)
            {
                crewUserId = matches[0].UserId;
                crewRoleId = matches[0].SuggestedRoleId > 0 ? matches[0].SuggestedRoleId : 4;
                resolvedCrewLabel = matches[0].Name;
            }
        }

        var perDayAmount = Math.Round(quantity.Value * ratePerUnit.Value, 2, MidpointRounding.AwayFromZero);
        var totalAmount = Math.Round(perDayAmount * dayCount, 2, MidpointRounding.AwayFromZero);
        var payload = new
        {
            CustomerId = customerId.Value,
            JobStartDate = jobStartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            JobEndDate = dayCount > 1 || jobEndDateArg.HasValue ? effectiveEndDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null,
            DayCount = dayCount,
            WorkLocation = workLocation,
            VehicleId = setup.VehicleId,
            ImplementAssetId = implementAssetId,
            RateCardId = rateCardId,
            UnitType = (int)unitType,
            Quantity = quantity.Value,
            RatePerUnit = ratePerUnit.Value,
            BillingDescription = $"{unitType} billing via TRAMS AI",
            CrewUserId = crewUserId,
            CrewRoleId = crewRoleId,
            StartReading = startReading,
            EndReading = endReading,
            JobStatus = (int)jobStatus,
            Notes = notes
        };

        var dateLabel = dayCount > 1
            ? $"{jobStartDate:yyyy-MM-dd} → {effectiveEndDate:yyyy-MM-dd} ({dayCount} days)"
            : jobStartDate.ToString("yyyy-MM-dd");
        var billingLabel = dayCount > 1
            ? $"{dayCount} days × {quantity.Value:0.##} {unitType} × ₹{ratePerUnit.Value:N2} = ₹{totalAmount:N2}"
            : $"{quantity.Value:0.##} {unitType} × ₹{ratePerUnit.Value:N2} = ₹{totalAmount:N2}";

        var changes = new List<AiFieldDiffDto>
        {
            new() { Field = "Customer", Before = "-", After = resolvedCustomerLabel! },
            new() { Field = "Vehicle", Before = "-", After = resolvedVehicleLabel },
            new() { Field = dayCount > 1 ? "Date Range" : "Work Date", Before = "-", After = dateLabel },
            new() { Field = "Billing", Before = "-", After = billingLabel },
            new() { Field = "Status", Before = "-", After = jobStatus.ToString() }
        };
        if (!string.IsNullOrWhiteSpace(resolvedImplementLabel))
            changes.Add(new() { Field = "Implement", Before = "-", After = resolvedImplementLabel });
        if (!string.IsNullOrWhiteSpace(workLocation))
            changes.Add(new() { Field = "Location", Before = "-", After = workLocation });
        if (!string.IsNullOrWhiteSpace(resolvedCrewLabel))
            changes.Add(new() { Field = "Driver / Crew", Before = "-", After = resolvedCrewLabel });

        return await PersistProposalAsync(
            permissions, convId, tool, "Job", null, $"{resolvedCustomerLabel} · {resolvedVehicleLabel}",
            $"Create {jobStatus} job for {resolvedCustomerLabel} with {resolvedVehicleLabel} (₹{totalAmount:N2}) {(dayCount > 1 ? $"from {jobStartDate:yyyy-MM-dd} to {effectiveEndDate:yyyy-MM-dd}" : $"on {jobStartDate:yyyy-MM-dd}")}",
            payload, changes, ct);
    }
}
