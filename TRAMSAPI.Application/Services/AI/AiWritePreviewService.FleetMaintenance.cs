using System.Globalization;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.Interfaces;

namespace TRAMSAPI.Application.Services;

public partial class AiWritePreviewService
{
    private async Task<AiWritePreviewOutcome> PrepareVehicleMeterAsync(
        AiPermissionSnapshot permissions, long convId, AiToolDescriptor tool, Dictionary<string, object?> args, CancellationToken ct)
    {
        var vehicleIdArg = AiSecurityHelper.TryGetLong(args, "vehicleId");
        var vehicleNum = AiSecurityHelper.TryGetString(args, "vehicleNumber");
        var readingVal = AiSecurityHelper.TryGetDecimal(args, "readingValue");

        if (readingVal == null || readingVal < 0)
            return new AiWritePreviewOutcome(false, false, false, "A non-negative meter reading value is required.", null, new());

        var (vehicleId, _, vehIssue) = await ResolveVehicleAsync(
            permissions.TenantId, vehicleIdArg, vehicleNum, $"Update meter reading to {readingVal.Value:0.##}", ct);
        if (vehIssue != null)
            return vehIssue;
        if (!vehicleId.HasValue)
            return new AiWritePreviewOutcome(false, false, true, "Which vehicle should this meter reading be applied to?", null, new());

        var vehRes = await _vehicleService.GetByIdAsync(vehicleId.Value, permissions.TenantId);
        if (!vehRes.Success || vehRes.Data == null)
            return new AiWritePreviewOutcome(false, false, false, $"Vehicle #{vehicleId} not found.", null, new());

        var v = vehRes.Data;
        var payload = new { VehicleId = v.VehicleId, CurrentKilometers = readingVal.Value };
        var changes = new List<AiFieldDiffDto>
        {
            new() { Field = "Current KM / Hours", Before = v.CurrentKilometers?.ToString("0.##") ?? "-", After = readingVal.Value.ToString("0.##") }
        };
        if (v.CurrentKilometers.HasValue && readingVal.Value < v.CurrentKilometers.Value)
            changes.Add(new() { Field = "Meter Check", Before = v.CurrentKilometers.Value.ToString("0.##"), After = $"Warning: lower than current reading ({readingVal.Value:0.##})" });

        return await PersistProposalAsync(
            permissions, convId, tool, "Vehicle", v.VehicleId, v.VehicleNumber,
            $"Update {v.VehicleNumber} meter reading: {v.CurrentKilometers?.ToString("0.##") ?? "unset"} → {readingVal.Value:0.##}",
            payload, changes, ct);
    }

