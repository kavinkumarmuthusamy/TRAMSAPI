using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Identity;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Application.Services;

public class RoleService : BaseService, IRoleService
{
    private readonly IIdentityRepository _repo;
    private readonly ICurrentUser _currentUser;
    private readonly IMemoryCache _memoryCache;

    public RoleService(IIdentityRepository repo, ICurrentUser currentUser, IMemoryCache memoryCache, ILogger<RoleService> logger) : base(logger)
    {
        _repo = repo;
        _currentUser = currentUser;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<PagedResultDto<RoleDto>>> GetAllAsync(long tenantId, PaginationFilterDto filter, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var (includeSystemRoles, includeDeveloperRole) = await RoleVisibilityHelper.ResolveAsync(_repo, _currentUser, _memoryCache, ct);
            var suffix = $"sr{includeSystemRoles}:dr{includeDeveloperRole}:p{filter.NormalizedPageNumber}:s{filter.NormalizedPageSize}:q{filter.NormalizedSearch}";
            var paged = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.Roles,
                tenantId,
                async () =>
                {
                    var (items, total) = await _repo.GetPagedRolesAsync(tenantId, filter, includeSystemRoles, includeDeveloperRole, ct);
                    return PagedResultDto<RoleDto>.Create(items.Select(MapRole).ToList(), total, filter.NormalizedPageNumber, filter.NormalizedPageSize);
                },
                VersionedCacheHelper.ResolveQueryTtl(filter.NormalizedSearch),
                suffix);

            return ServiceResult<PagedResultDto<RoleDto>>.Ok(paged);
        }, "retrieving roles");

    public Task<ServiceResult<RoleDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var (includeSystemRoles, includeDeveloperRole) = await RoleVisibilityHelper.ResolveAsync(_repo, _currentUser, _memoryCache, ct);
            var dto = await VersionedCacheHelper.GetOrCreateNullableAsync(
                _memoryCache,
                CacheScopes.Roles,
                tenantId,
                async () =>
                {
                    var role = await _repo.GetRoleByIdAsync(tenantId, id, ct);
                    if (role == null || !RoleVisibilityHelper.CanAccessRole(role, includeSystemRoles, includeDeveloperRole))
                        return null;
                    return MapRole(role);
                },
                VersionedCacheHelper.DefaultReadTtl,
                $"id:{id}:sr{includeSystemRoles}:dr{includeDeveloperRole}");

            return dto == null
                ? ServiceResult<RoleDto>.NotFound($"Role {id} not found.")
                : ServiceResult<RoleDto>.Ok(dto);
        }, $"retrieving role {id}");

    public Task<ServiceResult<RoleDto>> CreateAsync(long tenantId, long actorUserId, CreateRoleRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var roleName = request.RoleName.Trim();
            if (await _repo.RoleNameExistsAsync(tenantId, roleName, ct: ct))
                return ServiceResult<RoleDto>.Conflict($"Role '{roleName}' already exists.");

            var entity = new Role
            {
                TenantId = tenantId,
                RoleName = roleName,
                Description = NormalizeOptional(request.Description),
                IsSystemRole = false,
                IsActive = request.IsActive,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = actorUserId
            };

            var created = await _repo.AddRoleAsync(entity, ct);
            TramsCacheInvalidator.OnRoleChanged(_memoryCache, tenantId);
            return ServiceResult<RoleDto>.Created(MapRole(created), "Role created successfully.");
        }, "creating role");

    public Task<ServiceResult<RoleDto>> UpdateAsync(long tenantId, long id, UpdateRoleRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var role = await _repo.GetRoleByIdAsync(tenantId, id, ct);
            if (role == null)
                return ServiceResult<RoleDto>.NotFound($"Role {id} not found.");

            if (role.TenantId == 0)
                return ServiceResult<RoleDto>.Forbidden("Global system roles cannot be modified.");

            var roleName = request.RoleName.Trim();
            if (await _repo.RoleNameExistsAsync(tenantId, roleName, excludeRoleId: id, ct: ct))
                return ServiceResult<RoleDto>.Conflict($"Role '{roleName}' already exists.");

            role.RoleName = roleName;
            role.Description = NormalizeOptional(request.Description);
            role.IsActive = request.IsActive;

            await _repo.UpdateRoleAsync(role, ct);
            TramsCacheInvalidator.OnRoleChanged(_memoryCache, tenantId);
            return ServiceResult<RoleDto>.Ok(MapRole(role), "Role updated successfully.");
        }, $"updating role {id}");

    public Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var role = await _repo.GetRoleByIdAsync(tenantId, id, ct);
            if (role == null)
                return ServiceResult<bool>.NotFound($"Role {id} not found.");

            if (role.IsSystemRole)
                return ServiceResult<bool>.Conflict($"System role '{role.RoleName}' cannot be deleted.");

            if (role.TenantId == 0)
                return ServiceResult<bool>.Forbidden($"Global shared role '{role.RoleName}' cannot be deleted.");

            role.IsDelete = true;
            role.IsActive = false;
            await _repo.UpdateRoleAsync(role, ct);
            TramsCacheInvalidator.OnRoleChanged(_memoryCache, tenantId);
            return ServiceResult<bool>.Ok(true, "Role deleted successfully.");
        }, $"deleting role {id}");

    private static RoleDto MapRole(Role r) => new()
    {
        RoleId = r.RoleId,
        TenantId = r.TenantId,
        RoleName = r.RoleName,
        Description = r.Description,
        IsSystemRole = r.IsSystemRole,
        IsActive = r.IsActive,
        CreatedAt = r.CreatedAt
    };
}
