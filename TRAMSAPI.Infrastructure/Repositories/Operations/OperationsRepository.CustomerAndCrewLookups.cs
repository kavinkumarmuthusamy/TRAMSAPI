using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;
using TRAMSAPI.Infrastructure.Persistence;

namespace TRAMSAPI.Infrastructure.Repositories;

public partial class OperationsRepository
{
    // ── Dropdowns & Validation Lookups ────────────────────────────────────────
    public async Task<(IReadOnlyList<User> Items, int TotalCount)> GetPagedCustomersAsync(
        long tenantId,
        PaginationFilterDto filter,
        CancellationToken ct = default)
    {
        var query = ActiveCustomersQuery(tenantId);

        if (filter.NormalizedSearch is { } s)
        {
            query = query.Where(u =>
                u.Name.ToLower().Contains(s) ||
                (u.Email != null && u.Email.ToLower().Contains(s)) ||
                u.PhoneNo.ToLower().Contains(s));
        }

        var pagedQuery = query
            .OrderBy(u => u.Name)
            .Skip((filter.NormalizedPageNumber - 1) * filter.NormalizedPageSize)
            .Take(filter.NormalizedPageSize)
            .Select(u => new User
            {
                UserId = u.UserId,
                Name = u.Name,
                Email = u.Email,
                PhoneNo = u.PhoneNo
            });

        return await PagedQueryHelper.ExecutePagedAsync(query, pagedQuery, filter.NormalizedPageNumber, ct);
    }

    public async Task<IReadOnlyList<CrewCandidateDropdownDto>> GetCrewCandidatesAsync(
        long tenantId,
        string? search = null,
        CancellationToken ct = default)
    {
        var query = _context.Users
            .AsNoTracking()
            .Where(u => u.TenantId == tenantId && u.IsActive && !u.IsSystemUser);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLowerInvariant();
            query = query.Where(u => u.Name.ToLower().Contains(s) || u.PhoneNo.ToLower().Contains(s));
        }

        var rows = await query
            .OrderBy(u => u.Name)
            .Select(u => new
            {
                u.UserId,
                u.Name,
                u.PhoneNo,
                HasDriverProfile = _context.DriverOperatorDetails.Any(d => d.TenantId == tenantId && d.UserId == u.UserId && d.IsActive),
                Roles = u.UserRoleMappings
                    .Where(m => m.TenantId == tenantId && m.IsActive && m.Role != null && m.Role.IsActive)
                    .Select(m => new
                    {
                        m.Role!.RoleId,
                        m.Role.RoleName,
                        m.Role.IsSystemRole
                    })
                    .ToList()
            })
            .ToListAsync(ct);

