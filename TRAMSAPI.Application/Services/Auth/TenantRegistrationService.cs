using System.Security.Cryptography;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.TenantRegistration;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public class TenantRegistrationService : BaseService, ITenantRegistrationService
{
    private const int OtpValidityMinutes = 5;
    private const int OtpCooldownSeconds = 60;
    private const int MaxOtpAttempts = 3;

    private readonly ITenantRegistrationRepository _repository;
    private readonly IOtpNotificationService _notificationService;
    private readonly IMemoryCache _memoryCache;

    public TenantRegistrationService(
        ITenantRegistrationRepository repository,
        IOtpNotificationService notificationService,
        IMemoryCache memoryCache,
        ILogger<TenantRegistrationService> logger) : base(logger)
    {
        _repository = repository;
        _notificationService = notificationService;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<TenantRegistrationResponseDto>> RegisterTenantAsync(
        TenantRegistrationRequestDto request,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(async () =>
        {
            var companyEmail = request.CompanyEmail.Trim().ToLowerInvariant();
            var ownerEmail = request.OwnerEmail.Trim().ToLowerInvariant();

            var existingOwner = await _repository.GetOwnerByEmailAsync(ownerEmail, cancellationToken);
            if (existingOwner != null)
            {
                if (!existingOwner.IsActive)
                {
                    return ServiceResult<TenantRegistrationResponseDto>.Conflict(
                        "This owner email is registered and pending verification. Please enter your OTP or request a new verification code.");
                }

                return ServiceResult<TenantRegistrationResponseDto>.Conflict("This owner email is already registered.");
            }

            if (await _repository.CompanyEmailExistsAsync(companyEmail, cancellationToken))
            {
                return ServiceResult<TenantRegistrationResponseDto>.Conflict("This company email is already registered.");
            }

            var now = DateTime.UtcNow;
            var otpCode = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
            var otpHash = BCrypt.Net.BCrypt.HashPassword(otpCode);

            // Create organization and owner user in DB as inactive until email OTP is verified.
            var tenant = new TenantMaster
            {
                BusinessName = request.BusinessName.Trim(),
                CompanyEmail = companyEmail,
                CompanyPhoneNo = request.CompanyPhoneNo.Trim(),
                IsActive = false,
                CreatedAt = now
            };

            var owner = new User
            {
                Name = request.OwnerName.Trim(),
                Email = ownerEmail,
                PhoneNo = request.OwnerPhoneNo.Trim(),
                AlternatePhoneNo = NormalizeOptional(request.AlternatePhoneNo),
                Address = NormalizeOptional(request.Address),
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password),
                IsSystemUser = false,
                IsActive = false,
                CreatedAt = now
            };

            var userRoleMapping = new UserRoleMapping
            {
                IsActive = true,
                CreatedAt = now
            };

            var otpVerification = new UserOtpVerification
            {
                OtpHash = otpHash,
                Purpose = Purpose.VERIFY_EMAIL,
                IsVerified = false,
                AttemptCount = 0,
                CreatedAt = now
            };

            await _repository.RegisterAsync(tenant, owner, userRoleMapping, otpVerification, cancellationToken);
            TramsCacheInvalidator.OnTenantChanged(_memoryCache, tenant.TenantId);
            TramsCacheInvalidator.OnUserChanged(_memoryCache, tenant.TenantId, owner.UserId);

            var emailSent = await _notificationService.SendOtpAsync(ownerEmail, otpCode, Purpose.VERIFY_EMAIL);

            // Cache OTP verification state in memory so verification reads fast without round-trips.
            CacheOtpContext(new CachedTenantVerificationOtp
            {
                TenantId = tenant.TenantId,
                TenantCode = tenant.TenantCode,
                BusinessName = tenant.BusinessName,
                UserId = owner.UserId,
                OwnerEmail = ownerEmail,
                OtpId = otpVerification.OtpId,
                OtpHash = otpHash,
                AttemptCount = 0,
                CreatedAtUtc = now,
                LastSentAtUtc = now,
                EmailDelivered = emailSent
            });

            var message = emailSent
                ? "Organization created successfully. Please check your email for the 6-digit verification OTP to activate your account."
                : "Organization created, but sending the verification email failed or timed out. Please click 'Resend OTP' below to try again.";

            return ServiceResult<TenantRegistrationResponseDto>.Created(new TenantRegistrationResponseDto
            {
                TenantId = tenant.TenantId,
                TenantCode = tenant.TenantCode,
                BusinessName = tenant.BusinessName,
                UserId = owner.UserId,
                OwnerEmail = ownerEmail,
                VerificationRequired = true,
                IsActive = false,
                OtpExpirySeconds = OtpValidityMinutes * 60
            }, message);
        }, "registering the organization");

    public Task<ServiceResult<VerifyTenantEmailResponseDto>> VerifyTenantEmailAsync(
        VerifyTenantEmailRequestDto request,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(async () =>
        {
            var email = request.Email.Trim().ToLowerInvariant();
            var cacheKey = CacheKeys.TenantRegistrationOtp(email);

            _memoryCache.TryGetValue(cacheKey, out CachedTenantVerificationOtp? cached);

            long tenantId;
            long userId;
            string tenantCode;
            string businessName;
            UserOtpVerification? dbOtp = null;

            if (cached != null)
            {
                if (cached.AttemptCount >= MaxOtpAttempts)
                {
                    return ServiceResult<VerifyTenantEmailResponseDto>.BadRequest(
                        "Too many failed attempts. Please request a new verification OTP.");
                }

                if (DateTime.UtcNow - cached.CreatedAtUtc > TimeSpan.FromMinutes(OtpValidityMinutes))
                {
                    return ServiceResult<VerifyTenantEmailResponseDto>.BadRequest(
                        "Verification OTP has expired. Please request a new OTP.");
                }

                if (!BCrypt.Net.BCrypt.Verify(request.OtpCode, cached.OtpHash))
                {
                    cached.AttemptCount++;
                    CacheOtpContext(cached);

                    dbOtp = await _repository.GetLatestEmailVerificationOtpAsync(cached.UserId, cancellationToken);
                    if (dbOtp != null)
                    {
                        dbOtp.AttemptCount = cached.AttemptCount;
                        await _repository.UpdateOtpAsync(dbOtp, cancellationToken);
                    }

                    var remaining = Math.Max(0, MaxOtpAttempts - cached.AttemptCount);
                    return ServiceResult<VerifyTenantEmailResponseDto>.BadRequest(
                        $"Invalid OTP code. {remaining} attempt(s) remaining.");
                }

                tenantId = cached.TenantId;
                userId = cached.UserId;
                tenantCode = cached.TenantCode;
                businessName = cached.BusinessName;
            }
            else
            {
                // Fallback to durable database record if cache entry expired or app restarted
                var owner = await _repository.GetOwnerByEmailAsync(email, cancellationToken);
                if (owner == null || owner.Tenant == null)
                {
                    return ServiceResult<VerifyTenantEmailResponseDto>.NotFound(
                        "No registration found for this email address.");
                }

                if (owner.IsActive && owner.Tenant.IsActive)
                {
                    return ServiceResult<VerifyTenantEmailResponseDto>.Ok(new VerifyTenantEmailResponseDto
                    {
                        Verified = true,
                        TenantId = owner.TenantId,
                        TenantCode = owner.Tenant.TenantCode,
                        BusinessName = owner.Tenant.BusinessName,
                        UserId = owner.UserId,
                        OwnerEmail = email
                    }, "Your organization account is already verified and active.");
                }

                dbOtp = await _repository.GetLatestEmailVerificationOtpAsync(owner.UserId, cancellationToken);
                if (dbOtp == null)
                {
                    return ServiceResult<VerifyTenantEmailResponseDto>.BadRequest(
                        "No active verification OTP found. Please request a new OTP.");
                }

                if (dbOtp.IsVerified)
                {
                    return ServiceResult<VerifyTenantEmailResponseDto>.BadRequest("This OTP has already been used.");
                }

                if (dbOtp.AttemptCount >= MaxOtpAttempts)
                {
                    return ServiceResult<VerifyTenantEmailResponseDto>.BadRequest(
                        "Too many failed attempts. Please request a new verification OTP.");
                }

                if (DateTime.UtcNow - dbOtp.CreatedAt > TimeSpan.FromMinutes(OtpValidityMinutes))
                {
                    return ServiceResult<VerifyTenantEmailResponseDto>.BadRequest(
                        "Verification OTP has expired. Please request a new OTP.");
                }

                if (!BCrypt.Net.BCrypt.Verify(request.OtpCode, dbOtp.OtpHash))
                {
                    dbOtp.AttemptCount++;
                    await _repository.UpdateOtpAsync(dbOtp, cancellationToken);

                    var remaining = Math.Max(0, MaxOtpAttempts - dbOtp.AttemptCount);
                    return ServiceResult<VerifyTenantEmailResponseDto>.BadRequest(
                        $"Invalid OTP code. {remaining} attempt(s) remaining.");
                }

                tenantId = owner.TenantId;
                userId = owner.UserId;
                tenantCode = owner.Tenant.TenantCode;
                businessName = owner.Tenant.BusinessName;
            }

            await _repository.ActivateTenantAndOwnerAsync(
                tenantId,
                userId,
                cached?.OtpId ?? dbOtp?.OtpId,
                cancellationToken);

            _memoryCache.Remove(cacheKey);
            TramsCacheInvalidator.OnTenantChanged(_memoryCache, tenantId);
            TramsCacheInvalidator.OnUserChanged(_memoryCache, tenantId, userId);

            return ServiceResult<VerifyTenantEmailResponseDto>.Ok(new VerifyTenantEmailResponseDto
            {
                Verified = true,
                TenantId = tenantId,
                TenantCode = tenantCode,
                BusinessName = businessName,
                UserId = userId,
                OwnerEmail = email
            }, "Email verified successfully! Your organization account is now active.");
        }, "verifying organization email");

    public Task<ServiceResult<TenantRegistrationResponseDto>> ResendVerificationOtpAsync(
        ResendTenantOtpRequestDto request,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(async () =>
        {
            var email = request.Email.Trim().ToLowerInvariant();
            var cacheKey = CacheKeys.TenantRegistrationOtp(email);

            if (_memoryCache.TryGetValue(cacheKey, out CachedTenantVerificationOtp? cached) && cached != null && cached.EmailDelivered)
            {
                var elapsed = DateTime.UtcNow - cached.LastSentAtUtc;
                if (elapsed < TimeSpan.FromSeconds(OtpCooldownSeconds))
                {
                    var waitSeconds = Math.Max(1, (int)(TimeSpan.FromSeconds(OtpCooldownSeconds) - elapsed).TotalSeconds);
                    return ServiceResult<TenantRegistrationResponseDto>.BadRequest(
                        $"Please wait {waitSeconds} second(s) before requesting a new OTP.");
                }
            }

            var owner = await _repository.GetOwnerByEmailAsync(email, cancellationToken);
            if (owner == null || owner.Tenant == null)
            {
                return ServiceResult<TenantRegistrationResponseDto>.NotFound(
                    "No registration found for this email address.");
            }

            if (owner.IsActive && owner.Tenant.IsActive)
            {
                return ServiceResult<TenantRegistrationResponseDto>.Conflict(
                    "This account is already verified and active. You can log in directly.");
            }

            if (cached == null || cached.EmailDelivered)
            {
                var latestOtp = await _repository.GetLatestEmailVerificationOtpAsync(owner.UserId, cancellationToken);
                if (latestOtp != null)
                {
                    var elapsedDb = DateTime.UtcNow - latestOtp.CreatedAt;
                    if (elapsedDb < TimeSpan.FromSeconds(OtpCooldownSeconds))
                    {
                        var waitSeconds = Math.Max(1, (int)(TimeSpan.FromSeconds(OtpCooldownSeconds) - elapsedDb).TotalSeconds);
                        return ServiceResult<TenantRegistrationResponseDto>.BadRequest(
                            $"Please wait {waitSeconds} second(s) before requesting a new OTP.");
                    }
                }
            }

            var now = DateTime.UtcNow;
            var otpCode = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
            var otpHash = BCrypt.Net.BCrypt.HashPassword(otpCode);

            var otpVerification = new UserOtpVerification
            {
                UserId = owner.UserId,
                OtpHash = otpHash,
                Purpose = Purpose.VERIFY_EMAIL,
                IsVerified = false,
                AttemptCount = 0,
                CreatedAt = now
            };

            await _repository.SaveEmailVerificationOtpAsync(otpVerification, cancellationToken);

            var emailSent = await _notificationService.SendOtpAsync(email, otpCode, Purpose.VERIFY_EMAIL);
            if (!emailSent)
            {
                CacheOtpContext(new CachedTenantVerificationOtp
                {
                    TenantId = owner.TenantId,
                    TenantCode = owner.Tenant.TenantCode,
                    BusinessName = owner.Tenant.BusinessName,
                    UserId = owner.UserId,
                    OwnerEmail = email,
                    OtpId = otpVerification.OtpId,
                    OtpHash = otpHash,
                    AttemptCount = 0,
                    CreatedAtUtc = now,
                    LastSentAtUtc = now,
                    EmailDelivered = false
                });
                return ServiceResult<TenantRegistrationResponseDto>.ServiceUnavailable(
                    "We could not deliver the verification OTP email right now. Please try clicking 'Resend OTP' again in a few moments.");
            }

            CacheOtpContext(new CachedTenantVerificationOtp
            {
                TenantId = owner.TenantId,
                TenantCode = owner.Tenant.TenantCode,
                BusinessName = owner.Tenant.BusinessName,
                UserId = owner.UserId,
                OwnerEmail = email,
                OtpId = otpVerification.OtpId,
                OtpHash = otpHash,
                AttemptCount = 0,
                CreatedAtUtc = now,
                LastSentAtUtc = now,
                EmailDelivered = true
            });

            return ServiceResult<TenantRegistrationResponseDto>.Ok(new TenantRegistrationResponseDto
            {
                TenantId = owner.TenantId,
                TenantCode = owner.Tenant.TenantCode,
                BusinessName = owner.Tenant.BusinessName,
                UserId = owner.UserId,
                OwnerEmail = email,
                VerificationRequired = true,
                IsActive = false,
                OtpExpirySeconds = OtpValidityMinutes * 60
            }, "A new verification OTP has been sent to your email address.");
        }, "resending verification OTP");

    private void CacheOtpContext(CachedTenantVerificationOtp context)
    {
        _memoryCache.Set(
            CacheKeys.TenantRegistrationOtp(context.OwnerEmail),
            context,
            new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(15)
            });
    }

    private sealed class CachedTenantVerificationOtp
    {
        public long TenantId { get; init; }
        public string TenantCode { get; init; } = string.Empty;
        public string BusinessName { get; init; } = string.Empty;
        public long UserId { get; init; }
        public string OwnerEmail { get; init; } = string.Empty;
        public long OtpId { get; init; }
        public string OtpHash { get; init; } = string.Empty;
        public int AttemptCount { get; set; }
        public DateTime CreatedAtUtc { get; init; }
        public DateTime LastSentAtUtc { get; init; }
        public bool EmailDelivered { get; init; } = true;
    }
}
