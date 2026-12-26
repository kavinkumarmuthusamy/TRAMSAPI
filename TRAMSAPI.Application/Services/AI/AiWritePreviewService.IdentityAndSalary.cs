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
        "1. **Full Name** (e.g., Murugan, Ravi, Mani)\n" +
        "2. **Role** *(Client/Customer, Driver, Loader/Unloader, Operator, Helper, Conductor, or Owner)*\n" +
        "3. **Mobile Number** (10-digit phone number)\n" +
        "4. **Email & Address** *(optional — email is auto-generated if omitted)*\n" +
        "5. **Driver License No / Expiry** *(optional — if adding a Driver)*";

    private const string SalaryConfigGuidancePrompt =
        "To set up a salary / wage rule in TRAMS, please provide:\n\n" +
        "1. **Staff Name or Role** *(e.g., Driver Ravi, Loader/Unloader Mani, or Role-wide)*\n" +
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

        var cleanPhone = Regex.Replace(phoneNo.Trim(), @"\s+", "");
        var digits = Regex.Replace(cleanPhone, @"\D", "");
        var resolvedEmail = !string.IsNullOrWhiteSpace(email)
            ? email.Trim().ToLowerInvariant()
            : BuildGeneratedUserEmail(name, digits, permissions.TenantId);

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
        var hasDriverDetails = !string.IsNullOrWhiteSpace(licenseNo) || licenseExpiry.HasValue || expYears.HasValue || !string.IsNullOrWhiteSpace(specialization);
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
            AlternatePhoneNo = altPhone,
            Address = address,
            HasCustomPassword = !string.IsNullOrWhiteSpace(passwordArg),
            CustomPassword = passwordArg,
            CreateDriverProfile = willCreateDriverProfile,
            LicenseNo = licenseNo,
            LicenseExpiryDate = licenseExpiry?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ExperienceYears = expYears,
            Specialization = specialization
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
            changes.Add(new() { Field = "Address", Before = "-", After = address });
        if (willCreateDriverProfile)
            changes.Add(new() { Field = "Driver Profile", Before = "-", After = string.IsNullOrWhiteSpace(licenseNo) ? "Linked in Drivers module" : $"License {licenseNo}" });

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
        var effectiveFrom = AiSecurityHelper.TryGetDateOnly(args, "effectiveFrom") ?? IstToday();
        var notes = AiSecurityHelper.TryGetString(args, "notes");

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

        if (!TryParseSalaryBasis(basisStr, out var salaryBasis) || !salaryAmount.HasValue || salaryAmount.Value <= 0 || (!userId.HasValue && !roleId.HasValue))
            return new AiWritePreviewOutcome(false, false, true, SalaryConfigGuidancePrompt, null, new());

        long? vehicleId = null;
        string? resolvedVehicleLabel = null;
        if (!string.IsNullOrWhiteSpace(vehicleNumberArg))
        {
            var (vId, vNum, vehIssue) = await ResolveRateCardVehicleAsync(permissions.TenantId, null, vehicleNumberArg, ct);
            if (vehIssue != null) return vehIssue;
            vehicleId = vId;
            resolvedVehicleLabel = vNum;
        }

        var finalRoleId = roleId ?? 4L;
        var staffLabel = string.IsNullOrWhiteSpace(resolvedCrewName)
            ? $"All {resolvedRoleName ?? "Crew"} (Role Rule)"
            : $"{resolvedCrewName} ({resolvedRoleName ?? "Staff"})";

        var payload = new
        {
            UserId = userId,
            RoleId = finalRoleId,
            VehicleId = vehicleId,
            SalaryBasis = (int)salaryBasis,
            SalaryAmount = salaryAmount.Value,
            DefaultBata = defaultBata,
            EffectiveFrom = effectiveFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Notes = notes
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
        if (!string.IsNullOrWhiteSpace(resolvedVehicleLabel))
            changes.Add(new() { Field = "Vehicle Scope", Before = "-", After = resolvedVehicleLabel });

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
