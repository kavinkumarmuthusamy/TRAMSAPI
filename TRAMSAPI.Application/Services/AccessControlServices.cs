using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.AccessControl;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Application.Services;

public class ActionService : BaseService, IActionService
{
    private readonly IAccessControlRepository _repo;
    private readonly IMemoryCache _memoryCache;

    public ActionService(IAccessControlRepository repo, IMemoryCache memoryCache, ILogger<ActionService> logger) : base(logger)
    {
        _repo = repo;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<PagedResultDto<ActionMasterDto>>> GetAllAsync(PaginationFilterDto filter, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var suffix = $"p{filter.NormalizedPageNumber}:s{filter.NormalizedPageSize}:q{filter.NormalizedSearch}";
            var paged = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.Actions,
                0,
                async () =>
                {
                    var (items, total) = await _repo.GetPagedActionsAsync(filter, ct);
                    return PagedResultDto<ActionMasterDto>.Create(items.Select(MapAction).ToList(), total, filter.NormalizedPageNumber, filter.NormalizedPageSize);
                },
                VersionedCacheHelper.ResolveQueryTtl(filter.NormalizedSearch),
                suffix);
            return ServiceResult<PagedResultDto<ActionMasterDto>>.Ok(paged);
        }, "retrieving actions");

    public Task<ServiceResult<ActionMasterDto>> GetByIdAsync(long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var action = await _repo.GetActionByIdAsync(id, ct);
            return action == null
                ? ServiceResult<ActionMasterDto>.NotFound($"Action {id} not found.")
                : ServiceResult<ActionMasterDto>.Ok(MapAction(action));
        }, $"retrieving action {id}");

    public Task<ServiceResult<ActionMasterDto>> CreateAsync(long actorUserId, CreateActionRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var name = request.ActionName.Trim();
            if (await _repo.ActionNameExistsAsync(name, ct: ct))
                return ServiceResult<ActionMasterDto>.Conflict($"Action '{name}' already exists.");

            var entity = new ActionMaster
            {
                ActionName = name,
                Description = NormalizeOptional(request.Description),
                IsActive = request.IsActive,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = actorUserId
            };

            var created = await _repo.AddActionAsync(entity, ct);
            VersionedCacheHelper.InvalidateMenuCatalog(_memoryCache);
            return ServiceResult<ActionMasterDto>.Created(MapAction(created), "Action created successfully.");
        }, "creating action");

    public Task<ServiceResult<ActionMasterDto>> UpdateAsync(long id, UpdateActionRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetActionByIdAsync(id, ct);
            if (entity == null)
                return ServiceResult<ActionMasterDto>.NotFound($"Action {id} not found.");

            var name = request.ActionName.Trim();
            if (await _repo.ActionNameExistsAsync(name, excludeId: id, ct: ct))
                return ServiceResult<ActionMasterDto>.Conflict($"Action '{name}' already exists.");

            entity.ActionName = name;
            entity.Description = NormalizeOptional(request.Description);
            entity.IsActive = request.IsActive;

            await _repo.UpdateActionAsync(entity, ct);
            VersionedCacheHelper.InvalidateMenuCatalog(_memoryCache);
            return ServiceResult<ActionMasterDto>.Ok(MapAction(entity), "Action updated successfully.");
        }, $"updating action {id}");

    public Task<ServiceResult<bool>> DeleteAsync(long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetActionByIdAsync(id, ct);
            if (entity == null)
                return ServiceResult<bool>.NotFound($"Action {id} not found.");

            entity.IsDelete = true;
            entity.IsActive = false;
            await _repo.UpdateActionAsync(entity, ct);
            VersionedCacheHelper.InvalidateMenuCatalog(_memoryCache);
            return ServiceResult<bool>.Ok(true, "Action deleted successfully.");
        }, $"deleting action {id}");

    private static ActionMasterDto MapAction(ActionMaster a) => new()
    {
        ActionId = a.ActionId,
        ActionName = a.ActionName,
        Description = a.Description,
        IsActive = a.IsActive,
        CreatedAt = a.CreatedAt
    };
}

public class MenuActionService : BaseService, IMenuActionService
{
    private readonly IAccessControlRepository _repo;
    private readonly IMemoryCache _memoryCache;

