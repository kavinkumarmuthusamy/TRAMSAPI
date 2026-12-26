using Microsoft.EntityFrameworkCore;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Identity;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Infrastructure.Persistence;

namespace TRAMSAPI.Infrastructure.Repositories;

public partial class IdentityRepository : IIdentityRepository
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

        if (!string.IsNullOrWhiteSpace(filter.RoleName))
        {
            var rn = filter.RoleName.Trim().ToLowerInvariant();
            baseQuery = baseQuery.Where(u => u.UserRoleMappings.Any(m =>
                m.IsActive &&
                m.Role != null &&
                m.Role.IsActive &&
                m.Role.RoleName.ToLower().Contains(rn)));
        }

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

}
