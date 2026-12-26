using System.Globalization;
using System.Text.Json;
using TRAMSAPI.Application.DTOs.AI;

namespace TRAMSAPI.Application.Services;

public partial class AiChatService
{
    public const string LocalSkillPrefix = "[LOCAL_SKILL]";
    public const string LocalQaPrefix = "[LOCAL_QA]";

    internal static string? BuildAssistantMessageMetadataJson(
        AiActionProposalDto? proposal,
        AiEngineToolCallDto? capturedWriteCall,
        List<AiEngineToolCallDto> executedReadCalls,
        string refDate,
        bool canSaveAsStaticQa)
    {
        var meta = new Dictionary<string, object?>();
        if (proposal != null)
            meta["proposalId"] = proposal.ProposalId;

        var recipeCall = capturedWriteCall ?? (executedReadCalls.Count == 1 ? executedReadCalls[0] : null);
        if (recipeCall != null)
        {
            meta["learnedSkill"] = new Dictionary<string, object?>
            {
                ["kind"] = "tool_recipe",
                ["toolName"] = recipeCall.ToolName,
                ["isWrite"] = capturedWriteCall != null,
                ["argumentsTemplate"] = ParameterizeRelativeDates(recipeCall.Arguments, refDate)
            };
        }
        else if (canSaveAsStaticQa)
        {
            meta["canSaveAsStaticQa"] = true;
        }

        if (meta.Count == 0)
            return null;

        var json = JsonSerializer.Serialize(meta);
        if (json.Length <= 2000)
            return json;

        // Stay strictly within tb_trams_ai_message.metadata_json (MaxLength 2000)
        if (proposal != null)
            return JsonSerializer.Serialize(new Dictionary<string, object?> { ["proposalId"] = proposal.ProposalId });

        return null;
    }

    public static string? TryExtractGuidanceFromMessageMetadata(
        string? metadataJson,
        string? assistantContent,
        bool allowStaticQaFallback = false)
    {
        if (!string.IsNullOrWhiteSpace(metadataJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(metadataJson);
                if (doc.RootElement.TryGetProperty("learnedSkill", out var skillEl) &&
                    skillEl.ValueKind == JsonValueKind.Object)
                {
                    var candidate = $"{LocalSkillPrefix}{skillEl.GetRawText()}";
                    if (candidate.Length <= 1500)
                        return candidate;
                }

                if (allowStaticQaFallback &&
                    doc.RootElement.TryGetProperty("canSaveAsStaticQa", out var qaFlag) &&
                    qaFlag.ValueKind == JsonValueKind.True &&
                    !string.IsNullOrWhiteSpace(assistantContent))
                {
                    return BuildBoundedLocalQaRule(assistantContent);
                }
            }
            catch (JsonException)
            {
                // Ignore malformed historical metadata
            }
        }

        if (allowStaticQaFallback && !string.IsNullOrWhiteSpace(assistantContent))
            return BuildBoundedLocalQaRule(assistantContent);

        return null;
    }

    private static string BuildBoundedLocalQaRule(string answerText)
    {
        var clean = answerText.Trim();
        var maxChars = Math.Min(clean.Length, 1250);
        while (maxChars >= 40)
        {
            var payload = $"{LocalQaPrefix}{JsonSerializer.Serialize(new { kind = "qa", answer = clean[..maxChars] })}";
            if (payload.Length <= 1500)
                return payload;
            maxChars -= 120;
        }
        return $"{LocalQaPrefix}{JsonSerializer.Serialize(new { kind = "qa", answer = clean[..Math.Min(clean.Length, 40)] })}";
    }

    private static Dictionary<string, object?> ParameterizeRelativeDates(
        Dictionary<string, object?> arguments,
        string refDate)
    {
        DateOnly.TryParseExact(refDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var today);
        var todayIso = today != default ? today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : refDate;
        var yesterdayIso = today != default ? today.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty;
        var tomorrowIso = today != default ? today.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty;

        var result = new Dictionary<string, object?>();
        foreach (var (key, val) in arguments.Take(10))
        {
            if (val is JsonElement el)
                result[key] = ConvertJsonElement(el, todayIso, yesterdayIso, tomorrowIso);
            else if (val is string strVal)
                result[key] = ReplaceDateToken(strVal, todayIso, yesterdayIso, tomorrowIso);
            else
                result[key] = val;
        }
        return result;
    }

    private static object? ConvertJsonElement(JsonElement el, string todayIso, string yesterdayIso, string tomorrowIso) =>
        el.ValueKind switch
        {
            JsonValueKind.String => ReplaceDateToken(el.GetString() ?? string.Empty, todayIso, yesterdayIso, tomorrowIso),
            JsonValueKind.Number => el.TryGetInt64(out var l) ? l : el.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null
        };

    private static string ReplaceDateToken(string raw, string todayIso, string yesterdayIso, string tomorrowIso)
    {
        var trimmed = raw.Trim();
        if (!string.IsNullOrEmpty(yesterdayIso) && string.Equals(trimmed, yesterdayIso, StringComparison.OrdinalIgnoreCase))
            return "{yesterday}";
        if (!string.IsNullOrEmpty(todayIso) && string.Equals(trimmed, todayIso, StringComparison.OrdinalIgnoreCase))
            return "{today}";
        if (!string.IsNullOrEmpty(tomorrowIso) && string.Equals(trimmed, tomorrowIso, StringComparison.OrdinalIgnoreCase))
            return "{tomorrow}";
        return trimmed.Length > 180 ? trimmed[..180] : trimmed;
    }
}
