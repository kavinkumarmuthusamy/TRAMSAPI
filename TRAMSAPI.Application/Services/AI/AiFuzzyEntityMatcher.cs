using System.Text;

namespace TRAMSAPI.Application.Services;

/// <summary>
/// Dynamic fuzzy entity matcher for live tenant records (brands, vehicles, clients,
/// drivers, users, implements, rate cards, jobs, expenses, and maintenance).
/// Handles dropped/swapped/extra characters, merged/split words ("kavinkumar" vs "Kavin Kumar"),
/// single-token partial names ("kavin" / "kumar"), and Indian-English phonetic variations
/// ("saraj" / "sawraj" vs "Swaraj", "kavein" / "kawin" vs "Kavin") without hardcoded lists.
/// </summary>
public static class AiFuzzyEntityMatcher
{
    public const double DefaultThreshold = 0.72;

    public static bool IsAnyMatch(string? query, IEnumerable<string?> candidates, double threshold = DefaultThreshold) =>
        BestScore(query, candidates) >= threshold;

    public static bool IsAnyMatch(string? query, double threshold = DefaultThreshold, params string?[] candidates) =>
        BestScore(query, candidates) >= threshold;

    public static List<TItem> FilterAndRank<TItem>(
        IEnumerable<TItem> items,
        string? query,
        Func<TItem, IEnumerable<string?>> candidateSelector,
        int maxResults = 25,
        double threshold = DefaultThreshold)
    {
        if (string.IsNullOrWhiteSpace(query))
            return items.Take(maxResults).ToList();

        return items
            .Select(item => (Item: item, Score: BestScore(query, candidateSelector(item))))
            .Where(x => x.Score >= threshold)
            .OrderByDescending(x => x.Score)
            .Take(maxResults)
            .Select(x => x.Item)
            .ToList();
    }

    public static double BestScore(string? query, IEnumerable<string?> candidates)
    {
        if (string.IsNullOrWhiteSpace(query)) return 0.0;
        var qRaw = query.Trim();
        var qCompact = NormalizeCompact(qRaw);
        if (qCompact.Length < 2) return 0.0;

        var qTokens = Tokenize(qRaw);
        var qPhon = NormalizePhonetic(qCompact);
        var qCons = ConsonantSkeleton(qCompact);
        var qIsNumericHeavy = qCompact.Count(char.IsDigit) >= 2;

        double best = 0.0;
        foreach (var candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            var score = ScoreField(qRaw, qCompact, qTokens, qPhon, qCons, qIsNumericHeavy, candidate.Trim());
            if (score > best)
            {
                best = score;
                if (best >= 0.995) break;
            }
        }
        return best;
    }

    private static double ScoreField(
        string qRaw,
        string qCompact,
        string[] qTokens,
        string qPhon,
        string qCons,
        bool qIsNumericHeavy,
        string cRaw)
    {
        if (string.Equals(cRaw, qRaw, StringComparison.OrdinalIgnoreCase))
            return 1.0;

        var cCompact = NormalizeCompact(cRaw);
        if (cCompact.Length == 0) return 0.0;

        if (cCompact == qCompact)
            return 0.99;

        if (qRaw.Length >= 3 && cRaw.Contains(qRaw, StringComparison.OrdinalIgnoreCase))
            return 0.94;

        if (qCompact.Length >= 4 && cCompact.Contains(qCompact, StringComparison.OrdinalIgnoreCase))
            return 0.92;

        // Protect registration plates, phone numbers, and numeric codes from fuzzy false positives
        if (qIsNumericHeavy)
        {
            if (qCompact.Length >= 4 && qCompact.Contains(cCompact, StringComparison.OrdinalIgnoreCase) && cCompact.Length >= 4)
                return 0.85;
            return 0.0;
        }

        var cTokens = Tokenize(cRaw);

        // Exact token matching ("kavin" or "kumar" in "Kavin Kumar")
        if (qTokens.Length > 0 && cTokens.Length > 0)
        {
            var exactTokenHits = qTokens.Count(qt => cTokens.Any(ct => ct == qt));
            if (exactTokenHits == qTokens.Length)
                return qTokens.Length == cTokens.Length ? 0.98 : 0.93;
        }

        // For very short queries (<= 3 chars), require exact / substring / exact token match only
        if (qCompact.Length <= 3)
            return 0.0;

        var cPhon = NormalizePhonetic(cCompact);
        if (qPhon.Length >= 4 && cPhon == qPhon)
            return 0.95;

        if (qPhon.Length >= 5 && cPhon.Contains(qPhon, StringComparison.Ordinal))
            return 0.89;

        double best = 0.0;

        // Compact full-string similarity (catches "kavinkmar" vs "Kavin Kumar", "sawaraaj" vs "Swaraj")
        if (Math.Abs(qCompact.Length - cCompact.Length) <= 4)
        {
            best = Math.Max(best, TokenSimilarity(qCompact, cCompact, qPhon, qCons));
        }

        // Multi-token best-pair matching (catches "kavein kumar" vs "Kavin Kumar", "ashoke leland" vs "Ashok Leyland")
        if (qTokens.Length >= 2 && cTokens.Length >= 1)
        {
            double sum = 0.0;
            double minTok = 1.0;
            foreach (var qt in qTokens)
            {
                if (qt.Length < 2) continue;
                var qtPhon = NormalizePhonetic(qt);
                var qtCons = ConsonantSkeleton(qt);
                double bestTok = 0.0;
                foreach (var ct in cTokens)
                {
                    bestTok = Math.Max(bestTok, TokenSimilarity(qt, ct, qtPhon, qtCons));
                }
                sum += bestTok;
                minTok = Math.Min(minTok, bestTok);
            }
            var avg = sum / qTokens.Count(t => t.Length >= 2);
            if (minTok >= 0.62 && avg >= 0.74)
                best = Math.Max(best, Math.Min(0.96, avg + 0.04));
        }

        // Single query token against each candidate token (catches "saraj" / "sawraj" vs "Swaraj Nova", "kavein" vs "Kavin Kumar")
        if (qTokens.Length == 1 && qCompact.Length >= 4)
        {
            foreach (var ct in cTokens)
            {
                if (ct.Length < 3) continue;
                var sim = TokenSimilarity(qTokens[0], ct, qPhon, qCons);
                if (sim > best) best = sim;
            }
        }

        return best;
    }

