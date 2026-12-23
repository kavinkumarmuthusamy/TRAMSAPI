using System.ComponentModel.DataAnnotations;
using TRAMSAPI.Application.DTOs.Common;

namespace TRAMSAPI.Application.DTOs.Identity;

public class TenantDto
{
    public long TenantId { get; set; }
    public string BusinessName { get; set; } = string.Empty;
    public string TenantCode { get; set; } = string.Empty;
    public string? CompanyEmail { get; set; }
    public string? CompanyPhoneNo { get; set; }
    public string? LogoUrl { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public class CreateTenantRequest
{
    [Required, MaxLength(150)]
    public string BusinessName { get; set; } = string.Empty;

    [EmailAddress, MaxLength(150)]
    public string? CompanyEmail { get; set; }

    [MaxLength(20)]
    public string? CompanyPhoneNo { get; set; }

    [MaxLength(500)]
    public string? LogoUrl { get; set; }

    public bool IsActive { get; set; } = true;
}

public class UpdateTenantRequest
{
    [Required, MaxLength(150)]
    public string BusinessName { get; set; } = string.Empty;

    [EmailAddress, MaxLength(150)]
    public string? CompanyEmail { get; set; }

    [MaxLength(20)]
    public string? CompanyPhoneNo { get; set; }

    [MaxLength(500)]
    public string? LogoUrl { get; set; }

    public bool IsActive { get; set; } = true;
}

public class UserFilterDto : PaginationFilterDto
{
    public long? RoleId { get; set; }
    public string? RoleName { get; set; }
    public bool? IsActive { get; set; }
}

public class UserDto
{
    public long UserId { get; set; }
    public long TenantId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string PhoneNo { get; set; } = string.Empty;
    public string? AlternatePhoneNo { get; set; }
    public string? Address { get; set; }
    public string? ProfileImageUrl { get; set; }
    public bool IsSystemUser { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public List<RoleSummaryDto> Roles { get; set; } = new();
}

public class RoleSummaryDto
{
    public long RoleId { get; set; }
    public string RoleName { get; set; } = string.Empty;
}

public class CreateUserRequest
{
    public long TenantId { get; set; }

    [Required, MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [Required, EmailAddress, MaxLength(150)]
    public string Email { get; set; } = string.Empty;

    [Required, MaxLength(20)]
    public string PhoneNo { get; set; } = string.Empty;

    [MaxLength(20)]
    public string? AlternatePhoneNo { get; set; }

    [MaxLength(255)]
    public string? Address { get; set; }

    [MaxLength(500)]
    public string? ProfileImageUrl { get; set; }

    [Required, MinLength(8)]
    public string Password { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;
    public List<long>? RoleIds { get; set; }
}

public class UpdateUserRequest
{
    [Required, MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [Required, EmailAddress, MaxLength(150)]
    public string Email { get; set; } = string.Empty;

    [Required, MaxLength(20)]
    public string PhoneNo { get; set; } = string.Empty;

    [MaxLength(20)]
    public string? AlternatePhoneNo { get; set; }

    [MaxLength(255)]
    public string? Address { get; set; }

    [MaxLength(500)]
    public string? ProfileImageUrl { get; set; }

    [MinLength(8)]
    public string? NewPassword { get; set; }

    public bool IsActive { get; set; } = true;
    public List<long>? RoleIds { get; set; }
}

public class RoleDto
{
    public long RoleId { get; set; }
    public long TenantId { get; set; }
    public bool IsGlobal => TenantId == 0;
    public string RoleName { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsSystemRole { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class CreateRoleRequest
{
    public long? TenantId { get; set; }

    [Required, MaxLength(50)]
    public string RoleName { get; set; } = string.Empty;

    [MaxLength(255)]
    public string? Description { get; set; }

    public bool IsActive { get; set; } = true;
}

public class UpdateRoleRequest
{
    [Required, MaxLength(50)]
    public string RoleName { get; set; } = string.Empty;

    [MaxLength(255)]
    public string? Description { get; set; }

    public bool IsActive { get; set; } = true;
}

public class UserRoleMappingDto
{
    public long UserRoleId { get; set; }
    public long TenantId { get; set; }
    public long UserId { get; set; }
    public string? UserName { get; set; }
    public string? UserEmail { get; set; }
    public long RoleId { get; set; }
    public string? RoleName { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class CreateUserRoleMappingRequest
{
    public long TenantId { get; set; }

    [Range(1, long.MaxValue)]
    public long UserId { get; set; }

    [Range(1, long.MaxValue)]
    public long? RoleId { get; set; }

    public List<long>? RoleIds { get; set; }
}

public class UpdateUserRoleMappingRequest
{
    public long TenantId { get; set; }

    [Range(1, long.MaxValue)]
    public long? RoleId { get; set; }

    public List<long>? RoleIds { get; set; }

    public bool IsActive { get; set; } = true;
}

public class SyncUserRolesRequest
{
    public long TenantId { get; set; }

    [Range(1, long.MaxValue)]
    public long UserId { get; set; }

    public List<long> RoleIds { get; set; } = new();
}

public class DriverFilterDto : PaginationFilterDto
{
    public bool? IsActive { get; set; }
}

public class DriverOperatorDto
{
    public long DriverOperatorId { get; set; }
    public long TenantId { get; set; }
    public long UserId { get; set; }
    public string? DriverName { get; set; }
    public string? DriverEmail { get; set; }
    public string? DriverPhone { get; set; }
    public string? LicenseNo { get; set; }
    public DateOnly? LicenseExpiryDate { get; set; }
    public string? LicenseFrontUrl { get; set; }
    public string? LicenseBackUrl { get; set; }
    public int? ExperienceYears { get; set; }
    public string? Specialization { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class CreateDriverOperatorRequest
{
    public long TenantId { get; set; }

    [Range(1, long.MaxValue)]
    public long UserId { get; set; }

    [MaxLength(50)]
    public string? LicenseNo { get; set; }

    public DateOnly? LicenseExpiryDate { get; set; }

    [MaxLength(500)]
    public string? LicenseFrontUrl { get; set; }

    [MaxLength(500)]
    public string? LicenseBackUrl { get; set; }

    [Range(0, 80)]
    public int? ExperienceYears { get; set; }

    [MaxLength(100)]
    public string? Specialization { get; set; }

    public bool IsActive { get; set; } = true;
}

public class UpdateDriverOperatorRequest
{
    [MaxLength(50)]
    public string? LicenseNo { get; set; }

    public DateOnly? LicenseExpiryDate { get; set; }

    [MaxLength(500)]
    public string? LicenseFrontUrl { get; set; }

    [MaxLength(500)]
    public string? LicenseBackUrl { get; set; }

    [Range(0, 80)]
    public int? ExperienceYears { get; set; }

    [MaxLength(100)]
    public string? Specialization { get; set; }

    public bool IsActive { get; set; } = true;
}
