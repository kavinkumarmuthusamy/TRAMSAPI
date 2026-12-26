using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Financials;
using TRAMSAPI.Application.DTOs.Identity;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public partial class AiWriteConfirmationService
{
    private async Task<ExecutionOutcome> ExecuteExtendedToolThroughServicesAsync(
        AiPermissionSnapshot perms,
        string toolName,
        Dictionary<string, object?> args,
        CancellationToken ct)
    {
        switch (toolName.ToLowerInvariant())
        {
            case "create_user":
            {
                var roleId = AiSecurityHelper.TryGetLong(args, "RoleId");
                var customPw = AiSecurityHelper.TryGetString(args, "CustomPassword");
                var password = !string.IsNullOrWhiteSpace(customPw) ? customPw : AiSecurityHelper.GenerateTemporaryPassword();

                var r = await _userService.CreateAsync(perms.TenantId, perms.UserId, new CreateUserRequest
                {
                    TenantId = perms.TenantId,
                    Name = AiSecurityHelper.TryGetString(args, "Name") ?? string.Empty,
                    Email = AiSecurityHelper.TryGetString(args, "Email") ?? string.Empty,
                    PhoneNo = AiSecurityHelper.TryGetString(args, "PhoneNo") ?? string.Empty,
                    AlternatePhoneNo = AiSecurityHelper.TryGetString(args, "AlternatePhoneNo"),
                    Address = AiSecurityHelper.TryGetString(args, "Address"),
                    Password = password,
                    IsActive = true,
                    RoleIds = roleId is > 0 ? new List<long> { roleId.Value } : null
                }, ct: ct);

                if (!r.Success || r.Data == null)
                    return new(false, r.ErrorType, r.Message, null, r.Data, r.Errors);

                var wantsDriverProfile = AiSecurityHelper.TryGetBool(args, "CreateDriverProfile") == true;
                if (wantsDriverProfile && perms.HasPermission("drivers", "Create"))
                {
                    var drvRes = await _driverService.CreateAsync(perms.TenantId, perms.UserId, new CreateDriverOperatorRequest
                    {
                        TenantId = perms.TenantId,
                        UserId = r.Data.UserId,
                        LicenseNo = AiSecurityHelper.TryGetString(args, "LicenseNo"),
                        LicenseExpiryDate = AiSecurityHelper.TryGetDateOnly(args, "LicenseExpiryDate"),
                        ExperienceYears = (int?)AiSecurityHelper.TryGetLong(args, "ExperienceYears"),
                        Specialization = AiSecurityHelper.TryGetString(args, "Specialization"),
                        IsActive = true
                    }, ct: ct);

                    if (!drvRes.Success)
                    {
                        return new(true, ServiceErrorType.None,
                            $"{r.Message} (Driver profile note: {drvRes.Message})",
                            r.Data.UserId, r.Data, r.Errors);
                    }
                }

                return new(true, r.ErrorType, r.Message, r.Data.UserId, r.Data, r.Errors);
            }

            case "create_salary_config":
            {
                var basisInt = (int)(AiSecurityHelper.TryGetLong(args, "SalaryBasis") ?? (long)SalaryBasisType.Daily_Wage);
                var r = await _salaryConfigService.CreateAsync(perms.TenantId, perms.UserId, new CreateSalaryConfigRequest
                {
                    TenantId = perms.TenantId,
                    UserId = AiSecurityHelper.TryGetLong(args, "UserId"),
                    RoleId = AiSecurityHelper.TryGetLong(args, "RoleId") ?? 4L,
                    VehicleTypeId = AiSecurityHelper.TryGetLong(args, "VehicleTypeId"),
                    VehicleId = AiSecurityHelper.TryGetLong(args, "VehicleId"),
                    ImplementAssetId = AiSecurityHelper.TryGetLong(args, "ImplementAssetId"),
                    SalaryBasis = Enum.IsDefined(typeof(SalaryBasisType), basisInt) ? (SalaryBasisType)basisInt : SalaryBasisType.Daily_Wage,
                    SalaryAmount = AiSecurityHelper.TryGetDecimal(args, "SalaryAmount") ?? 0m,
                    DefaultBata = AiSecurityHelper.TryGetDecimal(args, "DefaultBata") ?? 0m,
                    IsTemporaryOverride = AiSecurityHelper.TryGetBool(args, "IsTemporaryOverride") ?? false,
                    EffectiveFrom = AiSecurityHelper.TryGetDateOnly(args, "EffectiveFrom") ?? DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5.5)),
                    EffectiveTo = AiSecurityHelper.TryGetDateOnly(args, "EffectiveTo"),
                    Notes = AiSecurityHelper.TryGetString(args, "Notes"),
                    IsActive = true
                }, ct);
                return new(r.Success, r.ErrorType, r.Message, r.Data?.SalaryConfigId, r.Data, r.Errors);
            }

            default:
                return new(false, ServiceErrorType.Validation, $"Unsupported tool '{toolName}'.", null, null, null);
        }
    }
}
