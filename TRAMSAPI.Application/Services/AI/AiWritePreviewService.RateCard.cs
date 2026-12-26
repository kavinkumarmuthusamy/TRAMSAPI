using System.Globalization;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public partial class AiWritePreviewService
{
    private const string RateCardGuidancePrompt =
        "To add a new rate card in TRAMS, please share the details:\n\n" +
        "1. **Vehicle / Model** (e.g., Swaraj Nova TN36AB8461 or Tractor)\n" +
        "2. **Implement / Implement Category** *(if applicable — e.g., kalappai, Rotator, IMP-0001)*\n" +
        "3. **Client / Customer Name** *(specific client, or leave as General)*\n" +
        "4. **Unit Type** *(Hours, Days, Kilometers, Acre, Trip, Load, Ton, Bag, Feet, Fixed)*\n" +
        "5. **Rate per Unit** *(in INR, e.g., 1000)*";

    private async Task<AiWritePreviewOutcome> PrepareCreateRateCardAsync(
        AiPermissionSnapshot permissions, long convId, AiToolDescriptor tool, Dictionary<string, object?> args, CancellationToken ct)
    {
        var rateCardNameArg = AiSecurityHelper.TryGetString(args, "rateCardName");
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
        var unitStr = AiSecurityHelper.TryGetString(args, "unitType");
        var ratePerUnit = AiSecurityHelper.TryGetDecimal(args, "ratePerUnit");
        var minUnits = AiSecurityHelper.TryGetDecimal(args, "minUnits") ?? 0m;
        var waitingCharge = AiSecurityHelper.TryGetDecimal(args, "waitingChargePerHour");
        var chargeTypeStr = AiSecurityHelper.TryGetString(args, "chargeType");
        var description = AiSecurityHelper.TryGetString(args, "description");

        long? vehicleId = null;
        string? resolvedVehicleLabel = null;
        long? vehicleTypeId = null;
        string? resolvedVehicleTypeLabel = null;

        if (vehicleIdArg is > 0 || !string.IsNullOrWhiteSpace(vehicleNumberArg))
        {
            var (vId, vLabel, vIssue) = await ResolveRateCardVehicleAsync(
                permissions.TenantId, vehicleIdArg, vehicleNumberArg, ct);
            if (vIssue != null) return vIssue;
            vehicleId = vId;
            resolvedVehicleLabel = vLabel;
        }

        if (!vehicleId.HasValue && (vehicleTypeIdArg is > 0 || !string.IsNullOrWhiteSpace(vehicleTypeNameArg)))
        {
            var (vtId, vtLabel, vtIssue) = await ResolveRateCardVehicleTypeAsync(
                permissions.TenantId, vehicleTypeIdArg, vehicleTypeNameArg, ct);
            if (vtIssue != null) return vtIssue;
            vehicleTypeId = vtId;
            resolvedVehicleTypeLabel = vtLabel;
        }

        long? implementMasterId = null;
        string? resolvedImplCategoryLabel = null;
        long? implementAssetId = null;
        string? resolvedImplAssetLabel = null;

        if (implMasterIdArg is > 0 || !string.IsNullOrWhiteSpace(implCategoryArg))
        {
            var (imId, imLabel, imIssue) = await ResolveRateCardImplementMasterAsync(
                permissions.TenantId, implMasterIdArg, implCategoryArg, ct);
            if (imIssue != null) return imIssue;
            implementMasterId = imId;
            resolvedImplCategoryLabel = imLabel;
        }

        if (!implementMasterId.HasValue && (implAssetIdArg is > 0 || !string.IsNullOrWhiteSpace(implNameArg)))
        {
            var (iaId, iaLabel, fallbackMasterId, fallbackMasterLabel, iaIssue) =
                await ResolveRateCardImplementAssetOrMasterAsync(permissions.TenantId, implAssetIdArg, implNameArg, ct);
            if (iaIssue != null) return iaIssue;
            implementAssetId = iaId;
            resolvedImplAssetLabel = iaLabel;
            implementMasterId = fallbackMasterId;
            resolvedImplCategoryLabel ??= fallbackMasterLabel;
        }

        var hasTarget = vehicleId.HasValue || vehicleTypeId.HasValue || implementMasterId.HasValue || implementAssetId.HasValue;
        var unitParsed = TryParseUnitType(unitStr, out var unitType);
        if (!hasTarget || !unitParsed || !ratePerUnit.HasValue || ratePerUnit.Value <= 0)
        {
            return new AiWritePreviewOutcome(false, false, true, RateCardGuidancePrompt, null, new());
        }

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
                        Value = $"Create rate card for customerId {c.UserId} ({c.Name}) rate {ratePerUnit.Value:0.##} per {unitType}"
                    }).ToList());
            }
            customerId = matches[0].UserId;
            customerLabel = matches[0].Name;
        }

        var chargeType = Enum.TryParse<ChargeType>(chargeTypeStr, true, out var parsedCharge)
            ? parsedCharge
            : ChargeType.Base_Vehicle_Charge;

        var targetParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(resolvedVehicleLabel)) targetParts.Add(resolvedVehicleLabel);
        else if (!string.IsNullOrWhiteSpace(resolvedVehicleTypeLabel)) targetParts.Add(resolvedVehicleTypeLabel);
        if (!string.IsNullOrWhiteSpace(resolvedImplCategoryLabel)) targetParts.Add(resolvedImplCategoryLabel);
        else if (!string.IsNullOrWhiteSpace(resolvedImplAssetLabel)) targetParts.Add(resolvedImplAssetLabel);
        var targetLabel = string.Join(" · ", targetParts);

        var rateCardName = !string.IsNullOrWhiteSpace(rateCardNameArg)
            ? rateCardNameArg.Trim()
            : $"{targetLabel} ({unitType})";
        if (rateCardName.Length > 150)
            rateCardName = rateCardName[..150];

        var payload = new
        {
            RateCardName = rateCardName,
            VehicleTypeId = vehicleTypeId,
            VehicleId = vehicleId,
            ImplementMasterId = implementMasterId,
            ImplementAssetId = implementAssetId,
            CustomerId = customerId,
            WaitingChargePerHour = waitingCharge,
            ChargeType = (int)chargeType,
            UnitType = (int)unitType,
            RatePerUnit = ratePerUnit.Value,
            MinUnits = minUnits,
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
        changes.Add(new() { Field = "Unit Type", Before = "-", After = unitType.ToString() });
        changes.Add(new() { Field = "Rate per Unit", Before = "-", After = $"₹{ratePerUnit.Value:N2} / {unitType}" });
        if (waitingCharge is > 0)
            changes.Add(new() { Field = "Waiting Charge / Hr", Before = "-", After = $"₹{waitingCharge.Value:N2}" });

        var summary = $"Create Rate Card '{rateCardName}' — ₹{ratePerUnit.Value:N2} per {unitType} ({customerLabel})";
        return await PersistProposalAsync(
            permissions, convId, tool, "RateCard", null, rateCardName, summary, payload, changes, ct);
    }
}
