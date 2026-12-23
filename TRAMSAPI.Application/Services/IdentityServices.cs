using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Identity;
using TRAMSAPI.Application.DTOs.Uploads;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Application.Services;

public class TenantService : BaseService, ITenantService
{
    private readonly IIdentityRepository _repo;
    private readonly ICurrentUser _currentUser;
    private readonly ICloudinaryService _cloudinary;
    private readonly IMemoryCache _memoryCache;

    public TenantService(
        IIdentityRepository repo,
        ICurrentUser currentUser,
        ICloudinaryService cloudinary,
        IMemoryCache memoryCache,
        ILogger<TenantService> logger)
        : base(logger)
    {
        _repo = repo;
        _currentUser = currentUser;
        _cloudinary = cloudinary;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<PagedResultDto<TenantDto>>> GetAllAsync(PaginationFilterDto filter, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            long? scoped = _currentUser.IsInRole("Developer") ? filter.TenantId : _currentUser.TenantId;
            var cacheTenant = scoped ?? 0;
            var suffix = $"p{filter.NormalizedPageNumber}:s{filter.NormalizedPageSize}:q{filter.NormalizedSearch}";
            var paged = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.Tenants,
                cacheTenant,
                async () =>
                {
                    var (items, total) = await _repo.GetPagedTenantsAsync(scoped, filter, ct);
                    return PagedResultDto<TenantDto>.Create(items.Select(MapTenant).ToList(), total, filter.NormalizedPageNumber, filter.NormalizedPageSize);
                },
                VersionedCacheHelper.ResolveQueryTtl(filter.NormalizedSearch),
                suffix);

            return ServiceResult<PagedResultDto<TenantDto>>.Ok(paged);
        }, "retrieving tenants");

    public Task<ServiceResult<TenantDto>> GetByIdAsync(long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            if (!_currentUser.IsInRole("Developer") && _currentUser.TenantId != id)
                return ServiceResult<TenantDto>.Forbidden("You are not authorized to access this tenant.");

            var dto = await VersionedCacheHelper.GetOrCreateNullableAsync(
                _memoryCache,
                CacheScopes.Tenants,
                id,
                async () =>
                {
                    var tenant = await _repo.GetTenantByIdAsync(id, ct);
                    return tenant == null ? null : MapTenant(tenant);
                },
                VersionedCacheHelper.DefaultReadTtl,
                $"id:{id}");

            return dto == null
                ? ServiceResult<TenantDto>.NotFound($"Tenant {id} not found.")
                : ServiceResult<TenantDto>.Ok(dto);
        }, $"retrieving tenant {id}");

    public Task<ServiceResult<TenantDto>> CreateAsync(CreateTenantRequest request, long actorUserId, FileUploadInput? logoFile = null, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var uploadedUrls = new List<string>();
            try
            {
                var scopeTenantId = _currentUser.TenantId ?? 0;
                var logoUrl = await MediaUploadHelper.ResolveCreateUrlAsync(
                    _cloudinary, logoFile, request.LogoUrl, scopeTenantId, "tenants", uploadedUrls, ct);

                var entity = new TenantMaster
                {
                    BusinessName = request.BusinessName.Trim(),
                    CompanyEmail = NormalizeOptional(request.CompanyEmail)?.ToLowerInvariant(),
                    CompanyPhoneNo = NormalizeOptional(request.CompanyPhoneNo),
                    LogoUrl = logoUrl,
                    IsActive = request.IsActive,
                    CreatedAt = DateTime.UtcNow,
                    CreatedBy = actorUserId
                };

                var created = await _repo.AddTenantAsync(entity, ct);
                TramsCacheInvalidator.OnTenantChanged(_memoryCache, created.TenantId);
                return ServiceResult<TenantDto>.Created(MapTenant(created), "Tenant created successfully.");
            }
            catch
            {
                await MediaUploadHelper.CleanupUrlsAsync(_cloudinary, uploadedUrls, ct);
                throw;
            }
        }, "creating tenant");

    public Task<ServiceResult<TenantDto>> UpdateAsync(long id, UpdateTenantRequest request, long actorUserId, FileUploadInput? logoFile = null, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            if (!_currentUser.IsInRole("Developer") && _currentUser.TenantId != id)
                return ServiceResult<TenantDto>.Forbidden("You are not authorized to modify this tenant.");

            var tenant = await _repo.GetTenantByIdAsync(id, ct);
            if (tenant == null)
                return ServiceResult<TenantDto>.NotFound($"Tenant {id} not found.");

            var uploadedUrls = new List<string>();
            var urlsToDeleteOnSuccess = new List<string>();
            try
            {
                tenant.LogoUrl = await MediaUploadHelper.ResolveUpdateUrlAsync(
                    _cloudinary, logoFile, request.LogoUrl, tenant.LogoUrl, id, "tenants", uploadedUrls, urlsToDeleteOnSuccess, ct);
                tenant.BusinessName = request.BusinessName.Trim();
                tenant.CompanyEmail = NormalizeOptional(request.CompanyEmail)?.ToLowerInvariant();
                tenant.CompanyPhoneNo = NormalizeOptional(request.CompanyPhoneNo);
                tenant.IsActive = request.IsActive;
                tenant.UpdatedAt = DateTime.UtcNow;
                tenant.UpdatedBy = actorUserId;

                await _repo.UpdateTenantAsync(tenant, ct);
                TramsCacheInvalidator.OnTenantChanged(_memoryCache, id);
            }
            catch
            {
                await MediaUploadHelper.CleanupUrlsAsync(_cloudinary, uploadedUrls, ct);
                throw;
            }

            await MediaUploadHelper.CleanupUrlsAsync(_cloudinary, urlsToDeleteOnSuccess, ct);
            return ServiceResult<TenantDto>.Ok(MapTenant(tenant), "Tenant updated successfully.");
        }, $"updating tenant {id}");

    public Task<ServiceResult<bool>> DeleteAsync(long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            if (id == 1)
                return ServiceResult<bool>.Conflict("System root tenant cannot be deleted.");

            var tenant = await _repo.GetTenantByIdAsync(id, ct);
            if (tenant == null)
                return ServiceResult<bool>.NotFound($"Tenant {id} not found.");

            tenant.IsDelete = true;
            tenant.IsActive = false;
            tenant.UpdatedAt = DateTime.UtcNow;
            await _repo.UpdateTenantAsync(tenant, ct);
            TramsCacheInvalidator.OnTenantChanged(_memoryCache, id);
            return ServiceResult<bool>.Ok(true, "Tenant deleted successfully.");
        }, $"deleting tenant {id}");

    private static TenantDto MapTenant(TenantMaster t) => new()
    {
        TenantId = t.TenantId,
        BusinessName = t.BusinessName,
        TenantCode = t.TenantCode,
        CompanyEmail = t.CompanyEmail,
        CompanyPhoneNo = t.CompanyPhoneNo,
        LogoUrl = t.LogoUrl,
        IsActive = t.IsActive,
        CreatedAt = t.CreatedAt,
        CreatedBy = t.CreatedBy,
        UpdatedAt = t.UpdatedAt
    };
}

