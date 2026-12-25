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
        var workLocation = AiSecurityHelper.TryGetString(args, "workLocation");
        var unitStr = AiSecurityHelper.TryGetString(args, "unitType");
        var quantity = AiSecurityHelper.TryGetDecimal(args, "quantity");
        var ratePerUnit = AiSecurityHelper.TryGetDecimal(args, "ratePerUnit");
        var implementAssetId = AiSecurityHelper.TryGetLong(args, "implementAssetId");
        var implementName = AiSecurityHelper.TryGetString(args, "implementName");
        var crewUserId = AiSecurityHelper.TryGetLong(args, "crewUserId");
        var crewName = AiSecurityHelper.TryGetString(args, "crewName");
        var startReading = AiSecurityHelper.TryGetDecimal(args, "startReading");
        var endReading = AiSecurityHelper.TryGetDecimal(args, "endReading");
        var statusStr = AiSecurityHelper.TryGetString(args, "jobStatus") ?? "Scheduled";
        var notes = AiSecurityHelper.TryGetString(args, "notes");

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
                return new AiWritePreviewOutcome(false, false, false, $"No active customer found matching '{customerName}'.", null, new());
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

        if (!Enum.TryParse<UnitsType>(unitStr, true, out var unitType))
            unitType = UnitsType.Hours;

        long? rateCardId = null;
        var matchingRate = setup.RateCards
            .SelectMany(rc => rc.Items.Select(item => new { rc.RateCardId, item }))
            .FirstOrDefault(x => x.item.UnitType == unitType)
            ?? setup.RateCards
                .SelectMany(rc => rc.Items.Select(item => new { rc.RateCardId, item }))
                .FirstOrDefault();

        if ((!ratePerUnit.HasValue || ratePerUnit.Value <= 0) && matchingRate != null)
        {
            rateCardId = matchingRate.RateCardId;
            ratePerUnit = matchingRate.item.UnitRate;
            if (string.IsNullOrWhiteSpace(unitStr))
                unitType = matchingRate.item.UnitType;
        }

        if (quantity == null || quantity.Value <= 0 || ratePerUnit == null || ratePerUnit.Value <= 0)
        {
            return new AiWritePreviewOutcome(false, false, true,
                $"To create a job for {resolvedCustomerLabel} on {resolvedVehicleLabel}, specify the worked quantity (e.g. hours/days/trips) and rate per unit.",
                null, new());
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

        if (!Enum.TryParse<JobStatusType>(statusStr, true, out var jobStatus))
            jobStatus = JobStatusType.Scheduled;

        var totalAmount = Math.Round(quantity.Value * ratePerUnit.Value, 2, MidpointRounding.AwayFromZero);
        var payload = new
        {
            CustomerId = customerId.Value,
            JobStartDate = jobStartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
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

        var changes = new List<AiFieldDiffDto>
        {
            new() { Field = "Customer", Before = "-", After = resolvedCustomerLabel! },
            new() { Field = "Vehicle", Before = "-", After = resolvedVehicleLabel },
            new() { Field = "Work Date", Before = "-", After = jobStartDate.ToString("yyyy-MM-dd") },
            new() { Field = "Billing", Before = "-", After = $"{quantity.Value:0.##} {unitType} × ₹{ratePerUnit.Value:N2} = ₹{totalAmount:N2}" },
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
            $"Create {jobStatus} job for {resolvedCustomerLabel} with {resolvedVehicleLabel} (₹{totalAmount:N2}) on {jobStartDate:yyyy-MM-dd}",
            payload, changes, ct);
    }
}
