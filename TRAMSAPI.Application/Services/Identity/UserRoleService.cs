using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Identity;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Application.Services;

public class UserRoleService : BaseService, IUserRoleService
{
    private readonly IIdentityRepository _repo;
    private readonly ICurrentUser _currentUser;
    private readonly IMemoryCache _memoryCache;

    public UserRoleService(IIdentityRepository repo, ICurrentUser currentUser, IMemoryCache memoryCache, ILogger<UserRoleService> logger)
        : base(logger)
    {
        _repo = repo;
        _currentUser = currentUser;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<PagedResultDto<UserRoleMappingDto>>> GetAllAsync(
        long tenantId,
        PaginationFilterDto filter,
        long? userId = null,
        long? roleId = null,
        CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var (includeSystemRoles, includeDeveloperRole) = await RoleVisibilityHelper.ResolveAsync(_repo, _currentUser, _memoryCache, ct);
            var suffix = $"u{userId}:r{roleId}:sr{includeSystemRoles}:dr{includeDeveloperRole}:p{filter.NormalizedPageNumber}:s{filter.NormalizedPageSize}:q{filter.NormalizedSearch}";
            var paged = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.UserRoles,
                tenantId,
                async () =>
                {
                    var (items, total) = await _repo.GetPagedUserRolesAsync(
                        tenantId, filter, userId, roleId, includeSystemRoles, includeDeveloperRole, ct);
                    return PagedResultDto<UserRoleMappingDto>.Create(items.Select(MapMapping).ToList(), total, filter.NormalizedPageNumber, filter.NormalizedPageSize);
                },
                VersionedCacheHelper.ResolveQueryTtl(filter.NormalizedSearch),
                suffix);

            return ServiceResult<PagedResultDto<UserRoleMappingDto>>.Ok(paged);
        }, "retrieving user role assignments");

    public Task<ServiceResult<UserRoleMappingDto>> AssignAsync(long tenantId, long actorUserId, CreateUserRoleMappingRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var user = await _repo.GetUserByIdAsync(tenantId, request.UserId, ct);
            if (user == null)
                return ServiceResult<UserRoleMappingDto>.NotFound($"User {request.UserId} not found in tenant.");

            var requestedIds = RoleVisibilityHelper.CollectRoleIds(request.RoleId, request.RoleIds);
            var (includeSystemRoles, includeDeveloperRole) = await RoleVisibilityHelper.ResolveAsync(_repo, _currentUser, _memoryCache, ct);
            var (validIds, roleError) = await RoleVisibilityHelper.ValidateRequestedRolesAsync<UserRoleMappingDto>(
                _repo, tenantId, requestedIds, includeSystemRoles, includeDeveloperRole, requireAtLeastOne: true, ct);
            if (roleError != null)
                return roleError;

            var added = await _repo.AssignUserRolesAsync(tenantId, request.UserId, validIds, actorUserId, ct);
            if (added.Count == 0)
                return ServiceResult<UserRoleMappingDto>.Conflict("Selected role(s) are already assigned to the user.");

            TramsCacheInvalidator.OnUserChanged(_memoryCache, tenantId, request.UserId);
            var message = added.Count == 1
                ? "Role assigned to user successfully."
                : $"{added.Count} roles assigned to user successfully.";
            return ServiceResult<UserRoleMappingDto>.Created(MapMapping(added[0]), message);
        }, "assigning role to user");

    public Task<ServiceResult<List<UserRoleMappingDto>>> SyncAsync(long tenantId, long actorUserId, SyncUserRolesRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var user = await _repo.GetUserByIdAsync(tenantId, request.UserId, ct);
            if (user == null)
                return ServiceResult<List<UserRoleMappingDto>>.NotFound($"User {request.UserId} not found in tenant.");

            var (includeSystemRoles, includeDeveloperRole) = await RoleVisibilityHelper.ResolveAsync(_repo, _currentUser, _memoryCache, ct);
            var (validIds, roleError) = await RoleVisibilityHelper.ValidateRequestedRolesAsync<List<UserRoleMappingDto>>(
                _repo, tenantId, request.RoleIds, includeSystemRoles, includeDeveloperRole, requireAtLeastOne: false, ct);
            if (roleError != null)
                return roleError;

            var synced = await _repo.SyncUserRolesAsync(
                tenantId, request.UserId, validIds, actorUserId, includeSystemRoles, includeDeveloperRole, ct);
            TramsCacheInvalidator.OnUserChanged(_memoryCache, tenantId, request.UserId);

            var visibleMappings = synced
                .Where(m => m.Role != null && RoleVisibilityHelper.CanAccessRole(m.Role, includeSystemRoles, includeDeveloperRole))
                .Select(MapMapping)
                .ToList();

            return ServiceResult<List<UserRoleMappingDto>>.Ok(visibleMappings, "User roles synchronized successfully.");
        }, "synchronizing user roles");

    public Task<ServiceResult<UserRoleMappingDto>> UpdateAsync(long tenantId, long id, long actorUserId, UpdateUserRoleMappingRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var mapping = await _repo.GetUserRoleByIdAsync(tenantId, id, ct);
            if (mapping == null)
                return ServiceResult<UserRoleMappingDto>.NotFound($"User role mapping {id} not found.");

            var (includeSystemRoles, includeDeveloperRole) = await RoleVisibilityHelper.ResolveAsync(_repo, _currentUser, _memoryCache, ct);
            if (mapping.Role != null && !RoleVisibilityHelper.CanAccessRole(mapping.Role, includeSystemRoles, includeDeveloperRole))
                return ServiceResult<UserRoleMappingDto>.Forbidden("You are not authorized to modify this system role assignment.");

            if (request.RoleIds != null || request.RoleId.HasValue)
            {
                var requestedIds = RoleVisibilityHelper.CollectRoleIds(request.RoleId, request.RoleIds);
                var (validIds, roleError) = await RoleVisibilityHelper.ValidateRequestedRolesAsync<UserRoleMappingDto>(
                    _repo, tenantId, requestedIds, includeSystemRoles, includeDeveloperRole, requireAtLeastOne: true, ct);
                if (roleError != null)
                    return roleError;

                var synced = await _repo.SyncUserRolesAsync(
                    tenantId, mapping.UserId, validIds, actorUserId, includeSystemRoles, includeDeveloperRole, ct);
                TramsCacheInvalidator.OnUserChanged(_memoryCache, tenantId, mapping.UserId);

                var primary = synced.FirstOrDefault(m => m.UserRoleId == id)
                    ?? synced.FirstOrDefault(m => m.IsActive && validIds.Contains(m.RoleId))
                    ?? mapping;
                return ServiceResult<UserRoleMappingDto>.Ok(MapMapping(primary), "User roles updated successfully.");
            }

            mapping.IsActive = request.IsActive;
            await _repo.UpdateUserRoleAsync(mapping, ct);
            TramsCacheInvalidator.OnUserChanged(_memoryCache, tenantId, mapping.UserId);
            return ServiceResult<UserRoleMappingDto>.Ok(MapMapping(mapping), "User role assignment updated successfully.");
        }, $"updating user role mapping {id}");

    public Task<ServiceResult<bool>> ToggleStatusAsync(long tenantId, long id, bool isActive, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var mapping = await _repo.GetUserRoleByIdAsync(tenantId, id, ct);
            if (mapping == null)
                return ServiceResult<bool>.NotFound($"User role mapping {id} not found.");

            mapping.IsActive = isActive;
            await _repo.UpdateUserRoleAsync(mapping, ct);
            TramsCacheInvalidator.OnUserChanged(_memoryCache, tenantId, mapping.UserId);
            return ServiceResult<bool>.Ok(true, "User role status updated.");
        }, $"toggling user role mapping {id}");

    public Task<ServiceResult<bool>> RemoveAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var mapping = await _repo.GetUserRoleByIdAsync(tenantId, id, ct);
            if (mapping == null)
                return ServiceResult<bool>.NotFound($"User role mapping {id} not found.");

            mapping.IsDelete = true;
            mapping.IsActive = false;
            await _repo.UpdateUserRoleAsync(mapping, ct);
            TramsCacheInvalidator.OnUserChanged(_memoryCache, tenantId, mapping.UserId);
            return ServiceResult<bool>.Ok(true, "User role mapping removed.");
        }, $"removing user role mapping {id}");

    private static UserRoleMappingDto MapMapping(UserRoleMapping m) => new()
    {
        UserRoleId = m.UserRoleId,
        TenantId = m.TenantId,
        UserId = m.UserId,
        UserName = m.User?.Name,
        UserEmail = m.User?.Email,
        RoleId = m.RoleId,
        RoleName = m.Role?.RoleName,
        IsActive = m.IsActive,
        CreatedAt = m.CreatedAt
    };
}
