using TRAMSAPI.Application.DTOs;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Identity;
using TRAMSAPI.Application.DTOs.Implements;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public partial class AiWriteConfirmationService
{
    private async Task<ExecutionOutcome> ExecuteEntityUpdateToolAsync(
        AiPermissionSnapshot perms,
        string toolName,
        Dictionary<string, object?> args,
        CancellationToken ct)
    {
        switch (toolName.ToLowerInvariant())
        {
            case "update_vehicle":
            {
                var vid = AiSecurityHelper.TryGetLong(args, "VehicleId") ?? 0;
                var existingRes = await _vehicleService.GetByIdAsync(vid, perms.TenantId);
                if (!existingRes.Success || existingRes.Data == null)
                    return new(false, existingRes.ErrorType, existingRes.Message, vid, null, existingRes.Errors);

                var v = existingRes.Data;
                var owInt = (int)(AiSecurityHelper.TryGetLong(args, "OwnershipType") ?? (long)v.OwnershipType);
                var stInt = (int)(AiSecurityHelper.TryGetLong(args, "VehicleStatus") ?? (long)v.VehicleStatus);
                var r = await _vehicleService.UpdateAsync(vid, perms.TenantId, new UpdateVehicleDto
                {
                    VehicleTypeId = AiSecurityHelper.TryGetLong(args, "VehicleTypeId") ?? v.VehicleTypeId,
                    VehicleBrandId = AiSecurityHelper.TryGetLong(args, "VehicleBrandId") ?? v.VehicleBrandId,
                    FuelTypeId = AiSecurityHelper.TryGetLong(args, "FuelTypeId") ?? v.FuelTypeId,
                    VehicleNumber = AiSecurityHelper.TryGetString(args, "VehicleNumber") ?? v.VehicleNumber,
                    ModelName = args.ContainsKey("ModelName") ? AiSecurityHelper.TryGetString(args, "ModelName") : v.ModelName,
                    ManufacturingYear = args.ContainsKey("ManufacturingYear") ? (int?)AiSecurityHelper.TryGetLong(args, "ManufacturingYear") : v.ManufacturingYear,
                    PurchaseDate = v.PurchaseDate,
                    PurchasePrice = v.PurchasePrice,
                    CurrentKilometers = args.ContainsKey("CurrentKilometers") ? AiSecurityHelper.TryGetDecimal(args, "CurrentKilometers") : v.CurrentKilometers,
                    TopSpeed = args.ContainsKey("TopSpeed") ? AiSecurityHelper.TryGetDecimal(args, "TopSpeed") : v.TopSpeed,
                    IsImplement = AiSecurityHelper.TryGetBool(args, "IsImplement") ?? v.IsImplement,
                    OwnershipType = Enum.IsDefined(typeof(OwnerShipType), owInt) ? (OwnerShipType)owInt : v.OwnershipType,
                    VehicleStatus = Enum.IsDefined(typeof(Status), stInt) ? (Status)stInt : v.VehicleStatus,
                    ImageUrl = v.ImageUrl,
                    RcBookUrl = v.RcBookUrl,
                    InsuranceUrl = v.InsuranceUrl,
                    FitnessCertUrl = v.FitnessCertUrl,
                    PermitUrl = v.PermitUrl,
                    Description = args.ContainsKey("Description") ? AiSecurityHelper.TryGetString(args, "Description") : v.Description,
                    UpdatedBy = perms.UserId
                });
                return new(r.Success, r.ErrorType, r.Message, vid, r.Data, r.Errors);
            }

            case "update_implement":
            {
                var id = AiSecurityHelper.TryGetLong(args, "ImplementAssetId") ?? 0;
                var existingRes = await _implementAssetService.GetByIdAsync(perms.TenantId, id, ct);
                if (!existingRes.Success || existingRes.Data == null)
                    return new(false, existingRes.ErrorType, existingRes.Message, id, null, existingRes.Errors);

                var imp = existingRes.Data;
                var owInt = (int)(AiSecurityHelper.TryGetLong(args, "OwnershipType") ?? (long)imp.OwnershipType);
                var stInt = (int)(AiSecurityHelper.TryGetLong(args, "Status") ?? (long)imp.Status);
                var r = await _implementAssetService.UpdateAsync(perms.TenantId, id, new UpdateImplementAssetRequest
                {
                    ImplementMasterId = args.ContainsKey("ImplementMasterId") ? AiSecurityHelper.TryGetLong(args, "ImplementMasterId") : imp.ImplementMasterId,
                    Name = args.ContainsKey("Name") ? AiSecurityHelper.TryGetString(args, "Name") : imp.Name,
                    OwnershipType = Enum.IsDefined(typeof(OwnerShipType), owInt) ? (OwnerShipType)owInt : imp.OwnershipType,
                    Status = Enum.IsDefined(typeof(Status), stInt) ? (Status)stInt : imp.Status,
                    ImageUrl = imp.ImageUrl,
                    Description = args.ContainsKey("Description") ? AiSecurityHelper.TryGetString(args, "Description") : imp.Description
                }, ct: ct);
                return new(r.Success, r.ErrorType, r.Message, id, r.Data, r.Errors);
            }

            case "update_rate_card":
            {
                var id = AiSecurityHelper.TryGetLong(args, "RateCardId") ?? 0;
                var existingRes = await _rateCardService.GetByIdAsync(perms.TenantId, id, ct);
                if (!existingRes.Success || existingRes.Data == null)
                    return new(false, existingRes.ErrorType, existingRes.Message, id, null, existingRes.Errors);

                var rc = existingRes.Data;
                var unitInt = (int)(AiSecurityHelper.TryGetLong(args, "UnitType") ?? (long)(rc.Items.FirstOrDefault()?.UnitType ?? UnitsType.Hours));
                var newUnit = Enum.IsDefined(typeof(UnitsType), unitInt) ? (UnitsType)unitInt : UnitsType.Hours;
                var newRate = AiSecurityHelper.TryGetDecimal(args, "RatePerUnit") ?? rc.Items.FirstOrDefault()?.UnitRate ?? 0m;

                var items = rc.Items.Count > 0
                    ? rc.Items.Select((it, idx) => new UpsertRateCardItemRequest
                    {
                        RateCardItemId = it.RateCardItemId,
                        ChargeType = it.ChargeType,
                        UnitType = idx == 0 ? newUnit : it.UnitType,
                        UnitRate = idx == 0 ? newRate : it.UnitRate,
                        MinUnits = it.MinUnits,
                        IsMandatory = it.IsMandatory
                    }).ToList()
                    : new List<UpsertRateCardItemRequest>
                    {
                        new()
                        {
                            ChargeType = ChargeType.Base_Vehicle_Charge,
                            UnitType = newUnit,
                            UnitRate = newRate,
                            MinUnits = 0m,
                            IsMandatory = true
                        }
                    };

                var r = await _rateCardService.UpdateAsync(perms.TenantId, id, perms.UserId, new UpdateRateCardRequest
                {
                    RateCardName = AiSecurityHelper.TryGetString(args, "RateCardName") ?? rc.RateCardName,
                    VehicleTypeId = AiSecurityHelper.TryGetLong(args, "VehicleTypeId"),
                    VehicleId = AiSecurityHelper.TryGetLong(args, "VehicleId"),
                    ImplementMasterId = AiSecurityHelper.TryGetLong(args, "ImplementMasterId"),
                    ImplementAssetId = AiSecurityHelper.TryGetLong(args, "ImplementAssetId"),
                    CustomerId = AiSecurityHelper.TryGetLong(args, "CustomerId"),
                    WaitingChargePerHour = args.ContainsKey("WaitingChargePerHour") ? AiSecurityHelper.TryGetDecimal(args, "WaitingChargePerHour") : rc.WaitingChargePerHour,
                    IsActive = AiSecurityHelper.TryGetBool(args, "IsActive") ?? rc.IsActive,
                    Description = args.ContainsKey("Description") ? AiSecurityHelper.TryGetString(args, "Description") : rc.Description,
                    Items = items
                }, ct);
                return new(r.Success, r.ErrorType, r.Message, id, r.Data, r.Errors);
            }

            case "update_user":
            {
                var id = AiSecurityHelper.TryGetLong(args, "UserId") ?? 0;
                var existingRes = await _userService.GetByIdAsync(perms.TenantId, id, ct);
                if (!existingRes.Success || existingRes.Data == null)
                    return new(false, existingRes.ErrorType, existingRes.Message, id, null, existingRes.Errors);

                var u = existingRes.Data;
                var roleId = AiSecurityHelper.TryGetLong(args, "RoleId");
                var roleIds = roleId is > 0
                    ? new List<long> { roleId.Value }
                    : u.Roles.Select(x => x.RoleId).ToList();

                var r = await _userService.UpdateAsync(perms.TenantId, id, perms.UserId, new UpdateUserRequest
                {
                    Name = AiSecurityHelper.TryGetString(args, "Name") ?? u.Name,
                    Email = AiSecurityHelper.TryGetString(args, "Email") ?? u.Email ?? string.Empty,
                    PhoneNo = AiSecurityHelper.TryGetString(args, "PhoneNo") ?? u.PhoneNo,
                    AlternatePhoneNo = args.ContainsKey("AlternatePhoneNo") ? AiSecurityHelper.TryGetString(args, "AlternatePhoneNo") : u.AlternatePhoneNo,
                    Address = args.ContainsKey("Address") ? AiSecurityHelper.TryGetString(args, "Address") : u.Address,
                    ProfileImageUrl = u.ProfileImageUrl,
                    IsActive = AiSecurityHelper.TryGetBool(args, "IsActive") ?? u.IsActive,
                    RoleIds = roleIds.Count > 0 ? roleIds : null
                }, ct: ct);

                if (!r.Success)
                    return new(false, r.ErrorType, r.Message, id, r.Data, r.Errors);

                var driverOpId = AiSecurityHelper.TryGetLong(args, "DriverOperatorId");
                var hasDriverUpdate = driverOpId is > 0 ||
                                      !string.IsNullOrWhiteSpace(AiSecurityHelper.TryGetString(args, "LicenseNo")) ||
                                      AiSecurityHelper.TryGetDateOnly(args, "LicenseExpiryDate").HasValue ||
                                      AiSecurityHelper.TryGetLong(args, "ExperienceYears").HasValue ||
                                      !string.IsNullOrWhiteSpace(AiSecurityHelper.TryGetString(args, "Specialization"));
                if (hasDriverUpdate && perms.HasPermission("drivers", driverOpId is > 0 ? "Edit" : "Create"))
                {
                    var lic = AiSecurityHelper.TryGetString(args, "LicenseNo");
                    var exp = AiSecurityHelper.TryGetDateOnly(args, "LicenseExpiryDate");
                    var yrs = (int?)AiSecurityHelper.TryGetLong(args, "ExperienceYears");
                    var spec = AiSecurityHelper.TryGetString(args, "Specialization");
                    if (driverOpId is > 0)
                    {
                        await _driverService.UpdateAsync(perms.TenantId, driverOpId.Value, new UpdateDriverOperatorRequest
                        {
                            LicenseNo = lic,
                            LicenseExpiryDate = exp,
                            ExperienceYears = yrs,
                            Specialization = spec,
                            IsActive = AiSecurityHelper.TryGetBool(args, "IsActive") ?? u.IsActive
                        }, ct: ct);
                    }
                    else
                    {
                        await _driverService.CreateAsync(perms.TenantId, perms.UserId, new CreateDriverOperatorRequest
                        {
                            TenantId = perms.TenantId,
                            UserId = id,
                            LicenseNo = lic,
                            LicenseExpiryDate = exp,
                            ExperienceYears = yrs,
                            Specialization = spec,
                            IsActive = true
                        }, ct: ct);
                    }
                }

                return new(true, ServiceErrorType.None, r.Message, id, r.Data, r.Errors);
            }

            default:
                return new(false, ServiceErrorType.Validation, $"Unsupported tool '{toolName}'.", null, null, null);
        }
    }
}
