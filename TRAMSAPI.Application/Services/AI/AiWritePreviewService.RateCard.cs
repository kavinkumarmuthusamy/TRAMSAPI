using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Application.Interfaces;

namespace TRAMSAPI.Application.Services;

public partial class AiWritePreviewService
{
    private const string RateCardGuidancePrompt =
        "To add a new rate card in TRAMS, share any ONE required target + 1 or more rate lines:\n\n" +
        "1. **Applies To (any 1 required)**: **Vehicle Type** (Tractor, Lorry, Train), **Specific Vehicle / Asset** (AB12CD3456 or Express 12674), **Implement Category** (Plough Unit, Loader Bucket), or **Implement Asset** (EQP-101)\n" +
        "2. **Paired Implement / Vehicle** *(optional — e.g., Tractor + Plough Unit; skip if only 1 target)*\n" +
        "3. **Client / Customer Name** *(optional — leave out for General / All Customers)*\n" +
        "4. **Billing Rate Lines (1, 2 or more)**: e.g. `Hours 1000` or `Hours 1000, Acre 1500, Waiting 200`";

    private async Task<AiWritePreviewOutcome> PrepareCreateRateCardAsync(
        AiPermissionSnapshot permissions, long convId, AiToolDescriptor tool, Dictionary<string, object?> args, CancellationToken ct)
    {
        var rateCardNameArg = AiSecurityHelper.TryGetString(args, "rateCardName");
        var targetQueryArg = AiSecurityHelper.TryGetString(args, "targetQuery");
        var vehicleIdArg = AiSecurityHelper.TryGetLong(args, "vehicleId");
        var vehicleNumberArg = AiSecurityHelper.TryGetString(args, "vehicleNumber");
        var vehicleTypeIdArg = AiSecurityHelper.TryGetLong(args, "vehicleTypeId");
        var vehicleTypeNameArg = AiSecurityHelper.TryGetString(args, "vehicleTypeName");
        var implMasterIdArg = AiSecurityHelper.TryGetLong(args, "implementMasterId");
        var implCategoryArg = AiSecurityHelper.TryGetString(args, "implementCategory")
                              ?? AiSecurityHelper.TryGetString(args, "implementMasterName");
        var implAssetIdArg = AiSecurityHelper.TryGetLong(args, "implementAssetId");
        var implNameArg = AiSecurityHelper.TryGetString(args, "implementName");
        var customerIdArg = AiSecurityHelper.TryGetLong(args, "customerId");
        var customerNameArg = AiSecurityHelper.TryGetString(args, "customerName");
        var waitingCharge = AiSecurityHelper.TryGetDecimal(args, "waitingChargePerHour");
        var description = AiSecurityHelper.TryGetString(args, "description");

        long? vehicleId = null;
        string? resolvedVehicleLabel = null;
        long? vehicleTypeId = null;
        string? resolvedVehicleTypeLabel = null;
        long? implementMasterId = null;
        string? resolvedImplCategoryLabel = null;
        long? implementAssetId = null;
        string? resolvedImplAssetLabel = null;

        if (vehicleIdArg is > 0 || !IsSkipToken(vehicleNumberArg))
        {
            var (vId, vLabel, vIssue) = await ResolveRateCardVehicleAsync(
                permissions.TenantId, vehicleIdArg, vehicleNumberArg, ct);
            if (vIssue != null) return vIssue;
            vehicleId = vId;
            resolvedVehicleLabel = vLabel;
        }

        if (!vehicleId.HasValue && (vehicleTypeIdArg is > 0 || !IsSkipToken(vehicleTypeNameArg)))
        {
            var (vtId, vtLabel, vtIssue) = await ResolveRateCardVehicleTypeAsync(
                permissions.TenantId, vehicleTypeIdArg, vehicleTypeNameArg, ct);
            if (vtIssue != null) return vtIssue;
            vehicleTypeId = vtId;
            resolvedVehicleTypeLabel = vtLabel;
        }

        if (implMasterIdArg is > 0 || !IsSkipToken(implCategoryArg))
        {
            var (imId, imLabel, aId, aLabel, imIssue) = await ResolveRateCardImplementCategoryWithAssetFallbackAsync(
                permissions.TenantId, implMasterIdArg, implCategoryArg, ct);
            if (imIssue != null) return imIssue;
            implementMasterId = imId;
            resolvedImplCategoryLabel = imLabel;
            implementAssetId = aId;
            resolvedImplAssetLabel = aLabel;
        }

        if (!implementMasterId.HasValue && !implementAssetId.HasValue && (implAssetIdArg is > 0 || !IsSkipToken(implNameArg)))
        {
            var (iaId, iaLabel, fallbackMasterId, fallbackMasterLabel, iaIssue) =
                await ResolveRateCardImplementAssetOrMasterAsync(permissions.TenantId, implAssetIdArg, implNameArg, ct);
            if (iaIssue != null) return iaIssue;
            implementAssetId = iaId;
            resolvedImplAssetLabel = iaLabel;
            implementMasterId = fallbackMasterId;
            resolvedImplCategoryLabel ??= fallbackMasterLabel;
        }

        if (!vehicleId.HasValue && !vehicleTypeId.HasValue && !implementMasterId.HasValue && !implementAssetId.HasValue
            && !IsSkipToken(targetQueryArg))
        {
            var resolved = await ResolveGenericRateCardTargetAsync(permissions.TenantId, targetQueryArg!, ct);
            if (resolved.Error != null) return resolved.Error;
            vehicleId = resolved.VehicleId;
            vehicleTypeId = resolved.VehicleTypeId;
            implementMasterId = resolved.MasterId;
            implementAssetId = resolved.AssetId;
            resolvedVehicleLabel = resolved.VehLabel;
            resolvedVehicleTypeLabel = resolved.VtLabel;
            resolvedImplCategoryLabel = resolved.MasterLabel;
            resolvedImplAssetLabel = resolved.AssetLabel;
        }

        var hasTarget = vehicleId.HasValue || vehicleTypeId.HasValue || implementMasterId.HasValue || implementAssetId.HasValue;
        if (waitingCharge is < 0m)
            return ValidationError("Waiting charge per hour cannot be negative.");

        if (ValidateLength(description, 500, "Description") is { } rcLenErr)
            return ValidationError(rcLenErr);

        var rateLines = ExtractRateLineSpecs(args, out var hasInvalidLine);
        if (hasInvalidLine)
            return ValidationError("Every rate unit line must have a valid positive rate (> 0) and non-negative minimum units.");

        if (!hasTarget || rateLines.Count == 0)
        {
            return new AiWritePreviewOutcome(false, false, true, RateCardGuidancePrompt, null, new());
        }

        var duplicateLine = rateLines
            .GroupBy(r => (r.ChargeType, r.UnitType))
            .FirstOrDefault(g => g.Count() > 1);
        if (duplicateLine != null)
            return ValidationError($"Duplicate rate line for {duplicateLine.Key.ChargeType} ({duplicateLine.Key.UnitType}). Use distinct charge or unit types.");

        long? customerId = null;
        var customerLabel = "General (All Customers)";
        if (customerIdArg is > 0)
        {
            var custRes = await _jobService.GetCustomersAsync(permissions.TenantId, new PaginationFilterDto
            {
                TenantId = permissions.TenantId,
                PageSize = 100
            }, ct);
            var matched = custRes.Data?.Items.FirstOrDefault(c => c.UserId == customerIdArg.Value);
            if (matched == null)
                return new AiWritePreviewOutcome(false, false, false, $"Customer #{customerIdArg.Value} was not found.", null, new());
            customerId = matched.UserId;
            customerLabel = matched.Name;
        }
        else if (!string.IsNullOrWhiteSpace(customerNameArg) && !IsGeneralCustomerToken(customerNameArg))
        {
            var custRes = await _jobService.GetCustomersAsync(permissions.TenantId, new PaginationFilterDto
            {
                TenantId = permissions.TenantId,
                Search = customerNameArg.Trim(),
                PageSize = 8
            }, ct);
            var matches = custRes.Data?.Items ?? Array.Empty<CustomerDropdownDto>();
            if (matches.Count == 0)
                return new AiWritePreviewOutcome(false, false, false, $"No active customer found matching '{customerNameArg}'. Leave client empty or say General for standard rate.", null, new());
            if (matches.Count > 1)
            {
                return new AiWritePreviewOutcome(false, false, true, "Multiple clients matched. Select the client (or say General):", null,
                    matches.Select(c => new AiClarificationOptionDto
                    {
                        Label = $"{c.Name} ({c.PhoneNo})",
                        Value = $"Create rate card for customerId {c.UserId} ({c.Name})"
                    }).ToList());
            }
            customerId = matches[0].UserId;
            customerLabel = matches[0].Name;
        }

        var targetParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(resolvedVehicleLabel)) targetParts.Add(resolvedVehicleLabel);
        else if (!string.IsNullOrWhiteSpace(resolvedVehicleTypeLabel)) targetParts.Add(resolvedVehicleTypeLabel);
        if (!string.IsNullOrWhiteSpace(resolvedImplCategoryLabel)) targetParts.Add(resolvedImplCategoryLabel);
        else if (!string.IsNullOrWhiteSpace(resolvedImplAssetLabel)) targetParts.Add(resolvedImplAssetLabel);
        var targetLabel = string.Join(" · ", targetParts);

