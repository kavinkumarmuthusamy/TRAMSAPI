using System.Globalization;
using System.Net;
using System.Net.Sockets;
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

    public static bool TryNormalizeSafePublicImageUrl(string? raw, out Uri? normalizedUri)
    {
        normalizedUri = null;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        var trimmed = raw.Trim();
        if (trimmed.Length is < 12 or > 500)
            return false;

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            string.IsNullOrWhiteSpace(uri.Host))
        {
            return false;
        }

        var host = uri.Host.Trim('.').ToLowerInvariant();
        if (host is "localhost" or "127.0.0.1" or "0.0.0.0" or "::1" ||
            host.EndsWith(".local", StringComparison.Ordinal) ||
            host.EndsWith(".internal", StringComparison.Ordinal))
        {
            return false;
        }

        if (IPAddress.TryParse(host, out var literalIp) && !IsPublicIpAddress(literalIp))
            return false;

        normalizedUri = uri;
        return true;
    }

    public static async Task<bool> IsPublicRemoteHostAsync(Uri uri, CancellationToken ct)
    {
        if (uri.Scheme != Uri.UriSchemeHttps || string.IsNullOrWhiteSpace(uri.Host))
            return false;

        if (IPAddress.TryParse(uri.Host, out var literalIp))
            return IsPublicIpAddress(literalIp);

        try
        {
            var addresses = await Dns.GetHostAddressesAsync(uri.Host, ct);
            return addresses.Length > 0 && addresses.All(IsPublicIpAddress);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsPublicIpAddress(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) || ip.Equals(IPAddress.IPv6Loopback))
            return false;

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (ip.IsIPv6LinkLocal || ip.IsIPv6Multicast || ip.IsIPv6SiteLocal || ip.IsIPv6UniqueLocal)
                return false;
            if (ip.IsIPv4MappedToIPv6)
                return IsPublicIpAddress(ip.MapToIPv4());
            return true;
        }

        var bytes = ip.GetAddressBytes();
        if (bytes.Length != 4)
            return false;

        // Block 10.0.0.0/8, 127.0.0.0/8, 169.254.0.0/16, 172.16.0.0/12, 192.168.0.0/16, 100.64.0.0/10, 0.0.0.0/8
        if (bytes[0] is 0 or 10 or 127)
            return false;
        if (bytes[0] == 169 && bytes[1] == 254)
            return false;
        if (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
            return false;
        if (bytes[0] == 192 && bytes[1] == 168)
            return false;
        if (bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127)
            return false;
        return bytes[0] < 224;
    }
}
