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