    public MenuActionService(IAccessControlRepository repo, IMemoryCache memoryCache, ILogger<MenuActionService> logger) : base(logger)
    {
        _repo = repo;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<PagedResultDto<MenuActionMappingDto>>> GetAllAsync(long? menuId, PaginationFilterDto filter, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var suffix = $"m{menuId}:p{filter.NormalizedPageNumber}:s{filter.NormalizedPageSize}:q{filter.NormalizedSearch}";
            var paged = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.MenuActions,
                0,
                async () =>
                {
                    var (items, total) = await _repo.GetPagedMenuActionsAsync(menuId, filter, ct);
                    return PagedResultDto<MenuActionMappingDto>.Create(items.Select(MapMenuAction).ToList(), total, filter.NormalizedPageNumber, filter.NormalizedPageSize);
                },
                VersionedCacheHelper.ResolveQueryTtl(filter.NormalizedSearch),
                suffix);
            return ServiceResult<PagedResultDto<MenuActionMappingDto>>.Ok(paged);
        }, "retrieving menu-action mappings");

    public Task<ServiceResult<MenuActionMappingDto>> CreateAsync(long actorUserId, CreateMenuActionRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            if (!await _repo.MenuExistsAsync(request.MenuId, ct))
                return ServiceResult<MenuActionMappingDto>.NotFound($"Menu {request.MenuId} not found.");

            var requestedIds = CollectActionIds(request.ActionId, request.ActionIds);
            var (validIds, actionError) = await ValidateActionsAsync<MenuActionMappingDto>(requestedIds, requireAtLeastOne: true, ct);
            if (actionError != null)
                return actionError;

            var added = await _repo.AssignMenuActionsAsync(request.MenuId, validIds, request.IsActive, actorUserId, ct);
            if (added.Count == 0)
                return ServiceResult<MenuActionMappingDto>.Conflict("Selected action(s) are already mapped to this menu.");

            VersionedCacheHelper.InvalidateMenuCatalog(_memoryCache);
            var message = added.Count == 1
                ? "Menu action mapped successfully."
                : $"{added.Count} actions mapped to menu successfully.";
            return ServiceResult<MenuActionMappingDto>.Created(MapMenuAction(added[0]), message);
        }, "creating menu action mapping");

    public Task<ServiceResult<List<MenuActionMappingDto>>> SyncAsync(long actorUserId, SyncMenuActionsRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            if (!await _repo.MenuExistsAsync(request.MenuId, ct))
                return ServiceResult<List<MenuActionMappingDto>>.NotFound($"Menu {request.MenuId} not found.");

            var requestedIds = CollectActionIds(null, request.ActionIds);
            var (validIds, actionError) = await ValidateActionsAsync<List<MenuActionMappingDto>>(requestedIds, requireAtLeastOne: false, ct);
            if (actionError != null)
                return actionError;

            var synced = await _repo.SyncMenuActionsAsync(request.MenuId, validIds, request.IsActive, actorUserId, ct);
            VersionedCacheHelper.InvalidateMenuCatalog(_memoryCache);
            return ServiceResult<List<MenuActionMappingDto>>.Ok(
                synced.Select(MapMenuAction).ToList(),
                "Menu actions synchronized successfully.");
        }, $"synchronizing actions for menu {request.MenuId}");

    public Task<ServiceResult<MenuActionMappingDto>> UpdateAsync(long id, long actorUserId, UpdateMenuActionRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetMenuActionByIdAsync(id, ct);
            if (entity == null)
                return ServiceResult<MenuActionMappingDto>.NotFound($"Menu action mapping {id} not found.");

            if (request.ActionIds != null || request.ActionId.HasValue)
            {
                var requestedIds = CollectActionIds(request.ActionId, request.ActionIds);
                var (validIds, actionError) = await ValidateActionsAsync<MenuActionMappingDto>(requestedIds, requireAtLeastOne: true, ct);
                if (actionError != null)
                    return actionError;

                var synced = await _repo.SyncMenuActionsAsync(entity.MenuId, validIds, request.IsActive, actorUserId, ct);
                VersionedCacheHelper.InvalidateMenuCatalog(_memoryCache);
                var primary = synced.FirstOrDefault(m => m.MenuActionMappingId == id)
                    ?? synced.FirstOrDefault(m => validIds.Contains(m.ActionId))
                    ?? entity;
                return ServiceResult<MenuActionMappingDto>.Ok(MapMenuAction(primary), "Menu actions updated successfully.");
            }

            entity.IsActive = request.IsActive;
            await _repo.UpdateMenuActionAsync(entity, ct);
            VersionedCacheHelper.InvalidateMenuCatalog(_memoryCache);
            return ServiceResult<MenuActionMappingDto>.Ok(MapMenuAction(entity), "Menu action mapping updated successfully.");
        }, $"updating menu action mapping {id}");

    private static List<long> CollectActionIds(long? singleActionId, IReadOnlyList<long>? actionIds)
    {
        var list = new List<long>();
        if (actionIds != null)
            list.AddRange(actionIds.Where(id => id > 0));
        if (singleActionId is > 0)
            list.Add(singleActionId.Value);
        return list.Distinct().ToList();
    }

    private async Task<(IReadOnlyList<long> ValidActionIds, ServiceResult<T>? Error)> ValidateActionsAsync<T>(
        IReadOnlyList<long> ids,
        bool requireAtLeastOne,
        CancellationToken ct)
    {
        if (ids.Count == 0)
        {
            return requireAtLeastOne
                ? (ids, ServiceResult<T>.BadRequest("Select at least one action."))
                : (ids, null);
        }

        var actions = await _repo.GetActionsByIdsAsync(ids, ct);
        if (actions.Count != ids.Count)
            return (ids, ServiceResult<T>.NotFound("One or more selected actions were not found."));

        var inactive = actions.FirstOrDefault(a => !a.IsActive);
        if (inactive != null)
            return (ids, ServiceResult<T>.BadRequest($"Action '{inactive.ActionName}' is inactive and cannot be mapped."));

        return (ids, null);
    }

    public Task<ServiceResult<bool>> ToggleStatusAsync(long id, bool isActive, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetMenuActionByIdAsync(id, ct);
            if (entity == null)
                return ServiceResult<bool>.NotFound($"Menu action mapping {id} not found.");

            entity.IsActive = isActive;
            await _repo.UpdateMenuActionAsync(entity, ct);
            VersionedCacheHelper.InvalidateMenuCatalog(_memoryCache);
            return ServiceResult<bool>.Ok(true, "Menu action status updated.");
        }, $"toggling menu action mapping {id}");

    public Task<ServiceResult<bool>> DeleteAsync(long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetMenuActionByIdAsync(id, ct);
            if (entity == null)
                return ServiceResult<bool>.NotFound($"Menu action mapping {id} not found.");

            entity.IsDelete = true;
            entity.IsActive = false;
            await _repo.UpdateMenuActionAsync(entity, ct);
            VersionedCacheHelper.InvalidateMenuCatalog(_memoryCache);
            return ServiceResult<bool>.Ok(true, "Menu action mapping deleted.");
        }, $"deleting menu action mapping {id}");

    private static MenuActionMappingDto MapMenuAction(MenuActionMapping m) => new()
    {
        MenuActionMappingId = m.MenuActionMappingId,
        MenuId = m.MenuId,
        MenuName = m.Menu?.MenuName,
        MenuKey = m.Menu?.MenuKey,
        ParentMenuId = m.Menu?.ParentMenuId,
        ActionId = m.ActionId,
        ActionName = m.Action?.ActionName,
        IsActive = m.IsActive,
        CreatedAt = m.CreatedAt
    };
}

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

