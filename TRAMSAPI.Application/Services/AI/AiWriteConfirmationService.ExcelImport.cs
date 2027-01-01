using TRAMSAPI.Application.DTOs;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Expenses;
using TRAMSAPI.Application.DTOs.Identity;
using TRAMSAPI.Application.DTOs.Implements;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Application.DTOs.VehicleMaintenanceRecords;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public partial class AiWriteConfirmationService
{
    private async Task<ExecutionOutcome> ExecuteBulkImportExcelAsync(
        AiPermissionSnapshot perms,
        Dictionary<string, object?> args,
        CancellationToken ct)
    {
        var module = (AiSecurityHelper.TryGetString(args, "Module") ?? string.Empty).Trim().ToLowerInvariant();
        if (!args.TryGetValue("Items", out var rawItemsObj) || rawItemsObj == null)
            return new(false, ServiceErrorType.Validation, "No Excel rows found in this confirmation card.", null, null, null);

        var rows = ExtractJsonObjectList(rawItemsObj);
        if (rows.Count == 0)
            return new(false, ServiceErrorType.Validation, "No Excel rows to import.", null, null, null);

        var createdCount = 0;
        var failedCount = 0;
        long? firstId = null;
        var errors = new List<string>();

        var catCache = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var typeCache = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var brandCache = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var fuelCache = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var masterCache = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            try
            {
                ExecutionOutcome res = module switch
                {
                    "expenses" => await ExecuteExcelExpenseRowAsync(perms, row),
                    "vehicles" => await ExecuteExcelVehicleRowAsync(perms, row, catCache, typeCache, brandCache, fuelCache),
                    "implements" => await ExecuteSingleImplementCardAsync(perms, row, masterCache, ct),
                    "clients" or "drivers" => await ExecuteExcelUserRowAsync(perms, row, isDriver: module == "drivers", ct),
                    "rate_cards" => await ExecuteExcelRateCardRowAsync(perms, row, ct),
                    "maintenance" => await ExecuteExcelMaintenanceRowAsync(perms, row, ct),
                    _ => new(false, ServiceErrorType.Validation, $"Unsupported Excel module '{module}'.", null, null, null)
                };

                if (res.IsSuccess)
                {
                    if (module == "implements" && res.Data is IEnumerable<ImplementAssetDto> many)
                        createdCount += many.Count();
                    else
                        createdCount++;
                    firstId ??= res.EntityId;
                }
                else
                {
                    failedCount++;
                    if (errors.Count < 5)
                        errors.Add($"Row {i + 1}: {res.Message ?? "Failed"}");
                }
            }
            catch (Exception ex)
            {
                failedCount++;
                if (errors.Count < 5)
                    errors.Add($"Row {i + 1}: {ex.Message}");
            }
        }

        if (createdCount == 0)
        {
            return new(false, ServiceErrorType.Validation,
                $"No rows could be saved ({failedCount} failed). {string.Join(" | ", errors)}",
                null, null, errors);
        }

        var msg = $"Imported {createdCount} record(s) into {module}"
                  + (failedCount > 0 ? $" ({failedCount} skipped/failed: {string.Join("; ", errors)})" : " successfully.");
        return new(true, ServiceErrorType.None, msg, firstId, new { CreatedCount = createdCount, FailedCount = failedCount, Errors = errors }, errors.Count > 0 ? errors : null);
    }

    private async Task<ExecutionOutcome> ExecuteExcelExpenseRowAsync(AiPermissionSnapshot perms, Dictionary<string, object?> args)
    {
        var r = await _expenseService.CreateAsync(new CreateExpenseRequestDto
        {
            ExpenseCategoryId = AiSecurityHelper.TryGetLong(args, "ExpenseCategoryId") ?? 0,
            IsForVehicle = AiSecurityHelper.TryGetBool(args, "IsForVehicle") ?? false,
            VehicleId = AiSecurityHelper.TryGetLong(args, "VehicleId"),
            ImplementAssetId = AiSecurityHelper.TryGetLong(args, "ImplementAssetId"),
            ExpenseDate = AiSecurityHelper.TryGetDateOnly(args, "ExpenseDate") ?? DateOnly.FromDateTime(DateTime.UtcNow),
            Title = AiSecurityHelper.TryGetString(args, "Title") ?? "Expense",
            Amount = AiSecurityHelper.TryGetDecimal(args, "Amount") ?? 0,
            PaymentMode = AiSecurityHelper.TryGetString(args, "PaymentMode") ?? "Cash",
            VendorName = AiSecurityHelper.TryGetString(args, "VendorName"),
            BillNumber = AiSecurityHelper.TryGetString(args, "BillNumber"),
            Description = AiSecurityHelper.TryGetString(args, "Description")
        });
        return new(r.Success, r.ErrorType, r.Message, r.Data?.ExpenseId, r.Data, r.Errors);
    }

    private async Task<ExecutionOutcome> ExecuteExcelVehicleRowAsync(
        AiPermissionSnapshot perms,
        Dictionary<string, object?> args,
        Dictionary<string, long> catCache,
        Dictionary<string, long> typeCache,
        Dictionary<string, long> brandCache,
        Dictionary<string, long> fuelCache)
    {
        var catId = AiSecurityHelper.TryGetLong(args, "VehicleCategoryId");
        var catName = AiSecurityHelper.TryGetString(args, "CategoryName") ?? "Tractor";
        if ((!catId.HasValue || catId.Value <= 0) && AiSecurityHelper.TryGetBool(args, "AutoCreateCategory") == true)
        {
            if (catCache.TryGetValue(catName, out var cachedCat)) catId = cachedCat;
            else
            {
                if (!perms.HasPermission("vehicle_categories", "Create"))
                    return new(false, ServiceErrorType.Forbidden, "Missing 'vehicle_categories:Create'.", null, null, null);
                var cRes = await _vehicleCategoryService.CreateAsync(new CreateVehicleCategoryDto { TenantId = perms.TenantId, CategoryName = catName, CreatedBy = perms.UserId });
                if (!cRes.Success || cRes.Data == null) return new(false, cRes.ErrorType, cRes.Message, null, null, cRes.Errors);
                catId = catCache[catName] = cRes.Data.VehicleCategoryId;
            }
        }

        var typeId = AiSecurityHelper.TryGetLong(args, "VehicleTypeId");
        var typeName = AiSecurityHelper.TryGetString(args, "TypeName") ?? "Tractor";
        if ((!typeId.HasValue || typeId.Value <= 0) && AiSecurityHelper.TryGetBool(args, "AutoCreateType") == true)
        {
            if (typeCache.TryGetValue(typeName, out var cachedType)) typeId = cachedType;
            else
            {
                if (!perms.HasPermission("vehicle_types", "Create"))
                    return new(false, ServiceErrorType.Forbidden, "Missing 'vehicle_types:Create'.", null, null, null);
                var tRes = await _vehicleTypeService.CreateAsync(new CreateVehicleTypeDto { TenantId = perms.TenantId, VehicleCategoryId = catId ?? 0, TypeName = typeName, CreatedBy = perms.UserId });
                if (!tRes.Success || tRes.Data == null) return new(false, tRes.ErrorType, tRes.Message, null, null, tRes.Errors);
                typeId = typeCache[typeName] = tRes.Data.VehicleTypeId;
            }
        }

        var brandId = AiSecurityHelper.TryGetLong(args, "VehicleBrandId");
        var brandName = AiSecurityHelper.TryGetString(args, "BrandName") ?? "Other";
        if ((!brandId.HasValue || brandId.Value <= 0) && AiSecurityHelper.TryGetBool(args, "AutoCreateBrand") == true)
        {
            if (brandCache.TryGetValue(brandName, out var cachedBrand)) brandId = cachedBrand;
            else
            {
                if (!perms.HasPermission("vehicle_brands", "Create"))
                    return new(false, ServiceErrorType.Forbidden, "Missing 'vehicle_brands:Create'.", null, null, null);
                var bRes = await _vehicleBrandService.CreateAsync(new CreateVehicleBrandDto { TenantId = perms.TenantId, BrandName = brandName, CreatedBy = perms.UserId });
                if (!bRes.Success || bRes.Data == null) return new(false, bRes.ErrorType, bRes.Message, null, null, bRes.Errors);
                brandId = brandCache[brandName] = bRes.Data.VehicleBrandId;
            }
        }

        var fuelId = AiSecurityHelper.TryGetLong(args, "FuelTypeId");
        var fuelName = AiSecurityHelper.TryGetString(args, "FuelName") ?? "Diesel";
        if ((!fuelId.HasValue || fuelId.Value <= 0) && AiSecurityHelper.TryGetBool(args, "AutoCreateFuel") == true)
        {
            if (fuelCache.TryGetValue(fuelName, out var cachedFuel)) fuelId = cachedFuel;
            else
            {
                if (!perms.HasPermission("fuel_types", "Create"))
                    return new(false, ServiceErrorType.Forbidden, "Missing 'fuel_types:Create'.", null, null, null);
                var fRes = await _fuelTypeService.CreateAsync(new CreateFuelTypeDto { TenantId = perms.TenantId, FuelName = fuelName, CreatedBy = perms.UserId });
                if (!fRes.Success || fRes.Data == null) return new(false, fRes.ErrorType, fRes.Message, null, null, fRes.Errors);
                fuelId = fuelCache[fuelName] = fRes.Data.FuelTypeId;
            }
        }

        var owInt = (int)(AiSecurityHelper.TryGetLong(args, "OwnershipType") ?? (long)OwnerShipType.Own);
        var stInt = (int)(AiSecurityHelper.TryGetLong(args, "VehicleStatus") ?? (long)Status.Active);
        var r = await _vehicleService.CreateAsync(new CreateVehicleDto
        {
            TenantId = perms.TenantId,
            VehicleTypeId = typeId ?? 0,
            VehicleBrandId = brandId ?? 0,
            FuelTypeId = fuelId ?? 0,
            VehicleNumber = AiSecurityHelper.TryGetString(args, "VehicleNumber") ?? string.Empty,
            ModelName = AiSecurityHelper.TryGetString(args, "ModelName"),
            ManufacturingYear = (int?)AiSecurityHelper.TryGetLong(args, "ManufacturingYear"),
            CurrentKilometers = AiSecurityHelper.TryGetDecimal(args, "CurrentKilometers"),
            TopSpeed = AiSecurityHelper.TryGetDecimal(args, "TopSpeed"),
            IsImplement = AiSecurityHelper.TryGetBool(args, "IsImplement") ?? false,
            OwnershipType = Enum.IsDefined(typeof(OwnerShipType), owInt) ? (OwnerShipType)owInt : OwnerShipType.Own,
            VehicleStatus = Enum.IsDefined(typeof(Status), stInt) ? (Status)stInt : Status.Active,
            Description = AiSecurityHelper.TryGetString(args, "Description"),
            CreatedBy = perms.UserId
        }, null);
        return new(r.Success, r.ErrorType, r.Message, r.Data?.VehicleId, r.Data, r.Errors);
    }

    private async Task<ExecutionOutcome> ExecuteExcelUserRowAsync(
        AiPermissionSnapshot perms, Dictionary<string, object?> args, bool isDriver, CancellationToken ct)
    {
        var roleId = AiSecurityHelper.TryGetLong(args, "RoleId");
        var r = await _userService.CreateAsync(perms.TenantId, perms.UserId, new CreateUserRequest
        {
            TenantId = perms.TenantId,
            Name = AiSecurityHelper.TryGetString(args, "Name") ?? string.Empty,
            Email = AiSecurityHelper.TryGetString(args, "Email") ?? string.Empty,
            PhoneNo = AiSecurityHelper.TryGetString(args, "PhoneNo") ?? string.Empty,
            AlternatePhoneNo = AiSecurityHelper.TryGetString(args, "AlternatePhoneNo"),
            Address = AiSecurityHelper.TryGetString(args, "Address"),
            Password = AiSecurityHelper.GenerateTemporaryPassword(),
            IsActive = true,
            RoleIds = roleId is > 0 ? [roleId.Value] : null
        }, ct: ct);

        if (!r.Success || r.Data == null)
            return new(false, r.ErrorType, r.Message, null, r.Data, r.Errors);

        if (isDriver && perms.HasPermission("drivers", "Create"))
        {
            await _driverService.CreateAsync(perms.TenantId, perms.UserId, new CreateDriverOperatorRequest
            {
                TenantId = perms.TenantId,
                UserId = r.Data.UserId,
                LicenseNo = AiSecurityHelper.TryGetString(args, "LicenseNo"),
                LicenseExpiryDate = AiSecurityHelper.TryGetDateOnly(args, "LicenseExpiryDate"),
                ExperienceYears = (int?)AiSecurityHelper.TryGetLong(args, "ExperienceYears"),
                Specialization = AiSecurityHelper.TryGetString(args, "Specialization"),
                IsActive = true
            }, ct: ct);
        }
        return new(true, ServiceErrorType.None, r.Message, r.Data.UserId, r.Data, null);
    }

    private async Task<ExecutionOutcome> ExecuteExcelRateCardRowAsync(
        AiPermissionSnapshot perms, Dictionary<string, object?> args, CancellationToken ct)
    {
        var unitInt = (int)(AiSecurityHelper.TryGetLong(args, "UnitType") ?? (long)UnitsType.Hours);
        var r = await _rateCardService.CreateAsync(perms.TenantId, perms.UserId, new CreateRateCardRequest
        {
            TenantId = perms.TenantId,
            RateCardName = AiSecurityHelper.TryGetString(args, "RateCardName") ?? "Rate Card",
            VehicleTypeId = AiSecurityHelper.TryGetLong(args, "VehicleTypeId"),
            VehicleId = AiSecurityHelper.TryGetLong(args, "VehicleId"),
            ImplementMasterId = AiSecurityHelper.TryGetLong(args, "ImplementMasterId"),
            ImplementAssetId = AiSecurityHelper.TryGetLong(args, "ImplementAssetId"),
            CustomerId = AiSecurityHelper.TryGetLong(args, "CustomerId"),
            WaitingChargePerHour = AiSecurityHelper.TryGetDecimal(args, "WaitingChargePerHour"),
            IsActive = true,
            Description = AiSecurityHelper.TryGetString(args, "Description"),
            Items =
            [
                new UpsertRateCardItemRequest
                {
                    ChargeType = ChargeType.Base_Vehicle_Charge,
                    UnitType = Enum.IsDefined(typeof(UnitsType), unitInt) ? (UnitsType)unitInt : UnitsType.Hours,
                    UnitRate = AiSecurityHelper.TryGetDecimal(args, "RatePerUnit") ?? 0m,
                    MinUnits = AiSecurityHelper.TryGetDecimal(args, "MinUnits") ?? 0m,
                    IsMandatory = true
                }
            ]
        }, ct);
        return new(r.Success, r.ErrorType, r.Message, r.Data?.RateCardId, r.Data, r.Errors);
    }

    private async Task<ExecutionOutcome> ExecuteExcelMaintenanceRowAsync(
        AiPermissionSnapshot perms, Dictionary<string, object?> args, CancellationToken ct)
    {
        var r = await _maintenanceService.CreateAsync(new CreateVehicleMaintenanceRecordRequest
        {
            TenantId = perms.TenantId,
            VehicleId = AiSecurityHelper.TryGetLong(args, "VehicleId"),
            ImplementAssetId = AiSecurityHelper.TryGetLong(args, "ImplementAssetId"),
            MaintenanceTypeId = AiSecurityHelper.TryGetLong(args, "MaintenanceTypeId") ?? 0,
            ServiceDate = AiSecurityHelper.TryGetDateOnly(args, "ServiceDate") ?? DateOnly.FromDateTime(DateTime.UtcNow),
            ServiceReading = AiSecurityHelper.TryGetDecimal(args, "ServiceReading"),
            NextServiceReading = AiSecurityHelper.TryGetDecimal(args, "NextServiceReading"),
            ServicePerformedBy = AiSecurityHelper.TryGetString(args, "ServicePerformedBy"),
            ServiceProviderName = AiSecurityHelper.TryGetString(args, "ServiceProviderName"),
            Description = AiSecurityHelper.TryGetString(args, "Description"),
            CreatedBy = perms.UserId
        }, cancellationToken: ct);
        return new(r.Success, r.ErrorType, r.Message, r.Data?.VehicleMaintenanceRecordId, r.Data, r.Errors);
    }
}
