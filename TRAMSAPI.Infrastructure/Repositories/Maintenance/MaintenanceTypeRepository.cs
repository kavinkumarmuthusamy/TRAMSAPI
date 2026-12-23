using Microsoft.EntityFrameworkCore;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Infrastructure.Persistence;

namespace TRAMSAPI.Infrastructure.Repositories;

/// <summary>
/// EF Core repository implementation for <see cref="MaintenanceType"/>.
/// </summary>
public class MaintenanceTypeRepository : IMaintenanceTypeRepository
{
    private readonly ApplicationDbContext _dbContext;

    public MaintenanceTypeRepository(ApplicationDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyList<MaintenanceType>> GetAllAsync(
        long? tenantId = null,
        bool? isActive = null,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.MaintenanceTypes
            .AsNoTracking()
            .Where(x => !x.IsDelete)
            .AsQueryable();

        if (tenantId.HasValue)
        {
            query = query.Where(x => x.TenantId == tenantId.Value || x.TenantId == 0);
        }

        if (isActive.HasValue)
        {
            query = query.Where(x => x.IsActive == isActive.Value);
        }

        return await query
            .OrderByDescending(x => tenantId.HasValue && x.TenantId == tenantId.Value)
            .ThenBy(x => x.MaintenanceName)
            .ToListAsync(cancellationToken);
    }

    public async Task<MaintenanceType?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        return await _dbContext.MaintenanceTypes
            .FirstOrDefaultAsync(x => x.MaintenanceTypeId == id && !x.IsDelete, cancellationToken);
    }

    public async Task<bool> TenantExistsAsync(long tenantId, CancellationToken cancellationToken = default)
    {
        if (tenantId == 0) return true;
        return await _dbContext.TenantMasters
            .AsNoTracking()
            .AnyAsync(x => x.TenantId == tenantId && !x.IsDelete, cancellationToken);
    }

    public async Task<bool> ExistsByNameAsync(
        long tenantId,
        string maintenanceName,
        long? excludeId = null,
        CancellationToken cancellationToken = default)
    {
        var normalized = maintenanceName.ToLower();
        return await _dbContext.MaintenanceTypes
            .AsNoTracking()
            .AnyAsync(
                x => (x.TenantId == tenantId || x.TenantId == 0)
                     && !x.IsDelete
                     && x.MaintenanceName.ToLower() == normalized
                     && (!excludeId.HasValue || x.MaintenanceTypeId != excludeId.Value),
                cancellationToken);
    }

    public async Task<bool> HasMaintenanceRecordsAsync(long maintenanceTypeId, CancellationToken cancellationToken = default)
    {
        return await _dbContext.VehicleMaintenanceRecords
            .AsNoTracking()
            .AnyAsync(x => x.MaintenanceTypeId == maintenanceTypeId && !x.IsDelete, cancellationToken);
    }

    public async Task<MaintenanceType> AddAsync(MaintenanceType entity, CancellationToken cancellationToken = default)
    {
        _dbContext.MaintenanceTypes.Add(entity);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return entity;
    }

    public async Task UpdateAsync(MaintenanceType entity, CancellationToken cancellationToken = default)
    {
        if (_dbContext.Entry(entity).State == EntityState.Detached)
        {
            _dbContext.MaintenanceTypes.Update(entity);
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public Task DeleteAsync(MaintenanceType entity, CancellationToken cancellationToken = default)
    {
        entity.IsDelete = true;
        return UpdateAsync(entity, cancellationToken);
    }
}