        var unitSummarySuffix = rateLines.Count == 1
            ? rateLines[0].UnitType.ToString()
            : string.Join(" + ", rateLines.Select(r => r.UnitType.ToString()));

        var rateCardName = !string.IsNullOrWhiteSpace(rateCardNameArg)
            ? rateCardNameArg.Trim()
            : $"{targetLabel} ({unitSummarySuffix})";
        if (rateCardName.Length > 150)
            rateCardName = rateCardName[..150];

        var firstLine = rateLines[0];
        var payload = new
        {
            RateCardName = rateCardName,
            VehicleTypeId = vehicleTypeId,
            VehicleId = vehicleId,
            ImplementMasterId = implementMasterId,
            ImplementAssetId = implementAssetId,
            CustomerId = customerId,
            WaitingChargePerHour = waitingCharge,
            ChargeType = (int)firstLine.ChargeType,
            UnitType = (int)firstLine.UnitType,
            RatePerUnit = firstLine.UnitRate,
            MinUnits = firstLine.MinUnits,
            Items = rateLines.Select(r => new
            {
                ChargeType = (int)r.ChargeType,
                UnitType = (int)r.UnitType,
                UnitRate = r.UnitRate,
                MinUnits = r.MinUnits
            }).ToList(),
            Description = description
        };

