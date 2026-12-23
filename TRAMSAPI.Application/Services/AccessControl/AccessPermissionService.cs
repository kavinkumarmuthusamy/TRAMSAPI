using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.AccessControl;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Application.Services;

public partial class AccessPermissionService : BaseService, IAccessPermissionService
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
