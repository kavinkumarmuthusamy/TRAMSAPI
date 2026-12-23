using Microsoft.EntityFrameworkCore;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;
using TRAMSAPI.Infrastructure.Persistence;
using TRAMSAPI.Infrastructure.Persistence.Seeds;

namespace TRAMSAPI.Infrastructure.Repositories;

public class TenantRegistrationRepository : ITenantRegistrationRepository
{
    private readonly ApplicationDbContext _context;

    public TenantRegistrationRepository(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<bool> CompanyEmailExistsAsync(string email, CancellationToken cancellationToken = default)
    {
        var normalizedEmail = email.Trim().ToLowerInvariant();

        return await _context.TenantMasters.AnyAsync(t =>
            t.CompanyEmail != null &&
            t.CompanyEmail.Trim().ToLower() == normalizedEmail,
            cancellationToken);
    }

    public async Task<bool> OwnerEmailExistsAsync(string email, CancellationToken cancellationToken = default)
    {
        var normalizedEmail = email.Trim().ToLowerInvariant();

        return await _context.Users.AnyAsync(u =>
            u.Email != null &&
            u.Email.Trim().ToLower() == normalizedEmail,
            cancellationToken);
    }

    public Task RegisterAsync(
        TenantMaster tenant,
        User owner,
        UserRoleMapping userRoleMapping,
        UserOtpVerification otpVerification,
        CancellationToken cancellationToken = default) =>
        _context.ExecuteInTransactionAsync(async ct =>
        {
            tenant.TenantId = 0;
            owner.UserId = 0;
            userRoleMapping.UserRoleId = 0;
            otpVerification.OtpId = 0;

            // 1. Allocate sequential TenantCode atomically and create inactive Tenant to generate TenantId
            tenant.TenantCode = await _context.GenerateNextTenantCodeAsync(ct);
            await _context.TenantMasters.AddAsync(tenant, ct);
            await _context.SaveChangesAsync(ct);

            // 2. Reuse the shared seeded Owner role (TenantId = 0) across all tenants instead of creating per-tenant Owner roles.
            var ownerRole = await _context.Roles
                .FirstOrDefaultAsync(r => r.TenantId == 0 && r.RoleId == UserSeedData.OwnerRoleId, ct)
                ?? await _context.Roles
                    .FirstOrDefaultAsync(r => r.TenantId == 0 && r.RoleName.ToLower() == "owner", ct);

            if (ownerRole == null)
            {
                ownerRole = new Role
                {
                    TenantId = 0,
                    RoleName = "Owner",
                    Description = "Primary owner of the registered organization",
                    IsSystemRole = false,
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow
                };
                await _context.Roles.AddAsync(ownerRole, ct);
                await _context.SaveChangesAsync(ct);
            }

            // 3. Create inactive Owner user, role mapping to shared Owner role & OTP in one batch
            owner.TenantId = tenant.TenantId;
            userRoleMapping.TenantId = tenant.TenantId;
            userRoleMapping.User = owner;
            userRoleMapping.RoleId = ownerRole.RoleId;
            otpVerification.User = owner;

            await _context.Users.AddAsync(owner, ct);
            await _context.UserRoleMappings.AddAsync(userRoleMapping, ct);
            await _context.UserOtpVerifications.AddAsync(otpVerification, ct);

            // 4. Grant default non-system menu permissions for the tenant's Owner role
            var assignableMenuActions = await _context.MenuActionMappings
                .AsNoTracking()
                .Include(mam => mam.Menu)
                .Include(mam => mam.Action)
                .Where(mam => mam.IsActive &&
                              mam.Menu != null &&
                              mam.Menu.IsActive &&
                              !mam.Menu.IsSystemMenu &&
                              mam.Action != null &&
                              mam.Action.IsActive)
                .ToListAsync(ct);

            var now = DateTime.UtcNow;
            foreach (var mam in assignableMenuActions)
            {
                if (string.Equals(mam.Menu!.MenuKey, "organizations", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(mam.Action!.ActionName, "View", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(mam.Action!.ActionName, "Edit", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                await _context.AccessPermissionMappings.AddAsync(new AccessPermissionMapping
                {
                    TenantId = tenant.TenantId,
                    RoleId = ownerRole.RoleId,
                    MenuId = mam.MenuId,
                    ActionId = mam.ActionId,
                    IsActive = true,
                    CreatedAt = now
                }, ct);
            }

            await _context.SaveChangesAsync(ct);
        }, cancellationToken);

    public async Task<User?> GetOwnerByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        var normalizedEmail = email.Trim().ToLowerInvariant();
        return await _context.Users
            .AsNoTracking()
            .Include(u => u.Tenant)
            .FirstOrDefaultAsync(u =>
                u.Email != null &&
                u.Email.Trim().ToLower() == normalizedEmail,
                cancellationToken);
    }

    public async Task<UserOtpVerification?> GetLatestEmailVerificationOtpAsync(long userId, CancellationToken cancellationToken = default)
    {
        return await _context.UserOtpVerifications
            .Where(o => o.UserId == userId && o.Purpose == Purpose.VERIFY_EMAIL)
            .OrderByDescending(o => o.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task SaveEmailVerificationOtpAsync(UserOtpVerification otp, CancellationToken cancellationToken = default)
    {
        var pending = await _context.UserOtpVerifications
            .Where(o => o.UserId == otp.UserId && o.Purpose == Purpose.VERIFY_EMAIL && !o.IsVerified)
            .ToListAsync(cancellationToken);

        foreach (var item in pending)
        {
            item.AttemptCount = 3;
        }

        await _context.UserOtpVerifications.AddAsync(otp, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateOtpAsync(UserOtpVerification otp, CancellationToken cancellationToken = default)
    {
        _context.UserOtpVerifications.Update(otp);
        await _context.SaveChangesAsync(cancellationToken);
    }

    public Task ActivateTenantAndOwnerAsync(
        long tenantId,
        long userId,
        long? otpId,
        CancellationToken cancellationToken = default) =>
        _context.ExecuteInTransactionAsync(async ct =>
        {
            var tenant = await _context.TenantMasters.FirstOrDefaultAsync(t => t.TenantId == tenantId, ct);
            if (tenant != null)
            {
                tenant.IsActive = true;
                tenant.CreatedBy ??= userId;
                tenant.UpdatedAt = DateTime.UtcNow;
                tenant.UpdatedBy = userId;
            }

            var user = await _context.Users.FirstOrDefaultAsync(u => u.UserId == userId, ct);
            if (user != null)
            {
                user.IsActive = true;
                user.CreatedBy ??= userId;
                user.UpdatedAt = DateTime.UtcNow;
                user.UpdatedBy = userId;
            }

            if (otpId.HasValue)
            {
                var otp = await _context.UserOtpVerifications.FirstOrDefaultAsync(o => o.OtpId == otpId.Value, ct);
                if (otp != null)
                {
                    otp.IsVerified = true;
                }
            }

            await _context.SaveChangesAsync(ct);
        }, cancellationToken);
}