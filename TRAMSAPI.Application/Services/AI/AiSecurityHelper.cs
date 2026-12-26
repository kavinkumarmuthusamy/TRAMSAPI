using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TRAMSAPI.Application.Services;

internal static class AiSecurityHelper
{
    public static string ComputeSha256Hex(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public static string GenerateSecureToken()
    {
        return Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
    }

    public static string GenerateTemporaryPassword()
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(12))
            .Replace('+', 'A')
            .Replace('/', '9')
            .TrimEnd('=');
        return $"Trams@{token}";
    }

    public static bool FixedTimeHashEquals(string rawToken, string expectedSha256Hex)
    {
        if (string.IsNullOrWhiteSpace(rawToken) || string.IsNullOrWhiteSpace(expectedSha256Hex))
            return false;

        var computed = ComputeSha256Hex(rawToken.Trim());
        var a = Encoding.UTF8.GetBytes(computed);
        var b = Encoding.UTF8.GetBytes(expectedSha256Hex.Trim().ToLowerInvariant());
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    public static string? TryGetString(Dictionary<string, object?> args, string key)
    {
        if (!args.TryGetValue(key, out var raw) || raw == null)
            return null;

        if (raw is JsonElement je)
        {
            return je.ValueKind switch
            {
                JsonValueKind.String => je.GetString()?.Trim(),
                JsonValueKind.Number => je.GetRawText(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => null
            };
        }

        return raw.ToString()?.Trim();
    }

    public static long? TryGetLong(Dictionary<string, object?> args, string key)
    {
        if (!args.TryGetValue(key, out var raw) || raw == null)
            return null;

        if (raw is JsonElement je)
        {
            if (je.ValueKind == JsonValueKind.Number && je.TryGetInt64(out var l)) return l;
            if (je.ValueKind == JsonValueKind.Number && je.TryGetDecimal(out var d)) return Convert.ToInt64(d);
            if (je.ValueKind == JsonValueKind.String && long.TryParse(je.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)) return parsed;
            return null;
        }

        if (raw is long lv) return lv;
        if (raw is int iv) return iv;
        return long.TryParse(raw.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) ? p : null;
    }

    public static decimal? TryGetDecimal(Dictionary<string, object?> args, string key)
    {
        if (!args.TryGetValue(key, out var raw) || raw == null)
            return null;

        if (raw is JsonElement je)
        {
            if (je.ValueKind == JsonValueKind.Number && je.TryGetDecimal(out var d)) return d;
            if (je.ValueKind == JsonValueKind.String)
            {
                var cleaned = (je.GetString() ?? "").Replace(",", "").Replace("₹", "").Trim();
                if (decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
                    return parsed;
            }
            return null;
        }

        if (raw is decimal dv) return dv;
        if (raw is double dbv) return Convert.ToDecimal(dbv);
        if (raw is int iv) return iv;
        if (raw is long lv) return lv;
        var text = (raw.ToString() ?? "").Replace(",", "").Replace("₹", "").Trim();
        return decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var p) ? p : null;
    }

    public static bool? TryGetBool(Dictionary<string, object?> args, string key)
    {
        if (!args.TryGetValue(key, out var raw) || raw == null)
            return null;

        if (raw is JsonElement je)
        {
            if (je.ValueKind == JsonValueKind.True) return true;
            if (je.ValueKind == JsonValueKind.False) return false;
            if (je.ValueKind == JsonValueKind.String && bool.TryParse(je.GetString(), out var b)) return b;
            return null;
        }

        if (raw is bool bv) return bv;
        return bool.TryParse(raw.ToString(), out var parsed) ? parsed : null;
    }

    public static DateOnly? TryGetDateOnly(Dictionary<string, object?> args, string key)
    {
        var str = TryGetString(args, key);
        if (string.IsNullOrWhiteSpace(str)) return null;

        if (DateOnly.TryParseExact(str, ["yyyy-MM-dd", "dd-MM-yyyy", "dd/MM/yyyy", "MM/dd/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            return d;

        return DateOnly.TryParse(str, CultureInfo.InvariantCulture, DateTimeStyles.None, out var fallback) ? fallback : null;
    }
}