public class UserService : BaseService, IUserService
{
    private readonly IIdentityRepository _repo;
    private readonly ICurrentUser _currentUser;
    private readonly IMemoryCache _memoryCache;
    private readonly ICloudinaryService _cloudinary;

    public UserService(
        IIdentityRepository repo,
        ICurrentUser currentUser,
        IMemoryCache memoryCache,
        ICloudinaryService cloudinary,
        ILogger<UserService> logger)
        : base(logger)
    {
        _repo = repo;
        _currentUser = currentUser;
        _memoryCache = memoryCache;
        _cloudinary = cloudinary;
    }

    public Task<ServiceResult<PagedResultDto<UserDto>>> GetAllAsync(long tenantId, UserFilterDto filter, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var suffix = $"r{filter.RoleId}:rn{filter.RoleName?.Trim().ToLowerInvariant()}:a{filter.IsActive}:p{filter.NormalizedPageNumber}:s{filter.NormalizedPageSize}:q{filter.NormalizedSearch}";
            var paged = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.Users,
                tenantId,
                async () =>
                {
                    var (items, total) = await _repo.GetPagedUsersAsync(tenantId, filter, ct);
                    return PagedResultDto<UserDto>.Create(items.Select(MapUser).ToList(), total, filter.NormalizedPageNumber, filter.NormalizedPageSize);
                },
                VersionedCacheHelper.ResolveQueryTtl(filter.NormalizedSearch),
                suffix);

