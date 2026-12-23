using Microsoft.EntityFrameworkCore;
using TRAMSAPI.Application.DTOs.AccessControl;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Infrastructure.Persistence;

namespace TRAMSAPI.Infrastructure.Repositories;

public class AccessControlRepository : IAccessControlRepository
{
    private readonly ApplicationDbContext _context;

    public AccessControlRepository(ApplicationDbContext context)
    {
        _context = context;
    }

    // ── Actions ───────────────────────────────────────────────────────────────
    public async Task<(IReadOnlyList<ActionMaster> Items, int TotalCount)> GetPagedActionsAsync(
        PaginationFilterDto filter,
        CancellationToken ct = default)
    {
        var query = _context.ActionMasters.AsNoTracking().AsQueryable();

        if (filter.NormalizedSearch is { } s)
        {
            query = query.Where(a =>
                a.ActionName.ToLower().Contains(s) ||
                (a.Description != null && a.Description.ToLower().Contains(s)));
        }

        var pagedQuery = query
            .OrderBy(a => a.ActionName)
            .Skip((filter.NormalizedPageNumber - 1) * filter.NormalizedPageSize)
            .Take(filter.NormalizedPageSize);

        return await PagedQueryHelper.ExecutePagedAsync(query, pagedQuery, filter.NormalizedPageNumber, ct);
    }

    public Task<ActionMaster?> GetActionByIdAsync(long actionId, CancellationToken ct = default) =>
        _context.ActionMasters.FirstOrDefaultAsync(a => a.ActionId == actionId, ct);

    public async Task<IReadOnlyList<ActionMaster>> GetActionsByIdsAsync(IReadOnlyList<long> actionIds, CancellationToken ct = default)
    {
        var ids = actionIds.Where(id => id > 0).Distinct().ToList();
        if (ids.Count == 0)
            return Array.Empty<ActionMaster>();

        return await _context.ActionMasters
            .AsNoTracking()
            .Where(a => ids.Contains(a.ActionId))
            .ToListAsync(ct);
    }

    public Task<bool> ActionNameExistsAsync(string name, long? excludeId = null, CancellationToken ct = default)
    {
        var norm = name.Trim().ToLowerInvariant();
        return _context.ActionMasters.AnyAsync(a =>
            a.ActionName.ToLower() == norm &&
            (!excludeId.HasValue || a.ActionId != excludeId.Value), ct);
    }

    public async Task<ActionMaster> AddActionAsync(ActionMaster entity, CancellationToken ct = default)
    {
        await _context.ActionMasters.AddAsync(entity, ct);
        await _context.SaveChangesAsync(ct);
        return entity;
    }

    public async Task UpdateActionAsync(ActionMaster entity, CancellationToken ct = default)
    {
        _context.ActionMasters.Update(entity);
        await _context.SaveChangesAsync(ct);
    }

    // ── MenuActionMappings ────────────────────────────────────────────────────
    public async Task<(IReadOnlyList<MenuActionMapping> Items, int TotalCount)> GetPagedMenuActionsAsync(
        long? menuId,
        PaginationFilterDto filter,
        CancellationToken ct = default)
    {
        var query = _context.MenuActionMappings
            .AsNoTracking()
            .AsQueryable();

        if (menuId.HasValue)
            query = query.Where(m => m.MenuId == menuId.Value);

        if (filter.NormalizedSearch is { } s)
        {
            query = query.Where(m =>
                (m.Menu != null && (m.Menu.MenuName.ToLower().Contains(s) || m.Menu.MenuKey.ToLower().Contains(s))) ||
                (m.Action != null && m.Action.ActionName.ToLower().Contains(s)));
        }

        var pagedQuery = query
            .OrderBy(m => m.MenuId)
            .ThenBy(m => m.ActionId)
            .Skip((filter.NormalizedPageNumber - 1) * filter.NormalizedPageSize)
            .Take(filter.NormalizedPageSize)
            .Select(m => new MenuActionMapping
            {
                MenuActionMappingId = m.MenuActionMappingId,
                MenuId = m.MenuId,
                ActionId = m.ActionId,
                IsActive = m.IsActive,
                CreatedAt = m.CreatedAt,
                Menu = m.Menu == null ? null! : new MenuMaster
                {
                    MenuId = m.Menu.MenuId,
                    MenuName = m.Menu.MenuName,
                    MenuKey = m.Menu.MenuKey,
                    ParentMenuId = m.Menu.ParentMenuId
                },
                Action = m.Action == null ? null! : new ActionMaster
                {
                    ActionId = m.Action.ActionId,
                    ActionName = m.Action.ActionName
                }
            });

        return await PagedQueryHelper.ExecutePagedAsync(query, pagedQuery, filter.NormalizedPageNumber, ct);
    }

