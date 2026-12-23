using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Menu;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Application.Services;

public class MenuService : BaseService, IMenuService
{
    private const string MenuListScope = "menus-list";

    private readonly IMenuRepository _menuRepository;
    private readonly ICurrentUser _currentUser;
    private readonly IMemoryCache _memoryCache;

    public MenuService(
        IMenuRepository menuRepository,
        ICurrentUser currentUser,
        IMemoryCache memoryCache,
        ILogger<MenuService> logger) : base(logger)
    {
        _menuRepository = menuRepository;
        _currentUser = currentUser;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<MenuResponseDto>> CreateMenuAsync(
        CreateMenuRequestDto request,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(async () =>
        {
            var menuKey = request.MenuKey.Trim();
            if (await _menuRepository.MenuKeyExistsAsync(menuKey))
            {
                return ServiceResult<MenuResponseDto>.Conflict("A menu with this key already exists.");
            }

            if (request.ParentMenuId.HasValue && await _menuRepository.GetByIdAsync(request.ParentMenuId.Value) == null)
            {
                return ServiceResult<MenuResponseDto>.BadRequest("Selected parent menu was not found.");
            }

            var menu = new MenuMaster
            {
                MenuName = request.MenuName.Trim(),
                MenuKey = menuKey,
                ParentMenuId = request.ParentMenuId,
                IsSystemMenu = request.IsSystemMenu,
                DisplayOrder = request.DisplayOrder,
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = _currentUser.UserId
            };

            await _menuRepository.AddAsync(menu);
            VersionedCacheHelper.InvalidateMenuCatalog(_memoryCache);
            var created = await _menuRepository.GetByIdAsync(menu.MenuId) ?? menu;
            return ServiceResult<MenuResponseDto>.Created(MapToResponse(created), "Menu created successfully.");
        }, "creating menu");

    public Task<ServiceResult<PagedResultDto<MenuResponseDto>>> GetAllMenusAsync(
        PaginationFilterDto? filter = null,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(async () =>
        {
            var effectiveFilter = filter ?? new PaginationFilterDto();
            var menus = await GetCachedMenusAsync();

            var isFullAccess = _currentUser.IsSystemUser || _currentUser.IsInRole("Developer");
            IEnumerable<MenuMaster> query = isFullAccess ? menus : menus.Where(m => !m.IsSystemMenu);
            if (effectiveFilter.NormalizedSearch is { } search)
            {
                query = query.Where(m =>
                    m.MenuName.ToLowerInvariant().Contains(search) ||
                    m.MenuKey.ToLowerInvariant().Contains(search) ||
                    (m.ParentMenu != null && m.ParentMenu.MenuName.ToLowerInvariant().Contains(search)));
            }

            var list = query.ToList();
            return ServiceResult<PagedResultDto<MenuResponseDto>>.Ok(
                ToPagedResult(list, effectiveFilter, MapToResponse));
        }, "retrieving menus");

    public Task<ServiceResult<MenuResponseDto>> GetMenuByIdAsync(
        long menuId,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(async () =>
        {
            var menus = await GetCachedMenusAsync();
            var menu = menus.FirstOrDefault(m => m.MenuId == menuId);
            if (menu == null)
            {
                return ServiceResult<MenuResponseDto>.NotFound("Menu not found.");
            }

            return ServiceResult<MenuResponseDto>.Ok(MapToResponse(menu));
        }, $"retrieving menu {menuId}");

    private async Task<List<MenuMaster>> GetCachedMenusAsync()
    {
        var catalogVersion = VersionedCacheHelper.GetMenuCatalogVersion(_memoryCache);
        var listKey = CacheKeys.TenantLookupData(MenuListScope, 0, catalogVersion, catalogVersion);

        if (!_memoryCache.TryGetValue(listKey, out List<MenuMaster>? menus) || menus == null)
        {
            menus = await _menuRepository.GetAllAsync();
            _memoryCache.Set(listKey, menus, TimeSpan.FromMinutes(10));
        }

        return menus;
    }

    public Task<ServiceResult<MenuResponseDto>> UpdateMenuAsync(
        long menuId,
        UpdateMenuRequestDto request,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(async () =>
        {
            var menu = await _menuRepository.GetByIdAsync(menuId);
            if (menu == null)
            {
                return ServiceResult<MenuResponseDto>.NotFound("Menu not found.");
            }

            var menuKey = request.MenuKey.Trim();
            if (await _menuRepository.MenuKeyExistsAsync(menuKey, menuId))
            {
                return ServiceResult<MenuResponseDto>.Conflict("A menu with this key already exists.");
            }

            if (request.ParentMenuId == menuId)
            {
                return ServiceResult<MenuResponseDto>.BadRequest("A menu cannot be its own parent.");
            }

            if (request.ParentMenuId.HasValue && await _menuRepository.GetByIdAsync(request.ParentMenuId.Value) == null)
            {
                return ServiceResult<MenuResponseDto>.BadRequest("Selected parent menu was not found.");
            }

            menu.MenuName = request.MenuName.Trim();
            menu.MenuKey = menuKey;
            menu.ParentMenuId = request.ParentMenuId;
            menu.IsSystemMenu = request.IsSystemMenu;
            menu.DisplayOrder = request.DisplayOrder;

            await _menuRepository.UpdateAsync(menu);
            VersionedCacheHelper.InvalidateMenuCatalog(_memoryCache);
            var updated = await _menuRepository.GetByIdAsync(menu.MenuId) ?? menu;
            return ServiceResult<MenuResponseDto>.Ok(MapToResponse(updated), "Menu updated successfully.");
        }, $"updating menu {menuId}");

    public Task<ServiceResult<bool>> UpdateMenuStatusAsync(
        long menuId,
        bool isActive,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(async () =>
        {
            var menu = await _menuRepository.GetByIdAsync(menuId);
            if (menu == null)
            {
                return ServiceResult<bool>.NotFound("Menu not found.");
            }

            menu.IsActive = isActive;
            await _menuRepository.UpdateAsync(menu);
            VersionedCacheHelper.InvalidateMenuCatalog(_memoryCache);

            return ServiceResult<bool>.Ok(
                true,
                isActive ? "Menu activated successfully." : "Menu deactivated successfully.");
        }, $"updating menu status {menuId}");

    public Task<ServiceResult<bool>> DeleteMenuAsync(
        long menuId,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(async () =>
        {
            var menu = await _menuRepository.GetByIdAsync(menuId);
            if (menu == null)
            {
                return ServiceResult<bool>.NotFound("Menu not found.");
            }

            menu.IsDelete = true;
            await _menuRepository.UpdateAsync(menu);
            VersionedCacheHelper.InvalidateMenuCatalog(_memoryCache);
            return ServiceResult<bool>.Ok(true, "Menu deleted successfully.");
        }, $"deleting menu {menuId}");

    private static MenuResponseDto MapToResponse(MenuMaster menu) => new()
    {
        MenuId = menu.MenuId,
        MenuName = menu.MenuName,
        MenuKey = menu.MenuKey,
        ParentMenuId = menu.ParentMenuId,
        ParentMenuName = menu.ParentMenu?.MenuName,
        IsSystemMenu = menu.IsSystemMenu,
        DisplayOrder = menu.DisplayOrder,
        IsActive = menu.IsActive,
        CreatedAt = menu.CreatedAt
    };
}