            return ServiceResult<PagedResultDto<UserDto>>.Ok(paged);
        }, "retrieving users");

    public Task<ServiceResult<UserDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var dto = await VersionedCacheHelper.GetOrCreateNullableAsync(
                _memoryCache,
                CacheScopes.Users,
                tenantId,
                async () =>
                {
                    var user = await _repo.GetUserByIdAsync(tenantId, id, ct);
                    return user == null ? null : MapUser(user);
                },
                VersionedCacheHelper.DefaultReadTtl,
                $"id:{id}");

            return dto == null
                ? ServiceResult<UserDto>.NotFound($"User {id} not found.")
                : ServiceResult<UserDto>.Ok(dto);
        }, $"retrieving user {id}");

    public Task<ServiceResult<UserDto>> CreateAsync(long tenantId, long actorUserId, CreateUserRequest request, FileUploadInput? profileImageFile = null, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var email = request.Email.Trim().ToLowerInvariant();
            if (await _repo.UserEmailExistsAsync(email, ct: ct))
                return ServiceResult<UserDto>.Conflict($"Email '{email}' is already registered.");

            var (includeSystemRoles, includeDeveloperRole) = await RoleVisibilityHelper.ResolveAsync(_repo, _currentUser, _memoryCache, ct);
            if (request.RoleIds is { Count: > 0 })
            {
                var (_, roleError) = await RoleVisibilityHelper.ValidateRequestedRolesAsync<UserDto>(
                    _repo, tenantId, request.RoleIds, includeSystemRoles, includeDeveloperRole, requireAtLeastOne: false, ct);
                if (roleError != null)
                    return roleError;
            }

            var uploadedUrls = new List<string>();
            try
            {
                var profileImageUrl = await MediaUploadHelper.ResolveCreateUrlAsync(
                    _cloudinary, profileImageFile, request.ProfileImageUrl, tenantId, "users", uploadedUrls, ct);

                var user = new User
                {
                    TenantId = tenantId,
                    Name = request.Name.Trim(),
                    Email = email,
                    PhoneNo = request.PhoneNo.Trim(),
                    AlternatePhoneNo = NormalizeOptional(request.AlternatePhoneNo),
                    Address = NormalizeOptional(request.Address),
                    ProfileImageUrl = profileImageUrl,
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password),
                    IsSystemUser = false,
                    IsActive = request.IsActive,
                    CreatedAt = DateTime.UtcNow,
                    CreatedBy = actorUserId
                };

                var created = await _repo.AddUserAsync(user, request.RoleIds, actorUserId, includeSystemRoles, includeDeveloperRole, ct);
                TramsCacheInvalidator.OnUserChanged(_memoryCache, tenantId, created.UserId);
                return ServiceResult<UserDto>.Created(MapUser(created), "User created successfully.");
            }
            catch
            {
                await MediaUploadHelper.CleanupUrlsAsync(_cloudinary, uploadedUrls, ct);
                throw;
            }
        }, "creating user");

    public Task<ServiceResult<UserDto>> UpdateAsync(long tenantId, long id, long actorUserId, UpdateUserRequest request, FileUploadInput? profileImageFile = null, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var user = await _repo.GetUserByIdAsync(tenantId, id, ct);
            if (user == null)
                return ServiceResult<UserDto>.NotFound($"User {id} not found.");

            var email = request.Email.Trim().ToLowerInvariant();
            if (await _repo.UserEmailExistsAsync(email, excludeUserId: id, ct: ct))
                return ServiceResult<UserDto>.Conflict($"Email '{email}' is already used by another user.");

            var (includeSystemRoles, includeDeveloperRole) = await RoleVisibilityHelper.ResolveAsync(_repo, _currentUser, _memoryCache, ct);
            if (request.RoleIds is { Count: > 0 })
            {
                var (_, roleError) = await RoleVisibilityHelper.ValidateRequestedRolesAsync<UserDto>(
                    _repo, tenantId, request.RoleIds, includeSystemRoles, includeDeveloperRole, requireAtLeastOne: false, ct);
                if (roleError != null)
                    return roleError;
            }

            var uploadedUrls = new List<string>();
            var urlsToDeleteOnSuccess = new List<string>();
            try
            {
                user.ProfileImageUrl = await MediaUploadHelper.ResolveUpdateUrlAsync(
                    _cloudinary, profileImageFile, request.ProfileImageUrl, user.ProfileImageUrl, tenantId, "users", uploadedUrls, urlsToDeleteOnSuccess, ct);
                user.Name = request.Name.Trim();
                user.Email = email;
                user.PhoneNo = request.PhoneNo.Trim();
                user.AlternatePhoneNo = NormalizeOptional(request.AlternatePhoneNo);
                user.Address = NormalizeOptional(request.Address);
                user.IsActive = request.IsActive;
                user.UpdatedAt = DateTime.UtcNow;
                user.UpdatedBy = actorUserId;

                if (!string.IsNullOrWhiteSpace(request.NewPassword))
                {
                    user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);
                }

                await _repo.UpdateUserAsync(user, request.RoleIds, actorUserId, includeSystemRoles, includeDeveloperRole, ct);
            }
            catch
            {
                await MediaUploadHelper.CleanupUrlsAsync(_cloudinary, uploadedUrls, ct);
                throw;
            }

            await MediaUploadHelper.CleanupUrlsAsync(_cloudinary, urlsToDeleteOnSuccess, ct);
            TramsCacheInvalidator.OnUserChanged(_memoryCache, tenantId, id);

            var reloaded = request.RoleIds != null
                ? (await _repo.GetUserByIdAsync(tenantId, id, ct) ?? user)
                : user;
            return ServiceResult<UserDto>.Ok(MapUser(reloaded), "User updated successfully.");
        }, $"updating user {id}");

    public Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var user = await _repo.GetUserByIdAsync(tenantId, id, ct);
            if (user == null)
                return ServiceResult<bool>.NotFound($"User {id} not found.");

            if (user.IsSystemUser)
                return ServiceResult<bool>.Conflict($"System user '{user.Name}' cannot be deleted.");

            await _repo.DeleteUserAsync(user, ct);
            TramsCacheInvalidator.OnUserChanged(_memoryCache, tenantId, id);
            return ServiceResult<bool>.Ok(true, "User deleted successfully.");
        }, $"deleting user {id}");

    private static UserDto MapUser(User u) => new()
    {
        UserId = u.UserId,
        TenantId = u.TenantId,
        Name = u.Name,
        Email = u.Email,
        PhoneNo = u.PhoneNo,
        AlternatePhoneNo = u.AlternatePhoneNo,
        Address = u.Address,
        ProfileImageUrl = u.ProfileImageUrl,
        IsSystemUser = u.IsSystemUser,
        IsActive = u.IsActive,
        CreatedAt = u.CreatedAt,
        Roles = u.UserRoleMappings
            .Where(m => m.IsActive && m.Role != null && m.Role.IsActive)
            .Select(m => new RoleSummaryDto { RoleId = m.RoleId, RoleName = m.Role!.RoleName })
            .ToList()
    };
}

