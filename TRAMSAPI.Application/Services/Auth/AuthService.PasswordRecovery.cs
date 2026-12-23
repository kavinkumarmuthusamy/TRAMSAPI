using System.Security.Cryptography;
using System.Text;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Auth;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public partial class AuthService
{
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
