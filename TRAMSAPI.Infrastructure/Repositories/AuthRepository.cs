using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Auth;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;
using TRAMSAPI.Infrastructure.Persistence;

namespace TRAMSAPI.Infrastructure.Repositories;

public class AuthRepository : IAuthRepository
{
    private readonly ApplicationDbContext _context;
    private readonly IMemoryCache? _memoryCache;

    public AuthRepository(ApplicationDbContext context, IMemoryCache? memoryCache = null)
    {
        _context = context;
        _memoryCache = memoryCache;
    }

    public async Task<User?> GetUserByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        var normalizedEmail = email.Trim().ToLowerInvariant();
        return await QueryLightweightAuthUsers()
            .FirstOrDefaultAsync(u => u.Email != null && u.Email.ToLower() == normalizedEmail, cancellationToken);
    }

    public async Task<User?> GetUserByIdAsync(long userId, CancellationToken cancellationToken = default)
    {
        return await QueryLightweightAuthUsers()
            .FirstOrDefaultAsync(u => u.UserId == userId, cancellationToken);
    }

    public async Task<(long TenantId, bool IsUserActive, bool IsTenantActive)?> GetAccountStatusAsync(
        long userId,
        CancellationToken cancellationToken = default)
    {
        var status = await _context.Users
            .AsNoTracking()
            .Where(u => u.UserId == userId)
            .Select(u => new
            {
                u.TenantId,
                IsUserActive = u.IsActive && !u.IsDelete,
                IsTenantActive = u.Tenant != null && u.Tenant.IsActive && !u.Tenant.IsDelete
            })
            .FirstOrDefaultAsync(cancellationToken);

        return status == null
            ? null
            : (status.TenantId, status.IsUserActive, status.IsTenantActive);
    }

    // Projects out large profile_image payloads while retaining active tenant/role metadata for auth.
    private IQueryable<User> QueryLightweightAuthUsers() =>
        _context.Users
            .AsNoTracking()
            .Select(u => new User
            {
                UserId = u.UserId,
                TenantId = u.TenantId,
                Name = u.Name,
                Email = u.Email,
                PhoneNo = u.PhoneNo,
                AlternatePhoneNo = u.AlternatePhoneNo,
                Address = u.Address,
                ProfileImageUrl = u.ProfileImageUrl,
                PasswordHash = u.PasswordHash,
                IsSystemUser = u.IsSystemUser,
                IsActive = u.IsActive,
                IsDelete = u.IsDelete,
                Tenant = u.Tenant == null
                    ? null!
                    : new TenantMaster
                    {
                        TenantId = u.Tenant.TenantId,
                        BusinessName = u.Tenant.BusinessName,
                        TenantCode = u.Tenant.TenantCode,
                        IsActive = u.Tenant.IsActive,
                        IsDelete = u.Tenant.IsDelete
                    },
                UserRoleMappings = u.UserRoleMappings
                    .Where(m => m.IsActive && !m.IsDelete && m.Role != null && m.Role.IsActive && !m.Role.IsDelete)
                    .Select(m => new UserRoleMapping
                    {
                        UserRoleId = m.UserRoleId,
                        TenantId = m.TenantId,
                        UserId = m.UserId,
                        RoleId = m.RoleId,
                        IsActive = m.IsActive,
                        Role = new Role
                        {
                            RoleId = m.Role!.RoleId,
                            RoleName = m.Role.RoleName,
                            IsSystemRole = m.Role.IsSystemRole,
                            IsActive = m.Role.IsActive
                        }
                    })
                    .ToList()
            });

    public async Task<List<AllowedMenuDto>> GetAllowedMenusAsync(
        long userId,
        long tenantId,
        IReadOnlyList<long> roleIds,
        IReadOnlyList<string> roleNames,
        bool isSystemUser = false,
        CancellationToken cancellationToken = default)
    {
        var isFullAccessUser = isSystemUser || roleNames.Any(r =>
            string.Equals(r, "Developer", StringComparison.OrdinalIgnoreCase));

        List<MenuMaster> menus;
        var allMenusCacheKey = _memoryCache != null
            ? CacheKeys.MenusAll(VersionedCacheHelper.GetMenuCatalogVersion(_memoryCache))
            : null;

        if (allMenusCacheKey != null && _memoryCache!.TryGetValue(allMenusCacheKey, out List<MenuMaster>? cachedCatalog) && cachedCatalog != null)
        {
            menus = isFullAccessUser
                ? cachedCatalog
                : cachedCatalog.Where(m => !m.IsSystemMenu).ToList();
        }
        else
        {
            var loadedCatalog = await _context.MenuMasters
                .AsNoTracking()
                .Where(m => m.IsActive)
                .Include(m => m.MenuActionMappings)
                    .ThenInclude(mam => mam.Action)
                .OrderBy(m => m.ParentMenuId == null ? 0 : 1)
                .ThenBy(m => m.DisplayOrder)
                .ThenBy(m => m.MenuName)
                .ToListAsync(cancellationToken);

            if (allMenusCacheKey != null)
                _memoryCache!.Set(allMenusCacheKey, loadedCatalog, TimeSpan.FromMinutes(10));

            menus = isFullAccessUser
                ? loadedCatalog
                : loadedCatalog.Where(m => !m.IsSystemMenu).ToList();
        }

        if (isFullAccessUser)
        {
            return menus.Select(m => new AllowedMenuDto
            {
                MenuId = m.MenuId,
                MenuKey = m.MenuKey,
                MenuName = m.MenuName,
                ParentMenuId = m.ParentMenuId,
                DisplayOrder = m.DisplayOrder,
                Actions = m.MenuActionMappings
                    .Where(mam => mam.IsActive && mam.Action != null && mam.Action.IsActive)
                    .Select(mam => mam.Action!.ActionName)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList()
            }).ToList();
        }

        var permittedRows = await _context.AccessPermissionMappings
            .AsNoTracking()
            .Where(p => p.TenantId == tenantId
                        && p.IsActive
                        && (p.UserId == userId || (p.RoleId.HasValue && roleIds.Contains(p.RoleId.Value))))
            .Select(p => new { p.MenuId, p.ActionId })
            .Distinct()
            .ToListAsync(cancellationToken);

        var menuActionPairs = permittedRows
            .Where(p => p.MenuId.HasValue)
            .Select(p => (p.MenuId!.Value, p.ActionId))
            .ToHashSet();

        var globalActionIds = permittedRows
            .Where(p => !p.MenuId.HasValue)
            .Select(p => p.ActionId)
            .ToHashSet();

        return menus
            .Select(m =>
            {
                var actions = m.MenuActionMappings
                    .Where(mam => mam.IsActive
                                  && mam.Action != null
                                  && mam.Action.IsActive
                                  && (menuActionPairs.Contains((m.MenuId, mam.ActionId)) ||
                                      globalActionIds.Contains(mam.ActionId)))
                    .Select(mam => mam.Action!.ActionName)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                return new AllowedMenuDto
                {
                    MenuId = m.MenuId,
                    MenuKey = m.MenuKey,
                    MenuName = m.MenuName,
                    ParentMenuId = m.ParentMenuId,
                    DisplayOrder = m.DisplayOrder,
                    Actions = actions
                };
            })
            .Where(m => m.Actions.Count > 0)
            .ToList();
    }

    public async Task RecordLoginHistoryAsync(UserLoginHistory history, CancellationToken cancellationToken = default)
    {
        await _context.UserLoginHistories.AddAsync(history, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task SaveOtpAsync(UserOtpVerification otp, CancellationToken cancellationToken = default)
    {
        var pendingOtps = await _context.UserOtpVerifications
            .Where(o => o.UserId == otp.UserId && o.Purpose == otp.Purpose && !o.IsVerified)
            .ToListAsync(cancellationToken);

        foreach (var pending in pendingOtps)
        {
            pending.AttemptCount = 3;
        }

        await _context.UserOtpVerifications.AddAsync(otp, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task<UserOtpVerification?> GetLatestOtpAsync(long userId, Purpose purpose, CancellationToken cancellationToken = default)
    {
        return await _context.UserOtpVerifications
            .Where(o => o.UserId == userId && o.Purpose == purpose)
            .OrderByDescending(o => o.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task UpdateOtpAsync(UserOtpVerification otp, CancellationToken cancellationToken = default)
    {
        _context.UserOtpVerifications.Update(otp);
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> UpdatePasswordAsync(long userId, string newHashedPassword, CancellationToken cancellationToken = default)
    {
        var user = await _context.Users.FindAsync(new object[] { userId }, cancellationToken);
        if (user == null) return false;

        user.PasswordHash = newHashedPassword;
        user.UpdatedAt = DateTime.UtcNow;
        user.UpdatedBy = userId;

        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }
}
