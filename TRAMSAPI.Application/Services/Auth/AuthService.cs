using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Auth;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public partial class AuthService : BaseService, IAuthService
{
    private const int OtpValidityMinutes = 5;
    private const int MaxOtpAttempts = 3;
    private const int OtpCooldownSeconds = 120;

    private readonly IAuthRepository _authRepository;
    private readonly IJwtTokenGenerator _jwtTokenGenerator;
    private readonly IOtpNotificationService _notificationService;
    private readonly ICurrentUser _currentUser;
    private readonly IMemoryCache _memoryCache;
    private readonly IBackgroundWriteQueue? _backgroundWriteQueue;
    private readonly string _resetTokenSecret;

    public AuthService(
        IAuthRepository authRepository,
        IJwtTokenGenerator jwtTokenGenerator,
        IOtpNotificationService notificationService,
        ICurrentUser currentUser,
        IMemoryCache memoryCache,
        IConfiguration configuration,
        ILogger<AuthService> logger,
        IBackgroundWriteQueue? backgroundWriteQueue = null) : base(logger)
    {
        _authRepository = authRepository;
        _jwtTokenGenerator = jwtTokenGenerator;
        _notificationService = notificationService;
        _currentUser = currentUser;
        _memoryCache = memoryCache;
        _backgroundWriteQueue = backgroundWriteQueue;
        _resetTokenSecret = configuration["JwtSettings:ResetTokenSecret"]
            ?? configuration["JwtSettings:Secret"]
            ?? "TRAMS_RESET_PWD_SECRET_SALT_2026_DEFAULT";
    }

    public Task<ServiceResult<LoginResponseDto>> LoginAsync(
        LoginRequestDto request,
        string? ipAddress = null,
        string? deviceInfo = null,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(async () =>
        {
            var email = request.Email.Trim().ToLowerInvariant();
            var user = await _authRepository.GetUserByEmailAsync(email, cancellationToken);

            if (user == null)
            {
                await RecordHistoryAsync(null, null, EventType.FAILED_LOGIN, ipAddress, deviceInfo, cancellationToken);
                return ServiceResult<LoginResponseDto>.Unauthorized("Invalid email or password.");
            }

            if (!BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
            {
                await RecordHistoryAsync(user.TenantId, user.UserId, EventType.FAILED_LOGIN, ipAddress, deviceInfo, cancellationToken);
                return ServiceResult<LoginResponseDto>.Unauthorized("Invalid email or password.");
            }

            if (!user.IsActive || (user.Tenant != null && !user.Tenant.IsActive))
            {
                await RecordHistoryAsync(user.TenantId, user.UserId, EventType.FAILED_LOGIN, ipAddress, deviceInfo, cancellationToken);
                return ServiceResult<LoginResponseDto>.Unauthorized(
                    "Your account or organization is inactive or pending email verification.");
            }

            var activeMappings = user.UserRoleMappings
                .Where(urm => urm.IsActive && urm.Role != null && urm.Role.IsActive)
                .ToList();

            var roleNames = activeMappings
                .Select(urm => urm.Role!.RoleName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var roleIds = activeMappings
                .Select(urm => urm.RoleId)
                .Distinct()
                .ToList();

            var (token, expiresAt) = _jwtTokenGenerator.GenerateToken(user, roleNames);
            var allowedMenus = await GetOrCacheAllowedMenusAsync(user.TenantId, user.UserId, roleIds, roleNames, user.IsSystemUser, cancellationToken);

            _memoryCache.Set(
                CacheKeys.ActiveUserStatus(user.UserId),
                new CachedAccountStatus(
                    user.TenantId,
                    user.IsActive && !user.IsDelete,
                    user.Tenant == null || (user.Tenant.IsActive && !user.Tenant.IsDelete)),
                TimeSpan.FromSeconds(60));
            await RecordHistoryAsync(user.TenantId, user.UserId, EventType.LOGIN, ipAddress, deviceInfo, cancellationToken);

            return ServiceResult<LoginResponseDto>.Ok(new LoginResponseDto
            {
                Token = token,
                TokenType = "Bearer",
                ExpiresAt = expiresAt,
                UserId = user.UserId,
                TenantId = user.TenantId,
                TenantName = user.Tenant?.BusinessName ?? string.Empty,
                TenantCode = user.Tenant?.TenantCode ?? string.Empty,
                Name = user.Name,
                Email = user.Email,
                PhoneNo = user.PhoneNo,
                ProfileImageUrl = user.ProfileImageUrl,
                IsSystemUser = user.IsSystemUser,
                IsActive = user.IsActive,
                Roles = roleNames,
                AllowedMenus = allowedMenus
            }, "Login successful.");
        }, "authenticating user");

    public Task<ServiceResult<bool>> LogoutAsync(CancellationToken cancellationToken = default) =>
        ExecuteAsync(async () =>
        {
            if (!_currentUser.UserId.HasValue)
            {
                return ServiceResult<bool>.Unauthorized("User context is missing.");
            }

            var userId = _currentUser.UserId.Value;
            var tenantId = _currentUser.TenantId;

            _memoryCache.Remove(CacheKeys.ActiveUserStatus(userId));
            if (tenantId.HasValue)
            {
                _memoryCache.Remove(CacheKeys.UserAllowedMenus(tenantId.Value, userId));
            }

            await RecordHistoryAsync(
                tenantId,
                userId,
                EventType.LOGOUT,
                _currentUser.IpAddress,
                _currentUser.DeviceInfo,
                cancellationToken);

            return ServiceResult<bool>.Ok(true, "Logged out successfully.");
        }, "logging out user");

    public Task<ServiceResult<CurrentUserProfileDto>> GetCurrentProfileAsync(CancellationToken cancellationToken = default) =>
        ExecuteAsync(async () =>
        {
            if (!_currentUser.UserId.HasValue || !_currentUser.TenantId.HasValue)
            {
                return ServiceResult<CurrentUserProfileDto>.Unauthorized("User context is missing.");
            }

            var userId = _currentUser.UserId.Value;
            var tenantId = _currentUser.TenantId.Value;
            var catalogVersion = VersionedCacheHelper.GetMenuCatalogVersion(_memoryCache);

            var profile = await VersionedCacheHelper.GetOrCreateNullableAsync(
                _memoryCache,
                CacheScopes.Users,
                tenantId,
                async () =>
                {
                    var user = await _authRepository.GetUserByIdAsync(userId, cancellationToken);
                    if (user == null || !user.IsActive || (user.Tenant != null && !user.Tenant.IsActive))
                        return null;

                    var activeMappings = user.UserRoleMappings
                        .Where(urm => urm.IsActive && urm.Role != null && urm.Role.IsActive)
                        .ToList();

                    var roleNames = activeMappings.Select(m => m.Role!.RoleName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    var roleIds = activeMappings.Select(m => m.RoleId).Distinct().ToList();
                    var allowedMenus = await GetOrCacheAllowedMenusAsync(user.TenantId, user.UserId, roleIds, roleNames, user.IsSystemUser, cancellationToken);

                    return new CurrentUserProfileDto
                    {
                        UserId = user.UserId,
                        TenantId = user.TenantId,
                        TenantName = user.Tenant?.BusinessName ?? string.Empty,
                        TenantCode = user.Tenant?.TenantCode ?? string.Empty,
                        Name = user.Name,
                        Email = user.Email,
                        PhoneNo = user.PhoneNo,
                        AlternatePhoneNo = user.AlternatePhoneNo,
                        Address = user.Address,
                        ProfileImageUrl = user.ProfileImageUrl,
                        IsSystemUser = user.IsSystemUser,
                        IsActive = user.IsActive,
                        Roles = roleNames,
                        AllowedMenus = allowedMenus
                    };
                },
                VersionedCacheHelper.DefaultReadTtl,
                $"me:{userId}:mc{catalogVersion}");

            return profile == null
                ? ServiceResult<CurrentUserProfileDto>.Unauthorized("User account is unavailable.")
                : ServiceResult<CurrentUserProfileDto>.Ok(profile, "Profile retrieved successfully.");
        }, "loading current user profile");

    private sealed record CachedAllowedMenus(long CatalogVersion, List<AllowedMenuDto> Menus);

    private async Task<List<AllowedMenuDto>> GetOrCacheAllowedMenusAsync(
        long tenantId,
        long userId,
        IReadOnlyList<long> roleIds,
        IReadOnlyList<string> roleNames,
        bool isSystemUser,
        CancellationToken cancellationToken)
    {
        var catalogVersion = VersionedCacheHelper.GetMenuCatalogVersion(_memoryCache);
        var cacheKey = CacheKeys.UserAllowedMenus(tenantId, userId);
        if (_memoryCache.TryGetValue(cacheKey, out CachedAllowedMenus? cached) &&
            cached != null &&
            cached.CatalogVersion == catalogVersion)
        {
            return cached.Menus;
        }

        var menus = await _authRepository.GetAllowedMenusAsync(userId, tenantId, roleIds, roleNames, isSystemUser, cancellationToken);
        _memoryCache.Set(cacheKey, new CachedAllowedMenus(catalogVersion, menus), TimeSpan.FromMinutes(5));
        return menus;
    }

    private Task RecordHistoryAsync(
        long? tenantId,
        long? userId,
        EventType eventType,
        string? ipAddress,
        string? deviceInfo,
        CancellationToken cancellationToken)
    {
        var history = new UserLoginHistory
        {
            TenantId = tenantId,
            UserId = userId,
            EventType = eventType,
            EventTime = DateTime.UtcNow,
            IpAddress = ipAddress,
            DeviceInfo = deviceInfo
        };

        if (_backgroundWriteQueue != null)
        {
            _backgroundWriteQueue.EnqueueLoginHistory(history);
            return Task.CompletedTask;
        }

        return _authRepository.RecordLoginHistoryAsync(history, cancellationToken);
    }
}
