using Microsoft.EntityFrameworkCore;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Identity;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Infrastructure.Persistence;

namespace TRAMSAPI.Infrastructure.Repositories;

public class IdentityRepository : IIdentityRepository
{
    private readonly ApplicationDbContext _context;

    public IdentityRepository(ApplicationDbContext context)
    {
        _context = context;
    }

    // ── Tenants ───────────────────────────────────────────────────────────────
    public async Task<(IReadOnlyList<TenantMaster> Items, int TotalCount)> GetPagedTenantsAsync(
        long? scopedTenantId,
        PaginationFilterDto filter,
        CancellationToken ct = default)
    {
        var query = _context.TenantMasters.AsNoTracking().AsQueryable();

        if (scopedTenantId.HasValue)
            query = query.Where(t => t.TenantId == scopedTenantId.Value);

        if (filter.NormalizedSearch is { } s)
        {
            query = query.Where(t =>
                t.BusinessName.ToLower().Contains(s) ||
                t.TenantCode.ToLower().Contains(s) ||
                (t.CompanyEmail != null && t.CompanyEmail.ToLower().Contains(s)));
        }

        var pagedQuery = query
            .OrderByDescending(t => t.CreatedAt)
            .ThenBy(t => t.BusinessName)
            .Skip((filter.NormalizedPageNumber - 1) * filter.NormalizedPageSize)
            .Take(filter.NormalizedPageSize);

        return await PagedQueryHelper.ExecutePagedAsync(query, pagedQuery, filter.NormalizedPageNumber, ct);
    }

    public Task<TenantMaster?> GetTenantByIdAsync(long tenantId, CancellationToken ct = default) =>
        _context.TenantMasters.FirstOrDefaultAsync(t => t.TenantId == tenantId, ct);

    public Task<bool> TenantCodeExistsAsync(string code, long? excludeTenantId = null, CancellationToken ct = default)
    {
        var norm = code.Trim().ToUpperInvariant();
        return _context.TenantMasters.AnyAsync(t =>
            t.TenantCode.ToUpper() == norm &&
            (!excludeTenantId.HasValue || t.TenantId != excludeTenantId.Value), ct);
    }

    public Task<TenantMaster> AddTenantAsync(TenantMaster tenant, CancellationToken ct = default) =>
        _context.ExecuteInTransactionAsync(async token =>
        {
            tenant.TenantId = 0;
            tenant.TenantCode = await _context.GenerateNextTenantCodeAsync(token);
            await _context.TenantMasters.AddAsync(tenant, token);
            await _context.SaveChangesAsync(token);
            return tenant;
        }, ct);

    public async Task UpdateTenantAsync(TenantMaster tenant, CancellationToken ct = default)
    {
        _context.TenantMasters.Update(tenant);
        await _context.SaveChangesAsync(ct);
    }