internal static class RoleVisibilityHelper
{
    public static async Task<(bool IncludeSystemRoles, bool IncludeDeveloperRole)> ResolveAsync(
        IIdentityRepository repo,
        ICurrentUser currentUser,
        IMemoryCache memoryCache,
        CancellationToken ct)
    {
        var includeDeveloperRole = currentUser.IsSystemUser || currentUser.IsInRole("Developer");
        if (includeDeveloperRole)
            return (true, true);

        if (!currentUser.UserId.HasValue)
            return (false, false);

        var userId = currentUser.UserId.Value;
        var cacheKey = CacheKeys.UserHasSystemRole(userId);
        if (memoryCache.TryGetValue(cacheKey, out bool hasSystemRole))
            return (hasSystemRole, false);

        hasSystemRole = await repo.UserHasSystemRoleAsync(userId, ct);
        memoryCache.Set(cacheKey, hasSystemRole, TimeSpan.FromSeconds(60));
        return (hasSystemRole, false);
    }

    public static bool CanAccessRole(Role role, bool includeSystemRoles, bool includeDeveloperRole)
    {
        if (role.IsSystemRole && !includeSystemRoles)
            return false;
        if (string.Equals(role.RoleName, "Developer", StringComparison.OrdinalIgnoreCase) && !includeDeveloperRole)
            return false;
        return true;
    }

    public static List<long> CollectRoleIds(long? singleRoleId, IReadOnlyList<long>? roleIds)
    {
        var combined = new List<long>();
        if (roleIds != null)
            combined.AddRange(roleIds.Where(id => id > 0));
        if (singleRoleId is > 0)
            combined.Add(singleRoleId.Value);
        return combined.Distinct().ToList();
    }

