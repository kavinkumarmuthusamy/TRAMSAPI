using System.Globalization;
using System.Text.RegularExpressions;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Financials;
using TRAMSAPI.Application.DTOs.Identity;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public partial class AiWritePreviewService
{
    private const string CreateUserGuidancePrompt =
        "To add a new user / member in TRAMS, please share:\n\n" +
        "1. **Full Name** (e.g., Alex Carter, Jordan Lee, Sam Patel)\n" +
        "2. **Role** *(Client/Customer, Driver, Loader/Unloader, Operator, Helper, Conductor, or Owner)*\n" +
        "3. **Mobile Number** (10-digit phone number)\n" +
        "4. **Email & Address** *(optional — email is auto-generated if omitted)*\n" +
        "5. **Driver License No / Expiry** *(optional — if adding a Driver)*";

    private const string SalaryConfigGuidancePrompt =
        "To set up a salary / wage rule in TRAMS, please provide:\n\n" +
        "1. **Staff Name or Role** *(e.g., Driver Alex, Loader Sam, or Role-wide)*\n" +
        "2. **Salary Basis** *(Daily_Wage, Monthly_Fixed, Per_Hour, Per_Trip, Per_Km, Per_Ton, Percentage_Of_Job_Amount, Fixed_Per_Job)*\n" +
        "3. **Amount / Rate** *(INR amount or percentage, e.g., 800)*\n" +
        "4. **Default Bata / Allowance** *(optional, in INR)*\n" +
        "5. **Vehicle / Effective Date** *(optional)*";

    private async Task<AiWritePreviewOutcome> PrepareCreateUserAsync(
        AiPermissionSnapshot permissions, long convId, AiToolDescriptor tool, Dictionary<string, object?> args, CancellationToken ct)
    {
        var name = AiSecurityHelper.TryGetString(args, "name");
        var roleNameArg = AiSecurityHelper.TryGetString(args, "roleName");
        var phoneNo = AiSecurityHelper.TryGetString(args, "phoneNo");
        var email = AiSecurityHelper.TryGetString(args, "email");
        var altPhone = AiSecurityHelper.TryGetString(args, "alternatePhoneNo");
        var address = AiSecurityHelper.TryGetString(args, "address");
        var passwordArg = AiSecurityHelper.TryGetString(args, "password");
        var licenseNo = AiSecurityHelper.TryGetString(args, "licenseNo");
        var licenseExpiry = AiSecurityHelper.TryGetDateOnly(args, "licenseExpiryDate");
        var expYears = AiSecurityHelper.TryGetLong(args, "experienceYears");
        var specialization = AiSecurityHelper.TryGetString(args, "specialization");

        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(phoneNo) || string.IsNullOrWhiteSpace(roleNameArg))
            return new AiWritePreviewOutcome(false, false, true, CreateUserGuidancePrompt, null, new());

        var uLenErr = ValidateLength(name, 150, "Full name")
                      ?? ValidateLength(email, 150, "Email")
                      ?? ValidateLength(address, 255, "Address")
                      ?? ValidateLength(specialization, 100, "Specialization");
        if (uLenErr != null)
            return ValidationError(uLenErr);

        if (!TryNormalizeIndianMobile(phoneNo, out var cleanPhone, out var phoneErr))
            return ValidationError(phoneErr!);

        string? cleanAltPhone = null;
        if (!string.IsNullOrWhiteSpace(altPhone))
        {
            if (!TryNormalizeIndianMobile(altPhone, out cleanAltPhone, out var altErr))
                return ValidationError($"Alternate mobile: {altErr}");
        }

        if (!string.IsNullOrWhiteSpace(email) && !IsValidEmailFormat(email))
            return ValidationError($"'{email.Trim()}' is not a valid email address.");

        if (!TryNormalizeLicenseNo(licenseNo, out var cleanLicenseNo, out var licErr))
            return ValidationError(licErr!);

        if (expYears is < 0 or > 80)
            return ValidationError("Experience years must be between 0 and 80.");

        if (!string.IsNullOrWhiteSpace(passwordArg) && passwordArg.Length < 8)
            return new AiWritePreviewOutcome(false, false, false, "Password must be at least 8 characters (or omit password to auto-generate a secure temporary password).", null, new());

        var rolesRes = await _roleService.GetAllAsync(permissions.TenantId, new PaginationFilterDto { TenantId = permissions.TenantId, PageSize = 100 }, ct);
        var availableRoles = (rolesRes.Data?.Items ?? Array.Empty<RoleDto>()).Where(r => r.IsActive).ToList();
        var canonicalRole = MapRoleAlias(roleNameArg);

        var roleMatches = availableRoles
            .Where(r => r.RoleName.Contains(canonicalRole, StringComparison.OrdinalIgnoreCase)
                        || r.RoleName.Contains(roleNameArg.Trim(), StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (roleMatches.Count == 0)
            return new AiWritePreviewOutcome(false, false, false, $"No assignable active role matched '{roleNameArg}'.", null, new());

        RoleDto selectedRole;
        if (roleMatches.Count > 1)
        {
            var exact = roleMatches.FirstOrDefault(r =>
                string.Equals(r.RoleName, canonicalRole, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(r.RoleName, roleNameArg.Trim(), StringComparison.OrdinalIgnoreCase));
            if (exact == null)
            {
                return new AiWritePreviewOutcome(false, false, true, "Multiple roles matched. Select the exact role:", null,
                    roleMatches.Take(8).Select(r => new AiClarificationOptionDto
                    {
                        Label = r.RoleName,
                        Value = $"Add {r.RoleName} {name} phone {phoneNo}"
                    }).ToList());
            }
            selectedRole = exact;
        }
        else
        {
            selectedRole = roleMatches[0];
        }

        var resolvedEmail = !string.IsNullOrWhiteSpace(email)
            ? email.Trim().ToLowerInvariant()
            : BuildGeneratedUserEmail(name, cleanPhone, permissions.TenantId);

        var existingUsers = await _userService.GetAllAsync(permissions.TenantId, new UserFilterDto
        {
            TenantId = permissions.TenantId,
            Search = resolvedEmail,
            PageSize = 5
        }, ct);
        if (existingUsers.Data?.Items.Any(u => string.Equals(u.Email, resolvedEmail, StringComparison.OrdinalIgnoreCase)) == true)
            return new AiWritePreviewOutcome(false, false, false, $"A user with email '{resolvedEmail}' already exists.", null, new());

        var isDriverRole = selectedRole.RoleName.Contains("driver", StringComparison.OrdinalIgnoreCase)
                           || selectedRole.RoleName.Contains("operator", StringComparison.OrdinalIgnoreCase);
        var hasDriverDetails = !string.IsNullOrWhiteSpace(cleanLicenseNo) || licenseExpiry.HasValue || expYears.HasValue || !string.IsNullOrWhiteSpace(specialization);
        if (hasDriverDetails && !permissions.HasPermission("drivers", "Create"))
            return new AiWritePreviewOutcome(false, true, false, "Permission denied: adding driver license details requires 'Create' access on 'drivers'.", null, new());

        var willCreateDriverProfile = (isDriverRole || hasDriverDetails) && permissions.HasPermission("drivers", "Create");

        var payload = new
        {
            Name = name.Trim(),
            RoleId = selectedRole.RoleId,
            RoleName = selectedRole.RoleName,
            PhoneNo = cleanPhone,
            Email = resolvedEmail,
            AlternatePhoneNo = cleanAltPhone,
            Address = address?.Trim(),
            HasCustomPassword = !string.IsNullOrWhiteSpace(passwordArg),
            CustomPassword = passwordArg,
            CreateDriverProfile = willCreateDriverProfile,
            LicenseNo = cleanLicenseNo,
            LicenseExpiryDate = licenseExpiry?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ExperienceYears = expYears,
            Specialization = specialization?.Trim()
        };

        var changes = new List<AiFieldDiffDto>
        {
            new() { Field = "Full Name", Before = "-", After = name.Trim() },
            new() { Field = "Assigned Role", Before = "-", After = selectedRole.RoleName },
            new() { Field = "Mobile Number", Before = "-", After = cleanPhone },
            new() { Field = "Login Email", Before = "-", After = resolvedEmail },
            new() { Field = "Password", Before = "-", After = string.IsNullOrWhiteSpace(passwordArg) ? "Auto-generated secure temp password" : "Set from request (hidden)" }
        };
        if (!string.IsNullOrWhiteSpace(address))
            changes.Add(new() { Field = "Address", Before = "-", After = address.Trim() });
        if (willCreateDriverProfile)
            changes.Add(new() { Field = "Driver Profile", Before = "-", After = string.IsNullOrWhiteSpace(cleanLicenseNo) ? "Linked in Drivers module" : $"License {cleanLicenseNo}" });

        return await PersistProposalAsync(
            permissions, convId, tool, "User", null, $"{name.Trim()} ({selectedRole.RoleName})",
            $"Create {selectedRole.RoleName} user '{name.Trim()}' ({cleanPhone})", payload, changes, ct);
    }

    private async Task<AiWritePreviewOutcome> PrepareCreateSalaryConfigAsync(
        AiPermissionSnapshot permissions, long convId, AiToolDescriptor tool, Dictionary<string, object?> args, CancellationToken ct)
    {
        var crewNameArg = AiSecurityHelper.TryGetString(args, "crewName");
        var userIdArg = AiSecurityHelper.TryGetLong(args, "userId");
        var roleNameArg = AiSecurityHelper.TryGetString(args, "roleName");
        var basisStr = AiSecurityHelper.TryGetString(args, "salaryBasis");
        var salaryAmount = AiSecurityHelper.TryGetDecimal(args, "salaryAmount");
        var defaultBata = AiSecurityHelper.TryGetDecimal(args, "defaultBata") ?? 0m;
        var vehicleNumberArg = AiSecurityHelper.TryGetString(args, "vehicleNumber");
        var vehicleTypeNameArg = AiSecurityHelper.TryGetString(args, "vehicleTypeName");
        var implNameArg = AiSecurityHelper.TryGetString(args, "implementName");
        var isTempOverride = AiSecurityHelper.TryGetBool(args, "isTemporaryOverride") ?? false;
        var effectiveFrom = AiSecurityHelper.TryGetDateOnly(args, "effectiveFrom") ?? IstToday();
        var effectiveTo = AiSecurityHelper.TryGetDateOnly(args, "effectiveTo");
        var notes = AiSecurityHelper.TryGetString(args, "notes");

        if (defaultBata < 0)
            return ValidationError("Default bata / allowance cannot be negative.");
        if (ValidateLength(notes, 255, "Notes") is { } nLenErr)
            return ValidationError(nLenErr);
        if (effectiveTo.HasValue && effectiveTo.Value < effectiveFrom)
            return ValidationError("Effective To date cannot be earlier than Effective From date.");

        long? userId = userIdArg is > 0 ? userIdArg.Value : null;
        string? resolvedCrewName = crewNameArg;
        long? roleId = null;
        string? resolvedRoleName = null;

        if (!userId.HasValue && !string.IsNullOrWhiteSpace(crewNameArg))
        {
            var crewRes = await _jobService.GetCrewCandidatesAsync(permissions.TenantId, crewNameArg, ct);
            var matches = crewRes.Data ?? Array.Empty<DTOs.Operations.CrewCandidateDropdownDto>();
            if (matches.Count == 0)
                return new AiWritePreviewOutcome(false, false, false, $"No active staff/driver/loader found matching '{crewNameArg}'.", null, new());
            if (matches.Count > 1)
            {
                return new AiWritePreviewOutcome(false, false, true, "Multiple crew members matched. Select the exact member:", null,
                    matches.Take(8).Select(c => new AiClarificationOptionDto
                    {
                        Label = $"{c.Name} ({string.Join(", ", c.Roles)})",
                        Value = $"Set salary rule for userId {c.UserId} ({c.Name})"
                    }).ToList());
            }
            userId = matches[0].UserId;
            resolvedCrewName = matches[0].Name;
            roleId = matches[0].SuggestedRoleId;
            resolvedRoleName = matches[0].SuggestedRoleName;
        }

        if ((!roleId.HasValue || roleId.Value <= 0) && !string.IsNullOrWhiteSpace(roleNameArg))
        {
            var rolesRes = await _roleService.GetAllAsync(permissions.TenantId, new PaginationFilterDto { TenantId = permissions.TenantId, PageSize = 100 }, ct);
            var alias = MapRoleAlias(roleNameArg);
            var matchedRole = (rolesRes.Data?.Items ?? Array.Empty<RoleDto>())
                .FirstOrDefault(r => r.IsActive && (r.RoleName.Contains(alias, StringComparison.OrdinalIgnoreCase) || r.RoleName.Contains(roleNameArg, StringComparison.OrdinalIgnoreCase)));
            if (matchedRole != null)
            {
                roleId = matchedRole.RoleId;
                resolvedRoleName = matchedRole.RoleName;
            }
        }

        if (!TryParseSalaryBasis(basisStr, out var salaryBasis) || !salaryAmount.HasValue || salaryAmount.Value < 0.01m || (!userId.HasValue && !roleId.HasValue))
            return new AiWritePreviewOutcome(false, false, true, SalaryConfigGuidancePrompt, null, new());

        if (salaryBasis == SalaryBasisType.Percentage_Of_Job_Amount && salaryAmount.Value > 100m)
            return ValidationError("Percentage rate cannot exceed 100%.");

        if (isTempOverride && (!userId.HasValue || !effectiveTo.HasValue))
            return ValidationError("Temporary salary overrides require both a specific Staff User and an Effective To end date.");

        long? vehicleTypeId = null;
        string? resolvedVehicleTypeLabel = null;
        if (!string.IsNullOrWhiteSpace(vehicleTypeNameArg))
        {
            var (vtId, vtLabel, vtIssue) = await ResolveRateCardVehicleTypeAsync(permissions.TenantId, null, vehicleTypeNameArg, ct);
            if (vtIssue != null) return vtIssue;
            vehicleTypeId = vtId;
            resolvedVehicleTypeLabel = vtLabel;
        }

        long? vehicleId = null;
        string? resolvedVehicleLabel = null;
        if (!string.IsNullOrWhiteSpace(vehicleNumberArg))
        {
            var (vId, vNum, vehIssue) = await ResolveRateCardVehicleAsync(permissions.TenantId, null, vehicleNumberArg, ct);
            if (vehIssue != null) return vehIssue;
            vehicleId = vId;
            resolvedVehicleLabel = vNum;
        }

        long? implementAssetId = null;
        string? resolvedImplLabel = null;
        if (!string.IsNullOrWhiteSpace(implNameArg))
        {
            var (impId, impLabel, impIssue) = await ResolveImplementAssetAsync(permissions.TenantId, null, implNameArg, "Salary rule scope", ct);
            if (impIssue != null) return impIssue;
            implementAssetId = impId;
            resolvedImplLabel = impLabel;
        }

        var finalRoleId = roleId ?? 4L;
        var staffLabel = string.IsNullOrWhiteSpace(resolvedCrewName)
            ? $"All {resolvedRoleName ?? "Crew"} (Role Rule)"
            : $"{resolvedCrewName} ({resolvedRoleName ?? "Staff"})";

        var payload = new
        {
            UserId = userId,
            RoleId = finalRoleId,
            VehicleTypeId = vehicleTypeId,
            VehicleId = vehicleId,
            ImplementAssetId = implementAssetId,
            SalaryBasis = (int)salaryBasis,
            SalaryAmount = salaryAmount.Value,
            DefaultBata = defaultBata,
            IsTemporaryOverride = isTempOverride,
            EffectiveFrom = effectiveFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            EffectiveTo = effectiveTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Notes = notes?.Trim()
        };

        var rateDisplay = salaryBasis == SalaryBasisType.Percentage_Of_Job_Amount
            ? $"{salaryAmount.Value:0.##}% of Job Amount"
            : $"₹{salaryAmount.Value:N2} ({salaryBasis.ToString().Replace('_', ' ')})";

        var changes = new List<AiFieldDiffDto>
        {
            new() { Field = "Crew / Role", Before = "-", After = staffLabel },
            new() { Field = "Salary Basis", Before = "-", After = salaryBasis.ToString().Replace('_', ' ') },
            new() { Field = "Salary Rate", Before = "-", After = rateDisplay },
            new() { Field = "Default Bata", Before = "-", After = $"₹{defaultBata:N2}" },
            new() { Field = "Effective From", Before = "-", After = effectiveFrom.ToString("yyyy-MM-dd") }
        };
        if (effectiveTo.HasValue)
            changes.Add(new() { Field = "Effective To", Before = "-", After = effectiveTo.Value.ToString("yyyy-MM-dd") });
        if (isTempOverride)
            changes.Add(new() { Field = "Rule Type", Before = "-", After = "Temporary Override" });
        if (!string.IsNullOrWhiteSpace(resolvedVehicleTypeLabel))
            changes.Add(new() { Field = "Vehicle Type Scope", Before = "-", After = resolvedVehicleTypeLabel });
        if (!string.IsNullOrWhiteSpace(resolvedVehicleLabel))
            changes.Add(new() { Field = "Vehicle Scope", Before = "-", After = resolvedVehicleLabel });
        if (!string.IsNullOrWhiteSpace(resolvedImplLabel))
            changes.Add(new() { Field = "Implement Scope", Before = "-", After = resolvedImplLabel });

        return await PersistProposalAsync(
            permissions, convId, tool, "SalaryConfig", null, staffLabel,
            $"Set {salaryBasis.ToString().Replace('_', ' ')} salary rule ({rateDisplay}) for {staffLabel}", payload, changes, ct);
    }

    private static string MapRoleAlias(string raw)
    {
        var norm = raw.Trim().ToLowerInvariant();
        if (norm.Contains("load") || norm.Contains("unload")) return "Loader";
        if (norm.Contains("client") || norm.Contains("customer")) return "Client";
        if (norm.Contains("driver")) return "Driver";
        if (norm.Contains("operator")) return "Operator";
        if (norm.Contains("helper")) return "Helper";
        if (norm.Contains("conductor")) return "Conductor";
        if (norm.Contains("owner")) return "Owner";
        return raw.Trim();
    }

    private static string BuildGeneratedUserEmail(string name, string digits, long tenantId)
    {
        var slug = Regex.Replace(name.ToLowerInvariant(), @"[^a-z0-9]+", "").Trim();
        if (string.IsNullOrWhiteSpace(slug)) slug = "user";
        if (slug.Length > 18) slug = slug[..18];
        var suffix = digits.Length >= 4 ? digits[^4..] : (digits.Length > 0 ? digits : "0001");
        return $"{slug}.{suffix}@t{tenantId}.trams.local";
    }

    private static bool TryParseSalaryBasis(string? raw, out SalaryBasisType basis)
    {
        basis = SalaryBasisType.Daily_Wage;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        if (Enum.TryParse(raw.Trim(), true, out basis) && Enum.IsDefined(basis))
            return true;

        var norm = raw.Trim().ToLowerInvariant().Replace("-", "_").Replace(" ", "_");
        basis = norm switch
        {
            "monthly" or "monthly_fixed" or "month" => SalaryBasisType.Monthly_Fixed,
            "daily" or "daily_wage" or "day" or "per_day" => SalaryBasisType.Daily_Wage,
            "hour" or "hourly" or "per_hour" => SalaryBasisType.Per_Hour,
            "km" or "per_km" => SalaryBasisType.Per_Km,
            "trip" or "per_trip" => SalaryBasisType.Per_Trip,
            "ton" or "per_ton" => SalaryBasisType.Per_Ton,
            "bag" or "per_bag" => SalaryBasisType.Per_Bag,
            "acre" or "per_acre" => SalaryBasisType.Per_Acre,
            "percent" or "percentage" or "percentage_of_job_amount" => SalaryBasisType.Percentage_Of_Job_Amount,
            "fixed" or "fixed_per_job" or "per_job" => SalaryBasisType.Fixed_Per_Job,
            _ => default
        };
        return Enum.IsDefined(basis);
    }
}
