using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Application.Interfaces;

/// <summary>
/// Data access contract for <see cref="VehicleMaintenanceRecord"/> entities.
/// </summary>
public interface IVehicleMaintenanceRecordRepository
{
    Task<IReadOnlyList<VehicleMaintenanceRecord>> GetAllAsync(
        long? tenantId = null,
        long? vehicleId = null,
        long? implementAssetId = null,
        long? maintenanceTypeId = null,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        CancellationToken cancellationToken = default);

    Task<VehicleMaintenanceRecord?> GetByIdAsync(long id, bool trackChanges = false, CancellationToken cancellationToken = default);
    Task<bool> VehicleExistsAsync(long vehicleId, long tenantId, CancellationToken cancellationToken = default);
    Task<bool> ImplementAssetExistsAsync(long implementAssetId, long tenantId, CancellationToken cancellationToken = default);
    Task<bool> MaintenanceTypeExistsAsync(long maintenanceTypeId, long tenantId, CancellationToken cancellationToken = default);
    Task<bool> HasExpensesAsync(long vehicleMaintenanceRecordId, CancellationToken cancellationToken = default);
    Task<VehicleMaintenanceRecord> AddAsync(VehicleMaintenanceRecord entity, CancellationToken cancellationToken = default);
    Task UpdateAsync(VehicleMaintenanceRecord entity, CancellationToken cancellationToken = default);
    Task DeleteAsync(VehicleMaintenanceRecord entity, CancellationToken cancellationToken = default);
}
