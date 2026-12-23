using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Identity;
using TRAMSAPI.Application.DTOs.Uploads;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Application.Services;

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
