using System.Text;
using Microsoft.EntityFrameworkCore;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Uploads;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;
using Xunit;

namespace TRAMSAPI.Tests;

public class TramsAiAssetOnboardingTests
{
    private static readonly byte[] MinimalPngBytes = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+X2eoAAAAASUVORK5CYII=");

    private static async Task GrantAssetPermissionsAsync(TramsAiTestHarness harness, params string[] menuKeys)
    {
        var menus = await harness.Db.MenuMasters.IgnoreQueryFilters().ToListAsync();
        var actions = await harness.Db.ActionMasters.IgnoreQueryFilters()
            .ToDictionaryAsync(a => a.ActionName, a => a.ActionId, StringComparer.OrdinalIgnoreCase);

        long nextId = 71001;
        foreach (var key in menuKeys)
        {
            var menu = menus.FirstOrDefault(m => string.Equals(m.MenuKey, key, StringComparison.OrdinalIgnoreCase));
            if (menu == null) continue;
            foreach (var act in new[] { "View", "Create", "Edit", "Delete" })
            {
                if (!actions.TryGetValue(act, out var actionId)) continue;
                var exists = await harness.Db.AccessPermissionMappings.IgnoreQueryFilters()
                    .AnyAsync(p => p.TenantId == 100 && p.RoleId == 101 && p.MenuId == menu.MenuId && p.ActionId == actionId);
                if (!exists)
                {
                    harness.Db.AccessPermissionMappings.Add(new AccessPermissionMapping
                    {
                        AccessPermissionId = nextId++,
                        TenantId = 100,
                        RoleId = 101,
                        MenuId = menu.MenuId,
                        ActionId = actionId,
                        IsActive = true
                    });
                }
            }
        }
        await harness.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task AnalyzeMultiplePhotosAndConfirmVehicle_CreatesVehicleBrandAndPermanentCutoutPhoto()
    {
        using var harness = new TramsAiTestHarness();
        await harness.SeedBaselineAsync();
        await GrantAssetPermissionsAsync(
            harness,
            "vehicle_categories",
            "vehicle_types",
            "vehicle_brands",
            "fuel_types",
            "implements",
            "implementation_masters");

        harness.FakeEngine.MeterHandler = req =>
        {
            Assert.Equal(2, req.Images.Count);
            return new AiEngineMeterResponseDto
            {
                MeterType = "vehicle",
                DetectedAssetKind = "vehicle",
                DocumentTitle = "Swaraj 855 FE Tractor",
                BrandHint = "Swaraj",
                ModelHint = "855 FE",
                VehicleCategoryHint = "Heavy",
                VehicleTypeHint = "Tractor",
                FuelTypeHint = "Diesel",
                SupportsImplementsHint = true,
                OwnershipTypeHint = "Own",
                VehicleHint = "TN36AT4609",
                ReadingValue = 9110.5m,
                Unit = "Hours",
                Confidence = 0.94,
                PerImageNotes = new List<string>
                {
                    "Photo 1: Swaraj 855 FE front view with TN36AT4609 plate",
                    "Photo 2: Hour meter reading 9110.5 HOURS"
                },
                StudioImageBase64 = Convert.ToBase64String(MinimalPngBytes),
                StudioMimeType = "image/png",
                DetectedText = "SWARAJ 855 FE TN36AT4609 9110.5 HOURS",
                RequiresReview = true,
                Usage = new AiEngineUsageDto
                {
                    ProviderKey = "gemini",
                    ModelName = "gemini-3.5-flash-lite",
                    PromptTokens = 210,
                    CompletionTokens = 65,
                    TotalTokens = 275
                }
            };
        };

        harness.CurrentUser.ActAs(100, 1001, "Karthik Admin", "FleetAdmin");
        var meterSvc = harness.GetService<IAiMeterService>();
        var confirmSvc = harness.GetService<IAiWriteConfirmationService>();

        using var frontStream = new MemoryStream(MinimalPngBytes);
        using var meterStream = new MemoryStream(MinimalPngBytes);
        var files = new List<FileUploadInput>
        {
            new() { Stream = frontStream, FileName = "swaraj-front.jpg", ContentType = "image/jpeg", Length = MinimalPngBytes.Length },
            new() { Stream = meterStream, FileName = "swaraj-meter.jpg", ContentType = "image/jpeg", Length = MinimalPngBytes.Length }
        };

        var analyzeRes = await meterSvc.AnalyzeMetersAsync(
            100, 1001, false, new[] { "FleetAdmin" },
            files, "auto", null, "gemini", "en", null);

        Assert.True(analyzeRes.Success, analyzeRes.Message);
        Assert.NotNull(analyzeRes.Data);
        Assert.Equal(2, analyzeRes.Data!.ImagePreviews.Count);
        Assert.NotNull(analyzeRes.Data.StudioMediaAssetId);
        Assert.Contains("studio-cutout.png", analyzeRes.Data.StudioStorageUrl);
        Assert.Equal(9110.5m, analyzeRes.Data.ReadingValue);
        Assert.Equal("Swaraj", analyzeRes.Data.BrandHint);

        // Prepare confirmation card using Studio Cutout + misspelled 'Desiel' alias resolving to 'Diesel'
        var prepareRes = await meterSvc.PrepareSavePreviewAsync(
            100, 1001, false, new[] { "FleetAdmin" },
            new AiMeterPrepareSaveRequestDto
            {
                MediaAssetId = analyzeRes.Data.MediaAssetId,
                SelectedMediaAssetId = analyzeRes.Data.StudioMediaAssetId,
                ImageSelectionMode = "studio",
                TargetAction = "create_vehicle",
                VehicleNumber = "TN36AT4609",
                VehicleCategoryName = "Heavy",
                VehicleTypeName = "Tractor",
                BrandName = "Swaraj",
                ModelName = "855 FE",
                FuelName = "Desiel",
                ReadingValue = 9110.5m,
                ManufacturingYear = 2024,
                SupportsImplements = true,
                OwnershipType = "Own",
                Notes = "Onboarded from 2 SAMBLE photos"
            });

        Assert.True(prepareRes.Success, prepareRes.Message);
        Assert.NotNull(prepareRes.Data);
        Assert.Equal("create_vehicle", prepareRes.Data!.ToolName);
        Assert.Contains(prepareRes.Data.Changes, c => c.Field == "Vehicle Number" && c.After == "TN36AT4609");
        Assert.Contains(prepareRes.Data.Changes, c => c.Field == "Brand" && c.After!.Contains("Swaraj"));
        Assert.Contains(prepareRes.Data.Changes, c => c.Field == "Fuel Type" && c.After == "Diesel");

        var confirmRes = await confirmSvc.ConfirmAsync(
            100, 1001, false, new[] { "FleetAdmin" },
            prepareRes.Data.ProposalId, prepareRes.Data.ConfirmationToken!);

        Assert.True(confirmRes.Success, confirmRes.Message);

        var savedVehicle = await harness.Db.Vehicles.IgnoreQueryFilters()
            .FirstOrDefaultAsync(v => v.TenantId == 100 && v.VehicleNumber == "TN36AT4609");
        Assert.NotNull(savedVehicle);
        Assert.Equal("855 FE", savedVehicle!.ModelName);
        Assert.Equal(9110.5m, savedVehicle.CurrentKilometers);
        Assert.True(savedVehicle.IsImplement);
        Assert.Equal(analyzeRes.Data.StudioStorageUrl, savedVehicle.ImageUrl);

        var createdBrand = await harness.Db.VehicleBrands.IgnoreQueryFilters()
            .FirstOrDefaultAsync(b => b.TenantId == 100 && b.BrandName == "Swaraj");
        Assert.NotNull(createdBrand);
    }

    [Fact]
    public async Task CreateVehicle_MissingPlate_DuplicatePlate_And_MissingBrandCreatePermission_AreBlockedSafely()
    {
        using var harness = new TramsAiTestHarness();
        await harness.SeedBaselineAsync();
        // Deliberately do NOT grant vehicle_brands:Create to FleetAdmin

        harness.CurrentUser.ActAs(100, 1001, "Karthik Admin", "FleetAdmin");
        var perms = await harness.GetService<IAiPermissionChecker>()
            .GetLivePermissionsAsync(100, 1001, false, new[] { "FleetAdmin" });
        Assert.NotNull(perms);
        var previewSvc = harness.GetService<IAiWritePreviewService>();

        // 1. Missing registration plate asks for clarification instead of guessing
        var missingPlate = await previewSvc.PrepareWriteProposalAsync(perms!, 1, "create_vehicle", new()
        {
            ["brandName"] = "Mahindra",
            ["typeName"] = "Tractor"
        });
        Assert.False(missingPlate.Succeeded);
        Assert.True(missingPlate.NeedsClarification);
        Assert.Contains("Vehicle / Asset Number or Name", missingPlate.ErrorMessage);

        // 2. Duplicate existing plate TN561234 in Tenant 100 is rejected
        var duplicatePlate = await previewSvc.PrepareWriteProposalAsync(perms!, 1, "create_vehicle", new()
        {
            ["vehicleNumber"] = "TN561234",
            ["brandName"] = "Mahindra",
            ["typeName"] = "Tractor",
            ["fuelName"] = "Diesel"
        });
        Assert.False(duplicatePlate.Succeeded);
        Assert.Contains("already registered", duplicatePlate.ErrorMessage);

        // 3. Unknown Brand without vehicle_brands:Create NEVER auto-creates: offers existing brands cleanly
        var brandDenied = await previewSvc.PrepareWriteProposalAsync(perms!, 1, "create_vehicle", new()
        {
            ["vehicleNumber"] = "TN36ZZ9999",
            ["brandName"] = "Kubota",
            ["categoryName"] = "Heavy",
            ["typeName"] = "Tractor",
            ["fuelName"] = "Diesel"
        });
        Assert.False(brandDenied.Succeeded);
        Assert.True(brandDenied.NeedsClarification);
        Assert.Contains("Brand 'Kubota' was not found", brandDenied.ErrorMessage);
        Assert.Contains(brandDenied.ClarificationOptions, o => o.Label == "Mahindra");

        // 4. In a fresh uncached tenant with zero brands and no vehicle_brands:Create -> explicit Permission Denied
        using var noBrandHarness = new TramsAiTestHarness();
        await noBrandHarness.SeedBaselineAsync();
        noBrandHarness.Db.Vehicles.RemoveRange(await noBrandHarness.Db.Vehicles.IgnoreQueryFilters().ToListAsync());
        noBrandHarness.Db.VehicleBrands.RemoveRange(await noBrandHarness.Db.VehicleBrands.IgnoreQueryFilters().ToListAsync());
        await noBrandHarness.Db.SaveChangesAsync();

        noBrandHarness.CurrentUser.ActAs(100, 1001, "Karthik Admin", "FleetAdmin");
        var noBrandPerms = await noBrandHarness.GetService<IAiPermissionChecker>()
            .GetLivePermissionsAsync(100, 1001, false, new[] { "FleetAdmin" });
        var strictBrandDenied = await noBrandHarness.GetService<IAiWritePreviewService>()
            .PrepareWriteProposalAsync(noBrandPerms!, 1, "create_vehicle", new()
            {
                ["vehicleNumber"] = "TN36ZZ9999",
                ["brandName"] = "Kubota",
                ["categoryName"] = "Heavy",
                ["typeName"] = "Tractor",
                ["fuelName"] = "Diesel"
            });
        Assert.False(strictBrandDenied.Succeeded);
        Assert.True(strictBrandDenied.IsPermissionDenied);
        Assert.False(strictBrandDenied.NeedsClarification);
        Assert.Contains("vehicle_brands:Create", strictBrandDenied.ErrorMessage);
    }

    [Fact]
    public async Task CreateImplement_ResolvesRotatorAliasAndSavesAssetWithPhoto()
    {
        using var harness = new TramsAiTestHarness();
        await harness.SeedBaselineAsync();
        await GrantAssetPermissionsAsync(harness, "implements", "implementation_masters");

        harness.Db.ImplementationMasters.Add(new ImplementationMaster
        {
            ImplementationMasterId = 3001,
            TenantId = 100,
            VehicleTypeId = 1001,
            ImplementationName = "Rotavator",
            IsActive = true,
            CreatedBy = 1001
        });
        await harness.Db.SaveChangesAsync();

        harness.CurrentUser.ActAs(100, 1001, "Karthik Admin", "FleetAdmin");
        var perms = await harness.GetService<IAiPermissionChecker>()
            .GetLivePermissionsAsync(100, 1001, false, new[] { "FleetAdmin" });
        Assert.NotNull(perms);

        var meterSvc = harness.GetService<IAiMeterService>();
        var confirmSvc = harness.GetService<IAiWriteConfirmationService>();

        harness.FakeEngine.MeterHandler = _ => new AiEngineMeterResponseDto
        {
            MeterType = "implement",
            DetectedAssetKind = "implement",
            ImplementCategoryHint = "Rotavator",
            ImplementNameHint = "SV Gear Drive Rotavator",
            VehicleTypeHint = "Tractor",
            OwnershipTypeHint = "Own",
            Confidence = 0.91,
            StudioImageBase64 = Convert.ToBase64String(MinimalPngBytes),
            StudioMimeType = "image/png",
            DetectedText = "SV ROTAVATOR GEAR DRIVE",
            RequiresReview = true
        };

        using var photoStream = new MemoryStream(MinimalPngBytes);
        var analyzeRes = await meterSvc.AnalyzeMeterAsync(
            100, 1001, false, new[] { "FleetAdmin" },
            new FileUploadInput { Stream = photoStream, FileName = "sv-rotavator.jpg", ContentType = "image/jpeg", Length = MinimalPngBytes.Length },
            "implement", null, "gemini", "en", null);
        Assert.True(analyzeRes.Success, analyzeRes.Message);

        // 'Rotator' spelling should resolve seamlessly to 'Rotavator' master without needing AutoCreateMaster
        var prepareRes = await meterSvc.PrepareSavePreviewAsync(
            100, 1001, false, new[] { "FleetAdmin" },
            new AiMeterPrepareSaveRequestDto
            {
                MediaAssetId = analyzeRes.Data!.MediaAssetId,
                SelectedMediaAssetId = analyzeRes.Data.StudioMediaAssetId,
                ImageSelectionMode = "studio",
                TargetAction = "create_implement",
                ImplementCategory = "Rotator",
                ImplementName = "SV Gear Drive Rotavator",
                CompatibleVehicleType = "Tractor",
                OwnershipType = "Own"
            });

        Assert.True(prepareRes.Success, prepareRes.Message);
        Assert.Equal("create_implement", prepareRes.Data!.ToolName);
        Assert.Contains(prepareRes.Data.Changes, c => c.Field == "Category" && c.After == "Rotavator");

        var confirmRes = await confirmSvc.ConfirmAsync(
            100, 1001, false, new[] { "FleetAdmin" },
            prepareRes.Data.ProposalId, prepareRes.Data.ConfirmationToken!);
        Assert.True(confirmRes.Success, confirmRes.Message);

        var savedImp = await harness.Db.ImplementAssets.IgnoreQueryFilters()
            .FirstOrDefaultAsync(i => i.TenantId == 100 && i.Name == "SV Gear Drive Rotavator");
        Assert.NotNull(savedImp);
        Assert.Equal(3001, savedImp!.ImplementMasterId);
        Assert.Equal(analyzeRes.Data.StudioStorageUrl, savedImp.ImageUrl);
    }

    [Fact]
    public async Task EnrichAssetSpecs_JoinedFuelNeverFalseMatchesSingleFuel_And_SavesCombinedFuelAndTopSpeed()
    {
        using var harness = new TramsAiTestHarness();
        await harness.SeedBaselineAsync();
        await GrantAssetPermissionsAsync(
            harness,
            "vehicle_categories",
            "vehicle_types",
            "vehicle_brands",
            "fuel_types");

        // Seed single 'Petrol' fuel type to prove 'Petrol + CNG' does NOT falsely resolve to 'Petrol'
        harness.Db.FuelTypes.Add(new FuelType
        {
            FuelTypeId = 1002,
            TenantId = 100,
            FuelName = "Petrol",
            Status = VehicleMasterStatus.Active,
            CreatedBy = 1001
        });
        await harness.Db.SaveChangesAsync();

        harness.FakeEngine.EnrichHandler = req => new AiEngineAssetEnrichResponseDto
        {
            AssetKind = "vehicle",
            VehicleNumber = req.VehicleNumber ?? "TN36AT4609",
            RtoState = "Tamil Nadu",
            RtoOffice = "Gobichettipalayam",
            PlateColor = "Yellow",
            PlateSeriesType = "Yellow Commercial / Transport Plate",
            BrandName = "Maruti Suzuki",
            ModelName = "Super Carry S-CNG",
            VehicleCategoryName = "Heavy",
            VehicleTypeName = "Tractor",
            FuelTypeName = "Petrol + CNG",
            SupportsImplements = false,
            RecommendedTopSpeed = 80m,
            Confidence = 0.94,
            ContributingProviders = new List<string> { "trams-kb", "gemini", "openai" },
            Usage = new AiEngineUsageDto { ProviderKey = "multi-ai", ModelName = "gemini+openai", TotalTokens = 95 }
        };

        harness.CurrentUser.ActAs(100, 1001, "Karthik Admin", "FleetAdmin");
        var enrichSvc = harness.GetService<IAiAssetEnrichService>();
        var previewSvc = harness.GetService<IAiWritePreviewService>();
        var confirmSvc = harness.GetService<IAiWriteConfirmationService>();
        var conv = await harness.GetService<IAiRepository>().CreateConversationAsync(new AiConversation
        {
            TenantId = 100,
            UserId = 1001,
            Title = "Enrich & Combined Fuel Test",
            Language = "en",
            ProviderKey = "gemini",
            ModelName = "gemini-3.5-flash-lite"
        });
        var perms = await harness.GetService<IAiPermissionChecker>()
            .GetLivePermissionsAsync(100, 1001, false, new[] { "FleetAdmin" });

        // 1. Enrich before 'Petrol + CNG' exists -> MatchedFuelTypeId MUST stay null (never matches single 'Petrol'!)
        var enrichRes = await enrichSvc.EnrichAssetAsync(
            100, 1001, false, new[] { "FleetAdmin" },
            new AiAssetEnrichRequestDto
            {
                AssetKind = "vehicle",
                VehicleNumber = "TN36AT4609",
                ModelName = "Super Carry S-CNG",
                UseMultiAi = true
            });
        Assert.True(enrichRes.Success, enrichRes.Message);
        Assert.Null(enrichRes.Data!.MatchedFuelTypeId);
        Assert.Equal("Petrol + CNG", enrichRes.Data.FuelTypeName);
        Assert.Equal("Gobichettipalayam", enrichRes.Data.RtoOffice);
        Assert.Equal(80m, enrichRes.Data.RecommendedTopSpeed);

        // 2. Create vehicle with combined fuel 'Petrol + CNG' + TopSpeed 80 -> persists combined FuelType and TopSpeed
        var prep = await previewSvc.PrepareWriteProposalAsync(perms!, conv.ConversationId, "create_vehicle", new()
        {
            ["vehicleNumber"] = "TN36AT4609",
            ["categoryName"] = "Heavy",
            ["typeName"] = "Tractor",
            ["brandName"] = "Mahindra",
            ["modelName"] = "Super Carry S-CNG",
            ["fuelName"] = "Petrol + CNG",
            ["topSpeed"] = 80m,
            ["supportsImplements"] = false
        });
        Assert.True(prep.Succeeded, prep.ErrorMessage);
        Assert.Contains(prep.Proposal!.Changes, c => c.Field == "Fuel Type" && c.After!.StartsWith("Petrol + CNG"));
        Assert.Contains(prep.Proposal.Changes, c => c.Field == "Top Speed" && c.After!.Contains("80"));

        var conf = await confirmSvc.ConfirmAsync(
            100, 1001, false, new[] { "FleetAdmin" },
            prep.Proposal.ProposalId, prep.Proposal.ConfirmationToken!);
        Assert.True(conf.Success, conf.Message);

        var savedVehicle = await harness.Db.Vehicles.IgnoreQueryFilters()
            .FirstOrDefaultAsync(v => v.TenantId == 100 && v.VehicleNumber == "TN36AT4609");
        Assert.NotNull(savedVehicle);
        Assert.Equal(80m, savedVehicle!.TopSpeed);

        var combinedFuel = await harness.Db.FuelTypes.IgnoreQueryFilters()
            .FirstOrDefaultAsync(f => f.TenantId == 100 && f.FuelName == "Petrol + CNG");
        Assert.NotNull(combinedFuel);
        Assert.Equal(combinedFuel!.FuelTypeId, savedVehicle.FuelTypeId);

        // 3. Existing registered plate returns ExistingVehicleSummary cleanly
        var existingRes = await enrichSvc.EnrichAssetAsync(
            100, 1001, false, new[] { "FleetAdmin" },
            new AiAssetEnrichRequestDto { VehicleNumber = "TN561234" });
        Assert.True(existingRes.Success);
        Assert.Equal(1001, existingRes.Data!.ExistingVehicleId);
        Assert.Contains("TN561234", existingRes.Data.ExistingVehicleSummary);

        // 4. Read tool enrich_asset_specs executes within RBAC cleanly
        var toolRes = await harness.GetService<IAiReadToolExecutor>().ExecuteReadToolAsync(
            perms!,
            "enrich_asset_specs",
            new() { ["query"] = "TN36AT4609", ["vehicleNumber"] = "TN36AT4609" });
        Assert.True(toolRes.Succeeded);
        Assert.Contains("Gobichettipalayam", toolRes.OutputJson);
    }

    [Fact]
    public async Task CreateImplement_WithCount_And_Batch_AutoGeneratesUniqueCodes()
    {
        using var harness = new TramsAiTestHarness();
        await harness.SeedBaselineAsync();
        await GrantAssetPermissionsAsync(harness, "implements", "implementation_masters");

        harness.CurrentUser.ActAs(100, 1001, "Karthik Admin", "FleetAdmin");
        var perms = await harness.GetService<IAiPermissionChecker>()
            .GetLivePermissionsAsync(100, 1001, false, new[] { "FleetAdmin" });
        Assert.NotNull(perms);
        var meterSvc = harness.GetService<IAiMeterService>();
        var confirmSvc = harness.GetService<IAiWriteConfirmationService>();

        // 1. Single implement with count = 3 creates 3 unique records sharing name/ownership
        var singlePrep = await meterSvc.PrepareSavePreviewAsync(
            100, 1001, false, new[] { "FleetAdmin" },
            new AiMeterPrepareSaveRequestDto
            {
                TargetAction = "create_implement",
                ImplementCategory = "Spring Cultivator",
                ImplementName = "Spring Kalappai",
                CompatibleVehicleType = "Tractor",
                OwnershipType = "Own",
                Count = 3
            });
        Assert.True(singlePrep.Success, singlePrep.Message);
        Assert.Contains(singlePrep.Data!.Changes, c => c.Field == "Quantity / Count" && c.After == "3");

        var singleConf = await confirmSvc.ConfirmAsync(
            100, 1001, false, new[] { "FleetAdmin" },
            singlePrep.Data.ProposalId, singlePrep.Data.ConfirmationToken!);
        Assert.True(singleConf.Success, singleConf.Message);

        var springAssets = await harness.Db.ImplementAssets.IgnoreQueryFilters()
            .Where(a => a.TenantId == 100 && a.Name == "Spring Kalappai")
            .ToListAsync();
        Assert.Equal(3, springAssets.Count);
        Assert.Equal(3, springAssets.Select(a => a.ImplementCode).Distinct(StringComparer.OrdinalIgnoreCase).Count());

        // 2. Multi-card batch (1 + 1 + 2 = 4) creates 4 unique implement records cleanly
        var batchPrep = await meterSvc.PrepareSavePreviewAsync(
            100, 1001, false, new[] { "FleetAdmin" },
            new AiMeterPrepareSaveRequestDto
            {
                TargetAction = "create_implements_batch",
                BatchImplements = new List<AiImplementBatchItemRequestDto>
                {
                    new() { ImplementCategory = "Kalappai", ImplementName = "3 Tyne Kalappai", OwnershipType = "Own", Count = 1 },
                    new() { ImplementCategory = "Rotavator", ImplementName = "Gear Drive Rotavator", OwnershipType = "Own", Count = 1 },
                    new() { ImplementCategory = "Trailer", ImplementName = "Hydraulic Trailer", OwnershipType = "Rental", Count = 2 },
                }
            });
        Assert.True(batchPrep.Success, batchPrep.Message);
        Assert.Contains(batchPrep.Data!.Changes, c => c.Field == "Total Assets to Create" && c.After!.StartsWith("4"));

        var batchConf = await confirmSvc.ConfirmAsync(
            100, 1001, false, new[] { "FleetAdmin" },
            batchPrep.Data.ProposalId, batchPrep.Data.ConfirmationToken!);
        Assert.True(batchConf.Success, batchConf.Message);

        var allCreated = await harness.Db.ImplementAssets.IgnoreQueryFilters()
            .Where(a => a.TenantId == 100)
            .ToListAsync();
        Assert.True(allCreated.Count >= 7);
        Assert.Equal(allCreated.Count, allCreated.Select(a => a.ImplementCode).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }
}
