namespace TRAMSAPI.Application.Common.Caching;

/// <summary>
/// Centralized cache key builders used with IMemoryCache across Application and Web layers.
/// </summary>
public static class CacheKeys
{
    public static string TenantRegistrationOtp(string email) =>
        $"tenant-reg:otp:{email.Trim().ToLowerInvariant()}";

    public static string ActiveUserStatus(long userId) =>
        $"auth:active-user:{userId}";

    public static string UserHasSystemRole(long userId) =>
        $"auth:sys-role:{userId}";

    public static string UserAllowedMenus(long tenantId, long userId, long menuCatalogVersion = 0) =>
        $"auth:menus:{tenantId}:{userId}:v{menuCatalogVersion}";

    public static string TableListAll() =>
        "system:table-list:all";

    public static string MenuCatalogVersion() =>
        "v:menu-catalog";

    public static string MenusAll(long version) =>
        $"system:menus:all:v{version}";

    public static string ActiveMenuActions(long version) =>
        $"system:menu-actions:active:v{version}";

    public static string TenantLookupVersion(long tenantId, string scope) =>
        $"v:lookup:t{tenantId}:{scope}";

    public static string TenantLookupData(string scope, long tenantId, long globalVersion, long tenantVersion, string suffix = "all") =>
        $"lookup:{scope}:t{tenantId}:gv{globalVersion}:tv{tenantVersion}:{suffix}";
}

/// <summary>
/// Shared cached account/tenant status record written on login and read by request validation middleware.
/// </summary>
public sealed record CachedAccountStatus(long TenantId, bool IsUserActive, bool IsTenantActive);