    public async Task<IReadOnlyList<MenuActionMapping>> GetActiveMenuActionsAsync(CancellationToken ct = default) =>
        await _context.MenuActionMappings
            .AsNoTracking()
            .Include(m => m.Menu)
                .ThenInclude(menu => menu!.ParentMenu)
            .Include(m => m.Action)
            .Where(m => m.IsActive && m.Menu != null && m.Menu.IsActive && m.Action != null && m.Action.IsActive)
            .OrderBy(m => m.Menu!.ParentMenuId == null ? 0 : 1)
            .ThenBy(m => m.Menu!.DisplayOrder)
            .ThenBy(m => m.Menu!.MenuId)
            .ThenBy(m => m.ActionId)
            .ToListAsync(ct);

    public Task<MenuActionMapping?> GetMenuActionByIdAsync(long id, CancellationToken ct = default) =>
        _context.MenuActionMappings
            .Include(m => m.Menu)
            .Include(m => m.Action)
            .FirstOrDefaultAsync(m => m.MenuActionMappingId == id, ct);

    public Task<bool> MenuActionExistsAsync(long menuId, long actionId, CancellationToken ct = default) =>
        _context.MenuActionMappings.AnyAsync(m => m.MenuId == menuId && m.ActionId == actionId, ct);

    public Task<bool> MenuExistsAsync(long menuId, CancellationToken ct = default) =>
        _context.MenuMasters.AnyAsync(m => m.MenuId == menuId, ct);

    public Task<bool> IsMenuSystemAsync(long menuId, CancellationToken ct = default) =>
        _context.MenuMasters.AnyAsync(m => m.MenuId == menuId && m.IsSystemMenu, ct);

    public async Task<MenuActionMapping> AddMenuActionAsync(MenuActionMapping entity, CancellationToken ct = default)
    {
        await _context.MenuActionMappings.AddAsync(entity, ct);
        await _context.SaveChangesAsync(ct);
        return (await GetMenuActionByIdAsync(entity.MenuActionMappingId, ct))!;
    }

    private async Task<List<MenuActionMapping>> SyncMenuActionsCoreAsync(
        long menuId,
        IReadOnlyList<long> actionIds,
        bool isActive,
        long actorUserId,
        bool syncExisting,
        CancellationToken ct)
    {
        var existing = await _context.MenuActionMappings
            .Where(m => m.MenuId == menuId)
            .ToListAsync(ct);

        var desired = actionIds.Where(id => id > 0).Distinct().ToHashSet();

        if (syncExisting)
        {
            foreach (var mapping in existing)
            {
                if (!desired.Contains(mapping.ActionId))
                {
                    mapping.IsDelete = true;
                    mapping.IsActive = false;
                }
                else
                {
                    mapping.IsActive = isActive;
                }
            }
        }

        var existingActionIds = existing.Select(m => m.ActionId).ToHashSet();
        var toAdd = desired.Where(id => !existingActionIds.Contains(id)).ToList();
        var added = new List<MenuActionMapping>();

        if (toAdd.Count > 0)
        {
            var validActionIds = await _context.ActionMasters
                .Where(a => a.IsActive && toAdd.Contains(a.ActionId))
                .Select(a => a.ActionId)
                .ToListAsync(ct);

            var now = DateTime.UtcNow;
            foreach (var actionId in validActionIds.Distinct())
            {
                added.Add(new MenuActionMapping
                {
                    MenuId = menuId,
                    ActionId = actionId,
                    IsActive = isActive,
                    CreatedAt = now,
                    CreatedBy = actorUserId
                });
            }

            if (added.Count > 0)
            {
                await _context.MenuActionMappings.AddRangeAsync(added, ct);
            }
        }

        return added;
    }

