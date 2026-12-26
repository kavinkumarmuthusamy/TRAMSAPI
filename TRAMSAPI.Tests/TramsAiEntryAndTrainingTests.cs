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

        // 1. Missing inputs triggers 5-item clarification including Implement / Implement Category
        var missingOutcome = await previewSvc.PrepareWriteProposalAsync(adminPerms!, conv.ConversationId, "create_rate_card", new());
        Assert.False(missingOutcome.Succeeded);
        Assert.True(missingOutcome.NeedsClarification);
        Assert.Contains("Implement / Implement Category", missingOutcome.ErrorMessage);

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
        Assert.Contains(previewOutcome.Proposal.Changes, c => c.Field == "Rate per Unit" && c.After!.Contains("1,000.00"));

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
}