    private async Task<AiWritePreviewOutcome> PrepareCreateMaintenanceAsync(
        AiPermissionSnapshot permissions, long convId, AiToolDescriptor tool, Dictionary<string, object?> args, CancellationToken ct)
    {
        var vehicleIdArg = AiSecurityHelper.TryGetLong(args, "vehicleId");
        var vehicleNum = AiSecurityHelper.TryGetString(args, "vehicleNumber");
        var implementAssetIdArg = AiSecurityHelper.TryGetLong(args, "implementAssetId");
        var implementName = AiSecurityHelper.TryGetString(args, "implementName");
        var maintTypeId = AiSecurityHelper.TryGetLong(args, "maintenanceTypeId");
        var maintTypeName = AiSecurityHelper.TryGetString(args, "maintenanceTypeName");
        var serviceDate = AiSecurityHelper.TryGetDateOnly(args, "serviceDate") ?? IstToday();
        var serviceReading = AiSecurityHelper.TryGetDecimal(args, "serviceReading");
        var nextReading = AiSecurityHelper.TryGetDecimal(args, "nextServiceReading");
        var performedBy = AiSecurityHelper.TryGetString(args, "servicePerformedBy");
        var providerName = AiSecurityHelper.TryGetString(args, "serviceProviderName");
        var desc = AiSecurityHelper.TryGetString(args, "description");

        if (serviceReading is < 0 || nextReading is < 0)
            return ValidationError("Service reading and next service reading cannot be negative.");

        if (serviceReading.HasValue && nextReading.HasValue && nextReading.Value < serviceReading.Value)
            return ValidationError($"Next service reading ({nextReading.Value:0.##}) cannot be less than service reading ({serviceReading.Value:0.##}).");

        var mLenErr = ValidateLength(performedBy, 150, "Performed By")
                      ?? ValidateLength(providerName, 150, "Service provider")
                      ?? ValidateLength(desc, 500, "Service notes");
        if (mLenErr != null)
            return ValidationError(mLenErr);

        var (vehicleId, resolvedVehicleNum, vehIssue) = await ResolveVehicleAsync(
            permissions.TenantId, vehicleIdArg, vehicleNum, $"Log maintenance on {serviceDate:yyyy-MM-dd}", ct);
        if (vehIssue != null)
            return vehIssue;

        var (implementAssetId, resolvedImpLabel, impIssue) = await ResolveImplementAssetAsync(
            permissions.TenantId, implementAssetIdArg, implementName, $"Log maintenance on {serviceDate:yyyy-MM-dd}", ct);
        if (impIssue != null)
            return impIssue;

        if (vehicleId.HasValue && implementAssetId.HasValue)
            return ValidationError("A maintenance record cannot target both a Vehicle and an Implement Asset simultaneously.");
        if (!vehicleId.HasValue && !implementAssetId.HasValue)
            return new AiWritePreviewOutcome(false, false, true, "Specify which vehicle or implement asset this maintenance reading belongs to.", null, new());

        var typesRes = await _maintenanceTypeService.GetAllAsync(permissions.TenantId, true, new PaginationFilterDto { TenantId = permissions.TenantId, PageSize = 50 }, ct);
        var typeItems = typesRes.Data?.Items ?? Array.Empty<DTOs.MaintenanceTypes.MaintenanceTypeDto>();
        var matchedType = maintTypeId.HasValue
            ? typeItems.FirstOrDefault(t => t.MaintenanceTypeId == maintTypeId.Value)
            : null;

        if (matchedType == null && !string.IsNullOrWhiteSpace(maintTypeName))
        {
            var typeMatches = typeItems.Where(t => t.MaintenanceName.Contains(maintTypeName, StringComparison.OrdinalIgnoreCase)).ToList();
            if (typeMatches.Count > 1)
            {
                return new AiWritePreviewOutcome(false, false, true, "Multiple maintenance types matched. Pick one:", null,
                    typeMatches.Select(t => new AiClarificationOptionDto { Label = t.MaintenanceName, Value = $"Use maintenanceTypeId {t.MaintenanceTypeId} ({t.MaintenanceName})" }).ToList());
            }
            matchedType = typeMatches.FirstOrDefault();
        }
        matchedType ??= typeItems.FirstOrDefault();
        if (matchedType == null)
            return new AiWritePreviewOutcome(false, false, false, "No active maintenance type found.", null, new());

        var payload = new
        {
            VehicleId = vehicleId,
            ImplementAssetId = vehicleId.HasValue ? null : implementAssetId,
            MaintenanceTypeId = matchedType.MaintenanceTypeId,
            ServiceDate = serviceDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ServiceReading = serviceReading,
            NextServiceReading = nextReading,
            ServicePerformedBy = performedBy,
            ServiceProviderName = providerName,
            Description = desc
        };

        var targetLabel = vehicleId.HasValue
            ? (resolvedVehicleNum ?? $"Vehicle #{vehicleId.Value}")
            : (resolvedImpLabel ?? $"Implement #{implementAssetId!.Value}");
        var changes = new List<AiFieldDiffDto>
        {
            new() { Field = vehicleId.HasValue ? "Vehicle" : "Implement Asset", Before = "-", After = targetLabel },
            new() { Field = "Maintenance Type", Before = "-", After = matchedType.MaintenanceName },
            new() { Field = "Service Date", Before = "-", After = serviceDate.ToString("yyyy-MM-dd") },
            new() { Field = "Service Reading", Before = "-", After = serviceReading?.ToString("0.##") ?? "-" }
        };
        if (nextReading.HasValue)
            changes.Add(new() { Field = "Next Due Reading", Before = "-", After = nextReading.Value.ToString("0.##") });
        if (!string.IsNullOrWhiteSpace(performedBy))
            changes.Add(new() { Field = "Performed By", Before = "-", After = performedBy });
        if (!string.IsNullOrWhiteSpace(providerName))
            changes.Add(new() { Field = "Service Provider", Before = "-", After = providerName });

        return await PersistProposalAsync(
            permissions, convId, tool, "VehicleMaintenanceRecord", null, $"{targetLabel} - {matchedType.MaintenanceName}",
            $"Log {matchedType.MaintenanceName} for {targetLabel} on {serviceDate:yyyy-MM-dd} (Reading: {serviceReading?.ToString("0.##") ?? "-"})",
            payload, changes, ct);
    }
}