public class AccessPermissionService : BaseService, IAccessPermissionService
{
    private readonly IAccessControlRepository _repo;
    private readonly ICurrentUser _currentUser;
    private readonly IMemoryCache _memoryCache;

    public AccessPermissionService(
        IAccessControlRepository repo,
        ICurrentUser currentUser,
        IMemoryCache memoryCache,
        ILogger<AccessPermissionService> logger) : base(logger)
    {
        _repo = repo;
        _currentUser = currentUser;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<PagedResultDto<AccessPermissionDto>>> GetAllAsync(
        long tenantId,
        AccessPermissionFilterDto filter,
        CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var suffix = $"r{filter.RoleId}:u{filter.UserId}:m{filter.MenuId}:a{filter.ActionId}:p{filter.NormalizedPageNumber}:s{filter.NormalizedPageSize}:q{filter.NormalizedSearch}";
            var paged = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.AccessPermissions,
                tenantId,
                async () =>
                {
                    var (items, total) = await _repo.GetPagedPermissionsAsync(tenantId, filter, ct);
                    return PagedResultDto<AccessPermissionDto>.Create(items.Select(MapPerm).ToList(), total, filter.NormalizedPageNumber, filter.NormalizedPageSize);
                },
                VersionedCacheHelper.ResolveQueryTtl(filter.NormalizedSearch),
                suffix);
            return ServiceResult<PagedResultDto<AccessPermissionDto>>.Ok(paged);
        }, "retrieving access permissions");

    public Task<ServiceResult<List<PermissionMatrixMenuDto>>> GetMatrixAsync(
        long tenantId,
        long actorUserId,
        long? targetRoleId = null,
        CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var catalogVersion = VersionedCacheHelper.GetMenuCatalogVersion(_memoryCache);
            var isFullAccess = await PermissionScopeHelper.IsFullAccessUserAsync(_repo, _currentUser, ct);
            ServiceResult<List<PermissionMatrixMenuDto>>? error = null;

            var matrix = await VersionedCacheHelper.GetOrCreateNullableAsync(
                _memoryCache,
                CacheScopes.AccessPermissions,
                tenantId,
                async () =>
                {
                    var activeCacheKey = CacheKeys.ActiveMenuActions(catalogVersion);
                    if (!_memoryCache.TryGetValue(activeCacheKey, out IReadOnlyList<MenuActionMapping>? activeMappings) || activeMappings == null)
                    {
                        activeMappings = await _repo.GetActiveMenuActionsAsync(ct);
                        _memoryCache.Set(activeCacheKey, activeMappings, TimeSpan.FromMinutes(10));
                    }

                    var allowSystemMenus = isFullAccess;
                    if (targetRoleId.HasValue)
                    {
                        var targetRole = await _repo.GetRoleForPermissionTargetAsync(tenantId, targetRoleId.Value, ct);
                        if (targetRole == null)
                        {
                            error = ServiceResult<List<PermissionMatrixMenuDto>>.NotFound($"Role {targetRoleId.Value} not found.");
                            return null;
                        }

                        if (!isFullAccess &&
                            (targetRole.IsSystemRole || string.Equals(targetRole.RoleName, "Developer", StringComparison.OrdinalIgnoreCase)))
                        {
                            error = ServiceResult<List<PermissionMatrixMenuDto>>.Forbidden("You are not authorized to view or manage system role permissions.");
                            return null;
                        }

                        // System-only menus are never assignable to tenant Owner or other non-system roles.
                        if (!targetRole.IsSystemRole)
                        {
                            allowSystemMenus = false;
                        }
                    }

                    IEnumerable<MenuActionMapping> filtered = allowSystemMenus
                        ? activeMappings
                        : activeMappings.Where(mam => mam.Menu != null && !mam.Menu.IsSystemMenu);

                    if (!isFullAccess)
                    {
                        var (pairs, globalActions) = await PermissionScopeHelper.ResolveCallerScopeAsync(_repo, tenantId, actorUserId, ct);
                        filtered = filtered.Where(mam =>
                            PermissionScopeHelper.IsPermitted(mam.MenuId, mam.ActionId, pairs, globalActions));
                    }

                    return filtered
                        .Where(mam => mam.Menu != null && mam.Action != null)
                        .GroupBy(mam => new
                        {
                            mam.MenuId,
                            mam.Menu!.MenuName,
                            mam.Menu!.MenuKey,
                            mam.Menu!.ParentMenuId,
                            ParentMenuName = mam.Menu!.ParentMenu?.MenuName,
                            ParentOrder = mam.Menu!.ParentMenu?.DisplayOrder ?? mam.Menu!.DisplayOrder,
                            mam.Menu!.IsSystemMenu,
                            mam.Menu!.DisplayOrder
                        })
                        .OrderBy(g => g.Key.ParentOrder)
                        .ThenBy(g => g.Key.ParentMenuId.HasValue ? 1 : 0)
                        .ThenBy(g => g.Key.DisplayOrder)
                        .ThenBy(g => g.Key.MenuName)
                        .Select(g => new PermissionMatrixMenuDto
                        {
                            MenuId = g.Key.MenuId,
                            MenuName = g.Key.MenuName,
                            MenuKey = g.Key.MenuKey,
                            ParentMenuId = g.Key.ParentMenuId,
                            ParentMenuName = g.Key.ParentMenuName,
                            IsSystemMenu = g.Key.IsSystemMenu,
                            DisplayOrder = g.Key.DisplayOrder,
                            Actions = g
                                .GroupBy(x => new { x.ActionId, x.Action!.ActionName, x.Action!.Description })
                                .OrderBy(ag => ag.Key.ActionId)
                                .Select(ag => new PermissionMatrixActionDto
                                {
                                    ActionId = ag.Key.ActionId,
                                    ActionName = ag.Key.ActionName,
                                    Description = ag.Key.Description
                                })
                                .ToList()
                        })
                        .ToList();
                },
                VersionedCacheHelper.DefaultReadTtl,
                $"matrix:mc{catalogVersion}:fa{isFullAccess}:u{(isFullAccess ? 0 : actorUserId)}:tr{targetRoleId}");

            return error ?? ServiceResult<List<PermissionMatrixMenuDto>>.Ok(matrix!);
        }, "retrieving assignable permission matrix");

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

    private static AccessPermissionDto MapPerm(AccessPermissionMapping p) => new()
    {
        AccessPermissionId = p.AccessPermissionId,
        TenantId = p.TenantId,
        RoleId = p.RoleId,
        RoleName = p.Role?.RoleName,
        UserId = p.UserId,
        UserName = p.User?.Name,
        MenuId = p.MenuId,
        MenuName = p.Menu?.MenuName,
        MenuKey = p.Menu?.MenuKey,
        ActionId = p.ActionId,
        ActionName = p.Action?.ActionName,
        IsActive = p.IsActive,
        CreatedAt = p.CreatedAt
    };
}
