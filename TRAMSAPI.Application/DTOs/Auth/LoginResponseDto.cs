namespace TRAMSAPI.Application.DTOs.Auth;

public class LoginResponseDto
{
    public string Token { get; set; } = string.Empty;
    public string TokenType { get; set; } = "Bearer";
    public DateTime ExpiresAt { get; set; }
    public long UserId { get; set; }
    public long TenantId { get; set; }
    public string TenantName { get; set; } = string.Empty;
    public string TenantCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string PhoneNo { get; set; } = string.Empty;
    public string? ProfileImageUrl { get; set; }
    public bool IsSystemUser { get; set; }
    public bool IsActive { get; set; }
    public List<string> Roles { get; set; } = new();
    public List<AllowedMenuDto> AllowedMenus { get; set; } = new();
}

public class VerifyOtpResponseDto
{
    public bool Verified { get; set; }
    public string? ResetToken { get; set; }
}

public class AllowedMenuDto
{
    public long MenuId { get; set; }
    public string MenuKey { get; set; } = string.Empty;
    public string MenuName { get; set; } = string.Empty;
    public long? ParentMenuId { get; set; }
    public int DisplayOrder { get; set; }
    public List<string> Actions { get; set; } = new();
}

public class CurrentUserProfileDto
{
    public long UserId { get; set; }
    public long TenantId { get; set; }
    public string TenantName { get; set; } = string.Empty;
    public string TenantCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string PhoneNo { get; set; } = string.Empty;
    public string? AlternatePhoneNo { get; set; }
    public string? Address { get; set; }
    public string? ProfileImageUrl { get; set; }
    public bool IsSystemUser { get; set; }
    public bool IsActive { get; set; }
    public List<string> Roles { get; set; } = new();
    public List<AllowedMenuDto> AllowedMenus { get; set; } = new();
}
