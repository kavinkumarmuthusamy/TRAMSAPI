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

    [Fact]
    public async Task DeveloperAllTenantsVsSingleTenant_And_RoleFilteredReadTools_EnforceRbacAndScope()
    {
        using var harness = new TramsAiTestHarness();
        await harness.SeedBaselineAsync();

        var menus = await harness.Db.MenuMasters.IgnoreQueryFilters().ToListAsync();
        var viewActionId = await harness.Db.ActionMasters.IgnoreQueryFilters()
            .Where(a => a.ActionName == "View").Select(a => a.ActionId).FirstAsync();
        var settingsMenuId = menus.First(m => m.MenuKey == "settings").MenuId;
        var orgMenuId = menus.First(m => m.MenuKey == "organizations").MenuId;

        // Global roles (TenantId = 0): Developer, Owner, Client/Customer, Loader/Unloader
        harness.Db.Roles.AddRange(
            new Role { RoleId = 901, TenantId = 0, RoleName = "Developer", IsSystemRole = true, IsActive = true },
            new Role { RoleId = 902, TenantId = 0, RoleName = "Owner", IsActive = true },
            new Role { RoleId = 903, TenantId = 0, RoleName = "Client/Customer", IsActive = true },
            new Role { RoleId = 904, TenantId = 0, RoleName = "Loader/Unloader", IsActive = true }
        );

        harness.Db.Users.AddRange(
            new User { UserId = 999, TenantId = 100, Name = "Super Dev", Email = "dev@trams.test", PhoneNo = "9000000999", PasswordHash = "x", IsSystemUser = true, IsActive = true },
            new User { UserId = 1101, TenantId = 100, Name = "Alpha Owner", Email = "owner@alpha.test", PhoneNo = "9111111101", PasswordHash = "x", IsActive = true },
            new User { UserId = 1102, TenantId = 100, Name = "Alpha Loader", Email = "loader@alpha.test", PhoneNo = "9111111102", PasswordHash = "x", IsActive = true },
            new User { UserId = 1103, TenantId = 100, Name = "Alpha Client", Email = "client@alpha.test", PhoneNo = "9111111103", PasswordHash = "x", IsActive = true },
            new User { UserId = 2101, TenantId = 200, Name = "Omega Owner", Email = "owner@omega.test", PhoneNo = "9222222101", PasswordHash = "x", IsActive = true },
            new User { UserId = 2102, TenantId = 200, Name = "Omega Loader", Email = "loader@omega.test", PhoneNo = "9222222102", PasswordHash = "x", IsActive = true }
        );

        harness.Db.UserRoleMappings.AddRange(
            new UserRoleMapping { UserRoleId = 9991, TenantId = 100, UserId = 999, RoleId = 901, IsActive = true },
            new UserRoleMapping { UserRoleId = 11011, TenantId = 100, UserId = 1101, RoleId = 902, IsActive = true },
            new UserRoleMapping { UserRoleId = 11021, TenantId = 100, UserId = 1102, RoleId = 904, IsActive = true },
            new UserRoleMapping { UserRoleId = 11031, TenantId = 100, UserId = 1103, RoleId = 903, IsActive = true },
            new UserRoleMapping { UserRoleId = 21011, TenantId = 200, UserId = 2101, RoleId = 902, IsActive = true },
            new UserRoleMapping { UserRoleId = 21021, TenantId = 200, UserId = 2102, RoleId = 904, IsActive = true }
        );

        // Grant Tenant 100 Owner Role ONLY Tenant 100 settings:View & organizations:View
        harness.Db.AccessPermissionMappings.AddRange(
            new AccessPermissionMapping { AccessPermissionId = 60001, TenantId = 100, RoleId = 902, MenuId = settingsMenuId, ActionId = viewActionId, IsActive = true },
            new AccessPermissionMapping { AccessPermissionId = 60002, TenantId = 100, RoleId = 902, MenuId = orgMenuId, ActionId = viewActionId, IsActive = true }
        );
        await harness.Db.SaveChangesAsync();

        var permChecker = harness.GetService<IAiPermissionChecker>();
        var readExec = harness.GetService<IAiReadToolExecutor>();

        // 1. Developer in All-Tenants Mode (TenantId = 0) gets ALL organizations, ALL roles/users, and ALL tenant vehicles
        harness.CurrentUser.TenantId = 100;
        harness.CurrentUser.UserId = 999;
        harness.CurrentUser.IsSystemUser = true;
        harness.CurrentUser.Roles = new[] { "Developer" };

        var devAllPerms = await permChecker.GetLivePermissionsAsync(0, 999, true, new[] { "Developer" });
        Assert.NotNull(devAllPerms);
        Assert.True(devAllPerms!.IsAllTenantsScope);
        Assert.Equal("All Organizations", devAllPerms.CompanyName);

        var allOrgs = await readExec.ExecuteReadToolAsync(devAllPerms, "search_organizations", new());
        Assert.True(allOrgs.Succeeded);
        Assert.Contains("Alpha Transport", allOrgs.OutputJson);
        Assert.Contains("Omega Logistics", allOrgs.OutputJson);

        var allOwners = await readExec.ExecuteReadToolAsync(devAllPerms, "search_users", new() { ["roleName"] = "Owner" });
        Assert.True(allOwners.Succeeded);
        Assert.Contains("Alpha Owner", allOwners.OutputJson);
        Assert.Contains("Omega Owner", allOwners.OutputJson);

        var allLoaders = await readExec.ExecuteReadToolAsync(devAllPerms, "search_users", new() { ["roleName"] = "loading" });
        Assert.True(allLoaders.Succeeded);
        Assert.Contains("Alpha Loader", allLoaders.OutputJson);
        Assert.Contains("Omega Loader", allLoaders.OutputJson);
        Assert.DoesNotContain("Alpha Owner", allLoaders.OutputJson);

        var allClients = await readExec.ExecuteReadToolAsync(devAllPerms, "search_users", new() { ["roleName"] = "Client" });
        Assert.True(allClients.Succeeded);
        Assert.Contains("Alpha Client", allClients.OutputJson);

        var allVehicles = await readExec.ExecuteReadToolAsync(devAllPerms, "search_vehicles", new());
        Assert.True(allVehicles.Succeeded);
        Assert.Contains("TN561234", allVehicles.OutputJson);
        Assert.Contains("KA019999", allVehicles.OutputJson);

        // 2. Developer switched to Particular Tenant (TenantId = 200) sees ONLY Omega Logistics data
        var devOmegaPerms = await permChecker.GetLivePermissionsAsync(200, 999, true, new[] { "Developer" });
        Assert.NotNull(devOmegaPerms);
        Assert.False(devOmegaPerms!.IsAllTenantsScope);
        Assert.Equal("Omega Logistics", devOmegaPerms.CompanyName);

        var omegaLoaders = await readExec.ExecuteReadToolAsync(devOmegaPerms, "search_users", new() { ["roleName"] = "Loader" });
        Assert.True(omegaLoaders.Succeeded);
        Assert.Contains("Omega Loader", omegaLoaders.OutputJson);
        Assert.DoesNotContain("Alpha Loader", omegaLoaders.OutputJson);

        var omegaVehicles = await readExec.ExecuteReadToolAsync(devOmegaPerms, "search_vehicles", new());
        Assert.True(omegaVehicles.Succeeded);
        Assert.Contains("KA019999", omegaVehicles.OutputJson);
        Assert.DoesNotContain("TN561234", omegaVehicles.OutputJson);

        // 3. Non-Developer (Alpha Owner in Tenant 100) is blocked from Tenant 0 / Tenant 200 and sees ONLY Alpha data
        harness.CurrentUser.ActAs(100, 1101, "Alpha Owner", "Owner");
        Assert.Null(await permChecker.GetLivePermissionsAsync(0, 1101, false, new[] { "Owner" }));
        Assert.Null(await permChecker.GetLivePermissionsAsync(200, 1101, false, new[] { "Owner" }));

        var alphaOwnerPerms = await permChecker.GetLivePermissionsAsync(100, 1101, false, new[] { "Owner" });
        Assert.NotNull(alphaOwnerPerms);
        Assert.False(alphaOwnerPerms!.IsFullAccess);

        // Even if model passes tenantId=200 argument, non-Developer stays locked to Tenant 100
        var alphaUsersOnly = await readExec.ExecuteReadToolAsync(alphaOwnerPerms, "search_users", new() { ["roleName"] = "Owner", ["tenantId"] = 200L });
        Assert.True(alphaUsersOnly.Succeeded);
        Assert.Contains("Alpha Owner", alphaUsersOnly.OutputJson);
        Assert.DoesNotContain("Omega Owner", alphaUsersOnly.OutputJson);

        var alphaOrgOnly = await readExec.ExecuteReadToolAsync(alphaOwnerPerms, "search_organizations", new());
        Assert.True(alphaOrgOnly.Succeeded);
        Assert.Contains("Alpha Transport", alphaOrgOnly.OutputJson);
        Assert.DoesNotContain("Omega Logistics", alphaOrgOnly.OutputJson);

        // 4. Restricted role (ExpenseViewer without settings:View / organizations:View) is denied those tools
        harness.CurrentUser.ActAs(100, 1002, "Meena Viewer", "ExpenseViewer");
        var viewerPerms = await permChecker.GetLivePermissionsAsync(100, 1002, false, new[] { "ExpenseViewer" });
        Assert.NotNull(viewerPerms);
        var deniedUsers = await readExec.ExecuteReadToolAsync(viewerPerms!, "search_users", new() { ["roleName"] = "Owner" });
        Assert.False(deniedUsers.Succeeded);
        Assert.Contains("Permission denied", deniedUsers.OutputJson);
        var deniedBank = await readExec.ExecuteReadToolAsync(viewerPerms!, "search_bank_accounts", new());
        Assert.False(deniedBank.Succeeded);
    }

    [Fact]
    public async Task CreateRateCard_WithVehicleAndImplementCategory_PreviewConfirmSavesAndEnforcesRbac()
    {
        using var harness = new TramsAiTestHarness();
        await harness.SeedBaselineAsync();

        var menus = await harness.Db.MenuMasters.IgnoreQueryFilters().ToListAsync();
        var actions = await harness.Db.ActionMasters.IgnoreQueryFilters().ToDictionaryAsync(a => a.ActionName, a => a.ActionId, StringComparer.OrdinalIgnoreCase);
        var rateMenuId = menus.First(m => m.MenuKey == "rate_cards").MenuId;
        harness.Db.AccessPermissionMappings.AddRange(
            new AccessPermissionMapping { AccessPermissionId = 95001, TenantId = 100, RoleId = 101, MenuId = rateMenuId, ActionId = actions["View"], IsActive = true },
            new AccessPermissionMapping { AccessPermissionId = 95002, TenantId = 100, RoleId = 101, MenuId = rateMenuId, ActionId = actions["Create"], IsActive = true }
        );
        harness.Db.Vehicles.Add(new Vehicle
        {
            VehicleId = 1002, TenantId = 100, VehicleTypeId = 1001, VehicleBrandId = 1001, FuelTypeId = 1001,
            VehicleNumber = "TN36AB8461", ModelName = "Swaraj Nova", IsImplement = true, CurrentKilometers = 1254, CreatedBy = 1001
        });
        harness.Db.ImplementationMasters.Add(new ImplementationMaster
        {
            ImplementationMasterId = 1001, TenantId = 100, VehicleTypeId = 1001, ImplementationName = "kalappai", IsActive = true, CreatedBy = 1001
        });
        await harness.Db.SaveChangesAsync();

        harness.CurrentUser.ActAs(100, 1001, "Karthik Admin", "FleetAdmin");
        var permChecker = harness.GetService<IAiPermissionChecker>();
        var previewSvc = harness.GetService<IAiWritePreviewService>();
        var confirmSvc = harness.GetService<IAiWriteConfirmationService>();
        var aiRepo = harness.GetService<IAiRepository>();
        var conv = await aiRepo.CreateConversationAsync(new AiConversation
        {
            TenantId = 100, UserId = 1001, Title = "Rate Card Test", Language = "en", ProviderKey = "local-inbuilt", ModelName = "trams-inbuilt-nlp"
        });

        var adminPerms = await permChecker.GetLivePermissionsAsync(100, 1001, false, new[] { "FleetAdmin" });
        Assert.NotNull(adminPerms);

        // 1. Missing inputs triggers clarification explaining ANY 1 of the 4 targets + optional multi-unit rate lines
        var missingOutcome = await previewSvc.PrepareWriteProposalAsync(adminPerms!, conv.ConversationId, "create_rate_card", new());
        Assert.False(missingOutcome.Succeeded);
        Assert.True(missingOutcome.NeedsClarification);
        Assert.Contains("Applies To (any 1 required)", missingOutcome.ErrorMessage);

        // 2. Complete input with Swaraj Nova TN36AB8461 + kalappai Implement Category + Hours @ 1000
        var previewOutcome = await previewSvc.PrepareWriteProposalAsync(adminPerms!, conv.ConversationId, "create_rate_card", new()
        {
            ["vehicleNumber"] = "TN36AB8461",
            ["vehicleTypeName"] = "Tractor",
            ["implementCategory"] = "kalappai",
            ["unitType"] = "Hours",
            ["ratePerUnit"] = 1000m
        });
        Assert.True(previewOutcome.Succeeded);
        Assert.NotNull(previewOutcome.Proposal);
        Assert.Contains(previewOutcome.Proposal!.Changes, c => c.Field == "Vehicle" && c.After!.Contains("TN36AB8461"));
        Assert.Contains(previewOutcome.Proposal.Changes, c => c.Field == "Implement Category" && c.After == "kalappai");
        Assert.Contains(previewOutcome.Proposal.Changes, c => c.Field == "Unit Rate" && c.After!.Contains("1,000.00"));

        // 3. Explicit Confirmation saves RateCard + RateCardItem in PostgreSQL/EF DB
        var confirmRes = await confirmSvc.ConfirmAsync(
            100, 1001, false, new[] { "FleetAdmin" },
            previewOutcome.Proposal.ProposalId, previewOutcome.Proposal.ConfirmationToken!);
        Assert.True(confirmRes.Success, confirmRes.Message);

        var saved = await harness.Db.RateCards.Include(r => r.Items)
            .FirstOrDefaultAsync(r => r.TenantId == 100 && r.VehicleId == 1002 && r.ImplementMasterId == 1001);
        Assert.NotNull(saved);
        Assert.Null(saved!.CustomerId);
        Assert.Single(saved.Items);
        Assert.Equal(UnitsType.Hours, saved.Items.First().UnitType);
        Assert.Equal(1000m, saved.Items.First().UnitRate);

        // 4. Restricted role without rate_cards:Create is blocked
        harness.CurrentUser.ActAs(100, 1002, "Meena Viewer", "ExpenseViewer");
        var viewerPerms = await permChecker.GetLivePermissionsAsync(100, 1002, false, new[] { "ExpenseViewer" });
        var denied = await previewSvc.PrepareWriteProposalAsync(viewerPerms!, conv.ConversationId, "create_rate_card", new()
        {
            ["vehicleNumber"] = "TN36AB8461",
            ["unitType"] = "Hours",
            ["ratePerUnit"] = 1000m
        });
        Assert.True(denied.IsPermissionDenied);
    }

    [Fact]
    public async Task CreateUser_ClientDriverLoader_AndSalaryConfig_EnforceRbacAndConfirmSaves()
    {
        using var harness = new TramsAiTestHarness();
        await harness.SeedBaselineAsync();

        var menus = await harness.Db.MenuMasters.IgnoreQueryFilters().ToListAsync();
        var actions = await harness.Db.ActionMasters.IgnoreQueryFilters().ToDictionaryAsync(a => a.ActionName, a => a.ActionId, StringComparer.OrdinalIgnoreCase);
        long permId = 96000;
        foreach (var menuKey in new[] { "settings", "roles", "drivers", "salary_configs", "financials", "job_payments", "jobs" })
        {
            var menuId = menus.First(m => m.MenuKey == menuKey).MenuId;
            foreach (var actionName in new[] { "View", "Create" })
            {
                harness.Db.AccessPermissionMappings.Add(new AccessPermissionMapping
                {
                    AccessPermissionId = permId++, TenantId = 100, RoleId = 101, MenuId = menuId, ActionId = actions[actionName], IsActive = true
                });
            }
        }
        await harness.Db.SaveChangesAsync();

        harness.CurrentUser.ActAs(100, 1001, "Karthik Admin", "FleetAdmin");
        var permChecker = harness.GetService<IAiPermissionChecker>();
        var previewSvc = harness.GetService<IAiWritePreviewService>();
        var confirmSvc = harness.GetService<IAiWriteConfirmationService>();
        var aiRepo = harness.GetService<IAiRepository>();
        var conv = await aiRepo.CreateConversationAsync(new AiConversation
        {
            TenantId = 100, UserId = 1001, Title = "User & Salary Test", Language = "en", ProviderKey = "local-inbuilt", ModelName = "trams-inbuilt-nlp"
        });
        var adminPerms = await permChecker.GetLivePermissionsAsync(100, 1001, false, new[] { "FleetAdmin" });
        Assert.NotNull(adminPerms);

        // 1. Add Client/Customer
        var clientPrev = await previewSvc.PrepareWriteProposalAsync(adminPerms!, conv.ConversationId, "create_user", new()
        {
            ["name"] = "Anand Farm",
            ["roleName"] = "Client",
            ["phoneNo"] = "9876543210"
        });
        Assert.True(clientPrev.Succeeded, clientPrev.ErrorMessage);
        var clientConfirm = await confirmSvc.ConfirmAsync(100, 1001, false, new[] { "FleetAdmin" }, clientPrev.Proposal!.ProposalId, clientPrev.Proposal.ConfirmationToken!);
        Assert.True(clientConfirm.Success, clientConfirm.Message);
        var clientUser = await harness.Db.Users.FirstOrDefaultAsync(u => u.TenantId == 100 && u.PhoneNo == "9876543210");
        Assert.NotNull(clientUser);

        // 2. Add Driver (creates User + DriverOperatorDetail)
        var drvPrev = await previewSvc.PrepareWriteProposalAsync(adminPerms!, conv.ConversationId, "create_user", new()
        {
            ["name"] = "Ravi Driver",
            ["roleName"] = "Driver",
            ["phoneNo"] = "9876500001",
            ["licenseNo"] = "TN36DL12345"
        });
        Assert.True(drvPrev.Succeeded, drvPrev.ErrorMessage);
        Assert.Contains(drvPrev.Proposal!.Changes, c => c.Field == "Driver Profile");
        var drvConfirm = await confirmSvc.ConfirmAsync(100, 1001, false, new[] { "FleetAdmin" }, drvPrev.Proposal.ProposalId, drvPrev.Proposal.ConfirmationToken!);
        Assert.True(drvConfirm.Success, drvConfirm.Message);
        var drvUser = await harness.Db.Users.FirstOrDefaultAsync(u => u.TenantId == 100 && u.PhoneNo == "9876500001");
        Assert.NotNull(drvUser);
        Assert.True(await harness.Db.DriverOperatorDetails.AnyAsync(d => d.TenantId == 100 && d.UserId == drvUser!.UserId && d.LicenseNo == "TN36DL12345"));

        // 3. Add Loader/Unloader ("load and unload")
        var loaderPrev = await previewSvc.PrepareWriteProposalAsync(adminPerms!, conv.ConversationId, "create_user", new()
        {
            ["name"] = "Mani Loader",
            ["roleName"] = "load and unload",
            ["phoneNo"] = "9876511111"
        });
        Assert.True(loaderPrev.Succeeded, loaderPrev.ErrorMessage);
        Assert.Contains(loaderPrev.Proposal!.Changes, c => c.Field == "Assigned Role" && c.After == "Loader/Unloader");
        var loaderConfirm = await confirmSvc.ConfirmAsync(100, 1001, false, new[] { "FleetAdmin" }, loaderPrev.Proposal.ProposalId, loaderPrev.Proposal.ConfirmationToken!);
        Assert.True(loaderConfirm.Success, loaderConfirm.Message);
        var loaderUser = await harness.Db.Users.FirstOrDefaultAsync(u => u.TenantId == 100 && u.PhoneNo == "9876511111");
        Assert.NotNull(loaderUser);

        // 4. Add Salary Config for Loader
        var salPrev = await previewSvc.PrepareWriteProposalAsync(adminPerms!, conv.ConversationId, "create_salary_config", new()
        {
            ["crewName"] = "Mani Loader",
            ["roleName"] = "Loader/Unloader",
            ["salaryBasis"] = "Daily_Wage",
            ["salaryAmount"] = 750m,
            ["defaultBata"] = 150m
        });
        Assert.True(salPrev.Succeeded, salPrev.ErrorMessage);
        var salConfirm = await confirmSvc.ConfirmAsync(100, 1001, false, new[] { "FleetAdmin" }, salPrev.Proposal!.ProposalId, salPrev.Proposal.ConfirmationToken!);
        Assert.True(salConfirm.Success, salConfirm.Message);
        Assert.True(await harness.Db.SalaryConfigs.AnyAsync(s => s.TenantId == 100 && s.UserId == loaderUser!.UserId && s.SalaryAmount == 750m && s.DefaultBata == 150m));

        // 5. Security: Non-Developer cannot assign Developer role; Viewer cannot create users or salary configs
        var devBlock = await previewSvc.PrepareWriteProposalAsync(adminPerms!, conv.ConversationId, "create_user", new()
        {
            ["name"] = "Evil User",
            ["roleName"] = "Developer",
            ["phoneNo"] = "9876599999"
        });
        Assert.False(devBlock.Succeeded);

        harness.CurrentUser.ActAs(100, 1002, "Meena Viewer", "ExpenseViewer");
        var viewerPerms = await permChecker.GetLivePermissionsAsync(100, 1002, false, new[] { "ExpenseViewer" });
        Assert.True((await previewSvc.PrepareWriteProposalAsync(viewerPerms!, conv.ConversationId, "create_user", new() { ["name"] = "X", ["roleName"] = "Client", ["phoneNo"] = "9876500002" })).IsPermissionDenied);
        Assert.True((await previewSvc.PrepareWriteProposalAsync(viewerPerms!, conv.ConversationId, "create_salary_config", new() { ["roleName"] = "Driver", ["salaryBasis"] = "Daily_Wage", ["salaryAmount"] = 500m })).IsPermissionDenied);
    }

    [Fact]
    public async Task CreateRateCard_ImplementOnly_TargetQueryFallback_AndMultiUnitLines_WorkWithoutVehicle()
    {
        using var harness = new TramsAiTestHarness();
        await harness.SeedBaselineAsync();

        var menus = await harness.Db.MenuMasters.IgnoreQueryFilters().ToListAsync();
        var actions = await harness.Db.ActionMasters.IgnoreQueryFilters().ToDictionaryAsync(a => a.ActionName, a => a.ActionId, StringComparer.OrdinalIgnoreCase);
        var rateMenuId = menus.First(m => m.MenuKey == "rate_cards").MenuId;
        harness.Db.AccessPermissionMappings.AddRange(
            new AccessPermissionMapping { AccessPermissionId = 97001, TenantId = 100, RoleId = 101, MenuId = rateMenuId, ActionId = actions["View"], IsActive = true },
            new AccessPermissionMapping { AccessPermissionId = 97002, TenantId = 100, RoleId = 101, MenuId = rateMenuId, ActionId = actions["Create"], IsActive = true }
        );
        harness.Db.Vehicles.Add(new Vehicle
        {
            VehicleId = 1002, TenantId = 100, VehicleTypeId = 1001, VehicleBrandId = 1001, FuelTypeId = 1001,
            VehicleNumber = "TN36AB8461", ModelName = "Swaraj Nova", IsImplement = true, CurrentKilometers = 1254, CreatedBy = 1001
        });
        harness.Db.ImplementationMasters.Add(new ImplementationMaster
        {
            ImplementationMasterId = 1001, TenantId = 100, VehicleTypeId = 1001, ImplementationName = "kalappai", IsActive = true, CreatedBy = 1001
        });
        harness.Db.ImplementAssets.Add(new ImplementAsset
        {
            ImplementAssetId = 1001, TenantId = 100, ImplementMasterId = 1001, ImplementCode = "5KA001", Name = "5 kalappai", Status = Status.Active, CreatedBy = 1001
        });
        await harness.Db.SaveChangesAsync();

        harness.CurrentUser.ActAs(100, 1001, "Karthik Admin", "FleetAdmin");
        var permChecker = harness.GetService<IAiPermissionChecker>();
        var previewSvc = harness.GetService<IAiWritePreviewService>();
        var confirmSvc = harness.GetService<IAiWriteConfirmationService>();
        var aiRepo = harness.GetService<IAiRepository>();
        var jobSvc = harness.GetService<IJobService>();
        var conv = await aiRepo.CreateConversationAsync(new AiConversation
        {
            TenantId = 100, UserId = 1001, Title = "Implement Rate Card", Language = "en", ProviderKey = "local-inbuilt", ModelName = "trams-inbuilt-nlp"
        });
        var adminPerms = await permChecker.GetLivePermissionsAsync(100, 1001, false, new[] { "FleetAdmin" });
        Assert.NotNull(adminPerms);

        // 1. Unlabeled targetQuery="5 kalappai" resolves ImplementAsset without needing any Vehicle
        var assetPreview = await previewSvc.PrepareWriteProposalAsync(adminPerms!, conv.ConversationId, "create_rate_card", new()
        {
            ["targetQuery"] = "5 kalappai",
            ["unitType"] = "Hours",
            ["ratePerUnit"] = 1000m
        });
        Assert.True(assetPreview.Succeeded, assetPreview.ErrorMessage);
        Assert.Contains(assetPreview.Proposal!.Changes, c => c.Field == "Implement Asset" && c.After!.Contains("5KA001"));
        Assert.DoesNotContain(assetPreview.Proposal.Changes, c => c.Field == "Vehicle");

        // 2. Category fallback + Multi-line rateItems ("kalappai", Hours 1000 + Acre 1500 + Waiting 200)
        var multiPreview = await previewSvc.PrepareWriteProposalAsync(adminPerms!, conv.ConversationId, "create_rate_card", new()
        {
            ["implementCategory"] = "kalappai",
            ["rateItems"] = new List<object>
            {
                new Dictionary<string, object?> { ["unitType"] = "Hours", ["ratePerUnit"] = 1000m },
                new Dictionary<string, object?> { ["unitType"] = "Acre", ["ratePerUnit"] = 1500m }
            },
            ["waitingChargePerHour"] = 200m
        });
        Assert.True(multiPreview.Succeeded, multiPreview.ErrorMessage);
        Assert.Contains(multiPreview.Proposal!.Changes, c => c.Field == "Rate Line #1" && c.After!.Contains("Hours"));
        Assert.Contains(multiPreview.Proposal.Changes, c => c.Field == "Rate Line #2" && c.After!.Contains("Acre"));

        var confirmMulti = await confirmSvc.ConfirmAsync(100, 1001, false, new[] { "FleetAdmin" },
            multiPreview.Proposal.ProposalId, multiPreview.Proposal.ConfirmationToken!);
        Assert.True(confirmMulti.Success, confirmMulti.Message);

        var savedMulti = await harness.Db.RateCards.Include(r => r.Items)
            .FirstOrDefaultAsync(r => r.TenantId == 100 && r.ImplementMasterId == 1001 && r.VehicleId == null && r.VehicleTypeId == null);
        Assert.NotNull(savedMulti);
        Assert.Equal(200m, savedMulti!.WaitingChargePerHour);
        Assert.Equal(2, savedMulti.Items.Count);
        Assert.Contains(savedMulti.Items, i => i.UnitType == UnitsType.Hours && i.UnitRate == 1000m);
        Assert.Contains(savedMulti.Items, i => i.UnitType == UnitsType.Acre && i.UnitRate == 1500m);

        // 3. Implement-Master-only RateCard applies to vehicle+implement setup regardless of tractor (Vehicle 1002 supports implements)
        var setup = await jobSvc.GetVehicleSetupAsync(100, 1002, 1001, null);
        Assert.True(setup.Success, setup.Message);
        Assert.Contains(setup.Data!.RateCards, r => r.RateCardId == savedMulti.RateCardId);
    }

    [Fact]
    public async Task ScreenValidations_MatchUiAndApiRules_AcrossAiTools()
    {
        using var harness = new TramsAiTestHarness();
        await harness.SeedBaselineAsync();

        var menus = await harness.Db.MenuMasters.IgnoreQueryFilters().ToListAsync();
        var actions = await harness.Db.ActionMasters.IgnoreQueryFilters()
            .ToDictionaryAsync(a => a.ActionName, a => a.ActionId, StringComparer.OrdinalIgnoreCase);

        long pid = 98001;
        foreach (var mk in new[] { "jobs", "job_payments", "financials", "salary_configs", "rate_cards", "settings", "drivers", "implements" })
        {
            var mid = menus.First(m => m.MenuKey == mk).MenuId;
            foreach (var act in new[] { "View", "Create", "Edit" })
            {
                if (!harness.Db.AccessPermissionMappings.Any(p => p.RoleId == 101 && p.MenuId == mid && p.ActionId == actions[act]))
                {
                    harness.Db.AccessPermissionMappings.Add(new AccessPermissionMapping
                    {
                        AccessPermissionId = pid++, TenantId = 100, RoleId = 101, MenuId = mid, ActionId = actions[act], IsActive = true
                    });
                }
            }
        }

        harness.Db.Roles.AddRange(
            new Role { RoleId = 110, TenantId = 100, RoleName = "Driver", IsActive = true },
            new Role { RoleId = 111, TenantId = 100, RoleName = "Customer", IsActive = true }
        );
        harness.Db.Users.Add(new User
        {
            UserId = 1199, TenantId = 100, Name = "Selvam Client", Email = "selvam@alpha.test", PhoneNo = "9888888199", PasswordHash = "x", IsActive = true
        });
        harness.Db.UserRoleMappings.Add(new UserRoleMapping
        {
            UserRoleId = 1199, TenantId = 100, UserId = 1199, RoleId = 111, IsActive = true
        });
        harness.Db.ImplementationMasters.Add(new ImplementationMaster
        {
            ImplementationMasterId = 1005, TenantId = 100, VehicleTypeId = 1001, ImplementationName = "Rotator", IsActive = true, CreatedBy = 1001
        });
        harness.Db.ImplementAssets.Add(new ImplementAsset
        {
            ImplementAssetId = 1005, TenantId = 100, ImplementMasterId = 1005, ImplementCode = "ROT-001", Name = "Small Rotator", Status = Status.Active, CreatedBy = 1001
        });
        harness.Db.MaintenanceTypes.Add(new MaintenanceType
        {
            MaintenanceTypeId = 1001, TenantId = 100, MaintenanceName = "Oil Change", IsActive = true, CreatedBy = 1001
        });
        harness.Db.Jobs.Add(new Job
        {
            JobId = 9001, TenantId = 100, JobKey = "JOB-9001", CustomerId = 1199,
            JobStartDate = DateOnly.FromDateTime(DateTime.UtcNow), JobStatus = JobStatusType.In_Progress,
            SubtotalAmount = 1000m, TotalAmount = 1000m, CreatedBy = 1001
        });
        await harness.Db.SaveChangesAsync();

        harness.CurrentUser.ActAs(100, 1001, "Karthik Admin", "FleetAdmin");
        var permChecker = harness.GetService<IAiPermissionChecker>();
        var previewSvc = harness.GetService<IAiWritePreviewService>();
        var confirmSvc = harness.GetService<IAiWriteConfirmationService>();
        var aiRepo = harness.GetService<IAiRepository>();
        var perms = await permChecker.GetLivePermissionsAsync(100, 1001, false, new[] { "FleetAdmin" });
        var conv = await aiRepo.CreateConversationAsync(new AiConversation
        {
            TenantId = 100, UserId = 1001, Title = "Screen Validations", Language = "en", ProviderKey = "gemini", ModelName = "gemini-3.5-flash-lite"
        });

        // 1. Maintenance: reject NextServiceReading < ServiceReading; accept Implement maintenance & execute to DB
        var badMaint = await previewSvc.PrepareWriteProposalAsync(perms!, conv.ConversationId, "create_maintenance_reading", new()
        {
            ["vehicleNumber"] = "TN561234", ["serviceReading"] = 15000m, ["nextServiceReading"] = 14000m
        });
        Assert.False(badMaint.Succeeded);
        Assert.Contains("less than service reading", badMaint.ErrorMessage!, StringComparison.OrdinalIgnoreCase);

        var impMaint = await previewSvc.PrepareWriteProposalAsync(perms!, conv.ConversationId, "create_maintenance_reading", new()
        {
            ["implementName"] = "ROT-001", ["serviceReading"] = 200m, ["nextServiceReading"] = 500m
        });
        Assert.True(impMaint.Succeeded, impMaint.ErrorMessage);
        var impMaintExec = await confirmSvc.ConfirmAsync(100, 1001, false, new[] { "FleetAdmin" }, impMaint.Proposal!.ProposalId, impMaint.Proposal.ConfirmationToken!);
        Assert.True(impMaintExec.Success, impMaintExec.Message);
        Assert.True(await harness.Db.VehicleMaintenanceRecords.AnyAsync(m => m.ImplementAssetId == 1005 && m.NextServiceReading == 500m));

        // 2. Expense: reject Vehicle + Implement together; support Implement-only expense
        var bothExp = await previewSvc.PrepareWriteProposalAsync(perms!, conv.ConversationId, "create_expense", new()
        {
            ["title"] = "Grease", ["amount"] = 450m, ["vehicleNumber"] = "TN561234", ["implementName"] = "ROT-001"
        });
        Assert.False(bothExp.Succeeded);
        var impExp = await previewSvc.PrepareWriteProposalAsync(perms!, conv.ConversationId, "create_expense", new()
        {
            ["title"] = "Rotator Blade", ["amount"] = 450m, ["implementName"] = "ROT-001"
        });
        Assert.True(impExp.Succeeded, impExp.ErrorMessage);
        var impExpExec = await confirmSvc.ConfirmAsync(100, 1001, false, new[] { "FleetAdmin" }, impExp.Proposal!.ProposalId, impExp.Proposal.ConfirmationToken!);
        Assert.True(impExpExec.Success, impExpExec.Message);
        Assert.True(await harness.Db.Expenses.AnyAsync(e => e.ImplementAssetId == 1005 && e.Amount == 450m));

        // 3. User/Driver: reject invalid mobile & short license; accept +91 phone & spaced license
        Assert.False((await previewSvc.PrepareWriteProposalAsync(perms!, conv.ConversationId, "create_user", new()
        {
            ["name"] = "Bad Phone", ["roleName"] = "Driver", ["phoneNo"] = "12345"
        })).Succeeded);
        Assert.False((await previewSvc.PrepareWriteProposalAsync(perms!, conv.ConversationId, "create_user", new()
        {
            ["name"] = "Bad Lic", ["roleName"] = "Driver", ["phoneNo"] = "9876543211", ["licenseNo"] = "AB"
        })).Succeeded);
        var okUser = await previewSvc.PrepareWriteProposalAsync(perms!, conv.ConversationId, "create_user", new()
        {
            ["name"] = "Siva Driver", ["roleName"] = "Driver", ["phoneNo"] = "+91 9876543212", ["licenseNo"] = "tn01 20200012345", ["experienceYears"] = 6L
        });
        Assert.True(okUser.Succeeded, okUser.ErrorMessage);
        Assert.Contains(okUser.Proposal!.Changes, c => c.Field == "Mobile Number" && c.After == "9876543212");

        // 4. Salary Config: reject temp override without EffectiveTo or UserId, and Percentage > 100
        Assert.False((await previewSvc.PrepareWriteProposalAsync(perms!, conv.ConversationId, "create_salary_config", new()
        {
            ["roleName"] = "Driver", ["salaryBasis"] = "Daily_Wage", ["salaryAmount"] = 800m, ["isTemporaryOverride"] = true
        })).Succeeded);
        Assert.False((await previewSvc.PrepareWriteProposalAsync(perms!, conv.ConversationId, "create_salary_config", new()
        {
            ["roleName"] = "Driver", ["salaryBasis"] = "Percentage_Of_Job_Amount", ["salaryAmount"] = 120m
        })).Succeeded);

        // 5. Job & Payment: reject EndReading < StartReading, Scheduled < today, and overpayment > balance
        Assert.False((await previewSvc.PrepareWriteProposalAsync(perms!, conv.ConversationId, "create_job", new()
        {
            ["customerName"] = "Selvam", ["vehicleNumber"] = "TN561234", ["unitType"] = "Hours", ["quantity"] = 2m, ["ratePerUnit"] = 1000m,
            ["startReading"] = 500m, ["endReading"] = 490m
        })).Succeeded);
        Assert.False((await previewSvc.PrepareWriteProposalAsync(perms!, conv.ConversationId, "create_job", new()
        {
            ["customerName"] = "Selvam", ["vehicleNumber"] = "TN561234", ["unitType"] = "Hours", ["quantity"] = 2m, ["ratePerUnit"] = 1000m,
            ["jobStartDate"] = "2020-01-01", ["jobStatus"] = "Scheduled"
        })).Succeeded);
        var overPay = await previewSvc.PrepareWriteProposalAsync(perms!, conv.ConversationId, "record_job_payment", new()
        {
            ["jobKey"] = "JOB-9001", ["collectedAmount"] = 1500m, ["paymentType"] = "UPI"
        });
        Assert.False(overPay.Succeeded);
        Assert.Contains("exceeds", overPay.ErrorMessage!, StringComparison.OrdinalIgnoreCase);

        // 6. RateCard: reject negative waitingCharge & duplicate unit lines
        Assert.False((await previewSvc.PrepareWriteProposalAsync(perms!, conv.ConversationId, "create_rate_card", new()
        {
            ["implementCategory"] = "Rotator", ["unitType"] = "Hours", ["ratePerUnit"] = 1000m, ["waitingChargePerHour"] = -50m
        })).Succeeded);
        Assert.False((await previewSvc.PrepareWriteProposalAsync(perms!, conv.ConversationId, "create_rate_card", new()
        {
            ["implementCategory"] = "Rotator",
            ["rateItems"] = new List<object>
            {
                new Dictionary<string, object?> { ["unitType"] = "Hours", ["ratePerUnit"] = 1000m },
                new Dictionary<string, object?> { ["unitType"] = "Hours", ["ratePerUnit"] = 1200m }
            }
        })).Succeeded);
    }

    [Fact]
    public async Task ClientDetails_UnpaidJobs_Reports_MultiDayCreateAndUpdate_AndOptionalReadingMaintenance_WorkEndToEnd()
    {
        using var harness = new TramsAiTestHarness();
        await harness.SeedBaselineAsync();

        var menus = await harness.Db.MenuMasters.IgnoreQueryFilters().ToListAsync();
        var actions = await harness.Db.ActionMasters.IgnoreQueryFilters()
            .ToDictionaryAsync(a => a.ActionName, a => a.ActionId, StringComparer.OrdinalIgnoreCase);

        long pid = 99001;
        foreach (var mk in new[] { "jobs", "job_payments", "reports", "settings" })
        {
            var mid = menus.First(m => m.MenuKey == mk).MenuId;
            foreach (var act in new[] { "View", "Create", "Edit" })
            {
                if (!harness.Db.AccessPermissionMappings.Any(p => p.RoleId == 101 && p.MenuId == mid && p.ActionId == actions[act]))
                {
                    harness.Db.AccessPermissionMappings.Add(new AccessPermissionMapping
                    {
                        AccessPermissionId = pid++, TenantId = 100, RoleId = 101, MenuId = mid, ActionId = actions[act], IsActive = true
                    });
                }
            }
        }

        harness.Db.Roles.Add(new Role { RoleId = 112, TenantId = 100, RoleName = "Customer", IsActive = true });
        harness.Db.Users.Add(new User
        {
            UserId = 1299, TenantId = 100, Name = "Anand Estates", Email = "anand@alpha.test",
            PhoneNo = "9876543299", Address = "Pollachi Main Rd", PasswordHash = "x", IsActive = true
        });
        harness.Db.UserRoleMappings.Add(new UserRoleMapping { UserRoleId = 1299, TenantId = 100, UserId = 1299, RoleId = 112, IsActive = true });
        harness.Db.MaintenanceTypes.Add(new MaintenanceType
        {
            MaintenanceTypeId = 1002, TenantId = 100, MaintenanceName = "Oil Change", IsActive = true, CreatedBy = 1001
        });
        await harness.Db.SaveChangesAsync();

        harness.CurrentUser.ActAs(100, 1001, "Karthik Admin", "FleetAdmin");
        var permChecker = harness.GetService<IAiPermissionChecker>();
        var readExec = harness.GetService<IAiReadToolExecutor>();
        var previewSvc = harness.GetService<IAiWritePreviewService>();
        var confirmSvc = harness.GetService<IAiWriteConfirmationService>();
        var aiRepo = harness.GetService<IAiRepository>();
        var perms = await permChecker.GetLivePermissionsAsync(100, 1001, false, new[] { "FleetAdmin" });
        var conv = await aiRepo.CreateConversationAsync(new AiConversation
        {
            TenantId = 100, UserId = 1001, Title = "Client & MultiDay", Language = "en", ProviderKey = "gemini", ModelName = "gemini-3.5-flash-lite"
        });

        // 1. Maintenance add without optional reading succeeds cleanly
        var maintPrev = await previewSvc.PrepareWriteProposalAsync(perms!, conv.ConversationId, "create_maintenance_reading", new()
        {
            ["vehicleNumber"] = "TN561234", ["maintenanceTypeName"] = "Oil Change"
        });
        Assert.True(maintPrev.Succeeded, maintPrev.ErrorMessage);
        var maintConf = await confirmSvc.ConfirmAsync(100, 1001, false, new[] { "FleetAdmin" }, maintPrev.Proposal!.ProposalId, maintPrev.Proposal.ConfirmationToken!);
        Assert.True(maintConf.Success, maintConf.Message);

        // 2. Multi-day Job create (3 consecutive days: 2026-12-27..2026-12-29) & confirm
        var startDay = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(2));
        var endDay = startDay.AddDays(2);
        var jobPrev = await previewSvc.PrepareWriteProposalAsync(perms!, conv.ConversationId, "create_job", new()
        {
            ["customerName"] = "Anand Estates",
            ["vehicleNumber"] = "TN561234",
            ["jobStartDate"] = startDay.ToString("yyyy-MM-dd"),
            ["jobEndDate"] = endDay.ToString("yyyy-MM-dd"),
            ["unitType"] = "Hours",
            ["quantity"] = 5m,
            ["ratePerUnit"] = 1000m,
            ["workLocation"] = "North Farm"
        });
        Assert.True(jobPrev.Succeeded, jobPrev.ErrorMessage);
        Assert.Contains(jobPrev.Proposal!.Changes, c => c.Field == "Billing" && c.After!.Contains("15,000"));
        var jobConf = await confirmSvc.ConfirmAsync(100, 1001, false, new[] { "FleetAdmin" }, jobPrev.Proposal.ProposalId, jobPrev.Proposal.ConfirmationToken!);
        Assert.True(jobConf.Success, jobConf.Message);
        var createdJob = await harness.Db.Jobs.Include(j => j.VehicleLogs).FirstAsync(j => j.CustomerId == 1299);
        Assert.Equal(3, createdJob.VehicleLogs.Count);
        Assert.Equal(15000m, createdJob.TotalAmount);

        // 3. Extend existing job across 2 extra days via update_job & update status to In_Progress
        var updPrev = await previewSvc.PrepareWriteProposalAsync(perms!, conv.ConversationId, "update_job", new()
        {
            ["jobKey"] = createdJob.JobKey,
            ["addDays"] = 2L,
            ["jobStatus"] = "In_Progress"
        });
        Assert.True(updPrev.Succeeded, updPrev.ErrorMessage);
        var updConf = await confirmSvc.ConfirmAsync(100, 1001, false, new[] { "FleetAdmin" }, updPrev.Proposal!.ProposalId, updPrev.Proposal.ConfirmationToken!);
        Assert.True(updConf.Success, updConf.Message);
        var updatedJob = await harness.Db.Jobs.AsNoTracking().Include(j => j.VehicleLogs).FirstAsync(j => j.JobId == createdJob.JobId);
        Assert.Equal(5, updatedJob.VehicleLogs.Count);
        Assert.Equal(25000m, updatedJob.TotalAmount);
        Assert.Equal(JobStatusType.In_Progress, updatedJob.JobStatus);

        // 4. Client Details, Client Unpaid Jobs, Outstanding Report & AI Training Report
        var clientRes = await readExec.ExecuteReadToolAsync(perms!, "get_client_details", new() { ["customerName"] = "Anand Estates", ["unpaidOnly"] = true });
        Assert.True(clientRes.Succeeded);
        Assert.Contains("Pollachi Main Rd", clientRes.OutputJson);
        Assert.Contains(createdJob.JobKey, clientRes.OutputJson);
        Assert.Contains("25000", clientRes.OutputJson);

        var unpaidSearch = await readExec.ExecuteReadToolAsync(perms!, "search_jobs", new() { ["customerName"] = "Anand", ["unpaidOnly"] = true });
        Assert.True(unpaidSearch.Succeeded);
        Assert.Contains("TotalUnpaidBalance", unpaidSearch.OutputJson);

        var outRep = await readExec.ExecuteReadToolAsync(perms!, "get_reports_summary", new() { ["reportType"] = "customer_outstanding" });
        Assert.True(outRep.Succeeded);
        Assert.Contains("Anand Estates", outRep.OutputJson);

        var trRep = await readExec.ExecuteReadToolAsync(perms!, "get_ai_training_report", new() { ["days"] = 30L });
        Assert.True(trRep.Succeeded);
        Assert.Contains("ai_training_report", trRep.OutputJson);
    }

    [Fact]
    public async Task AllCalculationTools_VerifySalaryExpenseProfitAndMaintenanceDueWithRbac()
    {
        using var harness = new TramsAiTestHarness();
        await harness.SeedBaselineAsync();

        var menus = await harness.Db.MenuMasters.IgnoreQueryFilters().ToListAsync();
        var actions = await harness.Db.ActionMasters.IgnoreQueryFilters()
            .ToDictionaryAsync(a => a.ActionName, a => a.ActionId, StringComparer.OrdinalIgnoreCase);

        long pid = 99501;
        foreach (var mk in new[] { "jobs", "financials", "reports", "settings" })
        {
            var mid = menus.First(m => m.MenuKey == mk).MenuId;
            foreach (var act in new[] { "View", "Create", "Edit" })
            {
                if (!harness.Db.AccessPermissionMappings.Any(p => p.RoleId == 101 && p.MenuId == mid && p.ActionId == actions[act]))
                {
                    harness.Db.AccessPermissionMappings.Add(new AccessPermissionMapping
                    {
                        AccessPermissionId = pid++, TenantId = 100, RoleId = 101, MenuId = mid, ActionId = actions[act], IsActive = true
                    });
                }
            }
        }

        // Pure Driver role (IsDriverOnly = true) with financials:View only
        var finMenuId = menus.First(m => m.MenuKey == "financials").MenuId;
        var aiMenuId = menus.First(m => m.MenuKey == "ai_assistant").MenuId;
        harness.Db.Roles.AddRange(
            new Role { RoleId = 113, TenantId = 100, RoleName = "Driver", IsActive = true },
            new Role { RoleId = 114, TenantId = 100, RoleName = "Customer", IsActive = true }
        );
        harness.Db.AccessPermissionMappings.AddRange(
            new AccessPermissionMapping { AccessPermissionId = pid++, TenantId = 100, RoleId = 113, MenuId = finMenuId, ActionId = actions["View"], IsActive = true },
            new AccessPermissionMapping { AccessPermissionId = pid++, TenantId = 100, RoleId = 113, MenuId = aiMenuId, ActionId = actions["View"], IsActive = true }
        );
        harness.Db.Users.AddRange(
            new User { UserId = 1301, TenantId = 100, Name = "Selvam Driver", Email = "selvam.drv@alpha.test", PhoneNo = "9876501301", PasswordHash = "x", IsActive = true },
            new User { UserId = 1302, TenantId = 100, Name = "Mani Loader", Email = "mani.ldr@alpha.test", PhoneNo = "9876501302", PasswordHash = "x", IsActive = true },
            new User { UserId = 1303, TenantId = 100, Name = "Kaveri Farms", Email = "kaveri@alpha.test", PhoneNo = "9876501303", PasswordHash = "x", IsActive = true }
        );
        harness.Db.UserRoleMappings.AddRange(
            new UserRoleMapping { UserRoleId = 1301, TenantId = 100, UserId = 1301, RoleId = 113, IsActive = true },
            new UserRoleMapping { UserRoleId = 1302, TenantId = 100, UserId = 1302, RoleId = 113, IsActive = true },
            new UserRoleMapping { UserRoleId = 1303, TenantId = 100, UserId = 1303, RoleId = 114, IsActive = true }
        );

        var nowIst = DateTime.UtcNow.AddHours(5.5);
        var monthStart = new DateOnly(nowIst.Year, nowIst.Month, 1);
        harness.Db.SalaryConfigs.AddRange(
            new SalaryConfig
            {
                SalaryConfigId = 5001, TenantId = 100, UserId = 1301, RoleId = 113,
                SalaryBasis = SalaryBasisType.Monthly_Fixed, SalaryAmount = 30000m, DefaultBata = 200m,
                EffectiveFrom = monthStart, IsActive = true, CreatedBy = 1001
            },
            new SalaryConfig
            {
                SalaryConfigId = 5002, TenantId = 100, UserId = 1302, RoleId = 113,
                SalaryBasis = SalaryBasisType.Monthly_Fixed, SalaryAmount = 15000m, DefaultBata = 100m,
                EffectiveFrom = monthStart, IsActive = true, CreatedBy = 1001
            }
        );
        var tallyTime = new DateTime(nowIst.Year, nowIst.Month, Math.Min(15, DateTime.DaysInMonth(nowIst.Year, nowIst.Month)), 10, 0, 0, DateTimeKind.Utc);
        harness.Db.AmountTallies.AddRange(
            new AmountTally { AmountTallyId = 5001, TenantId = 100, UserId = 1301, Amount = 5000m, TransactionType = TransactionType.Salary, CreatedAt = tallyTime, CreatedBy = 1001 },
            new AmountTally { AmountTallyId = 5002, TenantId = 100, UserId = 1301, Amount = 1000m, TransactionType = TransactionType.Withdrawal, CreatedAt = tallyTime, CreatedBy = 1001 }
        );

        harness.Db.MaintenanceTypes.Add(new MaintenanceType
        {
            MaintenanceTypeId = 5001, TenantId = 100, MaintenanceName = "Engine Service", IsActive = true, CreatedBy = 1001
        });
        // TN561234 CurrentKilometers is 14000, NextServiceReading 13500 -> RemainingUnits = -500 (OVERDUE)
        harness.Db.VehicleMaintenanceRecords.Add(new VehicleMaintenanceRecord
        {
            VehicleMaintenanceRecordId = 5001, TenantId = 100, VehicleId = 1001, MaintenanceTypeId = 5001,
            ServiceDate = monthStart, ServiceReading = 11000m, NextServiceReading = 13500m, CreatedBy = 1001
        });
        harness.Db.ExpenseCategories.Add(new ExpenseCategory
        {
            ExpenseCategoryId = 5001, TenantId = 100, CategoryName = "Maintenance", IsActive = true, CreatedBy = 1001
        });
        harness.Db.Expenses.Add(new Expense
        {
            ExpenseId = 5001, TenantId = 100, ExpenseCategoryId = 5001, IsForVehicle = true, VehicleId = 1001,
            VehicleMaintenanceRecordId = 5001, ExpenseDate = monthStart, Title = "Oil Filter Change", Amount = 2400m, PaymentMode = "Cash", CreatedBy = 1001
        });
        await harness.Db.SaveChangesAsync();

        harness.CurrentUser.ActAs(100, 1001, "Karthik Admin", "FleetAdmin");
        var permChecker = harness.GetService<IAiPermissionChecker>();
        var readExec = harness.GetService<IAiReadToolExecutor>();
        var previewSvc = harness.GetService<IAiWritePreviewService>();
        var confirmSvc = harness.GetService<IAiWriteConfirmationService>();
        var aiRepo = harness.GetService<IAiRepository>();
        var adminPerms = await permChecker.GetLivePermissionsAsync(100, 1001, false, new[] { "FleetAdmin" });

        // Create a ₹15,000 Job via AI flow so profit calculation has live revenue
        var conv = await aiRepo.CreateConversationAsync(new AiConversation
        {
            TenantId = 100, UserId = 1001, Title = "Calc Test", Language = "en", ProviderKey = "local-inbuilt", ModelName = "trams-inbuilt-nlp"
        });
        var jobPrev = await previewSvc.PrepareWriteProposalAsync(adminPerms!, conv.ConversationId, "create_job", new()
        {
            ["customerName"] = "Kaveri Farms", ["vehicleNumber"] = "TN561234",
            ["unitType"] = "Hours", ["quantity"] = 10m, ["ratePerUnit"] = 1500m
        });
        Assert.True(jobPrev.Succeeded, jobPrev.ErrorMessage);
        var jobConf = await confirmSvc.ConfirmAsync(100, 1001, false, new[] { "FleetAdmin" }, jobPrev.Proposal!.ProposalId, jobPrev.Proposal.ConfirmationToken!);
        Assert.True(jobConf.Success, jobConf.Message);

        // 1. Single-staff salary calculation + Fleet salary calculation
        var salRes = await readExec.ExecuteReadToolAsync(adminPerms!, "get_salary_calculation", new()
        {
            ["staffName"] = "Selvam Driver", ["year"] = (long)nowIst.Year, ["month"] = (long)nowIst.Month
        });
        Assert.True(salRes.Succeeded, salRes.OutputJson);
        Assert.Contains("\"CalcType\":\"salary_calculation\"", salRes.OutputJson);
        Assert.Contains("\"MonthlyFixedBase\":30000", salRes.OutputJson);
        Assert.Contains("\"SalaryPaid\":5000", salRes.OutputJson);
        Assert.Contains("\"Withdrawals\":1000", salRes.OutputJson);

        var fleetSalRes = await readExec.ExecuteReadToolAsync(adminPerms!, "get_salary_calculation", new()
        {
            ["year"] = (long)nowIst.Year, ["month"] = (long)nowIst.Month
        });
        Assert.True(fleetSalRes.Succeeded, fleetSalRes.OutputJson);
        Assert.Contains("\"CalcType\":\"fleet_salary_calculation\"", fleetSalRes.OutputJson);

        // 2. Expense & Net Operating Profit calculation (Fuel=1800 + Maint=2400 -> Total=4200, Revenue=15000)
        var expProfitRes = await readExec.ExecuteReadToolAsync(adminPerms!, "get_expense_and_profit_calculation", new());
        Assert.True(expProfitRes.Succeeded, expProfitRes.OutputJson);
        Assert.Contains("\"CalcType\":\"expense_and_profit_calculation\"", expProfitRes.OutputJson);
        Assert.Contains("\"FuelExpenseTotal\":1800", expProfitRes.OutputJson);
        Assert.Contains("\"MaintenanceExpenseTotal\":2400", expProfitRes.OutputJson);
        Assert.Contains("\"TotalExpenseAmount\":4200", expProfitRes.OutputJson);
        Assert.Contains("\"TotalJobRevenue\":15000", expProfitRes.OutputJson);
        Assert.DoesNotContain("\"NetOperatingProfit\":null", expProfitRes.OutputJson);

        // 3. Maintenance Due & Cost calculation (RemainingUnits = 13500 - 14000 = -500 -> OVERDUE)
        var maintDueRes = await readExec.ExecuteReadToolAsync(adminPerms!, "get_maintenance_due_calculation", new()
        {
            ["vehicleNumber"] = "TN561234"
        });
        Assert.True(maintDueRes.Succeeded, maintDueRes.OutputJson);
        Assert.Contains("\"CalcType\":\"maintenance_due_calculation\"", maintDueRes.OutputJson);
        Assert.Contains("\"OverdueCount\":1", maintDueRes.OutputJson);
        Assert.Contains("\"RemainingUnits\":-500", maintDueRes.OutputJson);
        Assert.Contains("\"TotalMaintenanceExpenseCost\":2400", maintDueRes.OutputJson);

        // 4. RBAC Enforcement:
        // (a) ExpenseViewer (only expenses:View) is denied salary & maintenance due, and expense_and_profit hides Revenue/Profit
        harness.CurrentUser.ActAs(100, 1002, "Meena Viewer", "ExpenseViewer");
        var viewerPerms = await permChecker.GetLivePermissionsAsync(100, 1002, false, new[] { "ExpenseViewer" });
        Assert.False((await readExec.ExecuteReadToolAsync(viewerPerms!, "get_salary_calculation", new())).Succeeded);
        Assert.False((await readExec.ExecuteReadToolAsync(viewerPerms!, "get_maintenance_due_calculation", new())).Succeeded);

        var viewerExpRes = await readExec.ExecuteReadToolAsync(viewerPerms!, "get_expense_and_profit_calculation", new());
        Assert.True(viewerExpRes.Succeeded, viewerExpRes.OutputJson);
        Assert.Contains("\"TotalExpenseAmount\":4200", viewerExpRes.OutputJson);
        Assert.Contains("\"TotalJobRevenue\":null", viewerExpRes.OutputJson);
        Assert.Contains("\"NetOperatingProfit\":null", viewerExpRes.OutputJson);

        // (b) Driver (IsDriverOnly = true) asking for "Mani Loader" is forced back to own UserId (1301 = Selvam Driver)
        harness.CurrentUser.ActAs(100, 1301, "Selvam Driver", "Driver");
        var driverPerms = await permChecker.GetLivePermissionsAsync(100, 1301, false, new[] { "Driver" });
        var drvSalRes = await readExec.ExecuteReadToolAsync(driverPerms!, "get_salary_calculation", new()
        {
            ["staffName"] = "Mani Loader", ["year"] = (long)nowIst.Year, ["month"] = (long)nowIst.Month
        });
        Assert.True(drvSalRes.Succeeded, drvSalRes.OutputJson);
        Assert.Contains("\"UserId\":1301", drvSalRes.OutputJson);
        Assert.DoesNotContain("\"UserId\":1302", drvSalRes.OutputJson);
    }

    [Fact]
    public async Task UnifiedCrossTableReport_JoinsAllTablesAndEnforcesParticularFiltersAndRbac()
    {
        using var harness = new TramsAiTestHarness();
        await harness.SeedBaselineAsync();

        var menus = await harness.Db.MenuMasters.IgnoreQueryFilters().ToListAsync();
        var actions = await harness.Db.ActionMasters.IgnoreQueryFilters()
            .ToDictionaryAsync(a => a.ActionName, a => a.ActionId, StringComparer.OrdinalIgnoreCase);

        long pid = 99801;
        foreach (var mk in new[] { "jobs", "job_payments", "implements", "drivers", "financials", "reports", "settings" })
        {
            var mid = menus.First(m => m.MenuKey == mk).MenuId;
            foreach (var act in new[] { "View", "Create", "Edit" })
            {
                if (!harness.Db.AccessPermissionMappings.Any(p => p.RoleId == 101 && p.MenuId == mid && p.ActionId == actions[act]))
                {
                    harness.Db.AccessPermissionMappings.Add(new AccessPermissionMapping
                    {
                        AccessPermissionId = pid++, TenantId = 100, RoleId = 101, MenuId = mid, ActionId = actions[act], IsActive = true
                    });
                }
            }
        }

        var drvRole = new Role { RoleId = 601, TenantId = 100, RoleName = "Driver", IsActive = true };
        var ldrRole = new Role { RoleId = 602, TenantId = 100, RoleName = "Loader/Unloader", IsActive = true };
        var custRole = new Role { RoleId = 603, TenantId = 100, RoleName = "Customer", IsActive = true };
        harness.Db.Roles.AddRange(drvRole, ldrRole, custRole);

        // Grant restricted Driver role reports:View + jobs:View + financials:View to test row & financial redaction
        foreach (var mk in new[] { "reports", "jobs", "financials", "ai_assistant" })
        {
            var mid = menus.First(m => m.MenuKey == mk).MenuId;
            harness.Db.AccessPermissionMappings.Add(new AccessPermissionMapping
            {
                AccessPermissionId = pid++, TenantId = 100, RoleId = 601, MenuId = mid, ActionId = actions["View"], IsActive = true
            });
        }

        harness.Db.Users.AddRange(
            new User { UserId = 6101, TenantId = 100, Name = "Ravi Driver", Email = "ravi.u@alpha.test", PhoneNo = "9876506101", PasswordHash = "x", IsActive = true },
            new User { UserId = 6102, TenantId = 100, Name = "Mani Loader", Email = "mani.u@alpha.test", PhoneNo = "9876506102", PasswordHash = "x", IsActive = true },
            new User { UserId = 6201, TenantId = 100, Name = "Selvam Farms", Email = "selvam.u@alpha.test", PhoneNo = "9876506201", PasswordHash = "x", IsActive = true },
            new User { UserId = 6202, TenantId = 100, Name = "Arjun Mills", Email = "arjun.u@alpha.test", PhoneNo = "9876506202", PasswordHash = "x", IsActive = true }
        );
        harness.Db.UserRoleMappings.AddRange(
            new UserRoleMapping { UserRoleId = 6101, TenantId = 100, UserId = 6101, RoleId = 601, IsActive = true },
            new UserRoleMapping { UserRoleId = 6102, TenantId = 100, UserId = 6102, RoleId = 602, IsActive = true },
            new UserRoleMapping { UserRoleId = 6201, TenantId = 100, UserId = 6201, RoleId = 603, IsActive = true },
            new UserRoleMapping { UserRoleId = 6202, TenantId = 100, UserId = 6202, RoleId = 603, IsActive = true }
        );

        harness.Db.VehicleTypes.Add(new VehicleType { VehicleTypeId = 6002, TenantId = 100, VehicleCategoryId = 1001, TypeName = "Lorry", CreatedBy = 1001 });
        harness.Db.Vehicles.Add(new Vehicle
        {
            VehicleId = 6002, TenantId = 100, VehicleTypeId = 6002, VehicleBrandId = 1001, FuelTypeId = 1001,
            VehicleNumber = "TN36L9999", ModelName = "Eicher Pro", CurrentKilometers = 5000, CreatedBy = 1001
        });
        harness.Db.ImplementationMasters.Add(new ImplementationMaster
        {
            ImplementationMasterId = 6001, TenantId = 100, VehicleTypeId = 1001, ImplementationName = "kalappai", IsActive = true, CreatedBy = 1001
        });
        harness.Db.ImplementAssets.Add(new ImplementAsset
        {
            ImplementAssetId = 6001, TenantId = 100, ImplementMasterId = 6001, ImplementCode = "5KA001", Name = "5 kalappai", Status = Status.Active, CreatedBy = 1001
        });

        var day1 = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-2));
        var day2 = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1));
        harness.Db.Jobs.AddRange(
            new Job { JobId = 6001, TenantId = 100, JobKey = "JOB-6001", CustomerId = 6201, JobStartDate = day1, WorkLocation = "Pollachi", JobStatus = JobStatusType.Completed, SubtotalAmount = 12000m, AdditionalAmount = 0m, TotalAmount = 12000m, CreatedBy = 1001 },
            new Job { JobId = 6002, TenantId = 100, JobKey = "JOB-6002", CustomerId = 6202, JobStartDate = day2, WorkLocation = "Salem", JobStatus = JobStatusType.Completed, SubtotalAmount = 10000m, AdditionalAmount = 0m, TotalAmount = 10000m, CreatedBy = 1001 }
        );
        harness.Db.JobVehicleLogs.AddRange(
            new JobVehicleLog { JobVehicleLogId = 6001, TenantId = 100, JobId = 6001, WorkDate = day1, VehicleId = 1001, ImplementAssetId = 6001, LineTotalAmount = 12000m, CreatedBy = 1001 },
            new JobVehicleLog { JobVehicleLogId = 6002, TenantId = 100, JobId = 6002, WorkDate = day2, VehicleId = 6002, ImplementAssetId = null, LineTotalAmount = 10000m, CreatedBy = 1001 }
        );
        harness.Db.JobBillingItems.AddRange(
            new JobBillingItem { JobBillingItemId = 6001, TenantId = 100, JobVehicleLogId = 6001, ChargeType = ChargeType.Base_Vehicle_Charge, UnitType = UnitsType.Hours, Quantity = 12m, RatePerUnit = 1000m, Amount = 12000m },
            new JobBillingItem { JobBillingItemId = 6002, TenantId = 100, JobVehicleLogId = 6002, ChargeType = ChargeType.Base_Vehicle_Charge, UnitType = UnitsType.Trip, Quantity = 2m, RatePerUnit = 5000m, Amount = 10000m }
        );
        harness.Db.JobCrewAssignments.AddRange(
            new JobCrewAssignment { JobCrewId = 6001, TenantId = 100, JobVehicleLogId = 6001, UserId = 6101, RoleId = 601, EarnedAmount = 1500m, BataAllowance = 200m, CreatedBy = 1001 },
            new JobCrewAssignment { JobCrewId = 6002, TenantId = 100, JobVehicleLogId = 6002, UserId = 6102, RoleId = 602, EarnedAmount = 1200m, BataAllowance = 100m, CreatedBy = 1001 }
        );
        harness.Db.JobPayments.AddRange(
            new JobPayment { JobPaymentId = 6001, TenantId = 100, JobId = 6001, JobKey = "JOB-6001", CollectedAmount = 4000m, PaymentType = "UPI", SettlementStatus = SettlementType.Partially_Paid, CreatedBy = 1001 },
            new JobPayment { JobPaymentId = 6002, TenantId = 100, JobId = 6002, JobKey = "JOB-6002", CollectedAmount = 10000m, PaymentType = "Cash", SettlementStatus = SettlementType.Fully_Paid, CreatedBy = 1001 }
        );
        harness.Db.MaintenanceTypes.Add(new MaintenanceType { MaintenanceTypeId = 6001, TenantId = 100, MaintenanceName = "Oil Change", IsActive = true, CreatedBy = 1001 });
        harness.Db.VehicleMaintenanceRecords.Add(new VehicleMaintenanceRecord
        {
            VehicleMaintenanceRecordId = 6001, TenantId = 100, VehicleId = 1001, MaintenanceTypeId = 6001,
            ServiceDate = day1, ServiceReading = 12000m, NextServiceReading = 13800m, CreatedBy = 1001
        });
        harness.Db.ExpenseCategories.Add(new ExpenseCategory { ExpenseCategoryId = 6001, TenantId = 100, CategoryName = "Maintenance", IsActive = true, CreatedBy = 1001 });
        harness.Db.Expenses.Add(new Expense
        {
            ExpenseId = 6001, TenantId = 100, ExpenseCategoryId = 6001, IsForVehicle = true, VehicleId = 1001,
            VehicleMaintenanceRecordId = 6001, ExpenseDate = day1, Title = "Tractor Oil Change", Amount = 2400m, PaymentMode = "UPI", CreatedBy = 1001
        });
        harness.Db.AmountTallies.Add(new AmountTally
        {
            AmountTallyId = 6001, TenantId = 100, UserId = 6101, JobCrewId = 6001, Amount = 1500m, TransactionType = TransactionType.Salary, Incentive = 200m, CreatedBy = 1001
        });
        await harness.Db.SaveChangesAsync();

        harness.CurrentUser.ActAs(100, 1001, "Karthik Admin", "FleetAdmin");
        var permChecker = harness.GetService<IAiPermissionChecker>();
        var readExec = harness.GetService<IAiReadToolExecutor>();
        var adminPerms = await permChecker.GetLivePermissionsAsync(100, 1001, false, new[] { "FleetAdmin" });

        // 1. Single comprehensive joined query grouped by vehicle across ALL tables
        var compRes = await readExec.ExecuteReadToolAsync(adminPerms!, "query_unified_report", new()
        {
            ["reportType"] = "comprehensive",
            ["groupBy"] = "vehicle"
        });
        Assert.True(compRes.Succeeded, compRes.OutputJson);
        Assert.Contains("\"CalcType\":\"unified_cross_table_report\"", compRes.OutputJson);
        Assert.Contains("\"TotalJobsCount\":2", compRes.OutputJson);
        Assert.Contains("\"TotalBilled\":22000", compRes.OutputJson);
        Assert.Contains("\"TotalCollected\":14000", compRes.OutputJson);
        Assert.Contains("\"TotalPendingBalance\":8000", compRes.OutputJson);
        Assert.Contains("\"TotalExpenses\":4200", compRes.OutputJson);
        Assert.Contains("\"OverdueMaintenanceCount\":1", compRes.OutputJson);
        Assert.Contains("\"GroupKey\":\"TN561234\"", compRes.OutputJson);
        Assert.Contains("\"GroupKey\":\"TN36L9999\"", compRes.OutputJson);

        // 2. Particular multi-table filter: Tractor + kalappai + Ravi + unpaid + UPI
        var filtRes = await readExec.ExecuteReadToolAsync(adminPerms!, "query_unified_report", new()
        {
            ["reportType"] = "comprehensive",
            ["vehicleTypeName"] = "Tractor",
            ["implementCategory"] = "kalappai",
            ["crewName"] = "Ravi",
            ["paymentStatus"] = "unpaid",
            ["paymentMode"] = "UPI"
        });
        Assert.True(filtRes.Succeeded, filtRes.OutputJson);
        Assert.Contains("JOB-6001", filtRes.OutputJson);
        Assert.Contains("Selvam Farms", filtRes.OutputJson);
        Assert.DoesNotContain("JOB-6002", filtRes.OutputJson);
        Assert.DoesNotContain("Arjun Mills", filtRes.OutputJson);

        // 3. Unpaid grouped by client
        var cliRes = await readExec.ExecuteReadToolAsync(adminPerms!, "query_unified_report", new()
        {
            ["reportType"] = "unpaid",
            ["groupBy"] = "client"
        });
        Assert.True(cliRes.Succeeded, cliRes.OutputJson);
        Assert.Contains("Selvam Farms", cliRes.OutputJson);
        Assert.DoesNotContain("Arjun Mills", cliRes.OutputJson);

        // 4. RBAC: ExpenseViewer (no reports:View) is denied; Driver sees ONLY own jobs/tallies & redacted company financials
        harness.CurrentUser.ActAs(100, 1002, "Meena Viewer", "ExpenseViewer");
        var viewerPerms = await permChecker.GetLivePermissionsAsync(100, 1002, false, new[] { "ExpenseViewer" });
        Assert.False((await readExec.ExecuteReadToolAsync(viewerPerms!, "query_unified_report", new())).Succeeded);

        harness.CurrentUser.ActAs(100, 6101, "Ravi Driver", "Driver");
        var drvPerms = await permChecker.GetLivePermissionsAsync(100, 6101, false, new[] { "Driver" });
        var drvUni = await readExec.ExecuteReadToolAsync(drvPerms!, "query_unified_report", new()
        {
            ["reportType"] = "comprehensive"
        });
        Assert.True(drvUni.Succeeded, drvUni.OutputJson);
        Assert.Contains("JOB-6001", drvUni.OutputJson);
        Assert.DoesNotContain("JOB-6002", drvUni.OutputJson);
        Assert.Contains("\"TotalBilled\":null", drvUni.OutputJson);
        Assert.Contains("\"TotalExpenses\":null", drvUni.OutputJson);
        Assert.Contains("\"NetOperatingProfit\":null", drvUni.OutputJson);
        Assert.Contains("\"ExpenseRows\":[]", drvUni.OutputJson);
    }

    [Fact]
    public async Task ReviseProposal_UpdatesEditableFieldsAndConfirmationToken_WithRbacAndCancel()
    {
        using var harness = new TramsAiTestHarness();
        await harness.SeedBaselineAsync();

        harness.CurrentUser.ActAs(100, 1001, "Karthik Admin", "FleetAdmin");
        var permChecker = harness.GetService<IAiPermissionChecker>();
        var previewSvc = harness.GetService<IAiWritePreviewService>();
        var confirmSvc = harness.GetService<IAiWriteConfirmationService>();
        var aiRepo = harness.GetService<IAiRepository>();

        var perms = await permChecker.GetLivePermissionsAsync(100, 1001, false, new[] { "FleetAdmin" });
        var conv = await aiRepo.CreateConversationAsync(new AiConversation
        {
            TenantId = 100, UserId = 1001, Title = "Revise Proposal", Language = "en", ProviderKey = "local-inbuilt", ModelName = "trams-inbuilt-nlp"
        });

        // 1. Create initial Expense proposal and verify EditableFields populated
        var initial = await previewSvc.PrepareWriteProposalAsync(perms!, conv.ConversationId, "create_expense", new()
        {
            ["title"] = "Diesel",
            ["amount"] = 2000m,
            ["paymentMode"] = "Cash",
            ["vehicleNumber"] = "TN561234"
        });
        Assert.True(initial.Succeeded, initial.ErrorMessage);
        Assert.NotEmpty(initial.Proposal!.EditableFields);
        Assert.Contains(initial.Proposal.EditableFields, f => f.Key == "amount" && f.Value == "2000");

        // 2. Revise Amount (2000 -> 2850), Title, and PaymentMode ("UPI") before confirming
        var revisedRes = await previewSvc.ReviseProposalAsync(perms!, initial.Proposal.ProposalId, new()
        {
            ["amount"] = "2850",
            ["title"] = "Full Diesel Tank",
            ["paymentMode"] = "UPI"
        });
        Assert.True(revisedRes.Success, revisedRes.Message);
        var revised = revisedRes.Data!;
        Assert.NotEqual(initial.Proposal.ProposalId, revised.ProposalId);
        Assert.Contains(revised.Changes, c => c.Field == "Amount" && c.After!.Contains("2,850"));
        Assert.Contains(revised.Changes, c => c.Field == "Payment Mode" && c.After == "UPI");

        // 3. Old proposal was automatically cancelled and cannot be confirmed anymore
        var oldConfirm = await confirmSvc.ConfirmAsync(
            100, 1001, false, new[] { "FleetAdmin" },
            initial.Proposal.ProposalId, initial.Proposal.ConfirmationToken!);
        Assert.False(oldConfirm.Success);

        // 4. Another user / viewer cannot revise Admin's proposal
        harness.CurrentUser.ActAs(100, 1002, "Meena Viewer", "ExpenseViewer");
        var viewerPerms = await permChecker.GetLivePermissionsAsync(100, 1002, false, new[] { "ExpenseViewer" });
        var hijack = await previewSvc.ReviseProposalAsync(viewerPerms!, revised.ProposalId, new() { ["amount"] = "100" });
        Assert.False(hijack.Success);

        // 5. Confirm revised proposal saves exact edited values into DB
        harness.CurrentUser.ActAs(100, 1001, "Karthik Admin", "FleetAdmin");
        var newConfirm = await confirmSvc.ConfirmAsync(
            100, 1001, false, new[] { "FleetAdmin" },
            revised.ProposalId, revised.ConfirmationToken!);
        Assert.True(newConfirm.Success, newConfirm.Message);
        Assert.True(await harness.Db.Expenses.AnyAsync(e =>
            e.TenantId == 100 && e.Title == "Full Diesel Tank" && e.Amount == 2850m && e.PaymentMode == "UPI"));
    }

    [Fact]
    public async Task SearchRateCards_ByVehicle_MatchesOnlyApplicableCardsAndExplainsNoMatch()
    {
        using var harness = new TramsAiTestHarness();
        await harness.SeedBaselineAsync();

        var menus = await harness.Db.MenuMasters.IgnoreQueryFilters().ToListAsync();
        var actions = await harness.Db.ActionMasters.IgnoreQueryFilters().ToDictionaryAsync(a => a.ActionName, a => a.ActionId, StringComparer.OrdinalIgnoreCase);
        var rateMenuId = menus.First(m => m.MenuKey == "rate_cards").MenuId;
        harness.Db.AccessPermissionMappings.Add(new AccessPermissionMapping
        {
            AccessPermissionId = 98501,
            TenantId = 100,
            RoleId = 101,
            MenuId = rateMenuId,
            ActionId = actions["View"],
            IsActive = true
        });

        // Seed Tractor (TN36AB8461, IsImplement=true) + Lorry (TN36AZ5470, IsImplement=false) + Tractor Rate Card ONLY
        harness.Db.VehicleTypes.Add(new VehicleType
        {
            VehicleTypeId = 1002,
            TenantId = 100,
            VehicleCategoryId = 1001,
            TypeName = "Lorry",
            CreatedBy = 1001
        });
        harness.Db.VehicleBrands.Add(new VehicleBrand
        {
            VehicleBrandId = 1002,
            TenantId = 100,
            BrandName = "Ashok Leyland",
            CreatedBy = 1001
        });
        harness.Db.Vehicles.AddRange(
            new Vehicle
            {
                VehicleId = 1002,
                TenantId = 100,
                VehicleTypeId = 1001, // Tractor
                VehicleBrandId = 1001,
                FuelTypeId = 1001,
                VehicleNumber = "TN36AB8461",
                ModelName = "Swaraj Nova",
                IsImplement = true,
                CurrentKilometers = 1254,
                CreatedBy = 1001
            },
            new Vehicle
            {
                VehicleId = 1003,
                TenantId = 100,
                VehicleTypeId = 1002, // Lorry
                VehicleBrandId = 1002,
                FuelTypeId = 1001,
                VehicleNumber = "TN36AZ5470",
                ModelName = "Ashok Leyland",
                IsImplement = false,
                CurrentKilometers = 0,
                CreatedBy = 1001
            }
        );
        harness.Db.ImplementationMasters.Add(new ImplementationMaster
        {
            ImplementationMasterId = 1001,
            TenantId = 100,
            VehicleTypeId = 1001,
            ImplementationName = "kalappai",
            IsActive = true,
            CreatedBy = 1001
        });
        harness.Db.ImplementAssets.Add(new ImplementAsset
        {
            ImplementAssetId = 1001,
            TenantId = 100,
            ImplementMasterId = 1001,
            ImplementCode = "5KA001",
            Name = "5 kalappai",
            Status = Status.Active,
            CreatedBy = 1001
        });
        harness.Db.RateCards.Add(new RateCard
        {
            RateCardId = 5001,
            TenantId = 100,
            RateCardName = "Tractor · 5KA001 — 5 kalappai (Hours)",
            VehicleTypeId = 1001, // Tractor
            ImplementAssetId = 1001,
            IsActive = true,
            CreatedBy = 1001,
            Items = new List<RateCardItem>
            {
                new()
                {
                    RateCardItemId = 5001,
                    TenantId = 100,
                    ChargeType = ChargeType.Base_Vehicle_Charge,
                    UnitType = UnitsType.Hours,
                    UnitRate = 1000m,
                    IsMandatory = true
                }
            }
        });
        await harness.Db.SaveChangesAsync();

        harness.CurrentUser.ActAs(100, 1001, "Karthik Admin", "FleetAdmin");
        var perms = await harness.GetService<IAiPermissionChecker>().GetLivePermissionsAsync(100, 1001, false, new[] { "FleetAdmin" });
        var readExec = harness.GetService<IAiReadToolExecutor>();

        // 1. Lorry TN36AZ5470 must NOT falsely match Tractor rate card
        var lorryRes = await readExec.ExecuteReadToolAsync(perms!, "search_rate_cards", new()
        {
            ["vehicleNumber"] = "TN36AZ5470",
            ["query"] = "TN36AZ5470"
        });
        Assert.True(lorryRes.Succeeded, lorryRes.OutputJson);
        Assert.Contains("\"TotalCount\":0", lorryRes.OutputJson);
        Assert.Contains("No rate card matched vehicle TN36AZ5470", lorryRes.OutputJson);
        Assert.Contains("Lorry", lorryRes.OutputJson);

        // 2. Even free-text LLM query mentioning "TN36AZ5470 — Ashok Leyland (Lorry)" detects TN36AZ5470 and returns 0 match (not Tractor card!)
        var freeQueryRes = await readExec.ExecuteReadToolAsync(perms!, "search_rate_cards", new()
        {
            ["query"] = "TN36AZ5470 — Ashok Leyland (Lorry)"
        });
        Assert.True(freeQueryRes.Succeeded, freeQueryRes.OutputJson);
        Assert.Contains("\"TotalCount\":0", freeQueryRes.OutputJson);
        Assert.Contains("No rate card matched vehicle TN36AZ5470", freeQueryRes.OutputJson);

        // 3. Tractor TN36AB8461 DOES match the Tractor · 5KA001 rate card via VehicleTypeId
        var tractorRes = await readExec.ExecuteReadToolAsync(perms!, "search_rate_cards", new()
        {
            ["vehicleNumber"] = "TN36AB8461"
        });
        Assert.True(tractorRes.Succeeded, tractorRes.OutputJson);
        Assert.Contains("\"TotalCount\":1", tractorRes.OutputJson);
        Assert.Contains("Tractor", tractorRes.OutputJson);
        Assert.Contains("5KA001", tractorRes.OutputJson);

        // 4. Generic "Lorry" query returns 0 match; empty {} returns all tenant rate cards
        var typeRes = await readExec.ExecuteReadToolAsync(perms!, "search_rate_cards", new()
        {
            ["query"] = "Lorry"
        });
        Assert.True(typeRes.Succeeded, typeRes.OutputJson);
        Assert.Contains("\"TotalCount\":0", typeRes.OutputJson);

        var allRes = await readExec.ExecuteReadToolAsync(perms!, "search_rate_cards", new());
        Assert.True(allRes.Succeeded, allRes.OutputJson);
        Assert.Contains("\"TotalCount\":1", allRes.OutputJson);
        Assert.Contains("5KA001", allRes.OutputJson);

        // 5. Pasted AI output labels ("TN36AZ5470 — Ashok Leyland (Lorry)") also resolve cleanly in search_vehicles
        var pastedVehRes = await readExec.ExecuteReadToolAsync(perms!, "search_vehicles", new()
        {
            ["query"] = "TN36AZ5470 — Ashok Leyland (Lorry)"
        });
        Assert.True(pastedVehRes.Succeeded, pastedVehRes.OutputJson);
        Assert.Contains("TN36AZ5470", pastedVehRes.OutputJson);
    }

    [Fact]
    public async Task CreateJob_WithoutRateAndNoMatchingRateCard_PromptsForRateOrRateCardFirst()
    {
        using var harness = new TramsAiTestHarness();
        await harness.SeedBaselineAsync();

        var menus = await harness.Db.MenuMasters.IgnoreQueryFilters().ToListAsync();
        var actions = await harness.Db.ActionMasters.IgnoreQueryFilters().ToDictionaryAsync(a => a.ActionName, a => a.ActionId, StringComparer.OrdinalIgnoreCase);
        long permId = 99100;
        foreach (var mk in new[] { "jobs", "rate_cards" })
        {
            var mid = menus.First(m => m.MenuKey == mk).MenuId;
            foreach (var act in new[] { "View", "Create", "Edit" })
            {
                harness.Db.AccessPermissionMappings.Add(new AccessPermissionMapping
                {
                    AccessPermissionId = permId++,
                    TenantId = 100,
                    RoleId = 101,
                    MenuId = mid,
                    ActionId = actions[act],
                    IsActive = true
                });
            }
        }

        harness.Db.Roles.Add(new Role { RoleId = 109, TenantId = 100, RoleName = "Customer", IsActive = true });
        harness.Db.Users.Add(new User
        {
            UserId = 1099,
            TenantId = 100,
            Name = "Murugan Farm",
            Email = "murugan@alpha.test",
            PhoneNo = "9888888099",
            PasswordHash = "x",
            IsActive = true
        });
        harness.Db.UserRoleMappings.Add(new UserRoleMapping { UserRoleId = 1099, TenantId = 100, UserId = 1099, RoleId = 109, IsActive = true });

        harness.Db.VehicleTypes.Add(new VehicleType { VehicleTypeId = 1002, TenantId = 100, VehicleCategoryId = 1001, TypeName = "Lorry", CreatedBy = 1001 });
        harness.Db.VehicleBrands.Add(new VehicleBrand { VehicleBrandId = 1002, TenantId = 100, BrandName = "Ashok Leyland", CreatedBy = 1001 });
        harness.Db.Vehicles.Add(new Vehicle
        {
            VehicleId = 1003,
            TenantId = 100,
            VehicleTypeId = 1002,
            VehicleBrandId = 1002,
            FuelTypeId = 1001,
            VehicleNumber = "TN36AZ5470",
            ModelName = "Ashok Leyland",
            IsImplement = false,
            CreatedBy = 1001
        });
        harness.Db.ImplementationMasters.Add(new ImplementationMaster
        {
            ImplementationMasterId = 1001,
            TenantId = 100,
            VehicleTypeId = 1001,
            ImplementationName = "kalappai",
            IsActive = true,
            CreatedBy = 1001
        });
        harness.Db.ImplementAssets.Add(new ImplementAsset
        {
            ImplementAssetId = 1001,
            TenantId = 100,
            ImplementMasterId = 1001,
            ImplementCode = "5KA001",
            Name = "5 kalappai",
            Status = Status.Active,
            CreatedBy = 1001
        });
        harness.Db.Vehicles.Add(new Vehicle
        {
            VehicleId = 1002,
            TenantId = 100,
            VehicleTypeId = 1001,
            VehicleBrandId = 1001,
            FuelTypeId = 1001,
            VehicleNumber = "TN36AB8461",
            ModelName = "Swaraj Nova",
            IsImplement = true,
            CurrentKilometers = 1254,
            CreatedBy = 1001
        });
        // Seed ONLY Hours rate card on Tractor; NONE on Lorry TN36AZ5470
        harness.Db.RateCards.Add(new RateCard
        {
            RateCardId = 5101,
            TenantId = 100,
            RateCardName = "Tractor Hours Card",
            VehicleTypeId = 1001,
            ImplementAssetId = 1001,
            IsActive = true,
            CreatedBy = 1001,
            Items = new List<RateCardItem>
            {
                new() { RateCardItemId = 5101, TenantId = 100, ChargeType = ChargeType.Base_Vehicle_Charge, UnitType = UnitsType.Hours, UnitRate = 1000m, IsMandatory = true }
            }
        });
        await harness.Db.SaveChangesAsync();

        harness.CurrentUser.ActAs(100, 1001, "Karthik Admin", "FleetAdmin");
        var perms = await harness.GetService<IAiPermissionChecker>().GetLivePermissionsAsync(100, 1001, false, new[] { "FleetAdmin" });
        var previewSvc = harness.GetService<IAiWritePreviewService>();

        // 1. Lorry TN36AZ5470 has NO rate card and user did not specify rate -> MUST ask for trip rate or Rate Card first
        var missingRateRes = await previewSvc.PrepareWriteProposalAsync(perms!, 1, "create_job", new()
        {
            ["customerName"] = "Murugan",
            ["vehicleNumber"] = "TN36AZ5470",
            ["unitType"] = "Trip",
            ["quantity"] = 1m
        });
        Assert.False(missingRateRes.Succeeded);
        Assert.True(missingRateRes.NeedsClarification);
        Assert.Contains("No rate card is configured for TN36AZ5470", missingRateRes.ErrorMessage);
        Assert.Contains("enter the rate/amount per Trip", missingRateRes.ErrorMessage);
        Assert.Contains(missingRateRes.ClarificationOptions, o => o.Label.Contains("Add Rate Card"));

        // 2. Tractor with unknown implement name MUST not silently attach a different active implement
        var badImpRes = await previewSvc.PrepareWriteProposalAsync(perms!, 1, "create_job", new()
        {
            ["customerName"] = "Murugan",
            ["vehicleNumber"] = "TN36AB8461",
            ["implementName"] = "UnknownRotavator",
            ["unitType"] = "Hours",
            ["quantity"] = 2m
        });
        Assert.False(badImpRes.Succeeded);
        Assert.Contains("UnknownRotavator", badImpRes.ErrorMessage);

        // 3. Tractor with Hours rate card CANNOT silently apply Hours ₹1,000 when user requests Trip without Trip rate
        var wrongUnitRes = await previewSvc.PrepareWriteProposalAsync(perms!, 1, "create_job", new()
        {
            ["customerName"] = "Murugan",
            ["vehicleNumber"] = "TN36AB8461",
            ["implementName"] = "5KA001",
            ["unitType"] = "Trip",
            ["quantity"] = 1m
        });
        Assert.False(wrongUnitRes.Succeeded);
        Assert.True(wrongUnitRes.NeedsClarification);
        Assert.Contains("only has rate cards for [Hours:", wrongUnitRes.ErrorMessage);

        // 4. Explicit trip rate supplied by user succeeds cleanly
        var explicitOk = await previewSvc.PrepareWriteProposalAsync(perms!, 1, "create_job", new()
        {
            ["customerName"] = "Murugan",
            ["vehicleNumber"] = "TN36AZ5470",
            ["unitType"] = "Trip",
            ["quantity"] = 1m,
            ["ratePerUnit"] = 1500m
        });
        Assert.True(explicitOk.Succeeded, explicitOk.ErrorMessage);
        Assert.Contains(explicitOk.Proposal!.Changes, c => c.Field == "Billing" && c.After!.Contains("1,500"));
    }
}
