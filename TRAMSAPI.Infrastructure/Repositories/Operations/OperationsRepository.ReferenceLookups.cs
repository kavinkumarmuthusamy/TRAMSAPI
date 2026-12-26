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
    public Task<ImplementAsset?> GetImplementAssetByIdAsync(long tenantId, long implementAssetId, CancellationToken ct = default) =>
        _context.ImplementAssets.AsNoTracking().FirstOrDefaultAsync(i => i.TenantId == tenantId && i.ImplementAssetId == implementAssetId, ct);

    public async Task<IReadOnlyList<JobImplementOptionDto>> GetCompatibleImplementsAsync(
        long tenantId,
        long vehicleTypeId,
        CancellationToken ct = default)
    {
        return await _context.ImplementAssets
            .AsNoTracking()
            .Where(a =>
                a.TenantId == tenantId &&
                a.Status != Status.Inactive &&
                a.Status != Status.Maintenance &&
                (!a.ImplementMasterId.HasValue ||
                 _context.ImplementationMasters.Any(m =>
                     (m.TenantId == tenantId || m.TenantId == 0) &&
                     m.ImplementationMasterId == a.ImplementMasterId.Value &&
                     m.IsActive &&
                     (!m.VehicleTypeId.HasValue || m.VehicleTypeId.Value == vehicleTypeId))))
            .OrderBy(a => a.ImplementCode)
            .Select(a => new JobImplementOptionDto
            {
                ImplementAssetId = a.ImplementAssetId,
                ImplementCode = a.ImplementCode,
                Name = a.Name,
                ImplementMasterId = a.ImplementMasterId,
                ImplementationName = a.ImplementMasterId.HasValue
                    ? _context.ImplementationMasters
                        .Where(m => (m.TenantId == tenantId || m.TenantId == 0) && m.ImplementationMasterId == a.ImplementMasterId.Value)
                        .Select(m => m.ImplementationName)
                        .FirstOrDefault()
                    : null,
                Status = a.Status
            })
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<RateCard>> GetRateCardsForVehicleSetupAsync(
        long tenantId,
        long vehicleId,
        long vehicleTypeId,
        long? implementAssetId,
        long? implementMasterId = null,
        long? customerId = null,
        CancellationToken ct = default)
    {
        var cards = await _context.RateCards
            .AsNoTracking()
            .Include(r => r.VehicleType)
            .Include(r => r.Vehicle)
            .Include(r => r.ImplementMaster)
            .Include(r => r.ImplementAsset)
            .Include(r => r.Items)
            .Where(r => r.TenantId == tenantId &&
                        r.IsActive &&
                        (!customerId.HasValue ? r.CustomerId == null : (!r.CustomerId.HasValue || r.CustomerId == customerId.Value)) &&
                        ((implementAssetId.HasValue && r.ImplementAssetId == implementAssetId.Value &&
                          (!r.VehicleId.HasValue || r.VehicleId == vehicleId) &&
                          (!r.VehicleTypeId.HasValue || r.VehicleTypeId == vehicleTypeId)) ||
                         (implementMasterId.HasValue && r.ImplementMasterId == implementMasterId.Value && r.ImplementAssetId == null &&
                          (!r.VehicleId.HasValue || r.VehicleId == vehicleId) &&
                          (!r.VehicleTypeId.HasValue || r.VehicleTypeId == vehicleTypeId)) ||
                         (r.VehicleId == vehicleId && r.ImplementAssetId == null && r.ImplementMasterId == null) ||
                         (r.VehicleTypeId == vehicleTypeId && r.VehicleId == null && r.ImplementAssetId == null && r.ImplementMasterId == null)))
            .ToListAsync(ct);

        if (implementAssetId.HasValue)
        {
            var implementAssetCards = cards
                .Where(r => r.ImplementAssetId == implementAssetId.Value)
                .ToList();

            if (implementAssetCards.Count > 0)
            {
                return implementAssetCards
                    .OrderByDescending(r => customerId.HasValue && r.CustomerId == customerId.Value ? 1 : 0)
                    .ThenByDescending(r => r.VehicleId == vehicleId ? 2 : (r.VehicleTypeId == vehicleTypeId ? 1 : 0))
                    .ThenByDescending(r => r.CreatedAt)
                    .ToList();
            }

            if (implementMasterId.HasValue)
            {
                var implementMasterCards = cards
                    .Where(r => r.ImplementMasterId == implementMasterId.Value && r.ImplementAssetId == null)
                    .ToList();

                if (implementMasterCards.Count > 0)
                {
                    return implementMasterCards
                        .OrderByDescending(r => customerId.HasValue && r.CustomerId == customerId.Value ? 1 : 0)
                        .ThenByDescending(r => r.VehicleId == vehicleId ? 2 : (r.VehicleTypeId == vehicleTypeId ? 1 : 0))
                        .ThenByDescending(r => r.CreatedAt)
                        .ToList();
                }
            }
        }

        return cards
            .Where(r => r.ImplementAssetId == null && r.ImplementMasterId == null)
            .OrderByDescending(r => customerId.HasValue && r.CustomerId == customerId.Value ? 1 : 0)
            .ThenByDescending(r => r.VehicleId == vehicleId ? 2 : 1)
            .ThenByDescending(r => r.CreatedAt)
            .ToList();
    }

    public async Task<Dictionary<long, RateCard>> GetRateCardsByIdsAsync(long tenantId, IReadOnlyCollection<long> rateCardIds, CancellationToken ct = default)
    {
        var ids = rateCardIds.Distinct().ToList();
        return await _context.RateCards
            .AsNoTracking()
            .Include(r => r.Items)
            .Where(r => r.TenantId == tenantId && ids.Contains(r.RateCardId))
            .ToDictionaryAsync(r => r.RateCardId, ct);
    }

    public async Task<decimal?> GetLastJobEndReadingAsync(
        long tenantId,
        long vehicleId,
        long? implementAssetId,
        CancellationToken ct = default)
    {
        var query = _context.JobVehicleLogs
            .AsNoTracking()
            .Where(l => l.TenantId == tenantId &&
                        l.EndReading.HasValue &&
                        l.Job != null &&
                        !l.Job.IsDelete &&
                        l.Job.JobStatus != JobStatusType.Cancelled);

        query = implementAssetId.HasValue
            ? query.Where(l => l.ImplementAssetId == implementAssetId.Value)
            : query.Where(l => l.VehicleId == vehicleId && l.ImplementAssetId == null);

        return await query
            .OrderByDescending(l => l.WorkDate)
            .ThenByDescending(l => l.CreatedAt)
            .ThenByDescending(l => l.JobVehicleLogId)
            .Select(l => l.EndReading)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<HashSet<long>> GetActiveUserIdsAsync(long tenantId, IReadOnlyCollection<long> userIds, CancellationToken ct = default)
    {
        var ids = userIds.Distinct().ToList();
        var valid = await _context.Users
            .AsNoTracking()
            .Where(u => u.TenantId == tenantId && ids.Contains(u.UserId) && u.IsActive)
            .Select(u => u.UserId)
            .ToListAsync(ct);

        return valid.ToHashSet();
    }

    public async Task<HashSet<long>> GetValidCrewRoleIdsAsync(long tenantId, IReadOnlyCollection<long> roleIds, CancellationToken ct = default)
    {
        var ids = roleIds.Distinct().ToList();
        var valid = await _context.Roles
            .AsNoTracking()
            .Where(r => (r.TenantId == tenantId || r.TenantId == 0) &&
                        ids.Contains(r.RoleId) &&
                        r.IsActive &&
                        !r.IsSystemRole &&
                        r.RoleName.ToLower() != "developer")
            .Select(r => r.RoleId)
            .ToListAsync(ct);

        return valid.ToHashSet();
    }

    public async Task<IReadOnlyList<SalaryConfig>> GetActiveSalaryConfigsForCrewResolutionAsync(
        long tenantId,
        IReadOnlyCollection<long> userIds,
        CancellationToken ct = default)
    {
        var ids = userIds.Distinct().ToList();
        return await _context.SalaryConfigs
            .AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.IsActive && (!c.UserId.HasValue || ids.Contains(c.UserId.Value)))
            .ToListAsync(ct);
    }

    public async Task UpdateVehicleKilometersBatchAsync(
        long tenantId,
        IReadOnlyDictionary<long, decimal> maxKilometersByVehicle,
        CancellationToken ct = default)
    {
        if (maxKilometersByVehicle.Count == 0) return;

        var ids = maxKilometersByVehicle.Keys.ToList();
        var vehicles = await _context.Vehicles
            .Where(v => v.TenantId == tenantId && ids.Contains(v.VehicleId))
            .ToListAsync(ct);

        var updatedAny = false;
        var now = DateTime.UtcNow;
        foreach (var vehicle in vehicles)
        {
            if (maxKilometersByVehicle.TryGetValue(vehicle.VehicleId, out var km) &&
                (!vehicle.CurrentKilometers.HasValue || km > vehicle.CurrentKilometers.Value))
            {
                vehicle.CurrentKilometers = km;
                vehicle.UpdatedAt = now;
                updatedAny = true;
            }
        }

        if (updatedAny)
            await _context.SaveChangesAsync(ct);
    }

    public Task<bool> VehicleTypeExistsAsync(long tenantId, long vehicleTypeId, CancellationToken ct = default) =>
        _context.VehicleTypes.AnyAsync(t =>
            (t.TenantId == tenantId || t.TenantId == 0) &&
            t.VehicleTypeId == vehicleTypeId &&
            t.Status != VehicleMasterStatus.Deleted, ct);

    public Task<bool> VehicleExistsAsync(long tenantId, long vehicleId, CancellationToken ct = default) =>
        _context.Vehicles.AnyAsync(v => v.TenantId == tenantId && v.VehicleId == vehicleId, ct);

    public Task<bool> ImplementMasterExistsAsync(long tenantId, long implementMasterId, CancellationToken ct = default) =>
        _context.ImplementationMasters.AnyAsync(m => (m.TenantId == tenantId || m.TenantId == 0) && m.ImplementationMasterId == implementMasterId, ct);

    public Task<bool> ImplementAssetExistsAsync(long tenantId, long implementAssetId, CancellationToken ct = default) =>
        _context.ImplementAssets.AnyAsync(i => i.TenantId == tenantId && i.ImplementAssetId == implementAssetId, ct);

    public Task<bool> UserExistsAsync(long tenantId, long userId, CancellationToken ct = default) =>
        _context.Users.AnyAsync(u => u.TenantId == tenantId && u.UserId == userId, ct);

    public Task<bool> CustomerExistsAsync(long tenantId, long customerId, CancellationToken ct = default) =>
        ActiveCustomersQuery(tenantId).AnyAsync(u => u.UserId == customerId, ct);

}