    public static async Task<(IReadOnlyList<long> ValidRoleIds, ServiceResult<T>? Error)> ValidateRequestedRolesAsync<T>(
        IIdentityRepository repo,
        long tenantId,
        IReadOnlyList<long> requestedRoleIds,
        bool includeSystemRoles,
        bool includeDeveloperRole,
        bool requireAtLeastOne,
        CancellationToken ct)
    {
        var ids = requestedRoleIds.Where(id => id > 0).Distinct().ToList();
        if (ids.Count == 0)
        {
            return requireAtLeastOne
                ? (ids, ServiceResult<T>.BadRequest("Select at least one role."))
                : (ids, null);
        }

        var roles = await repo.GetRolesByIdsAsync(tenantId, ids, ct);
        if (roles.Count != ids.Count)
            return (ids, ServiceResult<T>.NotFound("One or more selected roles were not found."));

        var inactiveRole = roles.FirstOrDefault(r => !r.IsActive);
        if (inactiveRole != null)
            return (ids, ServiceResult<T>.BadRequest($"Role '{inactiveRole.RoleName}' is inactive and cannot be assigned."));

        var restrictedRole = roles.FirstOrDefault(r => !CanAccessRole(r, includeSystemRoles, includeDeveloperRole));
        if (restrictedRole != null)
            return (ids, ServiceResult<T>.Forbidden($"You are not authorized to assign restricted role '{restrictedRole.RoleName}'."));

        return (ids, null);
    }
}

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

public class DriverService : BaseService, IDriverService
{
    private readonly IIdentityRepository _repo;
    private readonly ICloudinaryService _cloudinary;
    private readonly IMemoryCache _memoryCache;

