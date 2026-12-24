using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Uploads;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;
using Xunit;

namespace TRAMSAPI.Tests;

public partial class TramsAiSecurityAndWorkflowTests
{
    [Fact]
    public async Task VerticalSlice_GeminiSearchAndPreviewUpdate_ConfirmUpdatesDbAndWritesAudits()
    {
        using var harness = new TramsAiTestHarness();
        await harness.SeedBaselineAsync();
        harness.CurrentUser.ActAs(100, 1001, "Karthik Admin", "FleetAdmin");

        var yesterdayStr = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)).ToString("yyyy-MM-dd");

        harness.FakeEngine.ChatTurns.Enqueue(_ => new AiEngineChatTurnResponseDto
        {
            Status = "tool_calls",
            DetectedLanguage = "tanglish",
            ToolCalls = new List<AiEngineToolCallDto>
            {
                new()
                {
                    CallId = "call_search_1",
                    ToolName = "search_expenses",
                    Arguments = new() { ["query"] = "Diesel", ["fromDate"] = yesterdayStr, ["toDate"] = yesterdayStr }
                }
            },
            Usage = new AiEngineUsageDto { ProviderKey = "gemini", ModelName = "gemini-2.5-flash", PromptTokens = 100, CompletionTokens = 25, TotalTokens = 125, EstimatedCostUsd = 0.0002m, LatencyMs = 80 }
        });

        harness.FakeEngine.ChatTurns.Enqueue(req =>
        {
            Assert.Single(req.ToolRoundOutputs);
            Assert.True(req.ToolRoundOutputs[0].Succeeded);
            Assert.Contains("Diesel Fill TN56", req.ToolRoundOutputs[0].OutputJson);
            Assert.DoesNotContain("Omega Diesel Confidential", req.ToolRoundOutputs[0].OutputJson);

            return new AiEngineChatTurnResponseDto
            {
                Status = "tool_calls",
                DetectedLanguage = "tanglish",
                ToolCalls = new List<AiEngineToolCallDto>
                {
                    new()
                    {
                        CallId = "call_update_2",
                        ToolName = "update_expense",
                        Arguments = new() { ["searchQuery"] = "Diesel", ["targetDate"] = yesterdayStr, ["amount"] = 2500m }
                    }
                },
                Usage = new AiEngineUsageDto { ProviderKey = "gemini", ModelName = "gemini-2.5-flash", PromptTokens = 140, CompletionTokens = 30, TotalTokens = 170, EstimatedCostUsd = 0.0003m, LatencyMs = 90 }
            };
        });

        var chatService = harness.GetService<IAiChatService>();
        var confirmService = harness.GetService<IAiWriteConfirmationService>();

        var chatRes = await chatService.ChatAsync(100, 1001, false, new[] { "FleetAdmin" }, new AiChatRequestDto
        {
            Message = "Change yesterday's diesel expense to 2500",
            Language = "tanglish",
            PreferredProvider = "gemini"
        });

        Assert.True(chatRes.Success, chatRes.Message);
        Assert.NotNull(chatRes.Data);
        Assert.Equal("confirmation_required", chatRes.Data!.Status);
        Assert.NotNull(chatRes.Data.ProposedAction);
        Assert.Equal("Alpha Transport", chatRes.Data.ProposedAction!.CompanyName);
        Assert.Equal("update_expense", chatRes.Data.ProposedAction.ToolName);
        Assert.Contains(chatRes.Data.ProposedAction.Changes, c => c.Field == "Amount" && c.Before!.Contains("1,800") && c.After!.Contains("2,500"));

        // CRITICAL: DB record must NOT change before explicit confirmation
        var beforeConfirmExpense = await harness.Db.Expenses.AsNoTracking().FirstAsync(e => e.ExpenseId == 1001);
        Assert.Equal(1800m, beforeConfirmExpense.Amount);

        var confirmRes = await confirmService.ConfirmAsync(
            100, 1001, false, new[] { "FleetAdmin" },
            chatRes.Data.ProposedAction.ProposalId,
            chatRes.Data.ProposedAction.ConfirmationToken!);

        Assert.True(confirmRes.Success, confirmRes.Message);
        Assert.Equal(AiProposalStatus.Executed, confirmRes.Data!.Status);

        var afterConfirmExpense = await harness.Db.Expenses.AsNoTracking().FirstAsync(e => e.ExpenseId == 1001);
        Assert.Equal(2500m, afterConfirmExpense.Amount);
        Assert.Contains(harness.Db.DataAudits, a => a.TableName == "tb_trams_expense" && a.RecordId == "1001" && a.Action == AuditActionType.Update);
        Assert.Contains(harness.Db.AiAuditLogs, a => a.ProposalId == chatRes.Data.ProposedAction.ProposalId && a.EventType == "ActionExecuted");
        Assert.Equal(2, await harness.Db.AiUsageLogs.CountAsync(u => u.TenantId == 100 && u.ProviderKey == "gemini"));
    }

    [Fact]
    public async Task ReadOnlyUser_CanQueryExpenses_ButDeniedUpdateAndDeleteWithoutLeakingDetails()
    {
        using var harness = new TramsAiTestHarness();
        await harness.SeedBaselineAsync();
        harness.CurrentUser.ActAs(100, 1002, "Meena Viewer", "ExpenseViewer");

        var permChecker = harness.GetService<IAiPermissionChecker>();
        var readExec = harness.GetService<IAiReadToolExecutor>();
        var writePreview = harness.GetService<IAiWritePreviewService>();
        var chatService = harness.GetService<IAiChatService>();

        var perms = await permChecker.GetLivePermissionsAsync(100, 1002, false, new[] { "ExpenseViewer" });
        Assert.NotNull(perms);
        Assert.True(perms!.HasPermission("expenses", "View"));
        Assert.False(perms.HasPermission("expenses", "Edit"));
        Assert.False(perms.HasPermission("expenses", "Delete"));

        var readOutcome = await readExec.ExecuteReadToolAsync(perms, "search_expenses", new() { ["query"] = "Diesel" });
        Assert.True(readOutcome.Succeeded);
        Assert.Contains("Diesel Fill TN56", readOutcome.OutputJson);

        // Even if prompt/model tries delete_expense, WritePreview blocks it and leaks NO record details
        harness.FakeEngine.ChatTurns.Enqueue(_ => new AiEngineChatTurnResponseDto
        {
            Status = "tool_calls",
            ToolCalls = new List<AiEngineToolCallDto>
            {
                new()
                {
                    CallId = "call_del_1",
                    ToolName = "delete_expense",
                    Arguments = new() { ["expenseId"] = 1001L }
                }
            },
            Usage = new AiEngineUsageDto { ProviderKey = "gemini", ModelName = "gemini-2.5-flash", TotalTokens = 50 }
        });

        var chatRes = await chatService.ChatAsync(100, 1002, false, new[] { "ExpenseViewer" }, new AiChatRequestDto
        {
            Message = "Delete Diesel expense 1001",
            Language = "en"
        });

        Assert.True(chatRes.Success, chatRes.Message);
        Assert.Contains("delete_expense (expenses:Delete)", harness.FakeEngine.CapturedChatRequests.Single().DeniedCapabilities);
        Assert.Equal("denied", chatRes.Data!.Status);
        Assert.Null(chatRes.Data.ProposedAction);
        Assert.DoesNotContain("1800", chatRes.Data.Reply);

        var directUpdate = await writePreview.PrepareWriteProposalAsync(
            perms, 1, "update_expense", new() { ["expenseId"] = 1001L, ["amount"] = 100m });
        Assert.True(directUpdate.IsPermissionDenied);
        Assert.Null(directUpdate.Proposal);
        Assert.Equal(1800m, (await harness.Db.Expenses.AsNoTracking().FirstAsync(e => e.ExpenseId == 1001)).Amount);
    }

    [Fact]
    public async Task CrossTenantIsolation_BlocksReadingOrConfirmingOtherTenantRecords()
    {
        using var harness = new TramsAiTestHarness();
        await harness.SeedBaselineAsync();

        var permChecker = harness.GetService<IAiPermissionChecker>();
        var readExec = harness.GetService<IAiReadToolExecutor>();
        var writePreview = harness.GetService<IAiWritePreviewService>();
        var chatService = harness.GetService<IAiChatService>();
        var confirmService = harness.GetService<IAiWriteConfirmationService>();

        // Tenant 200 user creates a conversation and pending proposal on Expense #2001
        harness.CurrentUser.ActAs(200, 2001, "Suresh Omega", "OmegaAdmin");
        var omegaPerms = await permChecker.GetLivePermissionsAsync(200, 2001, false, new[] { "OmegaAdmin" });
        var conv200 = await harness.GetService<IAiRepository>().CreateConversationAsync(new AiConversation
        {
            TenantId = 200, UserId = 2001, Title = "Omega Chat", Language = "en", ProviderKey = "gemini", ModelName = "gemini-2.5-flash"
        });
        var omegaPreview = await writePreview.PrepareWriteProposalAsync(
            omegaPerms!, conv200.ConversationId, "update_expense", new() { ["expenseId"] = 2001L, ["amount"] = 8888m });
        Assert.True(omegaPreview.Succeeded);

        // Switch actor to Tenant 100 Admin
        harness.CurrentUser.ActAs(100, 1001, "Karthik Admin", "FleetAdmin");
        var alphaPerms = await permChecker.GetLivePermissionsAsync(100, 1001, false, new[] { "FleetAdmin" });

        // 1. Search expenses never leaks Tenant 200 expense
        var readRes = await readExec.ExecuteReadToolAsync(alphaPerms!, "search_expenses", new());
        Assert.True(readRes.Succeeded);
        Assert.DoesNotContain("Omega", readRes.OutputJson);

        // 2. Cannot access Tenant 200 conversation history
        var foreignHistory = await chatService.GetMessagesAsync(100, 1001, conv200.ConversationId);
        Assert.False(foreignHistory.Success);

        // 3. Cannot preview write targeting Tenant 200 Expense #2001
        var crossWritePreview = await writePreview.PrepareWriteProposalAsync(
            alphaPerms!, 999, "update_expense", new() { ["expenseId"] = 2001L, ["amount"] = 1m });
        Assert.False(crossWritePreview.Succeeded);
        Assert.Null(crossWritePreview.Proposal);

        // 4. Cannot confirm Tenant 200's proposal using Tenant 100 credentials
        var crossConfirm = await confirmService.ConfirmAsync(
            100, 1001, false, new[] { "FleetAdmin" },
            omegaPreview.Proposal!.ProposalId,
            omegaPreview.Proposal.ConfirmationToken!);
        Assert.False(crossConfirm.Success);
        Assert.Equal(404, crossConfirm.StatusCode);
        Assert.Equal(9999m, (await harness.Db.Expenses.AsNoTracking().FirstAsync(e => e.ExpenseId == 2001)).Amount);
    }

    [Fact]
    public async Task RevokedPermissionAfterPreview_BlocksConfirmationAndPreservesRecord()
    {
        using var harness = new TramsAiTestHarness();
        await harness.SeedBaselineAsync();
        harness.CurrentUser.ActAs(100, 1001, "Karthik Admin", "FleetAdmin");

        var permChecker = harness.GetService<IAiPermissionChecker>();
        var writePreview = harness.GetService<IAiWritePreviewService>();
        var confirmService = harness.GetService<IAiWriteConfirmationService>();

        var perms = await permChecker.GetLivePermissionsAsync(100, 1001, false, new[] { "FleetAdmin" });
        var conv = await harness.GetService<IAiRepository>().CreateConversationAsync(new AiConversation
        {
            TenantId = 100, UserId = 1001, Title = "Revoke Test", Language = "en", ProviderKey = "gemini", ModelName = "gemini-2.5-flash"
        });
        var preview = await writePreview.PrepareWriteProposalAsync(
            perms!, conv.ConversationId, "update_expense", new() { ["expenseId"] = 1001L, ["amount"] = 3300m });
        Assert.True(preview.Succeeded);

        // Admin revokes expenses:Edit before user clicks Confirm
        var expMenuId = await harness.Db.MenuMasters.Where(m => m.MenuKey == "expenses").Select(m => m.MenuId).FirstAsync();
        var editActionId = await harness.Db.ActionMasters.Where(a => a.ActionName == "Edit").Select(a => a.ActionId).FirstAsync();
        var editPerm = await harness.Db.AccessPermissionMappings.FirstAsync(p => p.TenantId == 100 && p.RoleId == 101 && p.MenuId == expMenuId && p.ActionId == editActionId);
        editPerm.IsActive = false;
        await harness.Db.SaveChangesAsync();

        var confirmRes = await confirmService.ConfirmAsync(
            100, 1001, false, new[] { "FleetAdmin" },
            preview.Proposal!.ProposalId,
            preview.Proposal.ConfirmationToken!);

        Assert.False(confirmRes.Success);
        Assert.Equal(403, confirmRes.StatusCode);
        Assert.Equal(1800m, (await harness.Db.Expenses.AsNoTracking().FirstAsync(e => e.ExpenseId == 1001)).Amount);
        Assert.Equal(AiProposalStatus.Denied, (await harness.Db.AiActionProposals.AsNoTracking().FirstAsync(p => p.ProposalId == preview.Proposal.ProposalId)).Status);
    }
}
