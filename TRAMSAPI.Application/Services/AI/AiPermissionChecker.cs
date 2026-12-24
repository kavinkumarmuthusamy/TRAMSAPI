using TRAMSAPI.Application.Interfaces;

namespace TRAMSAPI.Application.Services;

public class AiPermissionChecker : IAiPermissionChecker
{
    private readonly IAiRepository _aiRepo;
    private readonly IAuthRepository _authRepo;

    public AiPermissionChecker(IAiRepository aiRepo, IAuthRepository authRepo)
    {
        _aiRepo = aiRepo;
        _authRepo = authRepo;
    }

    public async Task<AiPermissionSnapshot?> GetLivePermissionsAsync(
        long tenantId,
        long userId,
        bool isSystemUser,
        IReadOnlyList<string> jwtRoles,
        CancellationToken ct = default)
    {
        var identity = await _aiRepo.GetActiveUserIdentityAsync(tenantId, userId, ct);
        if (identity == null)
        {
            return null;
        }

        var roleIds = identity.Value.Roles.Select(r => r.RoleId).ToList();
        var roleNames = identity.Value.Roles.Select(r => r.RoleName).ToList();
        var companyName = await _aiRepo.GetCompanyNameAsync(tenantId, ct);

        var isDeveloper = identity.Value.IsSystemUser ||
                          roleNames.Any(r => string.Equals(r, "Developer", StringComparison.OrdinalIgnoreCase));

        var allowedMenus = await _authRepo.GetAllowedMenusAsync(
            userId,
            tenantId,
            roleIds,
            roleNames,
            identity.Value.IsSystemUser,
            ct);

        var menuMap = new Dictionary<string, IReadOnlySet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var menu in allowedMenus)
        {
            if (menu.Actions.Count == 0) continue;
            var key = menu.MenuKey.Trim().ToLowerInvariant();
            menuMap[key] = new HashSet<string>(menu.Actions, StringComparer.OrdinalIgnoreCase);
        }

        var isDriverOnly = !isDeveloper &&
                           roleNames.Count > 0 &&
                           roleNames.All(r => string.Equals(r, "Driver", StringComparison.OrdinalIgnoreCase));

        return new AiPermissionSnapshot(
            TenantId: tenantId,
            UserId: userId,
            CompanyName: companyName,
            UserName: identity.Value.UserName,
            IsFullAccess: isDeveloper,
            IsDriverOnly: isDriverOnly,
            Roles: roleNames,
            MenuActions: menuMap);
    }
}
