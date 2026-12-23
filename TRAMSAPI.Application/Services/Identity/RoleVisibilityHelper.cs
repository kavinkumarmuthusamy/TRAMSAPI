using Microsoft.Extensions.Caching.Memory;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Application.Services;

internal static class RoleVisibilityHelper
{
    public static async Task<(bool IncludeSystemRoles, bool IncludeDeveloperRole)> ResolveAsync(
        IIdentityRepository repo,
        ICurrentUser currentUser,
        IMemoryCache memoryCache,
        CancellationToken ct)
    {
        var includeDeveloperRole = currentUser.IsSystemUser || currentUser.IsInRole("Developer");
        if (includeDeveloperRole)
            return (true, true);

        if (!currentUser.UserId.HasValue)
            return (false, false);

        var userId = currentUser.UserId.Value;
        var cacheKey = CacheKeys.UserHasSystemRole(userId);
        if (memoryCache.TryGetValue(cacheKey, out bool hasSystemRole))
            return (hasSystemRole, false);

        hasSystemRole = await repo.UserHasSystemRoleAsync(userId, ct);
        memoryCache.Set(cacheKey, hasSystemRole, TimeSpan.FromSeconds(60));
        return (hasSystemRole, false);
    }

    public static bool CanAccessRole(Role role, bool includeSystemRoles, bool includeDeveloperRole)
    {
        if (role.IsSystemRole && !includeSystemRoles)
            return false;
        if (string.Equals(role.RoleName, "Developer", StringComparison.OrdinalIgnoreCase) && !includeDeveloperRole)
            return false;
        return true;
    }

    public static List<long> CollectRoleIds(long? singleRoleId, IReadOnlyList<long>? roleIds)
    {
        var combined = new List<long>();
        if (roleIds != null)
            combined.AddRange(roleIds.Where(id => id > 0));
        if (singleRoleId is > 0)
            combined.Add(singleRoleId.Value);
        return combined.Distinct().ToList();
    }

    public static async Task<(IReadOnlyList<long> ValidRoleIds, ServiceResult<T>? Error)> ValidateRequestedRolesAsync<T>(
        IIdentityRepository repo,
        long tenantId,
        IReadOnlyList<long> requestedRoleIds,
        bool includeSystemRoles,
        bool includeDeveloperRole,
        bool requireAtLeastOne,
        CancellationToken ct)
    {
        var ids = requestedRoleIds.Where(id => id > 0).Distinct().ToList();
        if (ids.Count == 0)
        {
            return requireAtLeastOne
                ? (ids, ServiceResult<T>.BadRequest("Select at least one role."))
                : (ids, null);
        }

        var roles = await repo.GetRolesByIdsAsync(tenantId, ids, ct);
        if (roles.Count != ids.Count)
            return (ids, ServiceResult<T>.NotFound("One or more selected roles were not found."));

        var inactiveRole = roles.FirstOrDefault(r => !r.IsActive);
        if (inactiveRole != null)
            return (ids, ServiceResult<T>.BadRequest($"Role '{inactiveRole.RoleName}' is inactive and cannot be assigned."));

        var restrictedRole = roles.FirstOrDefault(r => !CanAccessRole(r, includeSystemRoles, includeDeveloperRole));
        if (restrictedRole != null)
            return (ids, ServiceResult<T>.Forbidden($"You are not authorized to assign restricted role '{restrictedRole.RoleName}'."));

        return (ids, null);
    }
}
