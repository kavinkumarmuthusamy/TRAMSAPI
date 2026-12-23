using TRAMSAPI.Application.DTOs;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Uploads;

namespace TRAMSAPI.Application.Interfaces;

public interface IVehicleService
{
    Task<ServiceResult<VehicleResponseDto>> CreateAsync(CreateVehicleDto dto, VehicleMediaFiles? files = null);
    Task<ServiceResult<PagedResultDto<VehicleResponseDto>>> GetAllAsync(long tenantId, PaginationFilterDto? filter = null);
    Task<ServiceResult<VehicleResponseDto>> GetByIdAsync(long id, long tenantId);
    Task<ServiceResult<VehicleResponseDto>> UpdateAsync(long id, long tenantId, UpdateVehicleDto dto, VehicleMediaFiles? files = null);
    Task<ServiceResult<bool>> DeleteAsync(long id, long tenantId);
}
