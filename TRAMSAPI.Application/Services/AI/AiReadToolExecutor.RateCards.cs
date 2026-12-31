using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using TRAMSAPI.Application.DTOs;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Application.Interfaces;

namespace TRAMSAPI.Application.Services;

public partial class AiReadToolExecutor
{
    private async Task<(bool Succeeded, string OutputJson)> ExecuteSearchRateCardsAsync(
        AiPermissionSnapshot permissions,
        Dictionary<string, object?> arguments,
        string? query,
        CancellationToken ct)
    {
        var rateService = _serviceProvider.GetRequiredService<IRateCardService>();
        var vehicleIdArg = AiSecurityHelper.TryGetLong(arguments, "vehicleId");
        var vehicleNumberArg = AiSecurityHelper.TryGetString(arguments, "vehicleNumber");
        var trimmedQuery = string.IsNullOrWhiteSpace(query) ? null : query.Trim();

        var targets = await ResolveTargetTenantsAsync(permissions, arguments, ct);
        if (targets.Count == 0)
        {
            return (true, JsonSerializer.Serialize(new
            {
                Items = Array.Empty<object>(),
                TotalCount = 0,
                Scope = permissions.IsAllTenantsScope ? "AllOrganizations" : "SingleOrganization",
                Message = "No rate cards found."
            }));
        }

        var mergedItems = new JsonArray();
        var totalMatched = 0;
        var otherCardsCount = 0;
        var otherSampleNames = new List<string>();
        VehicleResponseDto? primaryMatchedVehicle = null;
        var hasExplicitVehicleLookup = vehicleIdArg.HasValue || !string.IsNullOrWhiteSpace(vehicleNumberArg);

        foreach (var (tid, tName) in targets)
        {
            List<VehicleResponseDto> matchedVehicles = [];
            if (hasExplicitVehicleLookup || !string.IsNullOrWhiteSpace(trimmedQuery))
            {
                var vehRes = await _vehicleService.GetAllAsync(tid, new PaginationFilterDto
                {
                    TenantId = tid,
                    PageNumber = 1,
                    PageSize = 100
                });
                var fleet = vehRes.Success && vehRes.Data != null ? vehRes.Data.Items : [];
                matchedVehicles = ResolveVehiclesForRateCardLookup(fleet, vehicleIdArg, vehicleNumberArg, trimmedQuery);
                if (primaryMatchedVehicle == null && matchedVehicles.Count == 1)
                    primaryMatchedVehicle = matchedVehicles[0];
            }

            var rcRes = await rateService.GetAllAsync(tid, new RateCardFilterDto
            {
                TenantId = tid,
                PageNumber = 1,
                PageSize = 100
            }, ct);
            if (!rcRes.Success || rcRes.Data == null) continue;

            var allCards = rcRes.Data.Items;
            otherCardsCount += allCards.Count;
            foreach (var c in allCards)
            {
                if (otherSampleNames.Count < 3 && !otherSampleNames.Contains(c.RateCardName, StringComparer.OrdinalIgnoreCase))
                    otherSampleNames.Add(c.RateCardName);
            }

            List<RateCardDto> filtered;
            if (matchedVehicles.Count > 0)
            {
                filtered = allCards
                    .Where(r => matchedVehicles.Any(v => IsRateCardApplicableToVehicle(r, v)))
                    .OrderByDescending(r => matchedVehicles.Any(v => r.VehicleId == v.VehicleId) ? 3 : (matchedVehicles.Any(v => r.VehicleTypeId == v.VehicleTypeId) ? 2 : 1))
                    .ThenByDescending(r => r.CustomerId == null ? 1 : 0)
                    .ThenByDescending(r => r.CreatedAt)
                    .ToList();
            }
            else if (hasExplicitVehicleLookup)
            {
                filtered = [];
            }
            else if (!string.IsNullOrWhiteSpace(trimmedQuery))
            {
                filtered = allCards.Where(r => MatchesRateCardText(r, trimmedQuery)).ToList();
            }
            else
            {
                filtered = allCards.ToList();
            }

            totalMatched += filtered.Count;
            foreach (var item in filtered)
            {
                if (mergedItems.Count >= 25) break;
                if (JsonSerializer.SerializeToNode(item) is JsonObject obj)
                {
                    var matchVeh = matchedVehicles.FirstOrDefault(v => IsRateCardApplicableToVehicle(item, v));
                    if (matchVeh != null)
                    {
                        obj["MatchScope"] = item.VehicleId == matchVeh.VehicleId
                            ? $"Direct Vehicle ({matchVeh.VehicleNumber})"
                            : item.VehicleTypeId == matchVeh.VehicleTypeId
                                ? $"Vehicle Type ({matchVeh.TypeName ?? "Matched Type"})"
                                : "Attachable Implement Rate Card";
                    }
                    if (targets.Count > 1 || permissions.IsAllTenantsScope)
                        obj["TenantName"] = tName;
                    mergedItems.Add(obj);
                }
            }
        }

        var envelope = new JsonObject
        {
            ["Items"] = mergedItems,
            ["TotalCount"] = totalMatched,
            ["Scope"] = targets.Count > 1 ? "AllOrganizations" : targets[0].BusinessName
        };

        if (mergedItems.Count > 0 && primaryMatchedVehicle != null)
        {
            var typeLabel = string.IsNullOrWhiteSpace(primaryMatchedVehicle.TypeName)
                ? string.Empty
                : $" ({primaryMatchedVehicle.TypeName})";
            envelope["FilterNote"] = $"Matching Rate Cards for {primaryMatchedVehicle.VehicleNumber}{typeLabel}";
        }
        else if (mergedItems.Count == 0)
        {
            envelope["Message"] = BuildEmptyRateCardMessage(
                primaryMatchedVehicle, vehicleNumberArg, trimmedQuery, otherCardsCount, otherSampleNames);
        }

        return (true, envelope.ToJsonString());
    }