    // ── Users ─────────────────────────────────────────────────────────────────
    public async Task<(IReadOnlyList<User> Items, int TotalCount)> GetPagedUsersAsync(
        long tenantId,
        UserFilterDto filter,
        CancellationToken ct = default)
    {
        var baseQuery = _context.Users
            .AsNoTracking()
            .Where(u => u.TenantId == tenantId);

        if (filter.IsActive.HasValue)
            baseQuery = baseQuery.Where(u => u.IsActive == filter.IsActive.Value);

        if (filter.RoleId.HasValue)
            baseQuery = baseQuery.Where(u => u.UserRoleMappings.Any(m => m.IsActive && m.RoleId == filter.RoleId.Value));

        if (filter.NormalizedSearch is { } s)
        {
            baseQuery = baseQuery.Where(u =>
                u.Name.ToLower().Contains(s) ||
                (u.Email != null && u.Email.ToLower().Contains(s)) ||
                u.PhoneNo.ToLower().Contains(s));
        }

        var pageQuery = baseQuery
            .OrderBy(u => u.Name)
            .Skip((filter.NormalizedPageNumber - 1) * filter.NormalizedPageSize)
            .Take(filter.NormalizedPageSize)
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
                IsSystemUser = u.IsSystemUser,
                IsActive = u.IsActive,
                CreatedAt = u.CreatedAt,
                UserRoleMappings = u.UserRoleMappings
                    .Where(m => m.IsActive)
                    .Select(m => new UserRoleMapping
                    {
                        UserRoleId = m.UserRoleId,
                        RoleId = m.RoleId,
                        IsActive = m.IsActive,
                        Role = m.Role == null ? null! : new Role
                        {
                            RoleId = m.Role.RoleId,
                            RoleName = m.Role.RoleName,
                            IsActive = m.Role.IsActive
                        }
                    })
                    .ToList()
            });

        return await PagedQueryHelper.ExecutePagedAsync(baseQuery, pageQuery, filter.NormalizedPageNumber, ct);
    }

    public Task<User?> GetUserByIdAsync(long tenantId, long userId, CancellationToken ct = default) =>
        _context.Users
            .Include(u => u.UserRoleMappings.Where(m => m.IsActive))
                .ThenInclude(m => m.Role)
            .FirstOrDefaultAsync(u => u.TenantId == tenantId && u.UserId == userId, ct);

    public Task<bool> UserEmailExistsAsync(string email, long? excludeUserId = null, CancellationToken ct = default)
    {
        var norm = email.Trim().ToLowerInvariant();
        return _context.Users.AnyAsync(u =>
            u.Email != null &&
            u.Email.ToLower() == norm &&
            (!excludeUserId.HasValue || u.UserId != excludeUserId.Value), ct);
    }

    private static bool IsRestrictedRole(Role role, bool includeSystemRoles, bool includeDeveloperRole) =>
        (role.IsSystemRole && !includeSystemRoles) ||
        (string.Equals(role.RoleName, "Developer", StringComparison.OrdinalIgnoreCase) && !includeDeveloperRole);

    private async Task<List<UserRoleMapping>> SyncUserRolesCoreAsync(
        long tenantId,
        long userId,
        IReadOnlyList<long> desiredRoleIds,
        long actorUserId,
        bool includeSystemRoles,
        bool includeDeveloperRole,
        bool syncExisting,
        CancellationToken ct)
    {
        var existing = await _context.UserRoleMappings
            .Include(m => m.Role)
            .Where(m => m.TenantId == tenantId && m.UserId == userId)
            .ToListAsync(ct);

        var desired = desiredRoleIds.Where(id => id > 0).Distinct().ToHashSet();

        if (syncExisting)
        {
            foreach (var mapping in existing)
            {
                if (mapping.Role != null && IsRestrictedRole(mapping.Role, includeSystemRoles, includeDeveloperRole))
                    continue;

                if (!desired.Contains(mapping.RoleId))
                {
                    mapping.IsDelete = true;
                    mapping.IsActive = false;
                }
                else
                {
                    mapping.IsActive = true;
                }
            }
        }

        var existingIds = existing.Select(m => m.RoleId).ToHashSet();
        var toAddIds = desired.Where(id => !existingIds.Contains(id)).ToList();
        var addedMappings = new List<UserRoleMapping>();

        if (toAddIds.Count > 0)
        {
            var validIds = await ApplyRoleVisibilityFilter(
                    _context.Roles.Where(r =>
                        r.IsActive &&
                        toAddIds.Contains(r.RoleId) &&
                        (r.TenantId == tenantId || r.TenantId == 0)),
                    includeSystemRoles,
                    includeDeveloperRole)
                .Select(r => r.RoleId)
                .ToListAsync(ct);

            var now = DateTime.UtcNow;
            foreach (var rid in validIds.Distinct())
            {
                var mapping = new UserRoleMapping
                {
                    TenantId = tenantId,
                    UserId = userId,
                    RoleId = rid,
                    IsActive = true,
                    CreatedAt = now,
                    CreatedBy = actorUserId
                };
                addedMappings.Add(mapping);
            }

            if (addedMappings.Count > 0)
            {
                await _context.UserRoleMappings.AddRangeAsync(addedMappings, ct);
            }
        }

        return addedMappings;
    }

    public async Task<User> AddUserAsync(
        User user,
        IReadOnlyList<long>? roleIds,
        long createdBy,
        bool includeSystemRoles = false,
        bool includeDeveloperRole = false,
        CancellationToken ct = default)
    {
        await _context.ExecuteInTransactionAsync(async token =>
        {
            user.UserId = 0;
            user.UserRoleMappings = new List<UserRoleMapping>();

            await _context.Users.AddAsync(user, token);
            await _context.SaveChangesAsync(token);

            if (roleIds is { Count: > 0 })
            {
                await SyncUserRolesCoreAsync(
                    user.TenantId,
                    user.UserId,
                    roleIds,
                    createdBy,
                    includeSystemRoles,
                    includeDeveloperRole,
                    syncExisting: false,
                    token);
                await _context.SaveChangesAsync(token);
            }
        }, ct);

        return (await GetUserByIdAsync(user.TenantId, user.UserId, ct))!;
    }

    public Task UpdateUserAsync(
        User user,
        IReadOnlyList<long>? roleIds,
        long updatedBy,
        bool includeSystemRoles = false,
        bool includeDeveloperRole = false,
        CancellationToken ct = default) =>
        _context.ExecuteInTransactionAsync(async token =>
        {
            if (_context.Entry(user).State == EntityState.Detached)
            {
                user.UserRoleMappings = new List<UserRoleMapping>();
                _context.Attach(user);
            }
            _context.Entry(user).State = EntityState.Modified;

            if (roleIds != null)
            {
                await SyncUserRolesCoreAsync(
                    user.TenantId,
                    user.UserId,
                    roleIds,
                    updatedBy,
                    includeSystemRoles,
                    includeDeveloperRole,
                    syncExisting: true,
                    token);
            }

            await _context.SaveChangesAsync(token);
        }, ct);

    public async Task DeleteUserAsync(User user, CancellationToken ct = default)
    {
        user.IsDelete = true;
        user.IsActive = false;
        user.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(ct);
    }

    // ── Roles ─────────────────────────────────────────────────────────────────
    private static IQueryable<Role> ApplyRoleVisibilityFilter(
        IQueryable<Role> query,
        bool includeSystemRoles,
        bool includeDeveloperRole)
    {
        if (!includeSystemRoles)
            query = query.Where(r => !r.IsSystemRole);

        if (!includeDeveloperRole)
            query = query.Where(r => r.RoleName.ToLower() != "developer");

        return query;
    }

    public async Task<(IReadOnlyList<Role> Items, int TotalCount)> GetPagedRolesAsync(
        long tenantId,
        PaginationFilterDto filter,
        bool includeSystemRoles = false,
        bool includeDeveloperRole = false,
        CancellationToken ct = default)
    {
        var query = ApplyRoleVisibilityFilter(
            _context.Roles.AsNoTracking().Where(r => r.TenantId == tenantId || r.TenantId == 0),
            includeSystemRoles,
            includeDeveloperRole);

        if (filter.NormalizedSearch is { } s)
        {
            query = query.Where(r =>
                r.RoleName.ToLower().Contains(s) ||
                (r.Description != null && r.Description.ToLower().Contains(s)));
        }

        var pagedQuery = query
            .OrderBy(r => r.RoleName)
            .Skip((filter.NormalizedPageNumber - 1) * filter.NormalizedPageSize)
            .Take(filter.NormalizedPageSize);

        return await PagedQueryHelper.ExecutePagedAsync(query, pagedQuery, filter.NormalizedPageNumber, ct);
    }

    public Task<Role?> GetRoleByIdAsync(long tenantId, long roleId, CancellationToken ct = default) =>
        _context.Roles.FirstOrDefaultAsync(r => r.RoleId == roleId && (r.TenantId == tenantId || r.TenantId == 0), ct);

    public async Task<IReadOnlyList<Role>> GetRolesByIdsAsync(long tenantId, IReadOnlyList<long> roleIds, CancellationToken ct = default)
    {
        var ids = roleIds.Where(id => id > 0).Distinct().ToList();
        if (ids.Count == 0)
            return Array.Empty<Role>();

        return await _context.Roles
            .AsNoTracking()
            .Where(r => ids.Contains(r.RoleId) && (r.TenantId == tenantId || r.TenantId == 0))
            .ToListAsync(ct);
    }

    public Task<bool> UserHasSystemRoleAsync(long userId, CancellationToken ct = default) =>
        _context.UserRoleMappings.AnyAsync(m =>
            m.UserId == userId &&
            m.IsActive &&
            m.Role != null &&
            m.Role.IsActive &&
            m.Role.IsSystemRole, ct);

    public Task<bool> RoleNameExistsAsync(long tenantId, string roleName, long? excludeRoleId = null, CancellationToken ct = default)
    {
        var norm = roleName.Trim().ToLowerInvariant();
        return _context.Roles.AnyAsync(r =>
            (r.TenantId == tenantId || r.TenantId == 0) &&
            r.RoleName.ToLower() == norm &&
            (!excludeRoleId.HasValue || r.RoleId != excludeRoleId.Value), ct);
    }

    public async Task<Role> AddRoleAsync(Role role, CancellationToken ct = default)
    {
        await _context.Roles.AddAsync(role, ct);
        await _context.SaveChangesAsync(ct);
        return role;
    }

    public async Task UpdateRoleAsync(Role role, CancellationToken ct = default)
    {
        _context.Roles.Update(role);
        await _context.SaveChangesAsync(ct);
    }

    // ── UserRoleMappings ──────────────────────────────────────────────────────
    public async Task<(IReadOnlyList<UserRoleMapping> Items, int TotalCount)> GetPagedUserRolesAsync(
        long tenantId,
        PaginationFilterDto filter,
        long? userId = null,
        long? roleId = null,
        bool includeSystemRoles = false,
        bool includeDeveloperRole = false,
        CancellationToken ct = default)
    {
        var query = _context.UserRoleMappings
            .AsNoTracking()
            .Where(m => m.TenantId == tenantId && m.Role != null);

        if (!includeSystemRoles)
            query = query.Where(m => !m.Role!.IsSystemRole);

        if (!includeDeveloperRole)
            query = query.Where(m => m.Role!.RoleName.ToLower() != "developer");

        if (userId.HasValue)
            query = query.Where(m => m.UserId == userId.Value);

        if (roleId.HasValue)
            query = query.Where(m => m.RoleId == roleId.Value);

        if (filter.NormalizedSearch is { } s)
        {
            query = query.Where(m =>
                (m.User != null && (m.User.Name.ToLower().Contains(s) || (m.User.Email != null && m.User.Email.ToLower().Contains(s)))) ||
                (m.Role != null && m.Role.RoleName.ToLower().Contains(s)));
        }

        var pageQuery = query
            .OrderByDescending(m => m.CreatedAt)
            .Skip((filter.NormalizedPageNumber - 1) * filter.NormalizedPageSize)
            .Take(filter.NormalizedPageSize)
            .Select(m => new UserRoleMapping
            {
                UserRoleId = m.UserRoleId,
                TenantId = m.TenantId,
                UserId = m.UserId,
                RoleId = m.RoleId,
                IsActive = m.IsActive,
                CreatedAt = m.CreatedAt,
                User = m.User == null ? null! : new User { UserId = m.User.UserId, Name = m.User.Name, Email = m.User.Email },
                Role = m.Role == null ? null! : new Role { RoleId = m.Role.RoleId, RoleName = m.Role.RoleName, IsSystemRole = m.Role.IsSystemRole }
            });

        return await PagedQueryHelper.ExecutePagedAsync(query, pageQuery, filter.NormalizedPageNumber, ct);
    }

    public Task<UserRoleMapping?> GetUserRoleByIdAsync(long tenantId, long userRoleId, CancellationToken ct = default) =>
        _context.UserRoleMappings
            .Include(m => m.User)
            .Include(m => m.Role)
            .FirstOrDefaultAsync(m => m.TenantId == tenantId && m.UserRoleId == userRoleId, ct);

    public Task<bool> UserRoleExistsAsync(long tenantId, long userId, long roleId, CancellationToken ct = default) =>
        _context.UserRoleMappings.AnyAsync(m => m.TenantId == tenantId && m.UserId == userId && m.RoleId == roleId, ct);

    public async Task<UserRoleMapping> AddUserRoleAsync(UserRoleMapping mapping, CancellationToken ct = default)
    {
        await _context.UserRoleMappings.AddAsync(mapping, ct);
        await _context.SaveChangesAsync(ct);
        return (await GetUserRoleByIdAsync(mapping.TenantId, mapping.UserRoleId, ct))!;
    }

    public async Task<IReadOnlyList<UserRoleMapping>> AssignUserRolesAsync(
        long tenantId,
        long userId,
        IReadOnlyList<long> roleIds,
        long actorUserId,
        CancellationToken ct = default)
    {
        List<long> addedIds = new();
        await _context.ExecuteInTransactionAsync(async token =>
        {
            var added = await SyncUserRolesCoreAsync(
                tenantId,
                userId,
                roleIds,
                actorUserId,
                includeSystemRoles: true,
                includeDeveloperRole: true,
                syncExisting: false,
                token);

            if (added.Count > 0)
            {
                await _context.SaveChangesAsync(token);
                addedIds = added.Select(m => m.UserRoleId).ToList();
            }
        }, ct);

        if (addedIds.Count == 0)
            return Array.Empty<UserRoleMapping>();

        return await _context.UserRoleMappings
            .AsNoTracking()
            .Include(m => m.User)
            .Include(m => m.Role)
            .Where(m => addedIds.Contains(m.UserRoleId))
            .OrderBy(m => m.UserRoleId)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<UserRoleMapping>> SyncUserRolesAsync(
        long tenantId,
        long userId,
        IReadOnlyList<long> roleIds,
        long actorUserId,
        bool includeSystemRoles = false,
        bool includeDeveloperRole = false,
        CancellationToken ct = default)
    {
        await _context.ExecuteInTransactionAsync(async token =>
        {
            await SyncUserRolesCoreAsync(
                tenantId,
                userId,
                roleIds,
                actorUserId,
                includeSystemRoles,
                includeDeveloperRole,
                syncExisting: true,
                token);
            await _context.SaveChangesAsync(token);
        }, ct);

        return await _context.UserRoleMappings
            .AsNoTracking()
            .Include(m => m.User)
            .Include(m => m.Role)
            .Where(m => m.TenantId == tenantId && m.UserId == userId)
            .OrderByDescending(m => m.CreatedAt)
            .ToListAsync(ct);
    }

    public async Task UpdateUserRoleAsync(UserRoleMapping mapping, CancellationToken ct = default)
    {
        _context.UserRoleMappings.Update(mapping);
        await _context.SaveChangesAsync(ct);
    }

    // ── Drivers ───────────────────────────────────────────────────────────────
    public async Task<(IReadOnlyList<DriverOperatorDetail> Items, int TotalCount)> GetPagedDriversAsync(
        long tenantId,
        DriverFilterDto filter,
        CancellationToken ct = default)
    {
        var query = _context.DriverOperatorDetails
            .AsNoTracking()
            .Where(d => d.TenantId == tenantId);

        if (filter.IsActive.HasValue)
            query = query.Where(d => d.IsActive == filter.IsActive.Value);

        if (filter.NormalizedSearch is { } s)
        {
            query = query.Where(d =>
                (d.LicenseNo != null && d.LicenseNo.ToLower().Contains(s)) ||
                (d.Specialization != null && d.Specialization.ToLower().Contains(s)) ||
                (d.User != null && (d.User.Name.ToLower().Contains(s) || d.User.PhoneNo.ToLower().Contains(s))));
        }

        var pageQuery = query
            .OrderByDescending(d => d.CreatedAt)
            .Skip((filter.NormalizedPageNumber - 1) * filter.NormalizedPageSize)
            .Take(filter.NormalizedPageSize)
            .Select(d => new DriverOperatorDetail
            {
                DriverOperatorId = d.DriverOperatorId,
                TenantId = d.TenantId,
                UserId = d.UserId,
                LicenseNo = d.LicenseNo,
                LicenseExpiryDate = d.LicenseExpiryDate,
                LicenseFrontUrl = d.LicenseFrontUrl,
                LicenseBackUrl = d.LicenseBackUrl,
                ExperienceYears = d.ExperienceYears,
                Specialization = d.Specialization,
                IsActive = d.IsActive,
                CreatedAt = d.CreatedAt,
                User = d.User == null ? null! : new User { UserId = d.User.UserId, Name = d.User.Name, Email = d.User.Email, PhoneNo = d.User.PhoneNo }
            });

        return await PagedQueryHelper.ExecutePagedAsync(query, pageQuery, filter.NormalizedPageNumber, ct);
    }

    public Task<DriverOperatorDetail?> GetDriverByIdAsync(long tenantId, long driverOperatorId, CancellationToken ct = default) =>
        _context.DriverOperatorDetails
            .Include(d => d.User)
            .FirstOrDefaultAsync(d => d.TenantId == tenantId && d.DriverOperatorId == driverOperatorId, ct);

    public async Task<DriverCreationCheckResult> GetDriverCreationCheckAsync(long tenantId, long userId, CancellationToken ct = default)
    {
        var check = await _context.Users
            .AsNoTracking()
            .Where(u => u.TenantId == tenantId && u.UserId == userId)
            .Select(u => new
            {
                u.Name,
                u.Email,
                u.PhoneNo,
                DriverExists = _context.DriverOperatorDetails.Any(d => d.TenantId == tenantId && d.UserId == userId)
            })
            .FirstOrDefaultAsync(ct);

        return check == null
            ? new DriverCreationCheckResult(false, null, null, null, false)
            : new DriverCreationCheckResult(true, check.Name, check.Email, check.PhoneNo, check.DriverExists);
    }

    public Task<bool> DriverExistsForUserAsync(long tenantId, long userId, long? excludeDriverId = null, CancellationToken ct = default) =>
        _context.DriverOperatorDetails.AnyAsync(d =>
            d.TenantId == tenantId &&
            d.UserId == userId &&
            (!excludeDriverId.HasValue || d.DriverOperatorId != excludeDriverId.Value), ct);

    public async Task<DriverOperatorDetail> AddDriverAsync(DriverOperatorDetail driver, CancellationToken ct = default)
    {
        await _context.DriverOperatorDetails.AddAsync(driver, ct);
        await _context.SaveChangesAsync(ct);
        return (await GetDriverByIdAsync(driver.TenantId, driver.DriverOperatorId, ct))!;
    }

    public async Task<DriverOperatorDetail> AddDriverWithoutReloadAsync(DriverOperatorDetail driver, CancellationToken ct = default)
    {
        await _context.DriverOperatorDetails.AddAsync(driver, ct);
        await _context.SaveChangesAsync(ct);
        return driver;
    }

    public async Task UpdateDriverAsync(DriverOperatorDetail driver, CancellationToken ct = default)
    {
        _context.DriverOperatorDetails.Update(driver);
        await _context.SaveChangesAsync(ct);
    }
}