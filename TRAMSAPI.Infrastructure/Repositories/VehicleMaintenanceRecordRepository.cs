using Microsoft.EntityFrameworkCore;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Infrastructure.Persistence;

namespace TRAMSAPI.Infrastructure.Repositories;

/// <summary>
/// EF Core repository implementation for <see cref="VehicleMaintenanceRecord"/>.
/// </summary>
public class VehicleMaintenanceRecordRepository : IVehicleMaintenanceRecordRepository
{
    private readonly ApplicationDbContext _dbContext;

    public VehicleMaintenanceRecordRepository(ApplicationDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyList<VehicleMaintenanceRecord>> GetAllAsync(
        long? tenantId = null,
        long? vehicleId = null,
        long? implementAssetId = null,
        long? maintenanceTypeId = null,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        CancellationToken cancellationToken = default)
    {
        var query = BuildBaseQuery(tenantId, vehicleId, implementAssetId, maintenanceTypeId, fromDate, toDate)
            .Include(x => x.Vehicle)
            .Include(x => x.ImplementAsset)
            .Include(x => x.MaintenanceType);

        return await query
            .OrderByDescending(x => x.ServiceDate)
            .ThenByDescending(x => x.VehicleMaintenanceRecordId)
            .ToListAsync(cancellationToken);
    }

    public async Task<(IReadOnlyList<VehicleMaintenanceRecord> Items, int TotalCount)> GetPagedAsync(
        long tenantId,
        long? vehicleId,
        long? implementAssetId,
        long? maintenanceTypeId,
        DateOnly? fromDate,
        DateOnly? toDate,
        PaginationFilterDto filter,
        CancellationToken cancellationToken = default)
    {
        var query = BuildBaseQuery(tenantId, vehicleId, implementAssetId, maintenanceTypeId, fromDate, toDate);

        if (filter.NormalizedSearch is { } search)
        {
            query = query.Where(x =>
                (x.Vehicle != null && x.Vehicle.VehicleNumber.ToLower().Contains(search)) ||
                (x.ImplementAsset != null && (x.ImplementAsset.ImplementCode.ToLower().Contains(search) ||
                                              (x.ImplementAsset.Name != null && x.ImplementAsset.Name.ToLower().Contains(search)))) ||
                (x.MaintenanceType != null && x.MaintenanceType.MaintenanceName.ToLower().Contains(search)) ||
                (x.ServiceProviderName != null && x.ServiceProviderName.ToLower().Contains(search)) ||
                (x.ServicePerformedBy != null && x.ServicePerformedBy.ToLower().Contains(search)) ||
                (x.Description != null && x.Description.ToLower().Contains(search)));
        }

        var pageQuery = query
            .OrderByDescending(x => x.ServiceDate)
            .ThenByDescending(x => x.VehicleMaintenanceRecordId)
            .Skip((filter.NormalizedPageNumber - 1) * filter.NormalizedPageSize)
            .Take(filter.NormalizedPageSize)
            .Select(x => new VehicleMaintenanceRecord
            {
                VehicleMaintenanceRecordId = x.VehicleMaintenanceRecordId,
                TenantId = x.TenantId,
                VehicleId = x.VehicleId,
                ImplementAssetId = x.ImplementAssetId,
                MaintenanceTypeId = x.MaintenanceTypeId,
                ServiceDate = x.ServiceDate,
                ServiceReading = x.ServiceReading,
                ServicePerformedBy = x.ServicePerformedBy,
                ServiceProviderName = x.ServiceProviderName,
                InvoiceUrl = x.InvoiceUrl,
                Description = x.Description,
                NextServiceReading = x.NextServiceReading,
                CreatedAt = x.CreatedAt,
                CreatedBy = x.CreatedBy,
                Vehicle = x.Vehicle == null ? null : new Vehicle { VehicleId = x.Vehicle.VehicleId, VehicleNumber = x.Vehicle.VehicleNumber },
                ImplementAsset = x.ImplementAsset == null ? null : new ImplementAsset { ImplementAssetId = x.ImplementAsset.ImplementAssetId, ImplementCode = x.ImplementAsset.ImplementCode, Name = x.ImplementAsset.Name },
                MaintenanceType = x.MaintenanceType == null ? null! : new MaintenanceType { MaintenanceTypeId = x.MaintenanceType.MaintenanceTypeId, MaintenanceName = x.MaintenanceType.MaintenanceName }
            });

        return await PagedQueryHelper.ExecutePagedAsync(query, pageQuery, filter.NormalizedPageNumber, cancellationToken);
    }

    private IQueryable<VehicleMaintenanceRecord> BuildBaseQuery(
        long? tenantId,
        long? vehicleId,
        long? implementAssetId,
        long? maintenanceTypeId,
        DateOnly? fromDate,
        DateOnly? toDate)
    {
        var query = _dbContext.VehicleMaintenanceRecords
            .AsNoTracking()
            .Where(x => !x.IsDelete)
            .AsQueryable();

        if (tenantId.HasValue)
            query = query.Where(x => x.TenantId == tenantId.Value);

        if (vehicleId.HasValue)
            query = query.Where(x => x.VehicleId == vehicleId.Value);

        if (implementAssetId.HasValue)
            query = query.Where(x => x.ImplementAssetId == implementAssetId.Value);

        if (maintenanceTypeId.HasValue)
            query = query.Where(x => x.MaintenanceTypeId == maintenanceTypeId.Value);

        if (fromDate.HasValue)
            query = query.Where(x => x.ServiceDate >= fromDate.Value);

        if (toDate.HasValue)
            query = query.Where(x => x.ServiceDate <= toDate.Value);

        return query;
    }

    public async Task<VehicleMaintenanceRecord?> GetByIdAsync(
        long id,
        bool trackChanges = false,
        CancellationToken cancellationToken = default)
    {
        if (trackChanges)
        {
            return await _dbContext.VehicleMaintenanceRecords
                .FirstOrDefaultAsync(x => x.VehicleMaintenanceRecordId == id && !x.IsDelete, cancellationToken);
        }

        return await _dbContext.VehicleMaintenanceRecords
            .AsNoTracking()
            .Include(x => x.Vehicle)
            .Include(x => x.ImplementAsset)
            .Include(x => x.MaintenanceType)
            .FirstOrDefaultAsync(x => x.VehicleMaintenanceRecordId == id && !x.IsDelete, cancellationToken);
    }

    public async Task<MaintenanceReferenceValidationResult> ValidateReferencesAsync(
        long tenantId,
        long? vehicleId,
        long? implementAssetId,
        long maintenanceTypeId,
        CancellationToken cancellationToken = default)
    {
        var check = await _dbContext.TablesList
            .AsNoTracking()
            .Select(_ => new
            {
                VehicleNumber = vehicleId.HasValue
                    ? _dbContext.Vehicles
                        .Where(v => v.VehicleId == vehicleId.Value && v.TenantId == tenantId && !v.IsDelete)
                        .Select(v => v.VehicleNumber)
                        .FirstOrDefault()
                    : null,
                Implement = implementAssetId.HasValue
                    ? _dbContext.ImplementAssets
                        .Where(i => i.ImplementAssetId == implementAssetId.Value && i.TenantId == tenantId && !i.IsDelete)
                        .Select(i => new { i.ImplementCode, i.Name })
                        .FirstOrDefault()
                    : null,
                MaintenanceName = _dbContext.MaintenanceTypes
                    .Where(m => m.MaintenanceTypeId == maintenanceTypeId && (m.TenantId == tenantId || m.TenantId == 0) && !m.IsDelete)
                    .Select(m => m.MaintenanceName)
                    .FirstOrDefault()
            })
            .FirstAsync(cancellationToken);

        return new MaintenanceReferenceValidationResult(
            !vehicleId.HasValue || check.VehicleNumber != null,
            check.VehicleNumber,
            !implementAssetId.HasValue || check.Implement != null,
            check.Implement?.ImplementCode,
            check.Implement?.Name,
            check.MaintenanceName != null,
            check.MaintenanceName);
    }

    public async Task<bool> VehicleExistsAsync(long vehicleId, long tenantId, CancellationToken cancellationToken = default)
    {
        return await _dbContext.Vehicles
            .AsNoTracking()
            .AnyAsync(x => x.VehicleId == vehicleId && x.TenantId == tenantId && !x.IsDelete, cancellationToken);
    }

    public async Task<bool> ImplementAssetExistsAsync(long implementAssetId, long tenantId, CancellationToken cancellationToken = default)
    {
        return await _dbContext.ImplementAssets
            .AsNoTracking()
            .AnyAsync(x => x.ImplementAssetId == implementAssetId && x.TenantId == tenantId && !x.IsDelete, cancellationToken);
    }

    public async Task<bool> MaintenanceTypeExistsAsync(long maintenanceTypeId, long tenantId, CancellationToken cancellationToken = default)
    {
        return await _dbContext.MaintenanceTypes
            .AsNoTracking()
            .AnyAsync(x => x.MaintenanceTypeId == maintenanceTypeId && (x.TenantId == tenantId || x.TenantId == 0) && !x.IsDelete, cancellationToken);
    }

    public async Task<bool> HasExpensesAsync(long vehicleMaintenanceRecordId, CancellationToken cancellationToken = default)
    {
        return await _dbContext.Expenses
            .AsNoTracking()
            .AnyAsync(x => x.VehicleMaintenanceRecordId == vehicleMaintenanceRecordId && !x.IsDelete, cancellationToken);
    }

    public async Task<VehicleMaintenanceRecord> AddAsync(VehicleMaintenanceRecord entity, CancellationToken cancellationToken = default)
    {
        _dbContext.VehicleMaintenanceRecords.Add(entity);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return entity;
    }

    public async Task UpdateAsync(VehicleMaintenanceRecord entity, CancellationToken cancellationToken = default)
    {
        if (_dbContext.Entry(entity).State == EntityState.Detached)
        {
            _dbContext.VehicleMaintenanceRecords.Update(entity);
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public Task DeleteAsync(VehicleMaintenanceRecord entity, CancellationToken cancellationToken = default)
    {
        entity.IsDelete = true;
        return UpdateAsync(entity, cancellationToken);
    }
}
