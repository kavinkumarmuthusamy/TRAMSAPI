using TRAMSAPI.Application.DTOs;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Implements;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public partial class AiWritePreviewService
{
    private async Task<AiWritePreviewOutcome> PrepareCreateVehicleAsync(
        AiPermissionSnapshot permissions, long convId, AiToolDescriptor tool, Dictionary<string, object?> args, CancellationToken ct)
    {
        var rawPlate = AiSecurityHelper.TryGetString(args, "vehicleNumber");
        if (string.IsNullOrWhiteSpace(rawPlate))
        {
            return new AiWritePreviewOutcome(false, false, true,
                "Please provide the **Vehicle / Asset Number or Name** (e.g., AB12CD3456, Express 12674, or TRK-104) to add this vehicle.",
                null, new());
        }

        var normalizedDisplay = System.Text.RegularExpressions.Regex.Replace(rawPlate.Trim(), @"\s+", " ").ToUpperInvariant();
        var plateCompact = new string(normalizedDisplay.Where(char.IsLetterOrDigit).ToArray());
        if (plateCompact.Length < 2 || normalizedDisplay.Length > 50)
            return ValidationError($"'{rawPlate}' does not look like a valid vehicle/asset name or number (expected 2-50 chars).");
        var plate = System.Text.RegularExpressions.Regex.IsMatch(plateCompact, @"^(?:[A-Z]{2}\d{1,2}[A-Z]{0,3}\d{3,4}|\d{2}BH\d{4}[A-Z]{1,2})$")
            ? plateCompact
            : normalizedDisplay;

        // Duplicate check in tenant
        var existingVehs = (await _vehicleService.GetAllAsync(permissions.TenantId, new PaginationFilterDto { TenantId = permissions.TenantId, PageSize = 100 }))
            .Data?.Items ?? Array.Empty<VehicleResponseDto>();
        var dup = existingVehs.FirstOrDefault(v => string.Equals(NormalizeCompact(v.VehicleNumber), plateCompact, StringComparison.OrdinalIgnoreCase));
        if (dup != null)
            return ValidationError($"Vehicle '{dup.VehicleNumber}' is already registered in your fleet (ID #{dup.VehicleId}).");

        var categoryName = AiSecurityHelper.TryGetString(args, "categoryName") ?? "Tractor";
        var typeName = AiSecurityHelper.TryGetString(args, "typeName") ?? "Tractor";
        var brandName = AiSecurityHelper.TryGetString(args, "brandName");
        var modelName = AiSecurityHelper.TryGetString(args, "modelName");
        var fuelName = AiSecurityHelper.TryGetString(args, "fuelName") ?? "Diesel";
        var currentKm = AiSecurityHelper.TryGetDecimal(args, "currentKilometers");
        var topSpeed = AiSecurityHelper.TryGetDecimal(args, "topSpeed");
        var mfgYear = (int?)AiSecurityHelper.TryGetLong(args, "manufacturingYear");
        var supportsImpl = AiSecurityHelper.TryGetBool(args, "supportsImplements")
                           ?? typeName.Contains("tractor", StringComparison.OrdinalIgnoreCase);
        var desc = AiSecurityHelper.TryGetString(args, "description");
        var imageMediaId = AiSecurityHelper.TryGetLong(args, "imageMediaAssetId");
        var imageUrl = AiSecurityHelper.TryGetString(args, "imageUrl");
        var imageMode = AiSecurityHelper.TryGetString(args, "imageSelectionMode") ?? "catalog";
        var count = (int)Math.Clamp(AiSecurityHelper.TryGetLong(args, "count") ?? 1, 1, 20);

        if (string.IsNullOrWhiteSpace(brandName))
        {
            return new AiWritePreviewOutcome(false, false, true,
                $"Which **Vehicle / Equipment Brand** applies to '{plate}' (e.g., Atlas Motors, Rail Corp, Alpha Fleet)?",
                null, new());
        }
        if (currentKm is < 0)
            return ValidationError("Meter reading cannot be negative.");
        if (topSpeed is < 0 or > 400)
            return ValidationError("Top speed must be between 0 and 400 km/h.");
        if (mfgYear is < 1950 or > 2100)
            return ValidationError("Manufacturing year must be between 1950 and 2100.");

        var ownership = Enum.TryParse<OwnerShipType>(AiSecurityHelper.TryGetString(args, "ownershipType"), true, out var ow) ? ow : OwnerShipType.Own;
        var vehStatus = Enum.TryParse<Status>(AiSecurityHelper.TryGetString(args, "vehicleStatus"), true, out var st) ? st : Status.Active;

        // Resolve existing master catalogs (Tenant + Global) cleanly
        var cats = (await _vehicleCategoryService.GetAllAsync(permissions.TenantId, new PaginationFilterDto { TenantId = permissions.TenantId, PageSize = 100 })).Data?.Items ?? Array.Empty<VehicleCategoryResponseDto>();
        var types = (await _vehicleTypeService.GetAllAsync(permissions.TenantId, new PaginationFilterDto { TenantId = permissions.TenantId, PageSize = 100 })).Data?.Items ?? Array.Empty<VehicleTypeResponseDto>();
        var brands = (await _vehicleBrandService.GetAllAsync(permissions.TenantId, new PaginationFilterDto { TenantId = permissions.TenantId, PageSize = 100 })).Data?.Items ?? Array.Empty<VehicleBrandResponseDto>();
        var fuels = (await _fuelTypeService.GetAllAsync(permissions.TenantId, new PaginationFilterDto { TenantId = permissions.TenantId, PageSize = 100 })).Data?.Items ?? Array.Empty<FuelTypeResponseDto>();

        var matchedType = types.FirstOrDefault(t => string.Equals(t.TypeName, typeName, StringComparison.OrdinalIgnoreCase))
                          ?? types.FirstOrDefault(t => AiAssetNameMatcher.MatchMasterName(t.TypeName, typeName));
        var matchedCat = matchedType != null
            ? cats.FirstOrDefault(c => c.VehicleCategoryId == matchedType.VehicleCategoryId)
            : (cats.FirstOrDefault(c => string.Equals(c.CategoryName, categoryName, StringComparison.OrdinalIgnoreCase))
               ?? cats.FirstOrDefault(c => AiAssetNameMatcher.MatchMasterName(c.CategoryName, categoryName)));
        var matchedBrand = brands.FirstOrDefault(b => string.Equals(b.BrandName, brandName, StringComparison.OrdinalIgnoreCase))
                           ?? brands.FirstOrDefault(b => AiAssetNameMatcher.MatchMasterName(b.BrandName, brandName));
        var matchedFuel = fuels.FirstOrDefault(f => string.Equals(f.FuelName, fuelName, StringComparison.OrdinalIgnoreCase))
                          ?? fuels.FirstOrDefault(f => AiAssetNameMatcher.MatchMasterName(f.FuelName, fuelName, AiAssetNameMatcher.FuelAliases));

        if (matchedCat == null && !permissions.HasPermission("vehicle_categories", "Create"))
        {
            if (cats.Count > 0)
            {
                return new AiWritePreviewOutcome(false, false, true, $"Vehicle category '{categoryName}' was not found. Select an existing category:", null,
                    cats.Take(8).Select(c => new AiClarificationOptionDto { Label = c.CategoryName, Value = $"Add vehicle {plate} with category {c.CategoryName}" }).ToList());
            }
            return new AiWritePreviewOutcome(false, true, false, $"Permission denied: missing 'vehicle_categories:Create' to add category '{categoryName}'.", null, new());
        }
        if (matchedType == null && !permissions.HasPermission("vehicle_types", "Create"))
        {
            if (types.Count > 0)
            {
                return new AiWritePreviewOutcome(false, false, true, $"Vehicle type '{typeName}' was not found. Select an existing type:", null,
                    types.Take(8).Select(t => new AiClarificationOptionDto { Label = t.TypeName, Value = $"Add vehicle {plate} with type {t.TypeName}" }).ToList());
            }
            return new AiWritePreviewOutcome(false, true, false, $"Permission denied: missing 'vehicle_types:Create' to add type '{typeName}'.", null, new());
        }
        if (matchedBrand == null && !permissions.HasPermission("vehicle_brands", "Create"))
        {
            if (brands.Count > 0)
            {
                return new AiWritePreviewOutcome(false, false, true, $"Brand '{brandName}' was not found. Select an existing brand:", null,
                    brands.Take(8).Select(b => new AiClarificationOptionDto { Label = b.BrandName, Value = $"Add vehicle {plate} with brand {b.BrandName}" }).ToList());
            }
            return new AiWritePreviewOutcome(false, true, false, $"Permission denied: missing 'vehicle_brands:Create' to add brand '{brandName}'.", null, new());
        }
        if (matchedFuel == null && !permissions.HasPermission("fuel_types", "Create"))
        {
            if (fuels.Count > 0)
            {
                return new AiWritePreviewOutcome(false, false, true, $"Fuel type '{fuelName}' was not found. Select an existing fuel type:", null,
                    fuels.Take(8).Select(f => new AiClarificationOptionDto { Label = f.FuelName, Value = $"Add vehicle {plate} with fuel {f.FuelName}" }).ToList());
            }
            return new AiWritePreviewOutcome(false, true, false, $"Permission denied: missing 'fuel_types:Create' to add fuel '{fuelName}'.", null, new());
        }

        var imgSelection = await ResolveOnboardingImageSelectionAsync(permissions, imageMediaId, imageUrl, imageMode, ct);
        if (imgSelection.Error != null)
            return ValidationError(imgSelection.Error);

        var effBrand = matchedBrand?.BrandName ?? brandName.Trim();
        var effType = matchedType?.TypeName ?? typeName.Trim();
        var effCat = matchedCat?.CategoryName ?? categoryName.Trim();
        var effFuel = matchedFuel?.FuelName ?? fuelName.Trim();

        var payload = new
        {
            VehicleNumber = plate,
            VehicleCategoryId = matchedCat?.VehicleCategoryId,
            CategoryName = effCat,
            AutoCreateCategory = matchedCat == null,
            VehicleTypeId = matchedType?.VehicleTypeId,
            TypeName = effType,
            AutoCreateType = matchedType == null,
            VehicleBrandId = matchedBrand?.VehicleBrandId,
            BrandName = effBrand,
            AutoCreateBrand = matchedBrand == null,
            FuelTypeId = matchedFuel?.FuelTypeId,
            FuelName = effFuel,
            AutoCreateFuel = matchedFuel == null,
            ModelName = modelName,
            CurrentKilometers = currentKm,
            TopSpeed = topSpeed,
            ManufacturingYear = mfgYear,
            IsImplement = supportsImpl,
            OwnershipType = (int)ownership,
            VehicleStatus = (int)vehStatus,
            ImageMediaAssetId = imgSelection.MediaAssetId,
            ImageUrl = imgSelection.ExternalImageUrl,
            Description = desc
        };

        var changes = new List<AiFieldDiffDto>
        {
            new() { Field = "Vehicle Number", Before = "-", After = plate },
            new() { Field = "Category", Before = "-", After = matchedCat == null ? $"{effCat} (new master)" : effCat },
            new() { Field = "Vehicle Type", Before = "-", After = matchedType == null ? $"{effType} (new master)" : effType },
            new() { Field = "Brand", Before = "-", After = matchedBrand == null ? $"{effBrand} (new master)" : effBrand },
            new() { Field = "Model", Before = "-", After = string.IsNullOrWhiteSpace(modelName) ? "-" : modelName },
            new() { Field = "Fuel Type", Before = "-", After = matchedFuel == null ? $"{effFuel} (new master)" : effFuel },
            new() { Field = "Supports Implements", Before = "-", After = supportsImpl ? "Yes" : "No" },
            new() { Field = "Ownership / Status", Before = "-", After = $"{ownership} / {vehStatus}" }
        };
        if (currentKm.HasValue)
            changes.Add(new() { Field = "Current Meter Reading", Before = "-", After = currentKm.Value.ToString("0.##") });
        if (topSpeed.HasValue)
            changes.Add(new() { Field = "Top Speed", Before = "-", After = $"{topSpeed.Value:0.#} km/h" });
        if (!string.IsNullOrWhiteSpace(imgSelection.Label))
            changes.Add(new() { Field = "Saved Vehicle Photo", Before = "-", After = imgSelection.Label });
        if (!string.IsNullOrWhiteSpace(desc))
            changes.Add(new() { Field = "Notes", Before = "-", After = desc });

        return await PersistProposalAsync(
            permissions, convId, tool, "Vehicle", null, $"{plate} ({effBrand} {modelName})".Trim(),
            $"Create vehicle '{plate}' — {effBrand} {modelName ?? ""} ({effType}, {effFuel})".Replace("  ", " ").Trim(),
            payload, changes, ct);
    }

    private async Task<AiWritePreviewOutcome> PrepareCreateImplementAsync(
        AiPermissionSnapshot permissions, long convId, AiToolDescriptor tool, Dictionary<string, object?> args, CancellationToken ct)
    {
        var categoryName = AiSecurityHelper.TryGetString(args, "implementCategory");
        var implName = AiSecurityHelper.TryGetString(args, "implementName");
        var compatType = AiSecurityHelper.TryGetString(args, "compatibleVehicleType") ?? "Tractor";
        var desc = AiSecurityHelper.TryGetString(args, "description");
        var imageMediaId = AiSecurityHelper.TryGetLong(args, "imageMediaAssetId");
        var imageUrl = AiSecurityHelper.TryGetString(args, "imageUrl");
        var imageMode = AiSecurityHelper.TryGetString(args, "imageSelectionMode") ?? "catalog";
        var count = (int)Math.Clamp(AiSecurityHelper.TryGetLong(args, "count") ?? 1, 1, 20);

        if (string.IsNullOrWhiteSpace(implName) && string.IsNullOrWhiteSpace(categoryName))
        {
            return new AiWritePreviewOutcome(false, false, true,
                "Please provide the **Implement Category / Master** (e.g., Plough Unit, Loader Bucket, Rail Wagon, Trailer) and **Implement Name**.",
                null, new());
        }

        var effCategory = !string.IsNullOrWhiteSpace(categoryName) ? categoryName.Trim() : implName!.Trim();
        var effName = !string.IsNullOrWhiteSpace(implName) ? implName.Trim() : effCategory;
        var ownership = Enum.TryParse<OwnerShipType>(AiSecurityHelper.TryGetString(args, "ownershipType"), true, out var ow) ? ow : OwnerShipType.Own;
        var status = Enum.TryParse<Status>(AiSecurityHelper.TryGetString(args, "status"), true, out var st) ? st : Status.Active;

        var masters = (await _implementMasterService.GetAllAsync(permissions.TenantId, new PaginationFilterDto { TenantId = permissions.TenantId, PageSize = 100 }, null, true, ct))
            .Data?.Items ?? Array.Empty<ImplementationMasterDto>();

        var matchedMaster = masters.FirstOrDefault(m => string.Equals(m.ImplementationName, effCategory, StringComparison.OrdinalIgnoreCase))
                            ?? masters.FirstOrDefault(m => AiAssetNameMatcher.MatchMasterName(m.ImplementationName, effCategory, AiAssetNameMatcher.ImplementAliases));

        if (matchedMaster == null && !permissions.HasPermission("implementation_masters", "Create"))
        {
            if (masters.Count > 0)
            {
                return new AiWritePreviewOutcome(false, false, true, $"Implement category '{effCategory}' was not found. Pick an existing Implementation Master:", null,
                    masters.Take(8).Select(m => new AiClarificationOptionDto { Label = m.ImplementationName, Value = $"Add implement {effName} under {m.ImplementationName}" }).ToList());
            }
            return new AiWritePreviewOutcome(false, true, false, $"Permission denied: missing 'implementation_masters:Create' to add master '{effCategory}'.", null, new());
        }

        var types = (await _vehicleTypeService.GetAllAsync(permissions.TenantId, new PaginationFilterDto { TenantId = permissions.TenantId, PageSize = 100 })).Data?.Items ?? Array.Empty<VehicleTypeResponseDto>();
        var compatVtId = types.FirstOrDefault(t => AiAssetNameMatcher.MatchMasterName(t.TypeName, compatType))?.VehicleTypeId;

        var imgSelection = await ResolveOnboardingImageSelectionAsync(permissions, imageMediaId, imageUrl, imageMode, ct);
        if (imgSelection.Error != null)
            return ValidationError(imgSelection.Error);

        var masterLabel = matchedMaster?.ImplementationName ?? effCategory;
        var payload = new
        {
            ImplementMasterId = matchedMaster?.ImplementationMasterId,
            ImplementCategory = masterLabel,
            AutoCreateMaster = matchedMaster == null,
            CompatibleVehicleTypeId = compatVtId,
            Name = effName,
            OwnershipType = (int)ownership,
            Status = (int)status,
            Count = count,
            ImageMediaAssetId = imgSelection.MediaAssetId,
            ImageUrl = imgSelection.ExternalImageUrl,
            Description = desc
        };

        var codeText = count > 1
            ? $"{count} unique codes assigned automatically"
            : "Assigned automatically";

        var changes = new List<AiFieldDiffDto>
        {
            new() { Field = "Implement Name", Before = "-", After = effName },
            new() { Field = "Category", Before = "-", After = matchedMaster == null ? $"{masterLabel} (new)" : masterLabel },
            new() { Field = "Quantity / Count", Before = "-", After = count.ToString() },
            new() { Field = "Compatible Vehicle", Before = "-", After = compatType },
            new() { Field = "Implement Code", Before = "-", After = codeText },
            new() { Field = "Ownership / Status", Before = "-", After = $"{ownership} / {status}" }
        };
        if (!string.IsNullOrWhiteSpace(imgSelection.Label))
            changes.Add(new() { Field = "Saved Photo", Before = "-", After = imgSelection.Label });
        if (!string.IsNullOrWhiteSpace(desc))
            changes.Add(new() { Field = "Notes", Before = "-", After = desc });

        var summary = count > 1
            ? $"Create {count} implements named '{effName}' ({masterLabel}, {ownership})"
            : $"Create implement '{effName}' ({masterLabel}, {ownership})";

        return await PersistProposalAsync(
            permissions, convId, tool, "ImplementAsset", null, count > 1 ? $"{effName} × {count}" : effName,
            summary,
            payload, changes, ct);
    }

    private async Task<AiWritePreviewOutcome> PrepareCreateImplementsBatchAsync(
        AiPermissionSnapshot permissions, long convId, AiToolDescriptor tool, Dictionary<string, object?> args, CancellationToken ct)
    {
        if (!args.TryGetValue("items", out var rawItemsObj) || rawItemsObj == null)
            return ValidationError("No implement cards supplied.");

        var rawList = ExtractItemDictionaries(rawItemsObj);
        if (rawList.Count == 0)
            return ValidationError("Please add at least one implement card.");
        if (rawList.Count > 10)
            return ValidationError("Maximum 10 implement cards can be submitted at once.");

        var masters = (await _implementMasterService.GetAllAsync(permissions.TenantId, new PaginationFilterDto { TenantId = permissions.TenantId, PageSize = 100 }, null, true, ct))
            .Data?.Items ?? Array.Empty<ImplementationMasterDto>();
        var types = (await _vehicleTypeService.GetAllAsync(permissions.TenantId, new PaginationFilterDto { TenantId = permissions.TenantId, PageSize = 100 })).Data?.Items ?? Array.Empty<VehicleTypeResponseDto>();

        var payloadItems = new List<object>();
        var changes = new List<AiFieldDiffDto>();
        var totalAssets = 0;

        for (var idx = 0; idx < rawList.Count; idx++)
        {
            var row = rawList[idx];
            var categoryName = AiSecurityHelper.TryGetString(row, "implementCategory");
            var implName = AiSecurityHelper.TryGetString(row, "implementName");
            if (string.IsNullOrWhiteSpace(implName) && string.IsNullOrWhiteSpace(categoryName))
                return ValidationError($"Implement card #{idx + 1}: Category or Name is required.");

            var effCategory = !string.IsNullOrWhiteSpace(categoryName) ? categoryName.Trim() : implName!.Trim();
            var effName = !string.IsNullOrWhiteSpace(implName) ? implName.Trim() : effCategory;
            var compatType = AiSecurityHelper.TryGetString(row, "compatibleVehicleType") ?? "Tractor";
            var ownership = Enum.TryParse<OwnerShipType>(AiSecurityHelper.TryGetString(row, "ownershipType"), true, out var ow) ? ow : OwnerShipType.Own;
            var status = Enum.TryParse<Status>(AiSecurityHelper.TryGetString(row, "status"), true, out var st) ? st : Status.Active;
            var count = (int)Math.Clamp(AiSecurityHelper.TryGetLong(row, "count") ?? 1, 1, 20);
            var desc = AiSecurityHelper.TryGetString(row, "description");
            var imageMediaId = AiSecurityHelper.TryGetLong(row, "imageMediaAssetId");
            var imageUrl = AiSecurityHelper.TryGetString(row, "imageUrl");
            var imageMode = AiSecurityHelper.TryGetString(row, "imageSelectionMode") ?? "original";

            totalAssets += count;
            if (totalAssets > 20)
                return ValidationError("Maximum 20 total implement assets can be created per confirmation.");

            var matchedMaster = masters.FirstOrDefault(m => string.Equals(m.ImplementationName, effCategory, StringComparison.OrdinalIgnoreCase))
                                ?? masters.FirstOrDefault(m => AiAssetNameMatcher.MatchMasterName(m.ImplementationName, effCategory, AiAssetNameMatcher.ImplementAliases));

            if (matchedMaster == null && !permissions.HasPermission("implementation_masters", "Create"))
            {
                return new AiWritePreviewOutcome(false, true, false,
                    $"Permission denied: missing 'implementation_masters:Create' to add master '{effCategory}' (card #{idx + 1}).",
                    null, new());
            }

            var imgSelection = await ResolveOnboardingImageSelectionAsync(permissions, imageMediaId, imageUrl, imageMode, ct);
            if (imgSelection.Error != null)
                return ValidationError($"Card #{idx + 1}: {imgSelection.Error}");

            var compatVtId = types.FirstOrDefault(t => AiAssetNameMatcher.MatchMasterName(t.TypeName, compatType))?.VehicleTypeId;
            var masterLabel = matchedMaster?.ImplementationName ?? effCategory;

            payloadItems.Add(new
            {
                ImplementMasterId = matchedMaster?.ImplementationMasterId,
                ImplementCategory = masterLabel,
                AutoCreateMaster = matchedMaster == null,
                CompatibleVehicleTypeId = compatVtId,
                Name = effName,
                OwnershipType = (int)ownership,
                Status = (int)status,
                Count = count,
                ImageMediaAssetId = imgSelection.MediaAssetId,
                ImageUrl = imgSelection.ExternalImageUrl,
                Description = desc
            });

            var masterNote = matchedMaster == null ? $"{masterLabel} [new master]" : masterLabel;
            var photoNote = string.IsNullOrWhiteSpace(imgSelection.Label) ? "No photo" : imgSelection.Label;
            changes.Add(new AiFieldDiffDto
            {
                Field = $"Card #{idx + 1} (×{count})",
                Before = "-",
                After = $"{effName} · {masterNote} · {ownership} · {photoNote}"
            });
        }

        changes.Add(new AiFieldDiffDto
        {
            Field = "Total Assets to Create",
            Before = "-",
            After = $"{totalAssets} implement(s) — unique IMP codes auto-generated"
        });

        var payload = new { Items = payloadItems };
        return await PersistProposalAsync(
            permissions,
            convId,
            tool,
            "ImplementAssetBatch",
            null,
            $"{rawList.Count} card(s) / {totalAssets} implement(s)",
            $"Create {totalAssets} implement asset(s) across {rawList.Count} card(s) with auto-generated unique Implement Codes",
            payload,
            changes,
            ct);
    }

    private static List<Dictionary<string, object?>> ExtractItemDictionaries(object rawItemsObj)
    {
        var result = new List<Dictionary<string, object?>>();
        if (rawItemsObj is System.Text.Json.JsonElement je && je.ValueKind == System.Text.Json.JsonValueKind.Array)
        {
            foreach (var elem in je.EnumerateArray())
            {
                if (elem.ValueKind != System.Text.Json.JsonValueKind.Object) continue;
                var dict = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in elem.EnumerateObject())
                    dict[p.Name] = p.Value;
                result.Add(dict);
            }
            return result;
        }
        if (rawItemsObj is IEnumerable<Dictionary<string, object?>> dicts)
        {
            return dicts.Select(d => new Dictionary<string, object?>(d, StringComparer.OrdinalIgnoreCase)).ToList();
        }
        if (rawItemsObj is System.Collections.IEnumerable seq)
        {
            foreach (var entry in seq)
            {
                if (entry is Dictionary<string, object?> d)
                    result.Add(new Dictionary<string, object?>(d, StringComparer.OrdinalIgnoreCase));
            }
        }
        return result;
    }

    private async Task<(long? MediaAssetId, string? ExternalImageUrl, string? Label, string? Error)> ResolveOnboardingImageSelectionAsync(
        AiPermissionSnapshot permissions,
        long? imageMediaId,
        string? externalImageUrl,
        string? imageMode,
        CancellationToken ct)
    {
        var preferCatalog = string.Equals(imageMode, "catalog", StringComparison.OrdinalIgnoreCase)
            || (!imageMediaId.HasValue && !string.IsNullOrWhiteSpace(externalImageUrl));

        if (preferCatalog && !string.IsNullOrWhiteSpace(externalImageUrl))
        {
            if (!AiSecurityHelper.TryNormalizeSafePublicImageUrl(externalImageUrl, out var safeUri) || safeUri == null)
                return (null, null, null, "Selected internet photo URL is invalid or must use public HTTPS.");
            return (null, safeUri.ToString(), "Internet Brand / Catalog Photo", null);
        }

        if (imageMediaId is > 0)
        {
            var media = await _aiRepo.GetMediaAssetAsync(permissions.TenantId, permissions.UserId, imageMediaId.Value, ct);
            if (media == null)
                return (null, null, null, "Uploaded asset photo was not found for your account.");
            return (imageMediaId.Value, null, $"Uploaded Photo ({media.FileName})", null);
        }

        return (null, null, null, null);
    }
}
