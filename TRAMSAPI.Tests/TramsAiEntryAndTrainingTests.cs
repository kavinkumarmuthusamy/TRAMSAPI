using Microsoft.EntityFrameworkCore;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;
using Xunit;

namespace TRAMSAPI.Tests;

public partial class TramsAiSecurityAndWorkflowTests
{
    [Fact]
    public async Task CreateJobAndCreateExpense_PreviewAndConfirm_CreatesRealDatabaseRecords()
    {
        using var harness = new TramsAiTestHarness();
        await harness.SeedBaselineAsync();

        // Grant jobs permissions to FleetAdmin + seed an active Customer user
        var menus = await harness.Db.MenuMasters.IgnoreQueryFilters().ToListAsync();
        var actions = await harness.Db.ActionMasters.IgnoreQueryFilters()
            .ToDictionaryAsync(a => a.ActionName, a => a.ActionId, StringComparer.OrdinalIgnoreCase);
        var jobsMenuId = menus.First(m => m.MenuKey == "jobs").MenuId;

        long nextPermId = 50001;
        foreach (var act in new[] { "View", "Create", "Edit", "Delete" })
        {
            harness.Db.AccessPermissionMappings.Add(new AccessPermissionMapping
            {
                AccessPermissionId = nextPermId++,
                TenantId = 100,
                RoleId = 101,
                MenuId = jobsMenuId,
                ActionId = actions[act],
                IsActive = true
            });
        }

        harness.Db.Roles.Add(new Role { RoleId = 109, TenantId = 100, RoleName = "Customer", IsActive = true });
        harness.Db.Users.Add(new User
        {
            UserId = 1099, TenantId = 100, Name = "Murugan Farm", Email = "murugan@alpha.test",
            PhoneNo = "9888888099", PasswordHash = "x", IsActive = true
        });
        harness.Db.UserRoleMappings.Add(new UserRoleMapping
        {
            UserRoleId = 1099, TenantId = 100, UserId = 1099, RoleId = 109, IsActive = true
        });
        await harness.Db.SaveChangesAsync();

        harness.CurrentUser.ActAs(100, 1001, "Karthik Admin", "FleetAdmin");

        var permChecker = harness.GetService<IAiPermissionChecker>();
        var previewSvc = harness.GetService<IAiWritePreviewService>();
        var confirmSvc = harness.GetService<IAiWriteConfirmationService>();
        var aiRepo = harness.GetService<IAiRepository>();
        var perms = await permChecker.GetLivePermissionsAsync(100, 1001, false, new[] { "FleetAdmin" });
        Assert.NotNull(perms);
        var conv = await aiRepo.CreateConversationAsync(new AiConversation
        {
            TenantId = 100, UserId = 1001, Title = "Entry Test", Language = "tanglish", ProviderKey = "gemini", ModelName = "gemini-3.5-flash-lite"
        });

        // 1. Create Expense with keyword category resolution ("diesel" -> "Fuel") and vehicle lookup
        var expPreview = await previewSvc.PrepareWriteProposalAsync(perms!, conv.ConversationId, "create_expense", new()
        {
            ["title"] = "Diesel Pump",
            ["amount"] = 2200m,
            ["paymentMode"] = "UPI",
            ["vehicleNumber"] = "TN561234",
            ["categoryName"] = "diesel"
        });
        Assert.True(expPreview.Succeeded, expPreview.ErrorMessage);
        Assert.Contains(expPreview.Proposal!.Changes, c => c.Field == "Category" && c.After == "Fuel");

        var expConfirm = await confirmSvc.ConfirmAsync(
            100, 1001, false, new[] { "FleetAdmin" },
            expPreview.Proposal.ProposalId, expPreview.Proposal.ConfirmationToken!);
        Assert.True(expConfirm.Success, expConfirm.Message);
        Assert.Contains(harness.Db.Expenses, e => e.TenantId == 100 && e.Title == "Diesel Pump" && e.Amount == 2200m && e.VehicleId == 1001);

        // 2. Create Rental Job via AI Preview + Confirm
        var jobPreview = await previewSvc.PrepareWriteProposalAsync(perms!, conv.ConversationId, "create_job", new()
        {
            ["customerName"] = "Murugan",
            ["vehicleNumber"] = "TN561234",
            ["unitType"] = "Hours",
            ["quantity"] = 4m,
            ["ratePerUnit"] = 1200m,
            ["workLocation"] = "Pollachi Field"
        });
        Assert.True(jobPreview.Succeeded, jobPreview.ErrorMessage);
        Assert.Contains(jobPreview.Proposal!.Changes, c => c.Field == "Billing" && c.After!.Contains("4,800"));

        var jobConfirm = await confirmSvc.ConfirmAsync(
            100, 1001, false, new[] { "FleetAdmin" },
            jobPreview.Proposal.ProposalId, jobPreview.Proposal.ConfirmationToken!);
        Assert.True(jobConfirm.Success, jobConfirm.Message);
        Assert.Contains(harness.Db.Jobs, j => j.TenantId == 100 && j.CustomerId == 1099 && j.TotalAmount == 4800m);
    }

