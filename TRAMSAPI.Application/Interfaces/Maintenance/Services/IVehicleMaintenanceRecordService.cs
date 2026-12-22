using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.VehicleMaintenanceRecords;

namespace TRAMSAPI.Application.Interfaces;

public interface IVehicleMaintenanceRecordService
{
    Task<ServiceResult<PagedResultDto<VehicleMaintenanceRecordDto>>> GetAllAsync(
        long tenantId,
        long? vehicleId = null,
        long? implementAssetId = null,
        long? maintenanceTypeId = null,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        PaginationFilterDto? filter = null,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<VehicleMaintenanceRecordDto>> GetByIdAsync(long id, CancellationToken cancellationToken = default);
    Task<ServiceResult<VehicleMaintenanceRecordDto>> CreateAsync(CreateVehicleMaintenanceRecordRequest request, CancellationToken cancellationToken = default);
    Task<ServiceResult<VehicleMaintenanceRecordDto>> UpdateAsync(long id, UpdateVehicleMaintenanceRecordRequest request, CancellationToken cancellationToken = default);
    Task<ServiceResult<object?>> DeleteAsync(long id, CancellationToken cancellationToken = default);
}