        var changes = new List<AiFieldDiffDto>
        {
            new() { Field = "Rate Card Name", Before = "-", After = rateCardName }
        };
        if (!string.IsNullOrWhiteSpace(resolvedVehicleLabel))
            changes.Add(new() { Field = "Vehicle", Before = "-", After = resolvedVehicleLabel });
        else if (!string.IsNullOrWhiteSpace(resolvedVehicleTypeLabel))
            changes.Add(new() { Field = "Vehicle Type", Before = "-", After = resolvedVehicleTypeLabel });
        if (!string.IsNullOrWhiteSpace(resolvedImplCategoryLabel))
            changes.Add(new() { Field = "Implement Category", Before = "-", After = resolvedImplCategoryLabel });
        if (!string.IsNullOrWhiteSpace(resolvedImplAssetLabel))
            changes.Add(new() { Field = "Implement Asset", Before = "-", After = resolvedImplAssetLabel });
        changes.Add(new() { Field = "Client / Scope", Before = "-", After = customerLabel });

        for (var i = 0; i < rateLines.Count; i++)
        {
            var ln = rateLines[i];
            var lbl = rateLines.Count == 1 ? "Unit Rate" : $"Rate Line #{i + 1}";
            changes.Add(new() { Field = lbl, Before = "-", After = $"₹{ln.UnitRate:N2} / {ln.UnitType}" });
        }
        if (waitingCharge is > 0)
            changes.Add(new() { Field = "Waiting Charge / Hr", Before = "-", After = $"₹{waitingCharge.Value:N2}" });

        var rateDesc = string.Join(", ", rateLines.Select(r => $"₹{r.UnitRate:N2}/{r.UnitType}"));
        var summary = $"Create Rate Card '{rateCardName}' — {rateDesc} ({customerLabel})";
        return await PersistProposalAsync(
            permissions, convId, tool, "RateCard", null, rateCardName, summary, payload, changes, ct);
    }
}
