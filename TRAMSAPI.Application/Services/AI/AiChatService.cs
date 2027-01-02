using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public partial class AiChatService : BaseService, IAiChatService
{
    private readonly IAiRepository _aiRepo;
    private readonly IAiPermissionChecker _permChecker;
    private readonly IAiToolRegistry _toolRegistry;
    private readonly IAiReadToolExecutor _readExecutor;
    private readonly IAiWritePreviewService _writePreview;
    private readonly IAiEngineClient _engineClient;
    private readonly int _maxHistoryMessages;
    private readonly int _maxToolHops;

    public AiChatService(
        IAiRepository aiRepo,
        IAiPermissionChecker permChecker,
        IAiToolRegistry toolRegistry,
        IAiReadToolExecutor readExecutor,
        IAiWritePreviewService writePreview,
        IAiEngineClient engineClient,
        IConfiguration configuration,
        ILogger<AiChatService> logger) : base(logger)
    {
        _aiRepo = aiRepo;
        _permChecker = permChecker;
        _toolRegistry = toolRegistry;
        _readExecutor = readExecutor;
        _writePreview = writePreview;
        _engineClient = engineClient;
        _maxHistoryMessages = int.TryParse(configuration["AiSettings:MaxHistoryMessages"], out var h) && h > 0 ? h : 20;
        _maxToolHops = int.TryParse(configuration["AiSettings:MaxToolHops"], out var t) && t > 0 ? t : 4;
    }

    public async Task<ServiceResult<IReadOnlyList<AiProviderInfoDto>>> GetProvidersAsync(CancellationToken ct = default)
    {
        try
        {
            var providers = await _engineClient.GetProvidersAsync(ct);
            return ServiceResult<IReadOnlyList<AiProviderInfoDto>>.Ok(providers);
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "TRAMSAI provider status fetch failed.");
            var detail = string.IsNullOrWhiteSpace(ex.Message) ? "connection failed" : ex.Message;
            if (detail.Length > 200) detail = detail[..200];
            var reason = detail.Contains("401", StringComparison.OrdinalIgnoreCase)
                ? detail
                : $"TRAMSAI unreachable ({detail}) — retry or wake AI.";
            return ServiceResult<IReadOnlyList<AiProviderInfoDto>>.Ok(new List<AiProviderInfoDto>
            {
                new() { ProviderKey = "gemini", DisplayName = "Google Gemini", ModelName = "gemini-3.5-flash-lite", Enabled = false, SupportsVision = true, SupportsTools = true, Reason = reason }
            });
        }
    }

    public Task<ServiceResult<IReadOnlyList<AiConversationDto>>> ListConversationsAsync(long tenantId, long userId, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var list = await _aiRepo.ListConversationsAsync(tenantId, userId, 30, ct);
            var dtos = list.Select(c => new AiConversationDto
            {
                ConversationId = c.ConversationId,
                Title = c.Title,
                Language = c.Language,
                ProviderKey = c.ProviderKey,
                ModelName = c.ModelName,
                CreatedAt = c.CreatedAt,
                UpdatedAt = c.UpdatedAt
            }).ToList();
            return ServiceResult<IReadOnlyList<AiConversationDto>>.Ok(dtos);
        }, "listing AI conversations", ct);

    public Task<ServiceResult<IReadOnlyList<AiMessageDto>>> GetMessagesAsync(long tenantId, long userId, long conversationId, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var conv = await _aiRepo.GetConversationAsync(tenantId, userId, conversationId, ct);
            if (conv == null) return ServiceResult<IReadOnlyList<AiMessageDto>>.NotFound("Conversation not found.");

            var msgs = await _aiRepo.GetRecentMessagesAsync(tenantId, userId, conversationId, 50, ct);
            var dtos = msgs.Select(m => new AiMessageDto
            {
                MessageId = m.MessageId,
                ConversationId = m.ConversationId,
                Role = m.Role,
                Content = m.Content,
                Language = m.Language,
                ProviderKey = m.ProviderKey,
                ModelName = m.ModelName,
                CreatedAt = m.CreatedAt
            }).ToList();
            return ServiceResult<IReadOnlyList<AiMessageDto>>.Ok(dtos);
        }, "loading AI messages", ct);

    public Task<ServiceResult<bool>> DeleteConversationAsync(long tenantId, long userId, long conversationId, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var deleted = await _aiRepo.DeleteConversationAsync(tenantId, userId, conversationId, ct);
            return deleted ? ServiceResult<bool>.Ok(true, "Conversation deleted.") : ServiceResult<bool>.NotFound("Conversation not found.");
        }, "deleting AI conversation", ct);

    public Task<ServiceResult<AiChatResponseDto>> ChatAsync(
        long tenantId,
        long userId,
        bool isSystemUser,
        IReadOnlyList<string> jwtRoles,
        AiChatRequestDto request,
        CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var perms = await _permChecker.GetLivePermissionsAsync(tenantId, userId, isSystemUser, jwtRoles, ct);
            if (perms == null)
                return ServiceResult<AiChatResponseDto>.Unauthorized("Your user account or organization is inactive.");

            AiConversation conversation;
            if (request.ConversationId.HasValue && request.ConversationId.Value > 0)
            {
                var found = await _aiRepo.GetConversationAsync(tenantId, userId, request.ConversationId.Value, ct);
                if (found == null)
                    return ServiceResult<AiChatResponseDto>.NotFound("Conversation not found for your account.");
                conversation = found;
            }
            else
            {
                var title = request.Message.Trim();
                if (title.Length > 80) title = title[..80] + "...";
                conversation = await _aiRepo.CreateConversationAsync(new AiConversation
                {
                    TenantId = tenantId,
                    UserId = userId,
                    Title = title,
                    Language = request.Language,
                    ProviderKey = request.PreferredProvider ?? "gemini",
                    ModelName = string.Empty,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                }, ct);
            }

            var recentHistory = await _aiRepo.GetRecentMessagesAsync(tenantId, userId, conversation.ConversationId, _maxHistoryMessages, ct);
            await _aiRepo.AddMessageAsync(new AiMessage
            {
                ConversationId = conversation.ConversationId,
                TenantId = tenantId,
                UserId = userId,
                Role = "user",
                Content = request.Message.Trim(),
                Language = request.Language,
                CreatedAt = DateTime.UtcNow
            }, ct);

            AiEngineMediaContextDto? mediaContext = null;
            if (request.MediaAssetId.HasValue && request.MediaAssetId.Value > 0)
            {
                var media = await _aiRepo.GetMediaAssetAsync(tenantId, userId, request.MediaAssetId.Value, ct);
                if (media == null)
                    return ServiceResult<AiChatResponseDto>.NotFound("Attached media upload was not found for your account.");

                mediaContext = new AiEngineMediaContextDto
                {
                    MediaAssetId = media.MediaAssetId,
                    AssetKind = media.AssetKind.ToString(),
                    ExtractedSummary = media.ExtractionJson ?? string.Empty,
                    RawOcrText = string.Empty,
                    InjectionDetected = media.InjectionDetected
                };
            }

            var permittedTools = _toolRegistry.GetPermittedEngineTools(perms, out var deniedCapabilities);
            var approvedHints = await _aiRepo.GetApprovedFeedbackHintsAsync(tenantId, 100, ct);
            var refDate = DateTime.UtcNow.AddHours(5.5).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            var engineRequest = new AiEngineChatTurnRequestDto
            {
                CompanyName = perms.CompanyName,
                UserDisplayName = perms.UserName,
                UserRoles = perms.Roles.ToList(),
                Message = request.Message.Trim(),
                Language = request.Language,
                PreferredProvider = request.PreferredProvider,
                ReferenceDate = refDate,
                PermittedTools = permittedTools,
                DeniedCapabilities = deniedCapabilities,
                History = recentHistory.Select(m => new AiEngineHistoryTurnDto { Role = m.Role, Content = m.Content }).ToList(),
                ToolRoundOutputs = new List<AiEngineToolOutputDto>(),
                MediaContext = mediaContext,
                ApprovedFeedbackHints = approvedHints.ToList(),
                UseRag = request.UseRag,
                AllowFailover = request.AllowFailover
            };

            AiEngineChatTurnResponseDto? lastEngineResp = null;
            AiActionProposalDto? proposedAction = null;
            var executedReadCalls = new List<AiEngineToolCallDto>();
            AiEngineToolCallDto? capturedWriteCall = null;
            var fallbackNotices = new List<string>();
            var totalPromptTokens = 0;
            var totalCompletionTokens = 0;
            var totalCostUsd = 0m;
            var totalLatencyMs = 0;

            for (var hop = 0; hop < _maxToolHops; hop++)
            {
                lastEngineResp = await _engineClient.RunChatTurnAsync(engineRequest, ct);

                if (string.Equals(lastEngineResp.Status, "tool_calls", StringComparison.OrdinalIgnoreCase) &&
                    (string.Equals(lastEngineResp.Usage.ProviderKey, "local-cache", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(lastEngineResp.Usage.ProviderKey, "local-inbuilt", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(lastEngineResp.Usage.ProviderKey, "local", StringComparison.OrdinalIgnoreCase)))
                {
                    engineRequest.PreferredProvider = lastEngineResp.Usage.ProviderKey;
                }

                if (!string.IsNullOrWhiteSpace(lastEngineResp.FallbackNotice))
                {
                    fallbackNotices.Add(lastEngineResp.FallbackNotice);
                    // Pin subsequent hops in this turn to the healthy provider that answered
                    engineRequest.PreferredProvider = lastEngineResp.Usage.ProviderKey;

                    await _aiRepo.AddAuditLogAsync(new AiAuditLog
                    {
                        TenantId = tenantId,
                        UserId = userId,
                        ConversationId = conversation.ConversationId,
                        EventType = "ProviderFailover",
                        ToolName = string.Empty,
                        MenuKey = "ai_assistant",
                        RequiredAction = "View",
                        Outcome = $"SwitchedTo:{lastEngineResp.Usage.ProviderKey}",
                        Detail = lastEngineResp.FallbackNotice.Length > 480
                            ? lastEngineResp.FallbackNotice[..480]
                            : lastEngineResp.FallbackNotice,
                        CreatedAt = DateTime.UtcNow
                    }, ct);
                }

                totalPromptTokens += lastEngineResp.Usage.PromptTokens;
                totalCompletionTokens += lastEngineResp.Usage.CompletionTokens;
                totalCostUsd += lastEngineResp.Usage.EstimatedCostUsd;
                totalLatencyMs += lastEngineResp.Usage.LatencyMs;

                await _aiRepo.AddUsageLogAsync(new AiUsageLog
                {
                    TenantId = tenantId,
                    UserId = userId,
                    ConversationId = conversation.ConversationId,
                    Purpose = AiTaskPurpose.Chat,
                    ProviderKey = lastEngineResp.Usage.ProviderKey,
                    ModelName = lastEngineResp.Usage.ModelName,
                    PromptTokens = lastEngineResp.Usage.PromptTokens,
                    CompletionTokens = lastEngineResp.Usage.CompletionTokens,
                    TotalTokens = lastEngineResp.Usage.TotalTokens,
                    EstimatedCostUsd = lastEngineResp.Usage.EstimatedCostUsd,
                    LatencyMs = lastEngineResp.Usage.LatencyMs,
                    Succeeded = true,
                    CreatedAt = DateTime.UtcNow
                }, ct);

                if (!string.Equals(lastEngineResp.Status, "tool_calls", StringComparison.OrdinalIgnoreCase) || lastEngineResp.ToolCalls.Count == 0)
                {
                    break;
                }

                // Check for a write tool call first -> NEVER auto-execute writes; prepare preview card & stop loop!
                var writeCall = lastEngineResp.ToolCalls.FirstOrDefault(tc =>
                {
                    var desc = _toolRegistry.FindTool(tc.ToolName);
                    return desc?.IsWrite == true;
                });

                if (writeCall != null)
                {
                    var previewOutcome = await _writePreview.PrepareWriteProposalAsync(
                        perms, conversation.ConversationId, writeCall.ToolName, writeCall.Arguments, ct);

                    if (previewOutcome.IsPermissionDenied)
                    {
                        lastEngineResp.Status = "denied";
                        lastEngineResp.Reply = previewOutcome.ErrorMessage ?? "Permission denied for that action.";
                    }
                    else if (previewOutcome.NeedsClarification)
                    {
                        lastEngineResp.Status = "clarification";
                        lastEngineResp.Reply = previewOutcome.ErrorMessage ?? "Please clarify which record you want to update.";
                        lastEngineResp.ClarificationOptions = previewOutcome.ClarificationOptions.Select(o => new AiEngineClarificationItemDto
                        {
                            Label = o.Label,
                            Value = o.Value,
                            Metadata = o.Metadata
                        }).ToList();
                    }
                    else if (previewOutcome.Succeeded && previewOutcome.Proposal != null)
                    {
                        capturedWriteCall = writeCall;
                        proposedAction = previewOutcome.Proposal;
                        lastEngineResp.Status = "confirmation_required";
                        lastEngineResp.Reply = $"Please review and confirm this change for {perms.CompanyName}:\n**{proposedAction.Summary}**";
                    }
                    else
                    {
                        lastEngineResp.Status = "final_answer";
                        lastEngineResp.Reply = previewOutcome.ErrorMessage ?? "Unable to prepare action preview.";
                    }
                    break;
                }

                // Execute allowlisted READ tools on .NET side and append outputs for the next hop
                var needsReadClarification = false;
                foreach (var call in lastEngineResp.ToolCalls)
                {
                    var (ok, json) = await _readExecutor.ExecuteReadToolAsync(perms, call.ToolName, call.Arguments, ct);
                    if (ok)
                    {
                        executedReadCalls.Add(call);
                        if (TryExtractReadClarification(json, out var clarPrompt, out var clarOptions))
                        {
                            lastEngineResp.Status = "clarification";
                            lastEngineResp.Reply = clarPrompt;
                            lastEngineResp.ClarificationOptions = clarOptions;
                            needsReadClarification = true;
                        }
                    }
                    engineRequest.ToolRoundOutputs.Add(new AiEngineToolOutputDto
                    {
                        CallId = call.CallId,
                        ToolName = call.ToolName,
                        Succeeded = ok,
                        OutputJson = json
                    });

                    await _aiRepo.AddAuditLogAsync(new AiAuditLog
                    {
                        TenantId = tenantId,
                        UserId = userId,
                        ConversationId = conversation.ConversationId,
                        EventType = "ReadToolExecuted",
                        ToolName = call.ToolName,
                        MenuKey = _toolRegistry.FindTool(call.ToolName)?.MenuKey ?? "",
                        RequiredAction = "View",
                        Outcome = ok ? "Success" : "Failed",
                        CreatedAt = DateTime.UtcNow
                    }, ct);

                    if (needsReadClarification) break;
                }
                if (needsReadClarification) break;
            }

            if (lastEngineResp == null)
                return ServiceResult<AiChatResponseDto>.BadGateway("AI engine returned no response.");

            conversation.ProviderKey = lastEngineResp.Usage.ProviderKey;
            conversation.ModelName = lastEngineResp.Usage.ModelName;
            conversation.Language = lastEngineResp.DetectedLanguage;
            conversation.UpdatedAt = DateTime.UtcNow;
            await _aiRepo.UpdateConversationAsync(conversation, ct);

            var canSaveAsStaticQa = string.Equals(lastEngineResp.Status, "final_answer", StringComparison.OrdinalIgnoreCase)
                && executedReadCalls.Count == 0
                && proposedAction == null
                && !string.IsNullOrWhiteSpace(lastEngineResp.Reply);

            var assistantMsg = await _aiRepo.AddMessageAsync(new AiMessage
            {
                ConversationId = conversation.ConversationId,
                TenantId = tenantId,
                UserId = userId,
                Role = "assistant",
                Content = lastEngineResp.Reply,
                Language = lastEngineResp.DetectedLanguage,
                ProviderKey = lastEngineResp.Usage.ProviderKey,
                ModelName = lastEngineResp.Usage.ModelName,
                MetadataJson = BuildAssistantMessageMetadataJson(proposedAction, capturedWriteCall, executedReadCalls, refDate, canSaveAsStaticQa),
                CreatedAt = DateTime.UtcNow
            }, ct);

            return ServiceResult<AiChatResponseDto>.Ok(new AiChatResponseDto
            {
                ConversationId = conversation.ConversationId,
                MessageId = assistantMsg.MessageId,
                Status = lastEngineResp.Status,
                Reply = lastEngineResp.Reply,
                DetectedLanguage = lastEngineResp.DetectedLanguage,
                ProviderKey = lastEngineResp.Usage.ProviderKey,
                ModelName = lastEngineResp.Usage.ModelName,
                ProposedAction = proposedAction,
                ClarificationOptions = lastEngineResp.ClarificationOptions.Select(o => new AiClarificationOptionDto
                {
                    Label = o.Label,
                    Value = o.Value,
                    Metadata = o.Metadata
                }).ToList(),
                Citations = lastEngineResp.Citations.Select(c => new AiRagCitationDto
                {
                    SourceFile = c.SourceFile,
                    Section = c.Section,
                    Snippet = c.Snippet,
                    Score = c.Score
                }).ToList(),
                Usage = new AiUsageSummaryItemDto
                {
                    ProviderKey = lastEngineResp.Usage.ProviderKey,
                    ModelName = lastEngineResp.Usage.ModelName,
                    PromptTokens = totalPromptTokens,
                    CompletionTokens = totalCompletionTokens,
                    TotalTokens = totalPromptTokens + totalCompletionTokens,
                    EstimatedCostUsd = totalCostUsd,
                    LatencyMs = totalLatencyMs
                },
                InjectionWarning = lastEngineResp.InjectionWarning,
                FallbackNotice = fallbackNotices.Count > 0 ? string.Join(" ", fallbackNotices.Distinct()) : null
            });
        }, "processing AI chat request", ct);

    private static bool TryExtractReadClarification(
        string json,
        out string prompt,
        out List<AiEngineClarificationItemDto> options)
    {
        prompt = string.Empty;
        options = new List<AiEngineClarificationItemDto>();
        if (string.IsNullOrWhiteSpace(json) || !json.Contains("\"NeedsClarification\":true", StringComparison.OrdinalIgnoreCase))
            return false;

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("NeedsClarification", out var flag) || flag.ValueKind != JsonValueKind.True)
                return false;

            prompt = root.TryGetProperty("ClarificationPrompt", out var pEl) && pEl.ValueKind == JsonValueKind.String
                ? pEl.GetString() ?? "Multiple records matched. Please select which one you mean:"
                : "Multiple records matched. Please select which one you mean:";

            if (root.TryGetProperty("ClarificationOptions", out var optsEl) && optsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in optsEl.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    var lbl = item.TryGetProperty("Label", out var lEl) && lEl.ValueKind == JsonValueKind.String ? lEl.GetString() : null;
                    var val = item.TryGetProperty("Value", out var vEl) && vEl.ValueKind == JsonValueKind.String ? vEl.GetString() : null;
                    if (!string.IsNullOrWhiteSpace(lbl) && !string.IsNullOrWhiteSpace(val))
                        options.Add(new AiEngineClarificationItemDto { Label = lbl, Value = val });
                }
            }
            return options.Count > 0;
        }
        catch
        {
            return false;
        }
    }
}