    public DriverService(
        IIdentityRepository repo,
        ICloudinaryService cloudinary,
        IMemoryCache memoryCache,
        ILogger<DriverService> logger) : base(logger)
    {
        _repo = repo;
        _cloudinary = cloudinary;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<PagedResultDto<DriverOperatorDto>>> GetAllAsync(long tenantId, DriverFilterDto filter, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var suffix = $"a{filter.IsActive}:p{filter.NormalizedPageNumber}:s{filter.NormalizedPageSize}:q{filter.NormalizedSearch}";
            var paged = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.Drivers,
                tenantId,
                async () =>
                {
                    var (items, total) = await _repo.GetPagedDriversAsync(tenantId, filter, ct);
                    return PagedResultDto<DriverOperatorDto>.Create(items.Select(d => MapDriver(d)).ToList(), total, filter.NormalizedPageNumber, filter.NormalizedPageSize);
                },
                VersionedCacheHelper.ResolveQueryTtl(filter.NormalizedSearch, VersionedCacheHelper.SignedReadTtl),
                suffix);

            return ServiceResult<PagedResultDto<DriverOperatorDto>>.Ok(paged);
        }, "retrieving drivers");

    public Task<ServiceResult<DriverOperatorDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var dto = await VersionedCacheHelper.GetOrCreateNullableAsync(
                _memoryCache,
                CacheScopes.Drivers,
                tenantId,
                async () =>
                {
                    var entity = await _repo.GetDriverByIdAsync(tenantId, id, ct);
                    return entity == null ? null : MapDriver(entity);
                },
                VersionedCacheHelper.SignedReadTtl,
                $"id:{id}");

            return dto == null
                ? ServiceResult<DriverOperatorDto>.NotFound($"Driver profile {id} not found.")
                : ServiceResult<DriverOperatorDto>.Ok(dto);
        }, $"retrieving driver {id}");

    public Task<ServiceResult<DriverOperatorDto>> CreateAsync(long tenantId, long actorUserId, CreateDriverOperatorRequest request, DriverMediaFiles? files = null, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var check = await _repo.GetDriverCreationCheckAsync(tenantId, request.UserId, ct);
            if (!check.UserExists)
                return ServiceResult<DriverOperatorDto>.NotFound($"User {request.UserId} not found in tenant.");

            if (check.DriverAlreadyExists)
                return ServiceResult<DriverOperatorDto>.Conflict($"User '{check.UserName}' already has a driver profile.");

            var uploadedUrls = new List<string>();
            try
            {
                var urls = await MediaUploadHelper.ResolveCreateUrlsBatchAsync(
                    _cloudinary,
                    tenantId,
                    [
                        (files?.LicenseFront, request.LicenseFrontUrl, "drivers"),
                        (files?.LicenseBack, request.LicenseBackUrl, "drivers")
                    ],
                    uploadedUrls,
                    ct);

                var entity = new DriverOperatorDetail
                {
                    TenantId = tenantId,
                    UserId = request.UserId,
                    LicenseNo = NormalizeOptional(request.LicenseNo),
                    LicenseExpiryDate = request.LicenseExpiryDate,
                    LicenseFrontUrl = urls[0],
                    LicenseBackUrl = urls[1],
                    ExperienceYears = request.ExperienceYears,
                    Specialization = NormalizeOptional(request.Specialization),
                    IsActive = request.IsActive,
                    CreatedAt = DateTime.UtcNow,
                    CreatedBy = actorUserId
                };

                var created = await _repo.AddDriverWithoutReloadAsync(entity, ct);
                TramsCacheInvalidator.OnDriverChanged(_memoryCache, tenantId);
                return ServiceResult<DriverOperatorDto>.Created(MapDriver(created, check), "Driver profile created successfully.");
            }
            catch
            {
                await MediaUploadHelper.CleanupUrlsAsync(_cloudinary, uploadedUrls, ct);
                throw;
            }
        }, "creating driver profile");

    public Task<ServiceResult<DriverOperatorDto>> UpdateAsync(long tenantId, long id, UpdateDriverOperatorRequest request, DriverMediaFiles? files = null, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetDriverByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<DriverOperatorDto>.NotFound($"Driver profile {id} not found.");

            var uploadedUrls = new List<string>();
            var urlsToDeleteOnSuccess = new List<string>();
            try
            {
                var urls = await MediaUploadHelper.ResolveUpdateUrlsBatchAsync(
                    _cloudinary,
                    tenantId,
                    [
                        (files?.LicenseFront, request.LicenseFrontUrl, entity.LicenseFrontUrl, "drivers"),
                        (files?.LicenseBack, request.LicenseBackUrl, entity.LicenseBackUrl, "drivers")
                    ],
                    uploadedUrls,
                    urlsToDeleteOnSuccess,
                    ct);

                entity.LicenseFrontUrl = urls[0];
                entity.LicenseBackUrl = urls[1];
                entity.LicenseNo = NormalizeOptional(request.LicenseNo);
                entity.LicenseExpiryDate = request.LicenseExpiryDate;
                entity.ExperienceYears = request.ExperienceYears;
                entity.Specialization = NormalizeOptional(request.Specialization);
                entity.IsActive = request.IsActive;

                await _repo.UpdateDriverAsync(entity, ct);
                TramsCacheInvalidator.OnDriverChanged(_memoryCache, tenantId);
            }
            catch
            {
                await MediaUploadHelper.CleanupUrlsAsync(_cloudinary, uploadedUrls, ct);
                throw;
            }

            await MediaUploadHelper.CleanupUrlsAsync(_cloudinary, urlsToDeleteOnSuccess, ct);
            return ServiceResult<DriverOperatorDto>.Ok(MapDriver(entity), "Driver profile updated successfully.");
        }, $"updating driver profile {id}");

    public Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetDriverByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<bool>.NotFound($"Driver profile {id} not found.");

            entity.IsDelete = true;
            entity.IsActive = false;
            await _repo.UpdateDriverAsync(entity, ct);
            TramsCacheInvalidator.OnDriverChanged(_memoryCache, tenantId);
            return ServiceResult<bool>.Ok(true, "Driver profile deleted successfully.");
        }, $"deleting driver profile {id}");

    private DriverOperatorDto MapDriver(DriverOperatorDetail d, DriverCreationCheckResult? check = null) => new()
    {
        DriverOperatorId = d.DriverOperatorId,
        TenantId = d.TenantId,
        UserId = d.UserId,
        DriverName = check?.UserName ?? d.User?.Name,
        DriverEmail = check?.UserEmail ?? d.User?.Email,
        DriverPhone = check?.UserPhoneNo ?? d.User?.PhoneNo,
        LicenseNo = d.LicenseNo,
        LicenseExpiryDate = d.LicenseExpiryDate,
        LicenseFrontUrl = _cloudinary.GetAccessibleUrl(d.LicenseFrontUrl),
        LicenseBackUrl = _cloudinary.GetAccessibleUrl(d.LicenseBackUrl),
        ExperienceYears = d.ExperienceYears,
        Specialization = d.Specialization,
        IsActive = d.IsActive,
        CreatedAt = d.CreatedAt
    };
}
