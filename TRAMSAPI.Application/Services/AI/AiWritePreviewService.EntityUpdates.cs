using System.Globalization;
using TRAMSAPI.Application.DTOs;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Identity;
using TRAMSAPI.Application.DTOs.Implements;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public partial class AiWritePreviewService
{
    private static bool? ParseActiveFlag(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var low = raw.Trim().ToLowerInvariant();
        if (low is "true" or "1" or "active" or "yes" or "enabled" or "on") return true;
        if (low is "false" or "0" or "inactive" or "no" or "disabled" or "off") return false;
        return null;
    }

    private static void AddDiff(List<AiFieldDiffDto> list, string field, string? before, string? after)
    {
        var b = string.IsNullOrWhiteSpace(before) ? "-" : before.Trim();
        var a = string.IsNullOrWhiteSpace(after) ? "-" : after.Trim();
        list.Add(new AiFieldDiffDto { Field = field, Before = b, After = a });
    }

    private async Task<AiWritePreviewOutcome> PrepareUpdateVehicleAsync(
        AiPermissionSnapshot permissions, long convId, AiToolDescriptor tool, Dictionary<string, object?> args, CancellationToken ct)
    {
        var vehicleIdArg = AiSecurityHelper.TryGetLong(args, "vehicleId");
        var targetQuery = AiSecurityHelper.TryGetString(args, "targetQuery")
                          ?? AiSecurityHelper.TryGetString(args, "vehicleNumber");

        var allRes = await _vehicleService.GetAllAsync(permissions.TenantId, new PaginationFilterDto { TenantId = permissions.TenantId, PageSize = 100 });
        var vehicles = allRes.Data?.Items ?? Array.Empty<VehicleResponseDto>();

        VehicleResponseDto? existing = null;
        if (vehicleIdArg is > 0)
        {
            existing = vehicles.FirstOrDefault(v => v.VehicleId == vehicleIdArg.Value);
            if (existing == null)
                return ValidationError($"Vehicle #{vehicleIdArg.Value} was not found.");
        }
        else if (!string.IsNullOrWhiteSpace(targetQuery))
        {
            var qNorm = NormalizeCompact(targetQuery);
            var matches = vehicles.Where(v =>
                NormalizeCompact(v.VehicleNumber).Contains(qNorm, StringComparison.OrdinalIgnoreCase) ||
                qNorm.Contains(NormalizeCompact(v.VehicleNumber), StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(v.ModelName) && v.ModelName.Contains(targetQuery, StringComparison.OrdinalIgnoreCase))).ToList();
            if (matches.Count == 0)
                return ValidationError($"No vehicle found matching '{targetQuery}'.");
            if (matches.Count > 1)
            {
                return new AiWritePreviewOutcome(false, false, true, "Multiple vehicles matched. Select the vehicle to edit:", null,
                    matches.Take(8).Select(v => new AiClarificationOptionDto
                    {
                        Label = FormatVehicleDisplay(v),
                        Value = $"Update vehicle vehicleId {v.VehicleId} ({v.VehicleNumber})"
                    }).ToList());
            }
            existing = matches[0];
        }
        else
        {
            return new AiWritePreviewOutcome(false, false, true,
                "Which vehicle should I edit? Share the **Vehicle Number** and the fields to update (e.g., model, fuel, meter reading, ownership, status, notes).",
                null, new());
        }

        var types = (await _vehicleTypeService.GetAllAsync(permissions.TenantId, new PaginationFilterDto { TenantId = permissions.TenantId, PageSize = 100 })).Data?.Items ?? Array.Empty<VehicleTypeResponseDto>();
        var brands = (await _vehicleBrandService.GetAllAsync(permissions.TenantId, new PaginationFilterDto { TenantId = permissions.TenantId, PageSize = 100 })).Data?.Items ?? Array.Empty<VehicleBrandResponseDto>();
        var fuels = (await _fuelTypeService.GetAllAsync(permissions.TenantId, new PaginationFilterDto { TenantId = permissions.TenantId, PageSize = 100 })).Data?.Items ?? Array.Empty<FuelTypeResponseDto>();

        var newPlate = AiSecurityHelper.TryGetString(args, "vehicleNumber");
        var plate = string.IsNullOrWhiteSpace(newPlate) ? existing.VehicleNumber : newPlate.Trim().ToUpperInvariant();
        if (plate.Length < 2 || plate.Length > 50)
            return ValidationError("Vehicle number must be 2-50 characters.");

        var typeNameArg = AiSecurityHelper.TryGetString(args, "typeName");
        var resolvedType = !string.IsNullOrWhiteSpace(typeNameArg)
            ? types.FirstOrDefault(t => string.Equals(t.TypeName, typeNameArg.Trim(), StringComparison.OrdinalIgnoreCase))
              ?? types.FirstOrDefault(t => AiAssetNameMatcher.MatchMasterName(t.TypeName, typeNameArg))
            : types.FirstOrDefault(t => t.VehicleTypeId == existing.VehicleTypeId);
        if (!string.IsNullOrWhiteSpace(typeNameArg) && resolvedType == null)
            return ValidationError($"No vehicle type found matching '{typeNameArg}'.");

        var brandNameArg = AiSecurityHelper.TryGetString(args, "brandName");
        var resolvedBrand = !string.IsNullOrWhiteSpace(brandNameArg)
            ? brands.FirstOrDefault(b => string.Equals(b.BrandName, brandNameArg.Trim(), StringComparison.OrdinalIgnoreCase))
              ?? brands.FirstOrDefault(b => AiAssetNameMatcher.MatchMasterName(b.BrandName, brandNameArg))
            : brands.FirstOrDefault(b => b.VehicleBrandId == existing.VehicleBrandId);
        if (!string.IsNullOrWhiteSpace(brandNameArg) && resolvedBrand == null)
            return ValidationError($"No vehicle brand found matching '{brandNameArg}'.");

        var fuelNameArg = AiSecurityHelper.TryGetString(args, "fuelName");
        var resolvedFuel = !string.IsNullOrWhiteSpace(fuelNameArg)
            ? fuels.FirstOrDefault(f => string.Equals(f.FuelName, fuelNameArg.Trim(), StringComparison.OrdinalIgnoreCase))
              ?? fuels.FirstOrDefault(f => AiAssetNameMatcher.MatchMasterName(f.FuelName, fuelNameArg, AiAssetNameMatcher.FuelAliases))
            : fuels.FirstOrDefault(f => f.FuelTypeId == existing.FuelTypeId);
        if (!string.IsNullOrWhiteSpace(fuelNameArg) && resolvedFuel == null)
            return ValidationError($"No fuel type found matching '{fuelNameArg}'.");

        var modelName = args.ContainsKey("modelName") ? AiSecurityHelper.TryGetString(args, "modelName") : existing.ModelName;
        var currentKm = args.ContainsKey("currentKilometers") ? AiSecurityHelper.TryGetDecimal(args, "currentKilometers") : existing.CurrentKilometers;
        var topSpeed = args.ContainsKey("topSpeed") ? AiSecurityHelper.TryGetDecimal(args, "topSpeed") : existing.TopSpeed;
        var mfgYear = args.ContainsKey("manufacturingYear") ? (int?)AiSecurityHelper.TryGetLong(args, "manufacturingYear") : existing.ManufacturingYear;
        var supportsImpl = ParseActiveFlag(AiSecurityHelper.TryGetString(args, "supportsImplements"))
                           ?? AiSecurityHelper.TryGetBool(args, "supportsImplements")
                           ?? existing.IsImplement;
        var desc = args.ContainsKey("description") ? AiSecurityHelper.TryGetString(args, "description") : existing.Description;

        if (currentKm is < 0) return ValidationError("Current KM / Hours cannot be negative.");
        if (topSpeed is < 0 or > 400) return ValidationError("Top speed must be between 0 and 400 km/h.");
        if (mfgYear is < 1950 or > 2100) return ValidationError("Manufacturing year must be between 1950 and 2100.");
        if (ValidateLength(modelName, 100, "Model name") is { } mErr) return ValidationError(mErr);
        if (ValidateLength(desc, 500, "Notes") is { } dErr) return ValidationError(dErr);

        var ownArg = AiSecurityHelper.TryGetString(args, "ownershipType");
        var ownership = !string.IsNullOrWhiteSpace(ownArg) && Enum.TryParse<OwnerShipType>(ownArg, true, out var ow) ? ow : existing.OwnershipType;
        var stArg = AiSecurityHelper.TryGetString(args, "vehicleStatus");
        var vehStatus = !string.IsNullOrWhiteSpace(stArg) && Enum.TryParse<Status>(stArg, true, out var st) ? st : existing.VehicleStatus;

        var payload = new
        {
            VehicleId = existing.VehicleId,
            VehicleTypeId = resolvedType?.VehicleTypeId ?? existing.VehicleTypeId,
            VehicleBrandId = resolvedBrand?.VehicleBrandId ?? existing.VehicleBrandId,
            FuelTypeId = resolvedFuel?.FuelTypeId ?? existing.FuelTypeId,
            VehicleNumber = plate,
            ModelName = modelName,
            ManufacturingYear = mfgYear,
            CurrentKilometers = currentKm,
            TopSpeed = topSpeed,
            IsImplement = supportsImpl,
            OwnershipType = (int)ownership,
            VehicleStatus = (int)vehStatus,
            Description = desc
        };

        var changes = new List<AiFieldDiffDto>();
        AddDiff(changes, "Vehicle Number", existing.VehicleNumber, plate);
        AddDiff(changes, "Vehicle Type", existing.TypeName, resolvedType?.TypeName ?? existing.TypeName);
        AddDiff(changes, "Brand", existing.BrandName, resolvedBrand?.BrandName ?? existing.BrandName);
        AddDiff(changes, "Model", existing.ModelName, modelName);
        AddDiff(changes, "Fuel Type", existing.FuelName, resolvedFuel?.FuelName ?? existing.FuelName);
        AddDiff(changes, "Current KM / Hours", existing.CurrentKilometers?.ToString("0.##"), currentKm?.ToString("0.##"));
        AddDiff(changes, "Top Speed", existing.TopSpeed?.ToString("0.#"), topSpeed?.ToString("0.#"));
        AddDiff(changes, "Manufacturing Year", existing.ManufacturingYear?.ToString(), mfgYear?.ToString());
        AddDiff(changes, "Supports Implements", existing.IsImplement ? "Yes" : "No", supportsImpl ? "Yes" : "No");
        AddDiff(changes, "Ownership", existing.OwnershipType.ToString(), ownership.ToString());
        AddDiff(changes, "Status", existing.VehicleStatus.ToString(), vehStatus.ToString());
        if (!string.IsNullOrWhiteSpace(existing.Description) || !string.IsNullOrWhiteSpace(desc))
            AddDiff(changes, "Notes", existing.Description, desc);

        return await PersistProposalAsync(
            permissions, convId, tool, "Vehicle", existing.VehicleId, existing.VehicleNumber,
            $"Update vehicle '{existing.VehicleNumber}' ({resolvedBrand?.BrandName ?? existing.BrandName} {modelName ?? ""})".Trim(),
            payload, changes, ct);
    }

    private async Task<AiWritePreviewOutcome> PrepareUpdateImplementAsync(
        AiPermissionSnapshot permissions, long convId, AiToolDescriptor tool, Dictionary<string, object?> args, CancellationToken ct)
    {
        var idArg = AiSecurityHelper.TryGetLong(args, "implementAssetId");
        var codeArg = AiSecurityHelper.TryGetString(args, "implementCode");
        var targetQuery = AiSecurityHelper.TryGetString(args, "targetQuery") ?? codeArg ?? AiSecurityHelper.TryGetString(args, "implementName");

        var assets = (await _implementAssetService.GetAllAsync(permissions.TenantId, new ImplementAssetFilterDto { TenantId = permissions.TenantId, PageSize = 100 }, ct))
            .Data?.Items ?? Array.Empty<ImplementAssetDto>();

        ImplementAssetDto? existing = null;
        if (idArg is > 0)
        {
            existing = assets.FirstOrDefault(a => a.ImplementAssetId == idArg.Value);
            if (existing == null) return ValidationError($"Implement asset #{idArg.Value} was not found.");
        }
        else if (!string.IsNullOrWhiteSpace(targetQuery))
        {
            var needle = targetQuery.Trim();
            var matches = assets.Where(a =>
                string.Equals(a.ImplementCode, needle, StringComparison.OrdinalIgnoreCase) ||
                a.ImplementCode.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(a.Name) && a.Name.Contains(needle, StringComparison.OrdinalIgnoreCase))).ToList();
            if (matches.Count == 0)
                return ValidationError($"No implement asset found matching '{targetQuery}'.");
            if (matches.Count > 1)
            {
                var exactCode = matches.FirstOrDefault(m => string.Equals(m.ImplementCode, needle, StringComparison.OrdinalIgnoreCase));
                if (exactCode != null) existing = exactCode;
                else
                {
                    return new AiWritePreviewOutcome(false, false, true, "Multiple implements matched. Select which implement to edit:", null,
                        matches.Take(8).Select(a => new AiClarificationOptionDto
                        {
                            Label = FormatImplementAssetDisplay(a),
                            Value = $"Update implement implementAssetId {a.ImplementAssetId} ({a.ImplementCode})"
                        }).ToList());
                }
            }
            else existing = matches[0];
        }
        else
        {
            return new AiWritePreviewOutcome(false, false, true,
                "Which implement should I edit? Share the **Implement Code** (e.g., `IMP-0008`) and the fields to change (name, category, ownership, status, notes).",
                null, new());
        }

        var masters = (await _implementMasterService.GetAllAsync(permissions.TenantId, new PaginationFilterDto { TenantId = permissions.TenantId, PageSize = 100 }, null, true, ct))
            .Data?.Items ?? Array.Empty<ImplementationMasterDto>();

        var catArg = AiSecurityHelper.TryGetString(args, "implementCategory");
        ImplementationMasterDto? resolvedMaster = !string.IsNullOrWhiteSpace(catArg)
            ? masters.FirstOrDefault(m => string.Equals(m.ImplementationName, catArg.Trim(), StringComparison.OrdinalIgnoreCase))
              ?? masters.FirstOrDefault(m => m.ImplementationName.Contains(catArg.Trim(), StringComparison.OrdinalIgnoreCase))
            : masters.FirstOrDefault(m => m.ImplementationMasterId == existing.ImplementMasterId);
        if (!string.IsNullOrWhiteSpace(catArg) && resolvedMaster == null)
            return ValidationError($"No implement category found matching '{catArg}'.");

        var newName = args.ContainsKey("implementName") ? AiSecurityHelper.TryGetString(args, "implementName") : existing.Name;
        var ownArg = AiSecurityHelper.TryGetString(args, "ownershipType");
        var ownership = !string.IsNullOrWhiteSpace(ownArg) && Enum.TryParse<OwnerShipType>(ownArg, true, out var ow) ? ow : existing.OwnershipType;
        var stArg = AiSecurityHelper.TryGetString(args, "status");
        var status = !string.IsNullOrWhiteSpace(stArg) && Enum.TryParse<Status>(stArg, true, out var st) ? st : existing.Status;
        var desc = args.ContainsKey("description") ? AiSecurityHelper.TryGetString(args, "description") : existing.Description;

        if (ValidateLength(newName, 150, "Implement name") is { } nErr) return ValidationError(nErr);
        if (ValidateLength(desc, 500, "Notes") is { } dErr) return ValidationError(dErr);

        var payload = new
        {
            ImplementAssetId = existing.ImplementAssetId,
            ImplementMasterId = resolvedMaster?.ImplementationMasterId ?? existing.ImplementMasterId,
            Name = newName,
            OwnershipType = (int)ownership,
            Status = (int)status,
            Description = desc
        };

        var changes = new List<AiFieldDiffDto>();
        AddDiff(changes, "Implement Code", existing.ImplementCode, existing.ImplementCode);
        AddDiff(changes, "Implement Name", existing.Name, newName);
        AddDiff(changes, "Category", existing.ImplementationName, resolvedMaster?.ImplementationName ?? existing.ImplementationName);
        AddDiff(changes, "Ownership", existing.OwnershipType.ToString(), ownership.ToString());
        AddDiff(changes, "Status", existing.Status.ToString(), status.ToString());
        if (!string.IsNullOrWhiteSpace(existing.Description) || !string.IsNullOrWhiteSpace(desc))
            AddDiff(changes, "Notes", existing.Description, desc);

        return await PersistProposalAsync(
            permissions, convId, tool, "ImplementAsset", existing.ImplementAssetId, FormatImplementAssetDisplay(existing),
            $"Update implement '{existing.ImplementCode}' ({newName ?? existing.Name ?? "Implement"})",
            payload, changes, ct);
    }

    private async Task<AiWritePreviewOutcome> PrepareUpdateRateCardAsync(
        AiPermissionSnapshot permissions, long convId, AiToolDescriptor tool, Dictionary<string, object?> args, CancellationToken ct)
    {
        var rcIdArg = AiSecurityHelper.TryGetLong(args, "rateCardId");
        var targetQuery = AiSecurityHelper.TryGetString(args, "targetQuery")
                          ?? AiSecurityHelper.TryGetString(args, "rateCardName");

        var allRes = await _rateCardService.GetAllAsync(permissions.TenantId, new RateCardFilterDto { TenantId = permissions.TenantId, PageSize = 100 }, ct);
        var rateCards = allRes.Data?.Items ?? Array.Empty<RateCardDto>();

        RateCardDto? existing = null;
        if (rcIdArg is > 0)
        {
            existing = rateCards.FirstOrDefault(r => r.RateCardId == rcIdArg.Value);
            if (existing == null) return ValidationError($"Rate card #{rcIdArg.Value} was not found.");
        }
        else if (!string.IsNullOrWhiteSpace(targetQuery))
        {
            var needle = targetQuery.Trim();
            var matches = rateCards.Where(r =>
                r.RateCardName.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(r.VehicleNumber) && NormalizeCompact(r.VehicleNumber).Contains(NormalizeCompact(needle), StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(r.ImplementCode) && r.ImplementCode.Contains(needle, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(r.ImplementName) && r.ImplementName.Contains(needle, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(r.CustomerName) && r.CustomerName.Contains(needle, StringComparison.OrdinalIgnoreCase))).ToList();
            if (matches.Count == 0)
                return ValidationError($"No rate card found matching '{targetQuery}'.");
            if (matches.Count > 1)
            {
                return new AiWritePreviewOutcome(false, false, true, "Multiple rate cards matched. Select which rate card to edit:", null,
                    matches.Take(8).Select(r => new AiClarificationOptionDto
                    {
                        Label = r.RateCardName,
                        Value = $"Update rate card rateCardId {r.RateCardId} ({r.RateCardName})"
                    }).ToList());
            }
            existing = matches[0];
        }
        else
        {
            return new AiWritePreviewOutcome(false, false, true,
                "Which rate card should I edit? Share the **Rate Card Name**, **Vehicle No.**, or **Implement Code** and the fields to change.",
                null, new());
        }

        // Preserve existing targets unless the caller explicitly passed a replacement target
        var vehicleId = existing.VehicleId;
        var vehicleTypeId = existing.VehicleTypeId;
        var vehLabel = existing.VehicleNumber;
        var vtLabel = existing.VehicleTypeName;
        var implMasterId = existing.ImplementMasterId;
        var implAssetId = existing.ImplementAssetId;
        var implCatLabel = existing.ImplementationName;
        var implAssetLabel = existing.ImplementCode;

        var vehArg = args.ContainsKey("vehicleNumber") ? AiSecurityHelper.TryGetString(args, "vehicleNumber") : null;
        var vtArg = args.ContainsKey("vehicleTypeName") ? AiSecurityHelper.TryGetString(args, "vehicleTypeName") : null;
        if (args.ContainsKey("vehicleNumber") || args.ContainsKey("vehicleTypeName"))
        {
            if (!IsSkipToken(vehArg))
            {
                var (vId, vLbl, err) = await ResolveRateCardVehicleAsync(permissions.TenantId, null, vehArg, ct);
                if (err != null) return err;
                vehicleId = vId; vehLabel = vLbl; vehicleTypeId = null; vtLabel = null;
            }
            else if (!IsSkipToken(vtArg))
            {
                var (vtId, vtLbl, err) = await ResolveRateCardVehicleTypeAsync(permissions.TenantId, null, vtArg, ct);
                if (err != null) return err;
                vehicleTypeId = vtId; vtLabel = vtLbl; vehicleId = null; vehLabel = null;
            }
            else
            {
                vehicleId = null; vehLabel = null; vehicleTypeId = null; vtLabel = null;
            }
        }

        var catArg = args.ContainsKey("implementCategory") ? AiSecurityHelper.TryGetString(args, "implementCategory") : null;
        var impArg = args.ContainsKey("implementName") ? AiSecurityHelper.TryGetString(args, "implementName") : null;
        if (args.ContainsKey("implementCategory") || args.ContainsKey("implementName"))
        {
            if (!IsSkipToken(impArg))
            {
                var (iaId, iaLbl, fmId, fmLbl, err) = await ResolveRateCardImplementAssetOrMasterAsync(permissions.TenantId, null, impArg, ct);
                if (err != null) return err;
                implAssetId = iaId; implAssetLabel = iaLbl; implMasterId = fmId; implCatLabel = fmLbl;
            }
            else if (!IsSkipToken(catArg))
            {
                var (imId, imLbl, iaId, iaLbl, err) = await ResolveRateCardImplementCategoryWithAssetFallbackAsync(permissions.TenantId, null, catArg, ct);
                if (err != null) return err;
                implMasterId = imId; implCatLabel = imLbl; implAssetId = iaId; implAssetLabel = iaLbl;
            }
            else
            {
                implMasterId = null; implCatLabel = null; implAssetId = null; implAssetLabel = null;
            }
        }

        if (!vehicleId.HasValue && !vehicleTypeId.HasValue && !implMasterId.HasValue && !implAssetId.HasValue)
            return ValidationError("Select at least ONE target: Vehicle Type, Vehicle No., Implement Category, or Implement Asset.");

        long? customerId = existing.CustomerId;
        var customerLabel = string.IsNullOrWhiteSpace(existing.CustomerName) ? "General (All Customers)" : existing.CustomerName;
        if (args.ContainsKey("customerName"))
        {
            var custArg = AiSecurityHelper.TryGetString(args, "customerName");
            if (string.IsNullOrWhiteSpace(custArg) || IsGeneralCustomerToken(custArg))
            {
                customerId = null;
                customerLabel = "General (All Customers)";
            }
            else
            {
                var custRes = await _jobService.GetCustomersAsync(permissions.TenantId, new PaginationFilterDto { TenantId = permissions.TenantId, Search = custArg.Trim(), PageSize = 8 }, ct);
                var matches = custRes.Data?.Items ?? Array.Empty<CustomerDropdownDto>();
                if (matches.Count == 0) return ValidationError($"No customer found matching '{custArg}'.");
                customerId = matches[0].UserId;
                customerLabel = matches[0].Name;
            }
        }

        var firstItem = existing.Items.FirstOrDefault();
        var unitArg = AiSecurityHelper.TryGetString(args, "unitType");
        var unit = !string.IsNullOrWhiteSpace(unitArg) && Enum.TryParse<UnitsType>(unitArg, true, out var parsedUnit)
            ? parsedUnit
            : firstItem?.UnitType ?? UnitsType.Hours;
        var ratePerUnit = args.ContainsKey("ratePerUnit")
            ? (AiSecurityHelper.TryGetDecimal(args, "ratePerUnit") ?? firstItem?.UnitRate ?? 0m)
            : (firstItem?.UnitRate ?? 0m);
        if (ratePerUnit <= 0) return ValidationError("Rate per unit must be greater than 0.");

        var waiting = args.ContainsKey("waitingChargePerHour")
            ? AiSecurityHelper.TryGetDecimal(args, "waitingChargePerHour")
            : existing.WaitingChargePerHour;
        if (waiting is < 0) return ValidationError("Waiting charge per hour cannot be negative.");

        var isActive = ParseActiveFlag(AiSecurityHelper.TryGetString(args, "isActive")) ?? existing.IsActive;
        var desc = args.ContainsKey("description") ? AiSecurityHelper.TryGetString(args, "description") : existing.Description;
        var nameArg = AiSecurityHelper.TryGetString(args, "rateCardName");
        var rcName = !string.IsNullOrWhiteSpace(nameArg) ? nameArg.Trim() : existing.RateCardName;
        if (ValidateLength(rcName, 150, "Rate card name") is { } rnErr) return ValidationError(rnErr);
        if (ValidateLength(desc, 500, "Description") is { } dErr) return ValidationError(dErr);

        var payload = new
        {
            RateCardId = existing.RateCardId,
            RateCardName = rcName,
            VehicleTypeId = vehicleTypeId,
            VehicleId = vehicleId,
            ImplementMasterId = implMasterId,
            ImplementAssetId = implAssetId,
            CustomerId = customerId,
            WaitingChargePerHour = waiting,
            IsActive = isActive,
            Description = desc,
            UnitType = (int)unit,
            RatePerUnit = ratePerUnit
        };

        var changes = new List<AiFieldDiffDto>();
        AddDiff(changes, "Rate Card Name", existing.RateCardName, rcName);
        if (!string.IsNullOrWhiteSpace(vehLabel) || !string.IsNullOrWhiteSpace(existing.VehicleNumber))
            AddDiff(changes, "Vehicle", existing.VehicleNumber, vehLabel);
        if (!string.IsNullOrWhiteSpace(vtLabel) || !string.IsNullOrWhiteSpace(existing.VehicleTypeName))
            AddDiff(changes, "Vehicle Type", existing.VehicleTypeName, vtLabel);
        if (!string.IsNullOrWhiteSpace(implCatLabel) || !string.IsNullOrWhiteSpace(existing.ImplementationName))
            AddDiff(changes, "Implement Category", existing.ImplementationName, implCatLabel);
        if (!string.IsNullOrWhiteSpace(implAssetLabel) || !string.IsNullOrWhiteSpace(existing.ImplementCode))
            AddDiff(changes, "Implement Asset", existing.ImplementCode, implAssetLabel);
        AddDiff(changes, "Client / Scope", string.IsNullOrWhiteSpace(existing.CustomerName) ? "General (All Customers)" : existing.CustomerName, customerLabel);
        AddDiff(changes, "Unit Rate", firstItem != null ? $"₹{firstItem.UnitRate:N2} / {firstItem.UnitType}" : "-", $"₹{ratePerUnit:N2} / {unit}");
        if (existing.WaitingChargePerHour.HasValue || waiting.HasValue)
            AddDiff(changes, "Waiting Charge / Hr", existing.WaitingChargePerHour?.ToString("0.##"), waiting?.ToString("0.##"));
        AddDiff(changes, "Status", existing.IsActive ? "Active" : "Inactive", isActive ? "Active" : "Inactive");
        if (!string.IsNullOrWhiteSpace(existing.Description) || !string.IsNullOrWhiteSpace(desc))
            AddDiff(changes, "Notes", existing.Description, desc);

        return await PersistProposalAsync(
            permissions, convId, tool, "RateCard", existing.RateCardId, rcName,
            $"Update Rate Card '{rcName}' — ₹{ratePerUnit:N2}/{unit} ({customerLabel})",
            payload, changes, ct);
    }

    private async Task<AiWritePreviewOutcome> PrepareUpdateUserAsync(
        AiPermissionSnapshot permissions, long convId, AiToolDescriptor tool, Dictionary<string, object?> args, CancellationToken ct)
    {
        var userIdArg = AiSecurityHelper.TryGetLong(args, "userId");
        var targetQuery = AiSecurityHelper.TryGetString(args, "targetQuery") ?? AiSecurityHelper.TryGetString(args, "name");

        var users = (await _userService.GetAllAsync(permissions.TenantId, new UserFilterDto { TenantId = permissions.TenantId, PageSize = 100 }, ct))
            .Data?.Items ?? Array.Empty<UserDto>();

        UserDto? existing = null;
        if (userIdArg is > 0)
        {
            existing = users.FirstOrDefault(u => u.UserId == userIdArg.Value);
            if (existing == null) return ValidationError($"User #{userIdArg.Value} was not found.");
        }
        else if (!string.IsNullOrWhiteSpace(targetQuery))
        {
            var needle = targetQuery.Trim();
            var matches = users.Where(u =>
                u.Name.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
                u.PhoneNo.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(u.Email) && u.Email.Contains(needle, StringComparison.OrdinalIgnoreCase))).ToList();
            if (matches.Count == 0) return ValidationError($"No user/customer/driver found matching '{targetQuery}'.");
            if (matches.Count > 1)
            {
                return new AiWritePreviewOutcome(false, false, true, "Multiple users matched. Select which user to edit:", null,
                    matches.Take(8).Select(u => new AiClarificationOptionDto
                    {
                        Label = $"{u.Name} ({u.PhoneNo})",
                        Value = $"Update user userId {u.UserId} ({u.Name})"
                    }).ToList());
            }
            existing = matches[0];
        }
        else
        {
            return new AiWritePreviewOutcome(false, false, true,
                "Which customer, driver, loader, or staff member should I edit? Share their **Name / Phone** and the fields to change.",
                null, new());
        }

        var existingRole = existing.Roles.FirstOrDefault();
        var roleArg = AiSecurityHelper.TryGetString(args, "roleName");
        long? resolvedRoleId = existingRole?.RoleId;
        var resolvedRoleName = existingRole?.RoleName ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(roleArg))
        {
            var roles = (await _roleService.GetAllAsync(permissions.TenantId, new PaginationFilterDto { TenantId = permissions.TenantId, PageSize = 100 }, ct))
                .Data?.Items?.Where(r => r.IsActive).ToList() ?? new List<RoleDto>();
            var canonical = MapRoleAlias(roleArg);
            var matched = roles.FirstOrDefault(r => string.Equals(r.RoleName, canonical, StringComparison.OrdinalIgnoreCase))
                          ?? roles.FirstOrDefault(r => r.RoleName.Contains(canonical, StringComparison.OrdinalIgnoreCase) || r.RoleName.Contains(roleArg.Trim(), StringComparison.OrdinalIgnoreCase));
            if (matched == null) return ValidationError($"No assignable active role matched '{roleArg}'.");
            resolvedRoleId = matched.RoleId;
            resolvedRoleName = matched.RoleName;
        }

        var newName = !string.IsNullOrWhiteSpace(AiSecurityHelper.TryGetString(args, "name"))
            ? AiSecurityHelper.TryGetString(args, "name")!.Trim()
            : existing.Name;
        var phoneRaw = AiSecurityHelper.TryGetString(args, "phoneNo") ?? existing.PhoneNo;
        if (!TryNormalizeIndianMobile(phoneRaw, out var cleanPhone, out var phoneErr))
            return ValidationError(phoneErr!);
        var altPhoneRaw = args.ContainsKey("alternatePhoneNo") ? AiSecurityHelper.TryGetString(args, "alternatePhoneNo") : existing.AlternatePhoneNo;
        string? cleanAltPhone = null;
        if (!string.IsNullOrWhiteSpace(altPhoneRaw))
        {
            if (!TryNormalizeIndianMobile(altPhoneRaw, out cleanAltPhone, out var altErr))
                return ValidationError($"Alternate mobile: {altErr}");
        }
        var email = args.ContainsKey("email") ? AiSecurityHelper.TryGetString(args, "email") : existing.Email;
        if (string.IsNullOrWhiteSpace(email)) email = existing.Email ?? BuildGeneratedUserEmail(newName, cleanPhone, permissions.TenantId);
        if (!IsValidEmailFormat(email)) return ValidationError($"'{email}' is not a valid email address.");

        var address = args.ContainsKey("address") ? AiSecurityHelper.TryGetString(args, "address") : existing.Address;
        var isActive = ParseActiveFlag(AiSecurityHelper.TryGetString(args, "isActive")) ?? existing.IsActive;

        // Load existing driver profile if user has one
        var drivers = (await _driverService.GetAllAsync(permissions.TenantId, new DriverFilterDto { TenantId = permissions.TenantId, PageSize = 100 }, ct))
            .Data?.Items ?? Array.Empty<DriverOperatorDto>();
        var existingDriver = drivers.FirstOrDefault(d => d.UserId == existing.UserId);

        var licenseNo = args.ContainsKey("licenseNo") ? AiSecurityHelper.TryGetString(args, "licenseNo") : existingDriver?.LicenseNo;
        if (!TryNormalizeLicenseNo(licenseNo, out var cleanLicenseNo, out var licErr))
            return ValidationError(licErr!);
        var licenseExpiry = args.ContainsKey("licenseExpiryDate")
            ? AiSecurityHelper.TryGetDateOnly(args, "licenseExpiryDate")
            : existingDriver?.LicenseExpiryDate;
        var expYears = args.ContainsKey("experienceYears") ? (int?)AiSecurityHelper.TryGetLong(args, "experienceYears") : existingDriver?.ExperienceYears;
        if (expYears is < 0 or > 80) return ValidationError("Experience years must be between 0 and 80.");
        var specialization = args.ContainsKey("specialization") ? AiSecurityHelper.TryGetString(args, "specialization") : existingDriver?.Specialization;

        var payload = new
        {
            UserId = existing.UserId,
            Name = newName,
            RoleId = resolvedRoleId,
            RoleName = resolvedRoleName,
            PhoneNo = cleanPhone,
            AlternatePhoneNo = cleanAltPhone,
            Email = email.Trim().ToLowerInvariant(),
            Address = address?.Trim(),
            IsActive = isActive,
            DriverOperatorId = existingDriver?.DriverOperatorId,
            LicenseNo = cleanLicenseNo,
            LicenseExpiryDate = licenseExpiry?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ExperienceYears = expYears,
            Specialization = specialization?.Trim()
        };

        var changes = new List<AiFieldDiffDto>();
        AddDiff(changes, "Full Name", existing.Name, newName);
        AddDiff(changes, "Role", existingRole?.RoleName, resolvedRoleName);
        AddDiff(changes, "Mobile Number", existing.PhoneNo, cleanPhone);
        if (!string.IsNullOrWhiteSpace(existing.AlternatePhoneNo) || !string.IsNullOrWhiteSpace(cleanAltPhone))
            AddDiff(changes, "Alternate Phone", existing.AlternatePhoneNo, cleanAltPhone);
        AddDiff(changes, "Email", existing.Email, email.Trim().ToLowerInvariant());
        if (!string.IsNullOrWhiteSpace(existing.Address) || !string.IsNullOrWhiteSpace(address))
            AddDiff(changes, "Address", existing.Address, address?.Trim());
        AddDiff(changes, "Status", existing.IsActive ? "Active" : "Inactive", isActive ? "Active" : "Inactive");
        if (existingDriver != null || !string.IsNullOrWhiteSpace(cleanLicenseNo) || licenseExpiry.HasValue || expYears.HasValue || !string.IsNullOrWhiteSpace(specialization))
        {
            AddDiff(changes, "License No.", existingDriver?.LicenseNo, cleanLicenseNo);
            AddDiff(changes, "License Expiry", existingDriver?.LicenseExpiryDate?.ToString("yyyy-MM-dd"), licenseExpiry?.ToString("yyyy-MM-dd"));
            AddDiff(changes, "Experience Years", existingDriver?.ExperienceYears?.ToString(), expYears?.ToString());
            AddDiff(changes, "Specialization", existingDriver?.Specialization, specialization?.Trim());
        }

        return await PersistProposalAsync(
            permissions, convId, tool, "User", existing.UserId, $"{existing.Name} ({resolvedRoleName})",
            $"Update {resolvedRoleName} '{existing.Name}' ({cleanPhone})",
            payload, changes, ct);
    }
}