    [Fact]
    public async Task CreateTrainingExample_AdminAddsApprovedRule_IncludedInAiEnginePrompt()
    {
        using var harness = new TramsAiTestHarness();
        await harness.SeedBaselineAsync();
        harness.CurrentUser.ActAs(100, 1001, "Karthik Admin", "FleetAdmin");

        var feedbackSvc = harness.GetService<IAiFeedbackUsageService>();
        var created = await feedbackSvc.CreateTrainingExampleAsync(
            100, 1001, false, new[] { "FleetAdmin" },
            new AiTrainingExampleCreateDto
            {
                PromptExample = "TN56 ku diesel podu",
                GuidanceRule = "Default TN56 to Tractor TN561234 and Fuel category."
            });

        Assert.True(created.Success, created.Message);
        Assert.Equal(AiFeedbackStatus.Approved, created.Data!.ApprovalStatus);

        var chatRes = await harness.GetService<IAiChatService>().ChatAsync(
            100, 1001, false, new[] { "FleetAdmin" },
            new AiChatRequestDto
            {
                Message = "TN56 ku diesel 1500 podu",
                Language = "tanglish"
            });

        Assert.True(chatRes.Success, chatRes.Message);
        var sentReq = harness.FakeEngine.CapturedChatRequests.Last();
        Assert.Contains(sentReq.ApprovedFeedbackHints,
            h => h.PromptExample == "TN56 ku diesel podu" && h.CorrectedGuidance.Contains("TN561234"));
    }

