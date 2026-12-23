using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.AccessControl;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Application.Services;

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
