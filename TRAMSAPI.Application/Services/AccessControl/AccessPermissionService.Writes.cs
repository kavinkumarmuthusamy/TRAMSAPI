using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.AccessControl;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Application.Services;

public partial class AccessPermissionService
{
    public Task<ServiceResult<AccessPermissionDto>> CreateAsync(
        long tenantId,
        long actorUserId,
        CreateAccessPermissionRequest request,
        CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            if (!request.RoleId.HasValue && !request.UserId.HasValue)
                return ServiceResult<AccessPermissionDto>.BadRequest("Either RoleId or UserId must be specified.");

            var isFullAccess = await PermissionScopeHelper.IsFullAccessUserAsync(_repo, _currentUser, ct);
            var targetIsSystemRole = false;
            if (request.RoleId.HasValue)
            {
                var (role, roleError) = await ResolveAndAuthorizeTargetRoleAsync<AccessPermissionDto>(tenantId, request.RoleId.Value, isFullAccess, ct);
                if (roleError != null)
                    return roleError;
                targetIsSystemRole = role!.IsSystemRole;
            }

            if (await _repo.GetActionByIdAsync(request.ActionId, ct) == null)
                return ServiceResult<AccessPermissionDto>.NotFound($"Action {request.ActionId} not found.");

            if (request.MenuId.HasValue)
            {
                if (!await _repo.MenuActionExistsAsync(request.MenuId.Value, request.ActionId, ct))
                    return ServiceResult<AccessPermissionDto>.BadRequest("Selected action is not mapped to the specified menu.");

                if ((!isFullAccess || !targetIsSystemRole) && await _repo.IsMenuSystemAsync(request.MenuId.Value, ct))
                    return ServiceResult<AccessPermissionDto>.Forbidden("System-only menus cannot be assigned to tenant Owner or non-system roles.");
            }

            if (!isFullAccess)
            {
                var (pairs, globalActions) = await PermissionScopeHelper.ResolveCallerScopeAsync(_repo, tenantId, actorUserId, ct);
                if (!PermissionScopeHelper.IsPermitted(request.MenuId, request.ActionId, pairs, globalActions))
                    return ServiceResult<AccessPermissionDto>.Forbidden("You can only assign menu and action permissions that your account holds.");
            }

            if (await _repo.PermissionExistsAsync(tenantId, request.RoleId, request.UserId, request.MenuId, request.ActionId, ct))
                return ServiceResult<AccessPermissionDto>.Conflict("This permission mapping already exists.");

            var entity = new AccessPermissionMapping
            {
                TenantId = tenantId,
                RoleId = request.RoleId,
                UserId = request.UserId,
                MenuId = request.MenuId,
                ActionId = request.ActionId,
                IsActive = request.IsActive,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = actorUserId
            };

            var created = await _repo.AddPermissionAsync(entity, ct);
            await InvalidateAffectedMenuCacheAsync(tenantId, request.RoleId, request.UserId, ct);
            return ServiceResult<AccessPermissionDto>.Created(MapPerm(created), "Permission granted successfully.");
        }, "creating access permission");

    public Task<ServiceResult<bool>> SyncAsync(
        long tenantId,
        long actorUserId,
        SyncPermissionsRequest request,
        CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            if (!request.RoleId.HasValue && !request.UserId.HasValue)
                return ServiceResult<bool>.BadRequest("Either RoleId or UserId must be specified.");

            var isFullAccess = await PermissionScopeHelper.IsFullAccessUserAsync(_repo, _currentUser, ct);
            var targetIsSystemRole = false;
            if (request.RoleId.HasValue)
            {
                var (role, roleError) = await ResolveAndAuthorizeTargetRoleAsync<bool>(tenantId, request.RoleId.Value, isFullAccess, ct);
                if (roleError != null)
                    return roleError;
                targetIsSystemRole = role!.IsSystemRole;
            }

            IReadOnlySet<(long MenuId, long ActionId)>? callerPairs = null;
            IReadOnlySet<long>? callerGlobalActions = null;

            if (request.Permissions != null)
            {
                var activeMappings = await _repo.GetActiveMenuActionsAsync(ct);
                var activeMenuActionMap = activeMappings.ToDictionary(mam => (mam.MenuId, mam.ActionId), mam => mam.Menu!.IsSystemMenu);

                var distinctRequested = request.Permissions
                    .Where(x => x.MenuId > 0 && x.ActionId > 0)
                    .GroupBy(x => (x.MenuId, x.ActionId))
                    .Select(g => g.First())
                    .ToList();

                if (distinctRequested.Any(item => !activeMenuActionMap.ContainsKey((item.MenuId, item.ActionId))))
                {
                    return ServiceResult<bool>.BadRequest("One or more selected menu-action permissions are invalid or inactive.");
                }

                if ((!isFullAccess || !targetIsSystemRole) &&
                    distinctRequested.Any(item => activeMenuActionMap[(item.MenuId, item.ActionId)]))
                {
                    return ServiceResult<bool>.Forbidden("System-only menus cannot be assigned to tenant Owner or non-system roles.");
                }

                if (!isFullAccess)
                {
                    var (pairs, globalActions) = await PermissionScopeHelper.ResolveCallerScopeAsync(_repo, tenantId, actorUserId, ct);
                    callerPairs = pairs;
                    callerGlobalActions = globalActions;

                    if (distinctRequested.Any(item => !PermissionScopeHelper.IsPermitted(item.MenuId, item.ActionId, pairs, globalActions)))
                    {
                        return ServiceResult<bool>.Forbidden("You can only assign menu and action permissions that your own role holds.");
                    }
                }

                await _repo.SyncPermissionsAsync(
                    tenantId,
                    request.RoleId,
                    request.UserId,
                    distinctRequested,
                    request.ActionIds,
                    actorUserId,
                    callerPairs,
                    callerGlobalActions,
                    ct);
            }
            else
            {
                if (!isFullAccess)
                {
                    var (pairs, globalActions) = await PermissionScopeHelper.ResolveCallerScopeAsync(_repo, tenantId, actorUserId, ct);
                    callerPairs = pairs;
                    callerGlobalActions = globalActions;

                    if (request.ActionIds.Any(id => !globalActions.Contains(id)))
                    {
                        return ServiceResult<bool>.Forbidden("You can only assign permissions that your own role holds.");
                    }
                }

                await _repo.SyncPermissionsAsync(
                    tenantId,
                    request.RoleId,
                    request.UserId,
                    null,
                    request.ActionIds,
                    actorUserId,
                    callerPairs,
                    callerGlobalActions,
                    ct);
            }

            await InvalidateAffectedMenuCacheAsync(tenantId, request.RoleId, request.UserId, ct);
            return ServiceResult<bool>.Ok(true, "Permissions synchronized successfully.");
        }, "synchronizing access permissions");

    public Task<ServiceResult<bool>> ToggleStatusAsync(long tenantId, long id, bool isActive, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetPermissionByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<bool>.NotFound($"Permission mapping {id} not found.");

            var authError = await ValidateCallerCanModifyMappingAsync<bool>(tenantId, entity, ct);
            if (authError != null)
                return authError;

            entity.IsActive = isActive;
            await _repo.UpdatePermissionAsync(entity, ct);
            await InvalidateAffectedMenuCacheAsync(tenantId, entity.RoleId, entity.UserId, ct);
            return ServiceResult<bool>.Ok(true, "Permission status updated.");
        }, $"toggling permission {id}");

    public Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetPermissionByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<bool>.NotFound($"Permission mapping {id} not found.");

            var authError = await ValidateCallerCanModifyMappingAsync<bool>(tenantId, entity, ct);
            if (authError != null)
                return authError;

            entity.IsDelete = true;
            entity.IsActive = false;
            await _repo.UpdatePermissionAsync(entity, ct);
            await InvalidateAffectedMenuCacheAsync(tenantId, entity.RoleId, entity.UserId, ct);
            return ServiceResult<bool>.Ok(true, "Permission mapping deleted.");
        }, $"deleting permission {id}");

    private async Task<(Role? Role, ServiceResult<T>? Error)> ResolveAndAuthorizeTargetRoleAsync<T>(
        long tenantId,
        long roleId,
        bool isFullAccess,
        CancellationToken ct)
    {
        var targetRole = await _repo.GetRoleForPermissionTargetAsync(tenantId, roleId, ct);
        if (targetRole == null)
            return (null, ServiceResult<T>.NotFound($"Role {roleId} not found."));

        if (!isFullAccess &&
            (targetRole.IsSystemRole || string.Equals(targetRole.RoleName, "Developer", StringComparison.OrdinalIgnoreCase)))
        {
            return (null, ServiceResult<T>.Forbidden("You are not authorized to manage permissions for a system role."));
        }

        return (targetRole, null);
    }

    private async Task<ServiceResult<T>?> ValidateCallerCanModifyMappingAsync<T>(
        long tenantId,
        AccessPermissionMapping entity,
        CancellationToken ct)
    {
        var isFullAccess = await PermissionScopeHelper.IsFullAccessUserAsync(_repo, _currentUser, ct);
        if (isFullAccess)
            return null;

        if (entity.RoleId.HasValue)
        {
            var (_, roleError) = await ResolveAndAuthorizeTargetRoleAsync<T>(tenantId, entity.RoleId.Value, isFullAccess: false, ct);
            if (roleError != null)
                return roleError;
        }

        if (!_currentUser.UserId.HasValue)
            return ServiceResult<T>.Unauthorized("User context is missing.");

        var (pairs, globalActions) = await PermissionScopeHelper.ResolveCallerScopeAsync(_repo, tenantId, _currentUser.UserId.Value, ct);
        if (!PermissionScopeHelper.IsPermitted(entity.MenuId, entity.ActionId, pairs, globalActions))
            return ServiceResult<T>.Forbidden("You are not authorized to modify permissions outside your assigned access scope.");

        return null;
    }

    private async Task InvalidateAffectedMenuCacheAsync(long tenantId, long? roleId, long? userId, CancellationToken ct)
    {
        TramsCacheInvalidator.OnRoleChanged(_memoryCache, tenantId);
        var affectedUserIds = await _repo.GetAffectedUserIdsAsync(tenantId, roleId, userId, ct);
        foreach (var uid in affectedUserIds)
        {
            _memoryCache.Remove(CacheKeys.UserAllowedMenus(tenantId, uid));
        }
    }
}
