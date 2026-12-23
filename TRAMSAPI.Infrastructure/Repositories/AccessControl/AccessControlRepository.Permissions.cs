using Microsoft.EntityFrameworkCore;
using TRAMSAPI.Application.DTOs.AccessControl;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Infrastructure.Persistence;

namespace TRAMSAPI.Infrastructure.Repositories;

public partial class AccessControlRepository
{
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