    public async Task<IReadOnlyList<MenuActionMapping>> AssignMenuActionsAsync(
        long menuId,
        IReadOnlyList<long> actionIds,
        bool isActive,
        long actorUserId,
        CancellationToken ct = default)
    {
        List<long> addedIds = new();
        await _context.ExecuteInTransactionAsync(async token =>
        {
            var added = await SyncMenuActionsCoreAsync(menuId, actionIds, isActive, actorUserId, syncExisting: false, token);
            if (added.Count > 0)
            {
                await _context.SaveChangesAsync(token);
                addedIds = added.Select(m => m.MenuActionMappingId).ToList();
            }
        }, ct);

        if (addedIds.Count == 0)
            return Array.Empty<MenuActionMapping>();

        return await _context.MenuActionMappings
            .AsNoTracking()
            .Include(m => m.Menu)
            .Include(m => m.Action)
            .Where(m => addedIds.Contains(m.MenuActionMappingId))
            .OrderBy(m => m.ActionId)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<MenuActionMapping>> SyncMenuActionsAsync(
        long menuId,
        IReadOnlyList<long> actionIds,
        bool isActive,
        long actorUserId,
        CancellationToken ct = default)
    {
        await _context.ExecuteInTransactionAsync(async token =>
        {
            await SyncMenuActionsCoreAsync(menuId, actionIds, isActive, actorUserId, syncExisting: true, token);
            await _context.SaveChangesAsync(token);
        }, ct);

        return await _context.MenuActionMappings
            .AsNoTracking()
            .Include(m => m.Menu)
            .Include(m => m.Action)
            .Where(m => m.MenuId == menuId)
            .OrderBy(m => m.ActionId)
            .ToListAsync(ct);
    }

    public async Task UpdateMenuActionAsync(MenuActionMapping entity, CancellationToken ct = default)
    {
        _context.MenuActionMappings.Update(entity);
        await _context.SaveChangesAsync(ct);
    }

    // ── AccessPermissionMappings ──────────────────────────────────────────────
    public async Task<(IReadOnlyList<AccessPermissionMapping> Items, int TotalCount)> GetPagedPermissionsAsync(
        long tenantId,
        AccessPermissionFilterDto filter,
        CancellationToken ct = default)
    {
        var query = _context.AccessPermissionMappings
            .AsNoTracking()
            .Where(p => p.TenantId == tenantId);

        if (filter.RoleId.HasValue)
            query = query.Where(p => p.RoleId == filter.RoleId.Value);

        if (filter.UserId.HasValue)
            query = query.Where(p => p.UserId == filter.UserId.Value);

        if (filter.MenuId.HasValue)
            query = query.Where(p => p.MenuId == filter.MenuId.Value);

        if (filter.ActionId.HasValue)
            query = query.Where(p => p.ActionId == filter.ActionId.Value);

        if (filter.NormalizedSearch is { } s)
        {
            query = query.Where(p =>
                (p.Role != null && p.Role.RoleName.ToLower().Contains(s)) ||
                (p.User != null && p.User.Name.ToLower().Contains(s)) ||
                (p.Menu != null && p.Menu.MenuName.ToLower().Contains(s)) ||
                (p.Action != null && p.Action.ActionName.ToLower().Contains(s)));
        }

        var pagedQuery = query
            .OrderByDescending(p => p.CreatedAt)
            .Skip((filter.NormalizedPageNumber - 1) * filter.NormalizedPageSize)
            .Take(filter.NormalizedPageSize)
            .Select(p => new AccessPermissionMapping
            {
                AccessPermissionId = p.AccessPermissionId,
                TenantId = p.TenantId,
                RoleId = p.RoleId,
                UserId = p.UserId,
                MenuId = p.MenuId,
                ActionId = p.ActionId,
                IsActive = p.IsActive,
                CreatedAt = p.CreatedAt,
                Role = p.Role == null ? null : new Role { RoleId = p.Role.RoleId, RoleName = p.Role.RoleName },
                User = p.User == null ? null : new User { UserId = p.User.UserId, Name = p.User.Name },
                Menu = p.Menu == null ? null : new MenuMaster { MenuId = p.Menu.MenuId, MenuName = p.Menu.MenuName, MenuKey = p.Menu.MenuKey },
                Action = p.Action == null ? null! : new ActionMaster { ActionId = p.Action.ActionId, ActionName = p.Action.ActionName }
            });

        return await PagedQueryHelper.ExecutePagedAsync(query, pagedQuery, filter.NormalizedPageNumber, ct);
    }

    public Task<AccessPermissionMapping?> GetPermissionByIdAsync(long tenantId, long id, CancellationToken ct = default) =>
        _context.AccessPermissionMappings
            .Include(p => p.Role)
            .Include(p => p.User)
            .Include(p => p.Menu)
            .Include(p => p.Action)
            .FirstOrDefaultAsync(p => p.TenantId == tenantId && p.AccessPermissionId == id, ct);

    public Task<bool> PermissionExistsAsync(long tenantId, long? roleId, long? userId, long? menuId, long actionId, CancellationToken ct = default) =>
        _context.AccessPermissionMappings.AnyAsync(p =>
            p.TenantId == tenantId &&
            p.RoleId == roleId &&
            p.UserId == userId &&
            p.MenuId == menuId &&
            p.ActionId == actionId, ct);

    public async Task<AccessPermissionMapping> AddPermissionAsync(AccessPermissionMapping entity, CancellationToken ct = default)
    {
        await _context.AccessPermissionMappings.AddAsync(entity, ct);
        await _context.SaveChangesAsync(ct);
        return (await GetPermissionByIdAsync(entity.TenantId, entity.AccessPermissionId, ct))!;
    }

    public async Task UpdatePermissionAsync(AccessPermissionMapping entity, CancellationToken ct = default)
    {
        _context.AccessPermissionMappings.Update(entity);
        await _context.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<AccessPermissionMapping>> GetCallerActivePermissionsAsync(
        long tenantId,
        long userId,
        CancellationToken ct = default)
    {
        return await _context.AccessPermissionMappings
            .AsNoTracking()
            .Where(p => p.TenantId == tenantId &&
                        p.IsActive &&
                        (p.UserId == userId ||
                         (p.RoleId.HasValue && _context.UserRoleMappings.Any(urm =>
                             urm.TenantId == tenantId &&
                             urm.UserId == userId &&
                             urm.RoleId == p.RoleId.Value &&
                             urm.IsActive &&
                             urm.Role != null &&
                             urm.Role.IsActive))))
            .ToListAsync(ct);
    }

    public Task<bool> UserHasSystemRoleAsync(long userId, CancellationToken ct = default) =>
        _context.UserRoleMappings.AnyAsync(m =>
            m.UserId == userId &&
            m.IsActive &&
            m.Role != null &&
            m.Role.IsActive &&
            m.Role.IsSystemRole, ct);

    public Task<Role?> GetRoleForPermissionTargetAsync(long tenantId, long roleId, CancellationToken ct = default) =>
        _context.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.RoleId == roleId && (r.TenantId == tenantId || r.TenantId == 0), ct);

    public async Task<IReadOnlyList<long>> GetAffectedUserIdsAsync(
        long tenantId,
        long? roleId,
        long? userId,
        CancellationToken ct = default)
    {
        var ids = new HashSet<long>();
        if (userId is > 0)
            ids.Add(userId.Value);

        if (roleId is > 0)
        {
            var roleUserIds = await _context.UserRoleMappings
                .AsNoTracking()
                .Where(m => m.TenantId == tenantId && m.RoleId == roleId.Value && m.IsActive)
                .Select(m => m.UserId)
                .Distinct()
                .ToListAsync(ct);

            foreach (var uid in roleUserIds)
                ids.Add(uid);
        }

        return ids.ToList();
    }

    public Task SyncPermissionsAsync(
        long tenantId,
        long? roleId,
        long? userId,
        IReadOnlyList<PermissionMenuActionItemDto>? menuPermissions,
        IReadOnlyList<long> actionIds,
        long actorUserId,
        IReadOnlySet<(long MenuId, long ActionId)>? callerPermittedPairs = null,
        IReadOnlySet<long>? callerGlobalActionIds = null,
        CancellationToken ct = default) =>
        _context.ExecuteInTransactionAsync(async token =>
        {
            var existing = await _context.AccessPermissionMappings
                .Where(p => p.TenantId == tenantId && p.RoleId == roleId && p.UserId == userId)
                .ToListAsync(token);

            var desiredKeys = menuPermissions != null
                ? menuPermissions
                    .Where(x => x.MenuId > 0 && x.ActionId > 0)
                    .Select(x => ((long?)x.MenuId, x.ActionId))
                    .ToHashSet()
                : actionIds
                    .Where(id => id > 0)
                    .Select(id => ((long?)null, id))
                    .ToHashSet();

            bool IsWithinCallerScope(long? menuId, long actionId)
            {
                if (callerPermittedPairs == null)
                    return true;

                if (menuId.HasValue)
                    return callerPermittedPairs.Contains((menuId.Value, actionId)) ||
                           (callerGlobalActionIds?.Contains(actionId) ?? false);

                return callerGlobalActionIds?.Contains(actionId) ?? false;
            }

            foreach (var item in existing)
            {
                if (!IsWithinCallerScope(item.MenuId, item.ActionId))
                    continue;

                if (!desiredKeys.Contains((item.MenuId, item.ActionId)))
                {
                    item.IsDelete = true;
                    item.IsActive = false;
                }
                else
                {
                    item.IsActive = true;
                }
            }

            var existingKeys = existing.Select(p => (p.MenuId, p.ActionId)).ToHashSet();
            var toAdd = desiredKeys
                .Where(k => !existingKeys.Contains(k) && IsWithinCallerScope(k.Item1, k.Item2))
                .ToList();

            if (toAdd.Count > 0)
            {
                var requestedActionIds = toAdd.Select(k => k.Item2).Distinct().ToList();
                var validActionIds = (await _context.ActionMasters
                    .Where(a => a.IsActive && requestedActionIds.Contains(a.ActionId))
                    .Select(a => a.ActionId)
                    .ToListAsync(token))
                    .ToHashSet();

                var validMenuActionPairs = (await _context.MenuActionMappings
                    .Where(mam => mam.IsActive)
                    .Select(mam => new { mam.MenuId, mam.ActionId })
                    .ToListAsync(token))
                    .Select(x => (x.MenuId, x.ActionId))
                    .ToHashSet();

                var now = DateTime.UtcNow;
                foreach (var (menuId, actionId) in toAdd)
                {
                    if (!validActionIds.Contains(actionId))
                        continue;

                    if (menuId.HasValue && !validMenuActionPairs.Contains((menuId.Value, actionId)))
                        continue;

                    await _context.AccessPermissionMappings.AddAsync(new AccessPermissionMapping
                    {
                        TenantId = tenantId,
                        RoleId = roleId,
                        UserId = userId,
                        MenuId = menuId,
                        ActionId = actionId,
                        IsActive = true,
                        CreatedAt = now,
                        CreatedBy = actorUserId
                    }, token);
                }
            }

            await _context.SaveChangesAsync(token);
        }, ct);
}
