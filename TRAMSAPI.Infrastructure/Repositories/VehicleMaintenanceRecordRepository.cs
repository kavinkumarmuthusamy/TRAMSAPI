using Microsoft.EntityFrameworkCore;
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
        var query = _dbContext.VehicleMaintenanceRecords
            .AsNoTracking()
            .Where(x => !x.IsDelete)
            .Include(x => x.Vehicle)
            .Include(x => x.ImplementAsset)
            .Include(x => x.MaintenanceType)
            .AsQueryable();

        if (tenantId.HasValue)
        {
            query = query.Where(x => x.TenantId == tenantId.Value);
        }

        if (vehicleId.HasValue)
        {
            query = query.Where(x => x.VehicleId == vehicleId.Value);
        }

        if (implementAssetId.HasValue)
        {
            query = query.Where(x => x.ImplementAssetId == implementAssetId.Value);
        }

        if (maintenanceTypeId.HasValue)
        {
            query = query.Where(x => x.MaintenanceTypeId == maintenanceTypeId.Value);
        }

        if (fromDate.HasValue)
        {
            query = query.Where(x => x.ServiceDate >= fromDate.Value);
        }

        if (toDate.HasValue)
        {
            query = query.Where(x => x.ServiceDate <= toDate.Value);
        }

        return await query
            .OrderByDescending(x => x.ServiceDate)
            .ThenByDescending(x => x.VehicleMaintenanceRecordId)
            .ToListAsync(cancellationToken);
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