    private static string NormalizePlateForRateMatch(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : new string(value.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    private static List<VehicleResponseDto> ResolveVehiclesForRateCardLookup(
        IReadOnlyList<VehicleResponseDto> fleet,
        long? vehicleId,
        string? vehicleNumber,
        string? query)
    {
        if (vehicleId.HasValue)
            return fleet.Where(v => v.VehicleId == vehicleId.Value).ToList();

        var plateNeedle = NormalizePlateForRateMatch(vehicleNumber);
        if (!string.IsNullOrEmpty(plateNeedle))
        {
            var exact = fleet.Where(v => NormalizePlateForRateMatch(v.VehicleNumber) == plateNeedle).ToList();
            if (exact.Count > 0) return exact;
            if (plateNeedle.Length >= 4)
                return fleet.Where(v =>
                {
                    var vp = NormalizePlateForRateMatch(v.VehicleNumber);
                    return vp.Length >= 4 && (vp.Contains(plateNeedle) || plateNeedle.Contains(vp));
                }).ToList();
            return [];
        }

        var qNorm = NormalizePlateForRateMatch(query);
        if (string.IsNullOrEmpty(qNorm)) return [];

        var exactQ = fleet.Where(v => NormalizePlateForRateMatch(v.VehicleNumber) == qNorm).ToList();
        if (exactQ.Count > 0) return exactQ;

        var plateMatched = fleet.Where(v =>
        {
            var vp = NormalizePlateForRateMatch(v.VehicleNumber);
            return vp.Length >= 4 && qNorm.Contains(vp);
        }).ToList();
        if (plateMatched.Count > 0) return plateMatched;

        return AiFuzzyEntityMatcher.FilterAndRank(
            fleet,
            query,
            v => [v.VehicleNumber, v.BrandName, v.ModelName, v.TypeName],
            maxResults: 10);
    }

    private static bool IsRateCardApplicableToVehicle(RateCardDto card, VehicleResponseDto vehicle)
    {
        if (card.VehicleId == vehicle.VehicleId)
            return true;
        if (card.VehicleTypeId == vehicle.VehicleTypeId && !card.VehicleId.HasValue)
            return vehicle.IsImplement || (!card.ImplementAssetId.HasValue && !card.ImplementMasterId.HasValue);
        if (!card.VehicleId.HasValue && !card.VehicleTypeId.HasValue &&
            (card.ImplementAssetId.HasValue || card.ImplementMasterId.HasValue))
            return vehicle.IsImplement;
        return false;
    }

    private static bool MatchesRateCardText(RateCardDto card, string query)
    {
        var haystack = string.Join(" ", new[]
        {
            card.RateCardName,
            card.VehicleNumber,
            card.VehicleTypeName,
            card.ImplementationName,
            card.ImplementCode,
            card.ImplementName,
            card.CustomerName,
            card.Description
        }.Where(s => !string.IsNullOrWhiteSpace(s)));

        if (haystack.Contains(query, StringComparison.OrdinalIgnoreCase))
            return true;

        var tokens = query.Split([' ', '-', '_', ',', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length > 1 && tokens.All(tok => haystack.Contains(tok, StringComparison.OrdinalIgnoreCase)))
            return true;

        return AiFuzzyEntityMatcher.IsAnyMatch(
            query,
            [
                card.RateCardName,
                card.VehicleNumber,
                card.VehicleTypeName,
                card.ImplementationName,
                card.ImplementCode,
                card.ImplementName,
                card.CustomerName,
                card.Description
            ]);
    }

    private static string BuildEmptyRateCardMessage(
        VehicleResponseDto? matchedVehicle,
        string? vehicleNumberArg,
        string? query,
        int otherCardsCount,
        IReadOnlyList<string> otherSampleNames)
    {
        if (matchedVehicle != null)
        {
            var brandType = string.Join(" · ", new[]
            {
                matchedVehicle.BrandName,
                string.IsNullOrWhiteSpace(matchedVehicle.TypeName) ? null : $"Type: {matchedVehicle.TypeName}"
            }.Where(s => !string.IsNullOrWhiteSpace(s)));
            var vehDesc = string.IsNullOrEmpty(brandType)
                ? matchedVehicle.VehicleNumber
                : $"{matchedVehicle.VehicleNumber} ({brandType})";

            if (otherCardsCount == 0)
                return $"No rate card is configured yet for vehicle {vehDesc}, and there are no rate cards in this organization.";

            var preview = string.Join(", ", otherSampleNames);
            return $"No rate card matched vehicle {vehDesc}. Note: {otherCardsCount} other rate card(s) exist for different vehicles/types ({preview}), which do not apply to {matchedVehicle.VehicleNumber}.";
        }

        if (!string.IsNullOrWhiteSpace(vehicleNumberArg))
            return $"No vehicle found matching '{vehicleNumberArg}', so no rate card could be matched.";

        if (!string.IsNullOrWhiteSpace(query))
        {
            return otherCardsCount > 0
                ? $"No rate card matched '{query}'. ({otherCardsCount} rate card(s) exist for other vehicles/types/clients.)"
                : $"No rate cards found matching '{query}'.";
        }

        return "No rate cards found.";
    }
}
