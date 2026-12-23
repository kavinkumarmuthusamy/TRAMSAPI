using TRAMSAPI.Application.Interfaces;

namespace TRAMSAPI.Application.Services;

internal static class PermissionScopeHelper
{
    public static async Task<bool> IsFullAccessUserAsync(
        IAccessControlRepository repo,
        ICurrentUser currentUser,
        CancellationToken ct)
    {
        if (currentUser.IsSystemUser || currentUser.IsInRole("Developer"))
            return true;

        return currentUser.UserId.HasValue && await repo.UserHasSystemRoleAsync(currentUser.UserId.Value, ct);
    }

    public static async Task<(HashSet<(long MenuId, long ActionId)> Pairs, HashSet<long> GlobalActions)> ResolveCallerScopeAsync(
        IAccessControlRepository repo,
        long tenantId,
        long actorUserId,
        CancellationToken ct)
    {
        var perms = await repo.GetCallerActivePermissionsAsync(tenantId, actorUserId, ct);
        var pairs = perms
            .Where(p => p.MenuId.HasValue)
            .Select(p => (p.MenuId!.Value, p.ActionId))
            .ToHashSet();

        var globalActions = perms
            .Where(p => !p.MenuId.HasValue)
            .Select(p => p.ActionId)
            .ToHashSet();

        return (pairs, globalActions);
    }

    public static bool IsPermitted(
        long? menuId,
        long actionId,
        IReadOnlySet<(long MenuId, long ActionId)> pairs,
        IReadOnlySet<long> globalActions)
    {
        return menuId.HasValue
            ? pairs.Contains((menuId.Value, actionId)) || globalActions.Contains(actionId)
            : globalActions.Contains(actionId);
    }
}