    private static double TokenSimilarity(string a, string b, string aPhon, string aCons)
    {
        if (a == b) return 1.0;
        if (a.Length <= 3 || b.Length <= 3)
            return a == b ? 1.0 : 0.0;

        var bPhon = NormalizePhonetic(b);
        if (aPhon.Length >= 4 && aPhon == bPhon)
            return 0.92;

        var rawSim = DamerauLevenshteinSimilarity(a, b);
        var phonSim = (aPhon.Length >= 3 && bPhon.Length >= 3)
            ? DamerauLevenshteinSimilarity(aPhon, bPhon)
            : 0.0;

        var bCons = ConsonantSkeleton(b);
        double consSim = 0.0;
        if (aCons.Length >= 3 && bCons.Length >= 3)
        {
            if (aCons == bCons)
                consSim = 0.88;
            else if (aCons[0] == bCons[0] && Math.Abs(aCons.Length - bCons.Length) <= 1)
                consSim = DamerauLevenshteinSimilarity(aCons, bCons) * 0.94;
        }

        // Also boost clean transposition / 1-edit matches on length >= 5 (e.g. "saraj"/"sawraj" vs "swaraj" = 0.833)
        return Math.Max(rawSim, Math.Max(phonSim, consSim));
    }

    private static string NormalizeCompact(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (char.IsLetterOrDigit(ch))
                sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }

    private static string[] Tokenize(string value)
    {
        var tokens = new List<string>();
        var sb = new StringBuilder();
        foreach (var ch in value)
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
            else if (sb.Length > 0)
            {
                tokens.Add(sb.ToString());
                sb.Clear();
            }
        }
        if (sb.Length > 0)
            tokens.Add(sb.ToString());
        return tokens.ToArray();
    }

    /// <summary>
    /// Folds common Indian-English / Tamil transliteration spelling swaps into a canonical form.
    /// </summary>
    public static string NormalizePhonetic(string compactLower)
    {
        if (string.IsNullOrEmpty(compactLower)) return string.Empty;
        var s = compactLower.ToLowerInvariant()
            .Replace("ph", "f")
            .Replace("sh", "s")
            .Replace("zh", "l")
            .Replace("th", "t")
            .Replace("dh", "d")
            .Replace("kh", "k")
            .Replace("bh", "b")
            .Replace("gh", "g")
            .Replace("ck", "k")
            .Replace("qu", "k")
            .Replace("ee", "i")
            .Replace("ei", "i")
            .Replace("ie", "i")
            .Replace("ey", "i")
            .Replace("ai", "i")
            .Replace("oo", "u")
            .Replace("ou", "u")
            .Replace("aa", "a")
            .Replace('w', 'v')
            .Replace('y', 'i');

        var sb = new StringBuilder(s.Length);
        char prev = '\0';
        foreach (var ch in s)
        {
            if (ch != prev)
            {
                sb.Append(ch);
                prev = ch;
            }
        }
        return sb.ToString();
    }

    private static string ConsonantSkeleton(string compactLower)
    {
        var phon = NormalizePhonetic(compactLower);
        if (phon.Length == 0) return string.Empty;
        var sb = new StringBuilder(phon.Length);
        sb.Append(phon[0]);
        char prev = phon[0];
        for (var i = 1; i < phon.Length; i++)
        {
            var ch = phon[i];
            if (ch is 'a' or 'e' or 'i' or 'o' or 'u')
                continue;
            if (ch != prev)
            {
                sb.Append(ch);
                prev = ch;
            }
        }
        return sb.ToString();
    }

    private static double DamerauLevenshteinSimilarity(string a, string b)
    {
        var maxLen = Math.Max(a.Length, b.Length);
        if (maxLen == 0) return 1.0;
        var dist = DamerauLevenshteinDistance(a, b);
        return 1.0 - (double)dist / maxLen;
    }

    private static int DamerauLevenshteinDistance(string a, string b)
    {
        var m = a.Length;
        var n = b.Length;
        var dp = new int[m + 1, n + 1];
        for (var i = 0; i <= m; i++) dp[i, 0] = i;
        for (var j = 0; j <= n; j++) dp[0, j] = j;

        for (var i = 1; i <= m; i++)
        {
            for (var j = 1; j <= n; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                var val = Math.Min(
                    Math.Min(dp[i - 1, j] + 1, dp[i, j - 1] + 1),
                    dp[i - 1, j - 1] + cost);

                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    val = Math.Min(val, dp[i - 2, j - 2] + 1);

                dp[i, j] = val;
            }
        }
        return dp[m, n];
    }
}
