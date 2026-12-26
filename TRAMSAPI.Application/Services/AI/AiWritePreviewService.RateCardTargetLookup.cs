using TRAMSAPI.Application.DTOs;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Implements;
using TRAMSAPI.Application.Interfaces;

namespace TRAMSAPI.Application.Services;

public partial class AiWritePreviewService
{
    private static bool IsSkipToken(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return true;
        var norm = raw.Trim().ToLowerInvariant();
        return norm is "none" or "no" or "nil" or "na" or "n/a" or "skip" or "-"
            or "not need" or "not needed" or "no need" or "optional";
    }

    private async Task<(long? VehicleId, long? VehicleTypeId, long? MasterId, long? AssetId, string? VehLabel, string? VtLabel, string? MasterLabel, string? AssetLabel, AiWritePreviewOutcome? Error)> ResolveGenericRateCardTargetAsync(
        long tenantId, string targetQuery, CancellationToken ct)
    {
        var needle = targetQuery.Trim();
        var needleCompact = NormalizeCompact(needle);

        var vehRes = await _vehicleService.GetAllAsync(tenantId, new PaginationFilterDto { TenantId = tenantId, PageSize = 100 });
        var vehicles = vehRes.Data?.Items ?? Array.Empty<VehicleResponseDto>();
        var assetRes = await _implementAssetService.GetAllAsync(tenantId, new ImplementAssetFilterDto { TenantId = tenantId, PageSize = 100 }, ct);
        var assets = assetRes.Data?.Items ?? Array.Empty<ImplementAssetDto>();
        var masterRes = await _implementMasterService.GetAllAsync(tenantId, new PaginationFilterDto { TenantId = tenantId, PageSize = 100 }, null, true, ct);
        var masters = masterRes.Data?.Items ?? Array.Empty<ImplementationMasterDto>();
        var vtRes = await _vehicleTypeService.GetAllAsync(tenantId, new PaginationFilterDto { TenantId = tenantId, PageSize = 100 });
        var vTypes = vtRes.Data?.Items ?? Array.Empty<VehicleTypeResponseDto>();

        var exactHits = new List<(string Kind, long Id, string Label)>();
        foreach (var v in vehicles)
        {
            if (string.Equals(NormalizeCompact(v.VehicleNumber), needleCompact, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(v.ModelName) && string.Equals(v.ModelName.Trim(), needle, StringComparison.OrdinalIgnoreCase)))
                exactHits.Add(("Vehicle", v.VehicleId, FormatVehicleDisplay(v)));
        }
        foreach (var a in assets)
        {
            if (string.Equals(NormalizeCompact(a.ImplementCode), needleCompact, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(a.Name) && string.Equals(a.Name.Trim(), needle, StringComparison.OrdinalIgnoreCase)))
                exactHits.Add(("ImplementAsset", a.ImplementAssetId, FormatImplementAssetDisplay(a)));
        }
        foreach (var m in masters)
        {
            if (string.Equals(m.ImplementationName.Trim(), needle, StringComparison.OrdinalIgnoreCase))
                exactHits.Add(("ImplementMaster", m.ImplementationMasterId, m.ImplementationName));
        }
        foreach (var t in vTypes)
        {
            if (string.Equals(t.TypeName.Trim(), needle, StringComparison.OrdinalIgnoreCase))
                exactHits.Add(("VehicleType", t.VehicleTypeId, t.TypeName));
        }

        if (exactHits.Count == 1)
            return MapResolvedTarget(exactHits[0]);

        if (exactHits.Count > 1)
        {
            return (null, null, null, null, null, null, null, null, new AiWritePreviewOutcome(false, false, true,
                $"Multiple items matched '{needle}'. Select the exact Rate Card target:", null,
                exactHits.Take(8).Select(h => BuildTargetClarification(h.Kind, h.Id, h.Label)).ToList()));
        }

        var partialHits = new List<(string Kind, long Id, string Label)>();
        var words = SplitQueryTokens(needle);
        foreach (var v in vehicles)
        {
            if (NormalizeCompact(v.VehicleNumber).Contains(needleCompact, StringComparison.OrdinalIgnoreCase)
                || needleCompact.Contains(NormalizeCompact(v.VehicleNumber), StringComparison.OrdinalIgnoreCase)
                || words.All(w => v.VehicleNumber.Contains(w, StringComparison.OrdinalIgnoreCase)
                    || (v.ModelName?.Contains(w, StringComparison.OrdinalIgnoreCase) ?? false)
                    || (v.BrandName?.Contains(w, StringComparison.OrdinalIgnoreCase) ?? false)))
                partialHits.Add(("Vehicle", v.VehicleId, FormatVehicleDisplay(v)));
        }
        foreach (var a in assets)
        {
            if (a.ImplementCode.Contains(needle, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(a.Name) && a.Name.Contains(needle, StringComparison.OrdinalIgnoreCase))
                || (words.Length > 1 && words.All(w => a.ImplementCode.Contains(w, StringComparison.OrdinalIgnoreCase) || (a.Name?.Contains(w, StringComparison.OrdinalIgnoreCase) ?? false))))
                partialHits.Add(("ImplementAsset", a.ImplementAssetId, FormatImplementAssetDisplay(a)));
        }
        foreach (var m in masters)
        {
            if (m.ImplementationName.Contains(needle, StringComparison.OrdinalIgnoreCase)
                || needle.Contains(m.ImplementationName, StringComparison.OrdinalIgnoreCase))
                partialHits.Add(("ImplementMaster", m.ImplementationMasterId, m.ImplementationName));
        }
        foreach (var t in vTypes)
        {
            if (t.TypeName.Contains(needle, StringComparison.OrdinalIgnoreCase))
                partialHits.Add(("VehicleType", t.VehicleTypeId, t.TypeName));
        }

        if (partialHits.Count == 1)
            return MapResolvedTarget(partialHits[0]);

        if (partialHits.Count > 1)
        {
            return (null, null, null, null, null, null, null, null, new AiWritePreviewOutcome(false, false, true,
                $"Multiple targets matched '{needle}'. Select which one:", null,
                partialHits.Take(8).Select(h => BuildTargetClarification(h.Kind, h.Id, h.Label)).ToList()));
        }

        return (null, null, null, null, null, null, null, null, new AiWritePreviewOutcome(false, false, false,
            $"No vehicle, vehicle type, implement category, or implement asset found matching '{needle}'.", null, new()));
    }

    private static (long?, long?, long?, long?, string?, string?, string?, string?, AiWritePreviewOutcome?) MapResolvedTarget((string Kind, long Id, string Label) h) => h.Kind switch
    {
        "Vehicle" => (h.Id, null, null, null, h.Label, null, null, null, null),
        "VehicleType" => (null, h.Id, null, null, null, h.Label, null, null, null),
        "ImplementMaster" => (null, null, h.Id, null, null, null, h.Label, null, null),
        "ImplementAsset" => (null, null, null, h.Id, null, null, null, h.Label, null),
        _ => (null, null, null, null, null, null, null, null, null)
    };

    private static AiClarificationOptionDto BuildTargetClarification(string kind, long id, string label) => new()
    {
        Label = $"{kind}: {label}",
        Value = kind switch
        {
            "Vehicle" => $"Use vehicleId {id} ({label})",
            "VehicleType" => $"Use vehicleTypeId {id} ({label})",
            "ImplementMaster" => $"Use implementMasterId {id} ({label})",
            _ => $"Use implementAssetId {id} ({label})"
        }
    };
}