    [Fact]
    public async Task ConfirmedCloudToolResponse_SavesParameterizedLocalSkill_WithStrictAdminRbac()
    {
        using var harness = new TramsAiTestHarness();
        await harness.SeedBaselineAsync();

        var istToday = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5.5));
        var istYesterdayIso = istToday.AddDays(-1).ToString("yyyy-MM-dd");

        harness.CurrentUser.ActAs(100, 1001, "Karthik Admin", "FleetAdmin");

        // Enqueue Hop 0 (cloud picks search_expenses) and Hop 1 (cloud summarizes live DB output)
        harness.FakeEngine.ChatTurns.Enqueue(_ => new AiEngineChatTurnResponseDto
        {
            Status = "tool_calls",
            DetectedLanguage = "tanglish",
            ToolCalls = new List<AiEngineToolCallDto>
            {
                new()
                {
                    CallId = "call_1",
                    ToolName = "search_expenses",
                    Arguments = new Dictionary<string, object?>
                    {
                        ["fromDate"] = istYesterdayIso,
                        ["toDate"] = istYesterdayIso
                    }
                }
            },
            Usage = new AiEngineUsageDto
            {
                ProviderKey = "gemini",
                ModelName = "gemini-3.5-flash-lite",
                PromptTokens = 80,
                CompletionTokens = 25,
                TotalTokens = 105
            }
        });
        harness.FakeEngine.ChatTurns.Enqueue(_ => new AiEngineChatTurnResponseDto
        {
            Status = "final_answer",
            Reply = "Nethu vehicle expense Rs 1,850.",
            DetectedLanguage = "tanglish",
            Usage = new AiEngineUsageDto
            {
                ProviderKey = "gemini",
                ModelName = "gemini-3.5-flash-lite",
                PromptTokens = 90,
                CompletionTokens = 30,
                TotalTokens = 120
            }
        });

        var chatSvc = harness.GetService<IAiChatService>();
        var feedbackSvc = harness.GetService<IAiFeedbackUsageService>();

        var firstChat = await chatSvc.ChatAsync(
            100, 1001, false, new[] { "FleetAdmin" },
            new AiChatRequestDto
            {
                Message = "Nethu vehicle expense evlo?",
                Language = "tanglish"
            });
        Assert.True(firstChat.Success, firstChat.Message);
        Assert.True(firstChat.Data!.MessageId > 0);

        // Admin confirms solution -> immediately saves Approved [LOCAL_SKILL] with {yesterday} placeholder
        var saveSkill = await feedbackSvc.SubmitFeedbackAsync(
            100, 1001,
            new AiFeedbackCreateDto
            {
                ConversationId = firstChat.Data.ConversationId,
                MessageId = firstChat.Data.MessageId,
                Rating = 1,
                UserPrompt = "Nethu vehicle expense evlo?",
                AssistantResponse = firstChat.Data.Reply,
                SaveAsLocalSkill = true
            },
            CancellationToken.None,
            isSystemUser: false,
            jwtRoles: new[] { "FleetAdmin" });

        Assert.True(saveSkill.Success, saveSkill.Message);
        Assert.Equal(AiFeedbackStatus.Approved, saveSkill.Data!.ApprovalStatus);
        Assert.NotNull(saveSkill.Data.CorrectedGuidance);
        Assert.StartsWith("[LOCAL_SKILL]", saveSkill.Data.CorrectedGuidance);
        Assert.Contains("search_expenses", saveSkill.Data.CorrectedGuidance);
        Assert.Contains("{yesterday}", saveSkill.Data.CorrectedGuidance);

        // Non-admin clicking SaveAsLocalSkill is kept Pending (strict RBAC: cannot self-approve local skills)
        harness.CurrentUser.ActAs(100, 1002, "Ravi Driver", "Driver");
        var unprivSave = await feedbackSvc.SubmitFeedbackAsync(
            100, 1002,
            new AiFeedbackCreateDto
            {
                Rating = 1,
                UserPrompt = "Driver trick prompt",
                AssistantResponse = "Should remain pending",
                SaveAsLocalSkill = true
            },
            CancellationToken.None,
            isSystemUser: false,
            jwtRoles: new[] { "Driver" });

        Assert.True(unprivSave.Success, unprivSave.Message);
        Assert.Equal(AiFeedbackStatus.Pending, unprivSave.Data!.ApprovalStatus);

        // Subsequent turn in tenant 100 receives approved [LOCAL_SKILL] and keeps Hop 1 pinned to local-cache
        harness.CurrentUser.ActAs(100, 1001, "Karthik Admin", "FleetAdmin");
        harness.FakeEngine.ChatTurns.Enqueue(_ => new AiEngineChatTurnResponseDto
        {
            Status = "tool_calls",
            DetectedLanguage = "tanglish",
            ToolCalls = new List<AiEngineToolCallDto>
            {
                new()
                {
                    CallId = "local_skill_1",
                    ToolName = "search_expenses",
                    Arguments = new Dictionary<string, object?> { ["fromDate"] = istYesterdayIso, ["toDate"] = istYesterdayIso }
                }
            },
            Usage = new AiEngineUsageDto { ProviderKey = "local-cache", ModelName = "learned-skill", TotalTokens = 0 }
        });
        harness.FakeEngine.ChatTurns.Enqueue(req =>
        {
            Assert.Equal("local-cache", req.PreferredProvider);
            return new AiEngineChatTurnResponseDto
            {
                Status = "final_answer",
                Reply = "Found 1 record(s) | Total: Rs 1,850.00",
                DetectedLanguage = "tanglish",
                Usage = new AiEngineUsageDto { ProviderKey = "local-cache", ModelName = "learned-skill", TotalTokens = 0 }
            };
        });

        var repeatChat = await chatSvc.ChatAsync(
            100, 1001, false, new[] { "FleetAdmin" },
            new AiChatRequestDto
            {
                ConversationId = firstChat.Data.ConversationId,
                Message = "Yesterday vehicle expense evlo",
                Language = "tanglish"
            });

        Assert.True(repeatChat.Success, repeatChat.Message);
        Assert.Equal("local-cache", repeatChat.Data!.ProviderKey);
        Assert.Equal(0, repeatChat.Data.Usage!.TotalTokens);
        var hop0Req = harness.FakeEngine.CapturedChatRequests[^2];
        Assert.Contains(hop0Req.ApprovedFeedbackHints, h => h.CorrectedGuidance.StartsWith("[LOCAL_SKILL]"));
    }
}
