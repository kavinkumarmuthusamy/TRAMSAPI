using System.Security.Cryptography;
using System.Text;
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

public class AuthService : BaseService, IAuthService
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

    public Task<ServiceResult<bool>> ForgotPasswordAsync(
        ForgotPasswordRequestDto request,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(async () =>
        {
            var email = request.Email.Trim().ToLowerInvariant();
            var user = await _authRepository.GetUserByEmailAsync(email, cancellationToken);

            if (user == null)
            {
                return ServiceResult<bool>.Ok(true, "If an account exists with this email, an OTP has been sent.");
            }

            if (!user.IsActive)
            {
                return ServiceResult<bool>.BadRequest("Account is inactive. Please verify your email or contact your administrator.");
            }

            var recentOtp = await _authRepository.GetLatestOtpAsync(user.UserId, Purpose.RESET_PASSWORD, cancellationToken);
            if (recentOtp != null)
            {
                var elapsed = DateTime.UtcNow - recentOtp.CreatedAt;
                if (elapsed < TimeSpan.FromSeconds(OtpCooldownSeconds))
                {
                    var remaining = Math.Max(1, (int)(TimeSpan.FromSeconds(OtpCooldownSeconds) - elapsed).TotalSeconds);
                    var reason = recentOtp.AttemptCount >= MaxOtpAttempts
                        ? $"Too many failed attempts. Please wait {remaining} second(s) before requesting a new OTP."
                        : !recentOtp.IsVerified
                            ? $"An OTP was recently sent. Please wait {remaining} second(s) before requesting a new code."
                            : null;

                    if (reason != null)
                    {
                        return ServiceResult<bool>.BadRequest(reason);
                    }
                }
            }

            var otpCode = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
            var otpEntity = new UserOtpVerification
            {
                UserId = user.UserId,
                OtpHash = BCrypt.Net.BCrypt.HashPassword(otpCode),
                Purpose = Purpose.RESET_PASSWORD,
                IsVerified = false,
                AttemptCount = 0,
                CreatedAt = DateTime.UtcNow
            };

            await _authRepository.SaveOtpAsync(otpEntity, cancellationToken);

            var destination = !string.IsNullOrWhiteSpace(user.Email) ? user.Email : user.PhoneNo;
            var emailSent = await _notificationService.SendOtpAsync(destination, otpCode, Purpose.RESET_PASSWORD);
            if (!emailSent)
            {
                return ServiceResult<bool>.ServiceUnavailable(
                    "Unable to deliver the password reset OTP email right now. Please check your connection or try again in a few moments.");
            }

            return ServiceResult<bool>.Ok(true, $"OTP has been sent successfully to {MaskEmail(destination)}.");
        }, "processing forgot password request");

    public Task<ServiceResult<VerifyOtpResponseDto>> VerifyOtpAsync(
        VerifyOtpRequestDto request,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(async () =>
        {
            var email = request.Email.Trim().ToLowerInvariant();
            var user = await _authRepository.GetUserByEmailAsync(email, cancellationToken);

            if (user == null)
            {
                return ServiceResult<VerifyOtpResponseDto>.BadRequest("Invalid request. Please try again.");
            }

            var latestOtp = await _authRepository.GetLatestOtpAsync(user.UserId, request.Purpose, cancellationToken);
            if (latestOtp == null)
            {
                return ServiceResult<VerifyOtpResponseDto>.BadRequest("No active OTP request found. Please request a new OTP.");
            }

            if (latestOtp.IsVerified)
            {
                return ServiceResult<VerifyOtpResponseDto>.BadRequest("This OTP has already been verified.");
            }

            if (latestOtp.AttemptCount >= MaxOtpAttempts)
            {
                return ServiceResult<VerifyOtpResponseDto>.BadRequest(
                    "Too many failed attempts. This OTP has been invalidated. Please request a new one.");
            }

            if (DateTime.UtcNow - latestOtp.CreatedAt > TimeSpan.FromMinutes(OtpValidityMinutes))
            {
                return ServiceResult<VerifyOtpResponseDto>.BadRequest("OTP has expired. Please request a new OTP.");
            }

            if (!BCrypt.Net.BCrypt.Verify(request.OtpCode, latestOtp.OtpHash))
            {
                latestOtp.AttemptCount++;
                await _authRepository.UpdateOtpAsync(latestOtp, cancellationToken);
                var remaining = Math.Max(0, MaxOtpAttempts - latestOtp.AttemptCount);
                return ServiceResult<VerifyOtpResponseDto>.BadRequest($"Invalid OTP. {remaining} attempt(s) remaining.");
            }

            latestOtp.IsVerified = true;
            await _authRepository.UpdateOtpAsync(latestOtp, cancellationToken);

            var resetToken = GenerateResetToken(user.UserId, latestOtp.OtpId);
            return ServiceResult<VerifyOtpResponseDto>.Ok(new VerifyOtpResponseDto
            {
                Verified = true,
                ResetToken = resetToken
            }, "OTP verified successfully.");
        }, "verifying OTP code");

    public Task<ServiceResult<bool>> ResetPasswordAsync(
        ResetPasswordRequestDto request,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(async () =>
        {
            var email = request.Email.Trim().ToLowerInvariant();
            var user = await _authRepository.GetUserByEmailAsync(email, cancellationToken);

            if (user == null)
            {
                return ServiceResult<bool>.BadRequest("Invalid request.");
            }

            var (isValidToken, userId, otpId) = ValidateResetToken(request.ResetToken);
            if (!isValidToken || userId != user.UserId)
            {
                return ServiceResult<bool>.BadRequest("Invalid or tampered reset token.");
            }

            var latestOtp = await _authRepository.GetLatestOtpAsync(user.UserId, Purpose.RESET_PASSWORD, cancellationToken);
            if (latestOtp == null || latestOtp.OtpId != otpId || !latestOtp.IsVerified || latestOtp.AttemptCount >= MaxOtpAttempts)
            {
                return ServiceResult<bool>.BadRequest("Reset session has expired or already been used. Please request a new OTP.");
            }

            if (request.NewPassword != request.ConfirmPassword)
            {
                return ServiceResult<bool>.BadRequest("New password and confirmation password do not match.");
            }

            var newPasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);
            var updated = await _authRepository.UpdatePasswordAsync(user.UserId, newPasswordHash, cancellationToken);
            if (!updated)
            {
                return ServiceResult<bool>.InternalServerError("Failed to update password. Please try again.");
            }

            latestOtp.AttemptCount = MaxOtpAttempts;
            await _authRepository.UpdateOtpAsync(latestOtp, cancellationToken);
            _memoryCache.Remove(CacheKeys.ActiveUserStatus(user.UserId));
            TramsCacheInvalidator.OnUserChanged(_memoryCache, user.TenantId, user.UserId);

            return ServiceResult<bool>.Ok(true, "Password has been reset successfully. You can now log in with your new password.");
        }, "resetting password");

    public Task<ServiceResult<bool>> ChangePasswordAsync(long userId, ChangePasswordRequestDto request, CancellationToken cancellationToken = default) =>
        ExecuteAsync(async () =>
        {
            if (request.NewPassword != request.ConfirmPassword)
            {
                return ServiceResult<bool>.BadRequest("New password and confirmation password do not match.");
            }

            if (request.CurrentPassword == request.NewPassword)
            {
                return ServiceResult<bool>.BadRequest("New password must be different from your current password.");
            }

            var user = await _authRepository.GetUserByIdAsync(userId, cancellationToken);
            if (user == null || user.IsDelete || !user.IsActive)
            {
                return ServiceResult<bool>.Unauthorized("Your account is inactive or no longer exists.");
            }

            if (!BCrypt.Net.BCrypt.Verify(request.CurrentPassword, user.PasswordHash))
            {
                return ServiceResult<bool>.BadRequest("Current password is incorrect.");
            }

            var newHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);
            var updated = await _authRepository.UpdatePasswordAsync(user.UserId, newHash, cancellationToken);
            if (!updated)
            {
                return ServiceResult<bool>.InternalServerError("Failed to update password. Please try again.");
            }

            _memoryCache.Remove(CacheKeys.ActiveUserStatus(user.UserId));
            TramsCacheInvalidator.OnUserChanged(_memoryCache, user.TenantId, user.UserId);
            return ServiceResult<bool>.Ok(true, "Password updated successfully.");
        }, "changing password");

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

    private string GenerateResetToken(long userId, long otpId)
    {
        var payload = $"{userId}:{otpId}:{DateTime.UtcNow.Ticks}";
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(_resetTokenSecret));
        var hash = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(payload)));
        return Convert.ToBase64String(Encoding.UTF8.GetBytes($"{payload}:{hash}"));
    }

    private (bool IsValid, long UserId, long OtpId) ValidateResetToken(string resetToken)
    {
        try
        {
            var rawToken = Encoding.UTF8.GetString(Convert.FromBase64String(resetToken));
            var parts = rawToken.Split(':');
            if (parts.Length != 4) return (false, 0, 0);

            var userId = long.Parse(parts[0]);
            var otpId = long.Parse(parts[1]);
            var ticks = long.Parse(parts[2]);
            var providedHash = parts[3];

            var payload = $"{userId}:{otpId}:{ticks}";
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(_resetTokenSecret));
            var computedHash = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(payload)));

            if (!CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(computedHash),
                    Encoding.UTF8.GetBytes(providedHash)))
            {
                return (false, 0, 0);
            }

            var tokenTime = new DateTime(ticks, DateTimeKind.Utc);
            if (DateTime.UtcNow - tokenTime > TimeSpan.FromMinutes(15))
            {
                return (false, 0, 0);
            }

            return (true, userId, otpId);
        }
        catch
        {
            return (false, 0, 0);
        }
    }

    private static string MaskEmail(string email)
    {
        if (email.Contains('@'))
        {
            var parts = email.Split('@');
            var name = parts[0];
            var domain = parts[1];
            var maskedName = name.Length <= 2
                ? name[0] + "*"
                : name[0] + new string('*', Math.Min(name.Length - 2, 6)) + name[^1];
            return $"{maskedName}@{domain}";
        }

        return email.Length <= 4
            ? "****"
            : new string('*', email.Length - 4) + email[^4..];
    }
}
