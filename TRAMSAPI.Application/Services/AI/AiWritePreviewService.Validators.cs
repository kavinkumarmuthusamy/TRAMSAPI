using System.Text.RegularExpressions;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Implements;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Application.Services;

public partial class AiWritePreviewService
{
    private static readonly Regex IndianMobileRegex = new(@"^[6-9]\d{9}$", RegexOptions.Compiled);
    private static readonly Regex EmailFormatRegex = new(@"^[^\s@]+@[^\s@]+\.[^\s@]+$", RegexOptions.Compiled);
    private static readonly Regex DriverLicenseRegex = new(@"^[A-Z0-9][A-Z0-9\s-]{4,48}[A-Z0-9]$", RegexOptions.Compiled);

    private static AiWritePreviewOutcome ValidationError(string message) =>
        new(false, false, false, message, null, new());

    private static string? ValidateLength(string? value, int maxLength, string fieldLabel) =>
        !string.IsNullOrWhiteSpace(value) && value.Trim().Length > maxLength
            ? $"{fieldLabel} cannot exceed {maxLength} characters."
            : null;

    private static bool TryNormalizeIndianMobile(string? raw, out string normalized, out string? error)
    {
        normalized = string.Empty;
        error = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = "Enter a valid 10-digit Indian mobile number.";
            return false;
        }

        var digits = Regex.Replace(raw, @"\D", string.Empty);
        if (digits.Length == 12 && digits.StartsWith("91", StringComparison.Ordinal))
            digits = digits[2..];
        else if (digits.Length == 11 && digits.StartsWith("0", StringComparison.Ordinal))
            digits = digits[1..];

        if (!IndianMobileRegex.IsMatch(digits))
        {
            error = $"'{raw.Trim()}' is not a valid 10-digit Indian mobile number (must start with 6-9).";
            return false;
        }

        normalized = digits;
        return true;
    }

    private static bool IsValidEmailFormat(string? raw) =>
        !string.IsNullOrWhiteSpace(raw) && raw.Trim().Length <= 150 && EmailFormatRegex.IsMatch(raw.Trim());

    private static bool TryNormalizeLicenseNo(string? raw, out string? normalized, out string? error)
    {
        normalized = null;
        error = null;
        if (string.IsNullOrWhiteSpace(raw))
            return true;

        var upper = raw.Trim().ToUpperInvariant();
        if (upper.Length < 6 || upper.Length > 50 || !DriverLicenseRegex.IsMatch(upper))
        {
            error = $"'{raw.Trim()}' is not a valid driving license number (6-50 chars, e.g. TN01 20200012345).";
            return false;
        }

        normalized = upper;
        return true;
    }

    private static bool TryParseStrictEnum<TEnum>(string? raw, TEnum defaultValue, out TEnum parsed)
        where TEnum : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            parsed = defaultValue;
            return true;
        }

        var clean = raw.Trim().Replace("-", "_").Replace(" ", "_");
        if (Enum.TryParse<TEnum>(clean, true, out parsed) && Enum.IsDefined(parsed))
            return true;

        parsed = defaultValue;
        return false;
    }

    private async Task<(long? ImplementAssetId, string? ImplementLabel, AiWritePreviewOutcome? ErrorOrClarification)>
        ResolveImplementAssetAsync(
            long tenantId,
            long? implementAssetId,
            string? implementName,
            string actionContext,
            CancellationToken ct)
    {
        if (implementAssetId.HasValue && implementAssetId.Value > 0)
        {
            var byId = await _implementAssetService.GetByIdAsync(tenantId, implementAssetId.Value, ct);
            if (!byId.Success || byId.Data == null)
                return (null, null, ValidationError($"Implement asset #{implementAssetId.Value} was not found."));
            var lbl = string.IsNullOrWhiteSpace(byId.Data.Name)
                ? byId.Data.ImplementCode
                : $"{byId.Data.ImplementCode} — {byId.Data.Name}";
            return (implementAssetId.Value, lbl, null);
        }

        if (string.IsNullOrWhiteSpace(implementName))
            return (null, null, null);

        var search = await _implementAssetService.GetAllAsync(
            tenantId,
            new ImplementAssetFilterDto { TenantId = tenantId, Search = implementName.Trim(), PageSize = 8 },
            ct);
        var matches = search.Data?.Items ?? Array.Empty<ImplementAssetDto>();
        if (matches.Count == 0)
            return (null, null, ValidationError($"No implement asset found matching '{implementName}'."));

        if (matches.Count > 1)
        {
            var exact = matches.FirstOrDefault(i =>
                string.Equals(i.ImplementCode, implementName.Trim(), StringComparison.OrdinalIgnoreCase) ||
                string.Equals(i.Name, implementName.Trim(), StringComparison.OrdinalIgnoreCase));
            if (exact != null)
            {
                var exactLbl = string.IsNullOrWhiteSpace(exact.Name)
                    ? exact.ImplementCode
                    : $"{exact.ImplementCode} — {exact.Name}";
                return (exact.ImplementAssetId, exactLbl, null);
            }

            var opts = matches.Select(i => new AiClarificationOptionDto
            {
                Label = $"{i.ImplementCode} ({i.Name ?? i.ImplementationName})",
                Value = $"{actionContext} using implementAssetId {i.ImplementAssetId} ({i.ImplementCode})"
            }).ToList();
            return (null, null, new AiWritePreviewOutcome(
                false, false, true, "Multiple implement assets matched. Select the exact implement:", null, opts));
        }

        var one = matches[0];
        var oneLbl = string.IsNullOrWhiteSpace(one.Name)
            ? one.ImplementCode
            : $"{one.ImplementCode} — {one.Name}";
        return (one.ImplementAssetId, oneLbl, null);
    }
}
