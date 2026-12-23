using Microsoft.EntityFrameworkCore;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;
using TRAMSAPI.Infrastructure.Persistence;

namespace TRAMSAPI.Infrastructure.Repositories.VehicleMaster;

public class VehicleRepository : IVehicleRepository
{
    private readonly ApplicationDbContext _context;

    public VehicleRepository(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<Vehicle> CreateAsync(Vehicle entity)
    {
        _context.Vehicles.Add(entity);
        await _context.SaveChangesAsync();
        return entity;
    }

    public async Task<IEnumerable<Vehicle>> GetAllAsync(long tenantId)
    {
        return await _context.Vehicles
            .Include(v => v.VehicleType)
            .Include(v => v.Brand)
            .Include(v => v.FuelType)
            .Where(v => v.TenantId == tenantId)
            .OrderBy(v => v.VehicleNumber)
            .AsNoTracking()
            .ToListAsync();
    }

    public async Task<(IReadOnlyList<Vehicle> Items, int TotalCount)> GetPagedAsync(long tenantId, PaginationFilterDto filter)
    {
        var query = _context.Vehicles
            .AsNoTracking()
            .Where(v => v.TenantId == tenantId);

        if (filter.NormalizedSearch is { } s)
        {
            query = query.Where(v =>
                v.VehicleNumber.ToLower().Contains(s) ||
                (v.ModelName != null && v.ModelName.ToLower().Contains(s)) ||
                (v.Brand != null && v.Brand.BrandName.ToLower().Contains(s)) ||
                (v.VehicleType != null && v.VehicleType.TypeName.ToLower().Contains(s)));
        }

        var pageQuery = query
            .OrderBy(v => v.VehicleNumber)
            .Skip((filter.NormalizedPageNumber - 1) * filter.NormalizedPageSize)
            .Take(filter.NormalizedPageSize)
            .Select(v => new Vehicle
            {
                VehicleId = v.VehicleId,
                TenantId = v.TenantId,
                VehicleTypeId = v.VehicleTypeId,
                VehicleBrandId = v.VehicleBrandId,
                FuelTypeId = v.FuelTypeId,
                VehicleNumber = v.VehicleNumber,
                ModelName = v.ModelName,
                ManufacturingYear = v.ManufacturingYear,
                PurchaseDate = v.PurchaseDate,
                PurchasePrice = v.PurchasePrice,
                CurrentKilometers = v.CurrentKilometers,
                TopSpeed = v.TopSpeed,
                IsImplement = v.IsImplement,
                OwnershipType = v.OwnershipType,
                VehicleStatus = v.VehicleStatus,
                ImageUrl = v.ImageUrl,
                RcBookUrl = v.RcBookUrl,
                InsuranceUrl = v.InsuranceUrl,
                FitnessCertUrl = v.FitnessCertUrl,
                PermitUrl = v.PermitUrl,
                Description = v.Description,
                CreatedAt = v.CreatedAt,
                UpdatedAt = v.UpdatedAt,
                UpdatedBy = v.UpdatedBy,
                VehicleType = v.VehicleType == null ? null! : new VehicleType { VehicleTypeId = v.VehicleType.VehicleTypeId, TypeName = v.VehicleType.TypeName },
                Brand = v.Brand == null ? null! : new VehicleBrand { VehicleBrandId = v.Brand.VehicleBrandId, BrandName = v.Brand.BrandName },
                FuelType = v.FuelType == null ? null! : new FuelType { FuelTypeId = v.FuelType.FuelTypeId, FuelName = v.FuelType.FuelName }
            });

        return await PagedQueryHelper.ExecutePagedAsync(query, pageQuery, filter.NormalizedPageNumber);
    }

    public Task<Vehicle?> GetByIdAsync(long id, long tenantId, bool asNoTracking = true)
    {
        IQueryable<Vehicle> query = _context.Vehicles;
        if (asNoTracking)
        {
            query = query
                .Include(v => v.VehicleType)
                .Include(v => v.Brand)
                .Include(v => v.FuelType)
                .AsNoTracking();
        }

        return query.FirstOrDefaultAsync(v => v.VehicleId == id && v.TenantId == tenantId);
    }

    public async Task<Vehicle> UpdateAsync(Vehicle entity)
    {
        if (_context.Entry(entity).State == EntityState.Detached)
            _context.Vehicles.Update(entity);
        await _context.SaveChangesAsync();
        return entity;
    }

    public async Task<bool> DeleteAsync(long id, long tenantId)
    {
        var entity = await _context.Vehicles
            .FirstOrDefaultAsync(v => v.VehicleId == id && v.TenantId == tenantId);

        if (entity == null) return false;

        entity.IsDelete = true;
        entity.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();
        return true;
    }

    public async Task<bool> VehicleNumberExistsAsync(string vehicleNumber, long tenantId, long? excludeId = null)
    {
        var query = _context.Vehicles
            .Where(v => v.VehicleNumber.ToUpper() == vehicleNumber.ToUpper() && v.TenantId == tenantId);

        if (excludeId.HasValue)
            query = query.Where(v => v.VehicleId != excludeId.Value);

        return await query.AnyAsync();
    }

    public async Task<bool> VehicleTypeExistsAsync(long vehicleTypeId, long tenantId)
    {
        return await _context.VehicleTypes
            .AnyAsync(t => t.VehicleTypeId == vehicleTypeId &&
                           (t.TenantId == tenantId || t.TenantId == 0) &&
                           t.Status == VehicleMasterStatus.Active);
    }

    public async Task<bool> VehicleBrandExistsAsync(long vehicleBrandId, long tenantId)
    {
        return await _context.VehicleBrands
            .AnyAsync(b => b.VehicleBrandId == vehicleBrandId &&
                           (b.TenantId == tenantId || b.TenantId == 0) &&
                           b.Status == VehicleMasterStatus.Active);
    }

    public async Task<bool> FuelTypeExistsAsync(long fuelTypeId, long tenantId)
    {
        return await _context.FuelTypes
            .AnyAsync(f => f.FuelTypeId == fuelTypeId &&
                           (f.TenantId == tenantId || f.TenantId == 0) &&
                           f.Status == VehicleMasterStatus.Active);
    }

    public async Task<VehicleReferenceValidationResult> ValidateVehicleReferencesAsync(
        string vehicleNumber,
        long vehicleTypeId,
        long vehicleBrandId,
        long fuelTypeId,
        long tenantId,
        long? excludeVehicleId = null)
    {
        var normalizedNumber = vehicleNumber.Trim().ToUpperInvariant();
        var check = await _context.TablesList
            .AsNoTracking()
            .Select(_ => new
            {
                NumberExists = _context.Vehicles.Any(v =>
                    v.VehicleNumber.ToUpper() == normalizedNumber &&
                    v.TenantId == tenantId &&
                    (!excludeVehicleId.HasValue || v.VehicleId != excludeVehicleId.Value)),
                TypeName = _context.VehicleTypes
                    .Where(t =>
                        t.VehicleTypeId == vehicleTypeId &&
                        (t.TenantId == tenantId || t.TenantId == 0) &&
                        t.Status == VehicleMasterStatus.Active)
                    .Select(t => t.TypeName)
                    .FirstOrDefault(),
                BrandName = _context.VehicleBrands
                    .Where(b =>
                        b.VehicleBrandId == vehicleBrandId &&
                        (b.TenantId == tenantId || b.TenantId == 0) &&
                        b.Status == VehicleMasterStatus.Active)
                    .Select(b => b.BrandName)
                    .FirstOrDefault(),
                FuelName = _context.FuelTypes
                    .Where(f =>
                        f.FuelTypeId == fuelTypeId &&
                        (f.TenantId == tenantId || f.TenantId == 0) &&
                        f.Status == VehicleMasterStatus.Active)
                    .Select(f => f.FuelName)
                    .FirstOrDefault()
            })
            .FirstAsync();

        return new VehicleReferenceValidationResult(
            check.NumberExists,
            check.TypeName != null,
            check.TypeName,
            check.BrandName != null,
            check.BrandName,
            check.FuelName != null,
            check.FuelName);
    }
}