        return rows
            .Where(r => r.HasDriverProfile || !r.Roles.All(rn => rn.RoleName.Contains("customer", StringComparison.OrdinalIgnoreCase) || rn.RoleName.Contains("client", StringComparison.OrdinalIgnoreCase)))
            .Select(r =>
            {
                var (suggestedRoleId, suggestedRoleName) = InferCrewRole(
                    r.Roles.Select(x => (x.RoleId, x.RoleName, x.IsSystemRole)).ToList(),
                    r.HasDriverProfile);

                return new CrewCandidateDropdownDto
                {
                    UserId = r.UserId,
                    Name = r.Name,
                    PhoneNo = r.PhoneNo,
                    Roles = r.Roles.Select(x => x.RoleName).ToList(),
                    HasDriverProfile = r.HasDriverProfile,
                    SuggestedRoleId = suggestedRoleId,
                    SuggestedRoleName = suggestedRoleName
                };
            })
            .ToList();
    }

    private static (long RoleId, string RoleName) InferCrewRole(
        IReadOnlyList<(long RoleId, string RoleName, bool IsSystemRole)> roles,
        bool hasDriverProfile)
    {
        foreach (var keyword in new[] { "operator", "helper", "conductor", "loader", "driver" })
        {
            var match = roles.FirstOrDefault(r => !r.IsSystemRole && r.RoleName.Contains(keyword, StringComparison.OrdinalIgnoreCase));
            if (match.RoleId > 0)
                return (match.RoleId, match.RoleName);
        }

        var customStaffRole = roles.FirstOrDefault(r =>
            !r.IsSystemRole &&
            !r.RoleName.Equals("Developer", StringComparison.OrdinalIgnoreCase) &&
            !r.RoleName.Equals("Owner", StringComparison.OrdinalIgnoreCase) &&
            !r.RoleName.Contains("customer", StringComparison.OrdinalIgnoreCase) &&
            !r.RoleName.Contains("client", StringComparison.OrdinalIgnoreCase));

        if (customStaffRole.RoleId > 0)
            return (customStaffRole.RoleId, customStaffRole.RoleName);

        return hasDriverProfile
            ? (4L, "Driver")
            : (6L, "Helper");
    }

    public async Task<Dictionary<long, string>> GetCustomerNamesAsync(
        long tenantId,
        IReadOnlyCollection<long> customerIds,
        CancellationToken ct = default)
    {
        if (customerIds.Count == 0)
            return new Dictionary<long, string>();

        var distinctIds = customerIds.Distinct().ToList();
        return await _context.Users
            .AsNoTracking()
            .Where(u => u.TenantId == tenantId && distinctIds.Contains(u.UserId))
            .Select(u => new { u.UserId, u.Name })
            .ToDictionaryAsync(u => u.UserId, u => u.Name, ct);
    }

    public Task<Vehicle?> GetVehicleByIdAsync(long tenantId, long vehicleId, CancellationToken ct = default) =>
        _context.Vehicles.AsNoTracking().FirstOrDefaultAsync(v => v.TenantId == tenantId && v.VehicleId == vehicleId, ct);

    public async Task<Dictionary<long, Vehicle>> GetVehiclesByIdsAsync(long tenantId, IReadOnlyCollection<long> vehicleIds, CancellationToken ct = default)
    {
        var ids = vehicleIds.Distinct().ToList();
        return await _context.Vehicles
            .AsNoTracking()
            .Where(v => v.TenantId == tenantId && ids.Contains(v.VehicleId))
            .ToDictionaryAsync(v => v.VehicleId, ct);
    }

    public async Task<Dictionary<long, ImplementAsset>> GetImplementAssetsByIdsAsync(long tenantId, IReadOnlyCollection<long> implementAssetIds, CancellationToken ct = default)
    {
        var ids = implementAssetIds.Distinct().ToList();
        return await _context.ImplementAssets
            .AsNoTracking()
            .Where(i => i.TenantId == tenantId && ids.Contains(i.ImplementAssetId))
            .ToDictionaryAsync(i => i.ImplementAssetId, ct);
    }

    public async Task<HashSet<long>> GetCompatibleImplementIdsAsync(long tenantId, long vehicleTypeId, IReadOnlyCollection<long> implementAssetIds, CancellationToken ct = default)
    {
        var ids = implementAssetIds.Distinct().ToList();
        var allowed = await _context.ImplementAssets
            .AsNoTracking()
            .Where(a => a.TenantId == tenantId && ids.Contains(a.ImplementAssetId) &&
                        (!a.ImplementMasterId.HasValue || _context.ImplementationMasters.Any(m =>
                            (m.TenantId == tenantId || m.TenantId == 0) &&
                            m.ImplementationMasterId == a.ImplementMasterId.Value &&
                            m.IsActive &&
                            (!m.VehicleTypeId.HasValue || m.VehicleTypeId.Value == vehicleTypeId))))
            .Select(a => a.ImplementAssetId)
            .ToListAsync(ct);

        return allowed.ToHashSet();
    }

    public async Task<Dictionary<long, HashSet<long>>> GetCompatibleImplementIdsByVehicleTypesAsync(
        long tenantId,
        IReadOnlyCollection<long> vehicleTypeIds,
        IReadOnlyCollection<long> implementAssetIds,
        CancellationToken ct = default)
    {
        var vtIds = vehicleTypeIds.Where(id => id > 0).Distinct().ToList();
        var ids = implementAssetIds.Where(id => id > 0).Distinct().ToList();
        var result = vtIds.ToDictionary(vt => vt, _ => new HashSet<long>());
        if (vtIds.Count == 0 || ids.Count == 0)
            return result;

        var rows = await _context.ImplementAssets
            .AsNoTracking()
            .Where(a => a.TenantId == tenantId && ids.Contains(a.ImplementAssetId))
            .Select(a => new
            {
                a.ImplementAssetId,
                HasImplementMaster = a.ImplementMasterId.HasValue,
                ActiveMaster = a.ImplementMasterId.HasValue
                    ? _context.ImplementationMasters
                        .Where(m => (m.TenantId == tenantId || m.TenantId == 0) &&
                                    m.ImplementationMasterId == a.ImplementMasterId.Value &&
                                    m.IsActive)
                        .Select(m => new { m.VehicleTypeId })
                        .FirstOrDefault()
                    : null
            })
            .ToListAsync(ct);

        foreach (var row in rows)
        {
            if (!row.HasImplementMaster)
            {
                foreach (var vtId in vtIds)
                    result[vtId].Add(row.ImplementAssetId);
            }
            else if (row.ActiveMaster != null)
            {
                if (!row.ActiveMaster.VehicleTypeId.HasValue)
                {
                    foreach (var vtId in vtIds)
                        result[vtId].Add(row.ImplementAssetId);
                }
                else if (result.TryGetValue(row.ActiveMaster.VehicleTypeId.Value, out var set))
                {
                    set.Add(row.ImplementAssetId);
                }
            }
        }

        return result;
    }

    public async Task<RateCardReferenceValidationResult> ValidateRateCardReferencesAsync(
        long tenantId,
        long? vehicleTypeId,
        long? vehicleId,
        long? implementMasterId,
        long? implementAssetId,
        long? customerId,
        CancellationToken ct = default)
    {
        var check = await _context.TablesList
            .AsNoTracking()
            .Select(_ => new
            {
                VehicleTypeExists = !vehicleTypeId.HasValue || _context.VehicleTypes.Any(t =>
                    (t.TenantId == tenantId || t.TenantId == 0) &&
                    t.VehicleTypeId == vehicleTypeId.Value &&
                    t.Status != VehicleMasterStatus.Deleted),
                VehicleExists = !vehicleId.HasValue || _context.Vehicles.Any(v =>
                    v.TenantId == tenantId && v.VehicleId == vehicleId.Value),
                ImplementMasterExists = !implementMasterId.HasValue || _context.ImplementationMasters.Any(m =>
                    (m.TenantId == tenantId || m.TenantId == 0) && m.ImplementationMasterId == implementMasterId.Value),
                ImplementAssetExists = !implementAssetId.HasValue || _context.ImplementAssets.Any(i =>
                    i.TenantId == tenantId && i.ImplementAssetId == implementAssetId.Value),
                CustomerExists = !customerId.HasValue || _context.Users.Any(u =>
                    u.TenantId == tenantId &&
                    u.UserId == customerId.Value &&
                    u.IsActive &&
                    u.UserRoleMappings.Any(m =>
                        m.TenantId == tenantId &&
                        m.IsActive &&
                        m.Role != null &&
                        m.Role.IsActive &&
                        (m.Role.RoleName.ToLower().Contains("customer") ||
                         m.Role.RoleName.ToLower().Contains("client"))))
            })
            .FirstAsync(ct);

        return new RateCardReferenceValidationResult(
            check.VehicleTypeExists,
            check.VehicleExists,
            check.ImplementMasterExists,
            check.ImplementAssetExists,
            check.CustomerExists);
    }

    private IQueryable<User> ActiveCustomersQuery(long tenantId) =>
        _context.Users
            .AsNoTracking()
            .Where(u => u.TenantId == tenantId &&
                        u.IsActive &&
                        u.UserRoleMappings.Any(m =>
                            m.TenantId == tenantId &&
                            m.IsActive &&
                            m.Role != null &&
                            m.Role.IsActive &&
                            (m.Role.RoleName.ToLower().Contains("customer") ||
                             m.Role.RoleName.ToLower().Contains("client"))));

}
