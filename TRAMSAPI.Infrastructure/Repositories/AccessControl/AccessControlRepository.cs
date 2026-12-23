using Microsoft.EntityFrameworkCore;
using TRAMSAPI.Application.DTOs.AccessControl;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Infrastructure.Persistence;

namespace TRAMSAPI.Infrastructure.Repositories;

public partial class AccessControlRepository : IAccessControlRepository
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

}
