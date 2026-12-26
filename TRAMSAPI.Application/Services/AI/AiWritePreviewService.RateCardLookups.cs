using System.Text.Json;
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

        if (IsSkipToken(query)) return (null, null, null);

        var allRes = await _vehicleService.GetAllAsync(tenantId, new PaginationFilterDto { TenantId = tenantId, PageSize = 100 });
        var vehicles = allRes.Data?.Items ?? Array.Empty<VehicleResponseDto>();
        var qNorm = NormalizeCompact(query!);
        var qWords = SplitQueryTokens(query!);

        var matches = vehicles.Where(v =>
            NormalizeCompact(v.VehicleNumber).Contains(qNorm, StringComparison.OrdinalIgnoreCase) ||
            qNorm.Contains(NormalizeCompact(v.VehicleNumber), StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrWhiteSpace(v.ModelName) && v.ModelName.Contains(query!, StringComparison.OrdinalIgnoreCase)) ||
            (qWords.Length > 0 && qWords.All(w =>
                v.VehicleNumber.Contains(w, StringComparison.OrdinalIgnoreCase) ||
                (v.ModelName?.Contains(w, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (v.BrandName?.Contains(w, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (v.TypeName?.Contains(w, StringComparison.OrdinalIgnoreCase) ?? false)))).ToList();

        if (matches.Count == 0)
            return (null, null, new AiWritePreviewOutcome(false, false, false, $"No vehicle found matching '{query}'.", null, new()));

        if (matches.Count > 1)
        {
            return (null, null, new AiWritePreviewOutcome(false, false, true, "Multiple vehicles matched. Select the exact vehicle:", null,
                matches.Take(8).Select(v => BuildTargetClarification("Vehicle", v.VehicleId, FormatVehicleDisplay(v))).ToList()));
        }

        return (matches[0].VehicleId, FormatVehicleDisplay(matches[0]), null);
    }

    private async Task<(long? VehicleTypeId, string? Label, AiWritePreviewOutcome? Error)> ResolveRateCardVehicleTypeAsync(
        long tenantId, long? vehicleTypeId, string? typeName, CancellationToken ct)
    {
        if (!vehicleTypeId.HasValue && IsSkipToken(typeName)) return (null, null, null);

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
                matches.Take(8).Select(t => BuildTargetClarification("VehicleType", t.VehicleTypeId, t.TypeName)).ToList()));
        }

        return (matches[0].VehicleTypeId, matches[0].TypeName, null);
    }

    private async Task<(long? MasterId, string? MasterLabel, long? AssetId, string? AssetLabel, AiWritePreviewOutcome? Error)> ResolveRateCardImplementCategoryWithAssetFallbackAsync(
        long tenantId, long? masterId, string? categoryName, CancellationToken ct)
    {
        if (!masterId.HasValue && IsSkipToken(categoryName)) return (null, null, null, null, null);

        var allRes = await _implementMasterService.GetAllAsync(tenantId, new PaginationFilterDto { TenantId = tenantId, PageSize = 100 }, null, true, ct);
        var masters = allRes.Data?.Items ?? Array.Empty<ImplementationMasterDto>();

        if (masterId is > 0)
        {
            var hit = masters.FirstOrDefault(m => m.ImplementationMasterId == masterId.Value);
            return hit == null
                ? (null, null, null, null, new AiWritePreviewOutcome(false, false, false, $"Implement category #{masterId.Value} was not found.", null, new()))
                : (hit.ImplementationMasterId, hit.ImplementationName, null, null, null);
        }

        var needle = (categoryName ?? string.Empty).Trim();
        var exactMaster = masters.FirstOrDefault(m => string.Equals(m.ImplementationName.Trim(), needle, StringComparison.OrdinalIgnoreCase));
        if (exactMaster != null)
            return (exactMaster.ImplementationMasterId, exactMaster.ImplementationName, null, null, null);

        // If user wrote e.g. "Implement Category (5 kalappai)", check Implement Assets first before failing
        var assetRes = await _implementAssetService.GetAllAsync(tenantId, new ImplementAssetFilterDto { TenantId = tenantId, PageSize = 100 }, ct);
        var assets = assetRes.Data?.Items ?? Array.Empty<ImplementAssetDto>();
        var exactAsset = assets.FirstOrDefault(a =>
            string.Equals(a.ImplementCode.Trim(), needle, StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrWhiteSpace(a.Name) && string.Equals(a.Name.Trim(), needle, StringComparison.OrdinalIgnoreCase)));
        if (exactAsset != null)
            return (null, null, exactAsset.ImplementAssetId, FormatImplementAssetDisplay(exactAsset), null);

        var masterMatches = masters.Where(m => m.ImplementationName.Contains(needle, StringComparison.OrdinalIgnoreCase)).ToList();
        if (masterMatches.Count == 1)
            return (masterMatches[0].ImplementationMasterId, masterMatches[0].ImplementationName, null, null, null);
        if (masterMatches.Count > 1)
        {
            return (null, null, null, null, new AiWritePreviewOutcome(false, false, true, "Multiple implement categories matched:", null,
                masterMatches.Take(8).Select(m => BuildTargetClarification("ImplementMaster", m.ImplementationMasterId, m.ImplementationName)).ToList()));
        }

        var assetMatches = assets.Where(a =>
            a.ImplementCode.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrWhiteSpace(a.Name) && a.Name.Contains(needle, StringComparison.OrdinalIgnoreCase))).ToList();
        if (assetMatches.Count == 1)
            return (null, null, assetMatches[0].ImplementAssetId, FormatImplementAssetDisplay(assetMatches[0]), null);
        if (assetMatches.Count > 1)
        {
            return (null, null, null, null, new AiWritePreviewOutcome(false, false, true, "Multiple implements matched. Select one:", null,
                assetMatches.Take(8).Select(a => BuildTargetClarification("ImplementAsset", a.ImplementAssetId, FormatImplementAssetDisplay(a))).ToList()));
        }

        return (null, null, null, null, new AiWritePreviewOutcome(false, false, false, $"No implement category or asset found matching '{categoryName}'.", null, new()));
    }

    private async Task<(long? AssetId, string? AssetLabel, long? MasterId, string? MasterLabel, AiWritePreviewOutcome? Error)> ResolveRateCardImplementAssetOrMasterAsync(
        long tenantId, long? assetId, string? query, CancellationToken ct)
    {
        if (!assetId.HasValue && IsSkipToken(query)) return (null, null, null, null, null);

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
            var (mId, mLabel, aId, aLabel, err) = await ResolveRateCardImplementCategoryWithAssetFallbackAsync(tenantId, null, needle, ct);
            return (aId, aLabel, mId, mLabel, err);
        }

        return (null, null, null, null, new AiWritePreviewOutcome(false, false, true, "Multiple implements matched. Select one:", null,
            assetMatches.Take(8).Select(a => BuildTargetClarification("ImplementAsset", a.ImplementAssetId, FormatImplementAssetDisplay(a))).ToList()));
    }

    internal sealed record RateLineSpec(ChargeType ChargeType, UnitsType UnitType, decimal UnitRate, decimal MinUnits);

    private static List<RateLineSpec> ExtractRateLineSpecs(Dictionary<string, object?> args, out bool hasInvalidLine)
    {
        var invalidFound = false;
        var specs = new List<RateLineSpec>();
        var defaultCharge = TryParseChargeType(AiSecurityHelper.TryGetString(args, "chargeType"), ChargeType.Base_Vehicle_Charge);

        if (args.TryGetValue("rateItems", out var rawArr))
        {
            if (rawArr is JsonElement je && je.ValueKind == JsonValueKind.Array)
            {
                foreach (var itemEl in je.EnumerateArray())
                {
                    if (itemEl.ValueKind != JsonValueKind.Object) continue;
                    var dict = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                    foreach (var prop in itemEl.EnumerateObject())
                        dict[prop.Name] = prop.Value;
                    TryAddLine(dict);
                }
            }
            else if (rawArr is IEnumerable<object> objList)
            {
                foreach (var entry in objList)
                {
                    if (entry is Dictionary<string, object?> dict)
                        TryAddLine(dict);
                }
            }
        }

        void TryAddLine(Dictionary<string, object?> dict)
        {
            var unitStr = AiSecurityHelper.TryGetString(dict, "unitType");
            var rate = AiSecurityHelper.TryGetDecimal(dict, "ratePerUnit");
            var minUnits = AiSecurityHelper.TryGetDecimal(dict, "minUnits") ?? 0m;
            if (!TryParseUnitType(unitStr, out var uType) || !rate.HasValue || rate.Value <= 0 || minUnits < 0)
            {
                invalidFound = true;
                return;
            }
            var cType = TryParseChargeType(AiSecurityHelper.TryGetString(dict, "chargeType"), defaultCharge);
            specs.Add(new RateLineSpec(cType, uType, rate.Value, minUnits));
        }

        var singleUnitStr = AiSecurityHelper.TryGetString(args, "unitType");
        var singleRate = AiSecurityHelper.TryGetDecimal(args, "ratePerUnit");
        var singleMinUnits = AiSecurityHelper.TryGetDecimal(args, "minUnits") ?? 0m;
        if (singleRate is <= 0 || singleMinUnits < 0)
        {
            invalidFound = true;
        }
        else if (TryParseUnitType(singleUnitStr, out var singleUnit) && singleRate is > 0)
        {
            if (!specs.Any(s => s.ChargeType == defaultCharge && s.UnitType == singleUnit))
                specs.Insert(0, new RateLineSpec(defaultCharge, singleUnit, singleRate.Value, singleMinUnits));
        }

        hasInvalidLine = invalidFound;
        return specs;
    }

    private static ChargeType TryParseChargeType(string? raw, ChargeType fallback) =>
        !string.IsNullOrWhiteSpace(raw) && Enum.TryParse<ChargeType>(raw.Trim(), true, out var parsed)
            ? parsed
            : fallback;

    private static string[] SplitQueryTokens(string query) => query
        .Split(new[] { ' ', ',', '(', ')', '[', ']', ':', ';', '-' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Where(w => w.Length >= 2)
        .ToArray();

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
        raw.Trim().ToLowerInvariant() is "general" or "all" or "standard" or "all customers" or "none" or "no" or "skip" or "-";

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
