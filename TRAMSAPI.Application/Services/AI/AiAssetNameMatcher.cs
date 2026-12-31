namespace TRAMSAPI.Application.Services;

internal static class AiAssetNameMatcher
{
    public static readonly Dictionary<string, string[]> FuelAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["diesel"] = new[] { "diesel", "desiel", "deisel", "hsd" },
        ["petrol"] = new[] { "petrol", "gasoline", "ms" },
        ["electric"] = new[] { "electric", "ev", "battery", "bev" },
        ["cng"] = new[] { "cng", "compressed natural gas", "gas" },
        ["lpg"] = new[] { "lpg", "lpg gas", "auto lpg" },
        ["petrol + cng"] = new[] { "petrol + cng", "petrol+cng", "petrol / cng", "petrol and cng", "cng + petrol", "bi-fuel cng" },
        ["petrol + lpg"] = new[] { "petrol + lpg", "petrol+lpg", "petrol / lpg", "petrol and lpg", "lpg + petrol" },
        ["petrol + electric"] = new[] { "petrol + electric", "petrol + ev", "petrol+ev", "petrol hybrid", "strong hybrid", "hybrid petrol", "phev" },
        ["diesel + electric"] = new[] { "diesel + electric", "diesel + ev", "diesel+ev", "diesel hybrid" },
        ["electric + cng"] = new[] { "electric + cng", "ev + cng", "cng + ev" },
    };

    public static readonly Dictionary<string, string[]> ImplementAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["rotavator"] = new[] { "rotavator", "rotator", "rotary" },
        ["kalappai"] = new[] { "kalappai", "kalapai", "cultivator", "plough", "plow" },
        ["spring"] = new[] { "spring cultivator", "spring kalappai", "spring tyne" },
        ["trailer"] = new[] { "trailer", "tipper trailer", "trolley", "private carrier" },
    };

    private static bool IsCombinedFuel(string value) =>
        value.Contains('+') || value.Contains('/') || value.Contains('&') || value.Contains("hybrid", StringComparison.OrdinalIgnoreCase);

    public static bool MatchMasterName(string candidate, string query, IReadOnlyDictionary<string, string[]>? aliases = null)
    {
        var c = candidate.Trim();
        var q = query.Trim();
        if (string.IsNullOrEmpty(c) || string.IsNullOrEmpty(q)) return false;
        if (string.Equals(c, q, StringComparison.OrdinalIgnoreCase)) return true;

        if (aliases != null)
        {
            foreach (var group in aliases.Values)
            {
                var qMatchesGroup = group.Any(g => string.Equals(g, q, StringComparison.OrdinalIgnoreCase));
                var cMatchesGroup = group.Any(g => string.Equals(g, c, StringComparison.OrdinalIgnoreCase));
                if (qMatchesGroup && cMatchesGroup) return true;
            }
        }

        // Prevent combined fuels like 'Petrol + CNG' from accidentally matching single 'Petrol' or 'CNG'
        var qCombined = IsCombinedFuel(q);
        var cCombined = IsCombinedFuel(c);
        if (qCombined != cCombined)
            return false;

        if (c.Contains(q, StringComparison.OrdinalIgnoreCase) || q.Contains(c, StringComparison.OrdinalIgnoreCase))
            return true;

        if (aliases != null)
        {
            foreach (var group in aliases.Values)
            {
                if (group.Any(g => string.Equals(g, q, StringComparison.OrdinalIgnoreCase) || (q.Length >= 4 && q.Contains(g, StringComparison.OrdinalIgnoreCase) && !IsCombinedFuel(q)))
                    && group.Any(g => string.Equals(g, c, StringComparison.OrdinalIgnoreCase) || (c.Length >= 4 && c.Contains(g, StringComparison.OrdinalIgnoreCase) && !IsCombinedFuel(c))))
                {
                    return true;
                }
            }
        }
        return false;
    }

    public static string NormalizePlateCompact(string? raw) =>
        string.IsNullOrWhiteSpace(raw)
            ? string.Empty
            : new string(raw.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
}
