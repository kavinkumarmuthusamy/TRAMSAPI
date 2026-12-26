using TRAMSAPI.Application.DTOs;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Implements;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public partial class AiWritePreviewService
{
    private async Task<(long? VehicleId, string? Label, AiWritePreviewOutcome? Error)> ResolveRateCardVehicleAsync(
        long tenantId, long? vehicleId, string? query, CancellationToken ct)
    {
        if (vehicleId is > 0)
        {
            var res = await _vehicleService.GetByIdAsync(vehicleId.Value, tenantId);
            if (!res.Success || res.Data == null)
                return (null, null, new AiWritePreviewOutcome(false, false, false, $"Vehicle #{vehicleId.Value} was not found.", null, new()));
            return (res.Data.VehicleId, FormatVehicleDisplay(res.Data), null);
        }

        if (string.IsNullOrWhiteSpace(query))
            return (null, null, null);

        var allRes = await _vehicleService.GetAllAsync(tenantId, new PaginationFilterDto { TenantId = tenantId, PageSize = 100 });
        var vehicles = allRes.Data?.Items ?? Array.Empty<VehicleResponseDto>();
        var qNorm = NormalizeCompact(query);
        var qWords = query
            .Split(new[] { ' ', ',', '(', ')', '[', ']', ':', ';', '-' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(w => w.Length >= 2)
            .ToArray();

        var matches = vehicles.Where(v =>
            NormalizeCompact(v.VehicleNumber).Contains(qNorm, StringComparison.OrdinalIgnoreCase) ||
            qNorm.Contains(NormalizeCompact(v.VehicleNumber), StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrWhiteSpace(v.ModelName) && v.ModelName.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
            qWords.All(w =>
                v.VehicleNumber.Contains(w, StringComparison.OrdinalIgnoreCase) ||
                (v.ModelName?.Contains(w, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (v.BrandName?.Contains(w, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (v.TypeName?.Contains(w, StringComparison.OrdinalIgnoreCase) ?? false))).ToList();

        if (matches.Count == 0)
            return (null, null, new AiWritePreviewOutcome(false, false, false, $"No vehicle found matching '{query}'.", null, new()));

        if (matches.Count > 1)
        {
            return (null, null, new AiWritePreviewOutcome(false, false, true, "Multiple vehicles matched. Select the exact vehicle:", null,
                matches.Take(8).Select(v => new AiClarificationOptionDto
                {
                    Label = FormatVehicleDisplay(v),
                    Value = $"Use vehicleId {v.VehicleId} ({v.VehicleNumber})"
                }).ToList()));
        }

        return (matches[0].VehicleId, FormatVehicleDisplay(matches[0]), null);
    }

    private async Task<(long? VehicleTypeId, string? Label, AiWritePreviewOutcome? Error)> ResolveRateCardVehicleTypeAsync(
        long tenantId, long? vehicleTypeId, string? typeName, CancellationToken ct)
    {
        var allRes = await _vehicleTypeService.GetAllAsync(tenantId, new PaginationFilterDto { TenantId = tenantId, PageSize = 100 });
        var types = allRes.Data?.Items ?? Array.Empty<VehicleTypeResponseDto>();

        if (vehicleTypeId is > 0)
        {
            var hit = types.FirstOrDefault(t => t.VehicleTypeId == vehicleTypeId.Value);
            return hit == null
                ? (null, null, new AiWritePreviewOutcome(false, false, false, $"Vehicle type #{vehicleTypeId.Value} was not found.", null, new()))
                : (hit.VehicleTypeId, hit.TypeName, null);
        }

        var needle = (typeName ?? string.Empty).Trim();
        var matches = types.Where(t => t.TypeName.Contains(needle, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0)
            return (null, null, new AiWritePreviewOutcome(false, false, false, $"No vehicle type found matching '{typeName}'.", null, new()));
        if (matches.Count > 1)
        {
            var exact = matches.FirstOrDefault(t => string.Equals(t.TypeName, needle, StringComparison.OrdinalIgnoreCase));
            if (exact != null) return (exact.VehicleTypeId, exact.TypeName, null);
            return (null, null, new AiWritePreviewOutcome(false, false, true, "Multiple vehicle types matched:", null,
                matches.Take(8).Select(t => new AiClarificationOptionDto { Label = t.TypeName, Value = $"Use vehicleTypeId {t.VehicleTypeId} ({t.TypeName})" }).ToList()));
        }

        return (matches[0].VehicleTypeId, matches[0].TypeName, null);
    }

    private async Task<(long? MasterId, string? Label, AiWritePreviewOutcome? Error)> ResolveRateCardImplementMasterAsync(
        long tenantId, long? masterId, string? categoryName, CancellationToken ct)
    {
        var allRes = await _implementMasterService.GetAllAsync(tenantId, new PaginationFilterDto { TenantId = tenantId, PageSize = 100 }, null, true, ct);
        var masters = allRes.Data?.Items ?? Array.Empty<ImplementationMasterDto>();

        if (masterId is > 0)
        {
            var hit = masters.FirstOrDefault(m => m.ImplementationMasterId == masterId.Value);
            return hit == null
                ? (null, null, new AiWritePreviewOutcome(false, false, false, $"Implement category #{masterId.Value} was not found.", null, new()))
                : (hit.ImplementationMasterId, hit.ImplementationName, null);
        }

        var needle = (categoryName ?? string.Empty).Trim();
        var matches = masters.Where(m => m.ImplementationName.Contains(needle, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0)
            return (null, null, new AiWritePreviewOutcome(false, false, false, $"No implement category/master found matching '{categoryName}'.", null, new()));
        if (matches.Count > 1)
        {
            var exact = matches.FirstOrDefault(m => string.Equals(m.ImplementationName, needle, StringComparison.OrdinalIgnoreCase));
            if (exact != null) return (exact.ImplementationMasterId, exact.ImplementationName, null);
            return (null, null, new AiWritePreviewOutcome(false, false, true, "Multiple implement categories matched:", null,
                matches.Take(8).Select(m => new AiClarificationOptionDto { Label = m.ImplementationName, Value = $"Use implementMasterId {m.ImplementationMasterId} ({m.ImplementationName})" }).ToList()));
        }

        return (matches[0].ImplementationMasterId, matches[0].ImplementationName, null);
    }

    private async Task<(long? AssetId, string? AssetLabel, long? MasterId, string? MasterLabel, AiWritePreviewOutcome? Error)> ResolveRateCardImplementAssetOrMasterAsync(
        long tenantId, long? assetId, string? query, CancellationToken ct)
    {
        var allAssets = await _implementAssetService.GetAllAsync(tenantId, new ImplementAssetFilterDto { TenantId = tenantId, PageSize = 100 }, ct);
        var assets = allAssets.Data?.Items ?? Array.Empty<ImplementAssetDto>();

        if (assetId is > 0)
        {
            var hit = assets.FirstOrDefault(a => a.ImplementAssetId == assetId.Value);
            return hit == null
                ? (null, null, null, null, new AiWritePreviewOutcome(false, false, false, $"Implement asset #{assetId.Value} was not found.", null, new()))
                : (hit.ImplementAssetId, FormatImplementAssetDisplay(hit), null, null, null);
        }

        var needle = (query ?? string.Empty).Trim();
        var assetMatches = assets.Where(a =>
            a.ImplementCode.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrWhiteSpace(a.Name) && a.Name.Contains(needle, StringComparison.OrdinalIgnoreCase))).ToList();

        if (assetMatches.Count == 1)
            return (assetMatches[0].ImplementAssetId, FormatImplementAssetDisplay(assetMatches[0]), null, null, null);

        if (assetMatches.Count == 0)
        {
            var (mId, mLabel, mErr) = await ResolveRateCardImplementMasterAsync(tenantId, null, needle, ct);
            if (mErr == null && mId.HasValue)
                return (null, null, mId, mLabel, null);
        }

        if (assetMatches.Count > 1)
        {
            return (null, null, null, null, new AiWritePreviewOutcome(false, false, true, "Multiple implements matched. Select one:", null,
                assetMatches.Take(8).Select(a => new AiClarificationOptionDto { Label = FormatImplementAssetDisplay(a), Value = $"Use implementAssetId {a.ImplementAssetId}" }).ToList()));
        }

        return (null, null, null, null, new AiWritePreviewOutcome(false, false, false, $"No implement asset or category found matching '{query}'.", null, new()));
    }

    private static bool TryParseUnitType(string? raw, out UnitsType unit)
    {
        unit = UnitsType.Hours;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var norm = raw.Trim().ToLowerInvariant();
        unit = norm switch
        {
            "hour" or "hours" or "hr" or "hrs" or "hourly" => UnitsType.Hours,
            "km" or "kms" or "kilometer" or "kilometers" or "kilometre" or "kilometres" => UnitsType.Kilometers,
            "day" or "days" or "daily" => UnitsType.Days,
            "feet" or "foot" or "ft" => UnitsType.Feet,
            "bag" or "bags" => UnitsType.Bag,
            "acre" or "acres" => UnitsType.Acre,
            "ton" or "tons" or "tonne" or "tonnes" => UnitsType.Ton,
            "trip" or "trips" => UnitsType.Trip,
            "load" or "loads" => UnitsType.Load,
            "fixed" or "flat" or "lumpsum" => UnitsType.Fixed,
            _ => default
        };
        return Enum.IsDefined(unit);
    }

    private static bool IsGeneralCustomerToken(string raw) =>
        raw.Trim().ToLowerInvariant() is "general" or "all" or "standard" or "all customers" or "none" or "-";

    private static string NormalizeCompact(string text) =>
        string.Concat(text.Where(ch => !char.IsWhiteSpace(ch)));

    private static string FormatVehicleDisplay(VehicleResponseDto v)
    {
        var model = string.IsNullOrWhiteSpace(v.ModelName) ? v.BrandName : v.ModelName;
        var type = string.IsNullOrWhiteSpace(v.TypeName) ? string.Empty : $" ({v.TypeName})";
        return string.IsNullOrWhiteSpace(model)
            ? $"{v.VehicleNumber}{type}"
            : $"{model} · {v.VehicleNumber}{type}";
    }

    private static string FormatImplementAssetDisplay(ImplementAssetDto a) =>
        string.IsNullOrWhiteSpace(a.Name) ? a.ImplementCode : $"{a.ImplementCode} — {a.Name}";
}
