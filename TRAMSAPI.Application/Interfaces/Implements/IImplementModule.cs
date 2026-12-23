using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Implements;
using TRAMSAPI.Application.DTOs.Uploads;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Application.Interfaces;

public interface IImplementRepository
{
    // ImplementationMaster
    Task<(IReadOnlyList<ImplementationMaster> Items, int TotalCount)> GetPagedMastersAsync(long tenantId, PaginationFilterDto filter, long? vehicleTypeId = null, bool? isActive = null, CancellationToken ct = default);
    Task<ImplementationMaster?> GetMasterByIdAsync(long tenantId, long id, CancellationToken ct = default);
    Task<bool> MasterNameExistsAsync(long tenantId, string name, long? excludeId = null, CancellationToken ct = default);
    Task<bool> VehicleTypeExistsAsync(long tenantId, long vehicleTypeId, CancellationToken ct = default);
    Task<Dictionary<long, string>> GetVehicleTypeNamesAsync(long tenantId, CancellationToken ct = default);
    Task<ImplementationMaster> AddMasterAsync(ImplementationMaster entity, CancellationToken ct = default);
    Task UpdateMasterAsync(ImplementationMaster entity, CancellationToken ct = default);

    // ImplementAsset
    Task<(IReadOnlyList<ImplementAsset> Items, int TotalCount)> GetPagedAssetsAsync(long tenantId, ImplementAssetFilterDto filter, CancellationToken ct = default);
    Task<ImplementAsset?> GetAssetByIdAsync(long tenantId, long id, CancellationToken ct = default);
    Task<bool> AssetCodeExistsAsync(long tenantId, string code, long? excludeId = null, CancellationToken ct = default);
    Task<string> GetNextImplementCodeAsync(long tenantId, CancellationToken ct = default);
    Task<Dictionary<long, string>> GetMasterNamesAsync(long tenantId, CancellationToken ct = default);
    Task<ImplementAsset> AddAssetAsync(ImplementAsset entity, CancellationToken ct = default);
    Task UpdateAssetAsync(ImplementAsset entity, CancellationToken ct = default);
}

public interface IImplementationMasterService
{
    Task<ServiceResult<PagedResultDto<ImplementationMasterDto>>> GetAllAsync(long tenantId, PaginationFilterDto filter, long? vehicleTypeId = null, bool? isActive = null, CancellationToken ct = default);
    Task<ServiceResult<ImplementationMasterDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default);
    Task<ServiceResult<ImplementationMasterDto>> CreateAsync(long tenantId, long actorUserId, CreateImplementationMasterRequest request, CancellationToken ct = default);
    Task<ServiceResult<ImplementationMasterDto>> UpdateAsync(long tenantId, long id, UpdateImplementationMasterRequest request, bool isDeveloper = false, CancellationToken ct = default);
    Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, bool isDeveloper = false, CancellationToken ct = default);
}

public interface IImplementAssetService
{
    Task<ServiceResult<PagedResultDto<ImplementAssetDto>>> GetAllAsync(long tenantId, ImplementAssetFilterDto filter, CancellationToken ct = default);
    Task<ServiceResult<ImplementAssetDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default);
    Task<ServiceResult<string>> GetNextCodeAsync(long tenantId, CancellationToken ct = default);
    Task<ServiceResult<ImplementAssetDto>> CreateAsync(long tenantId, long actorUserId, CreateImplementAssetRequest request, FileUploadInput? imageFile = null, CancellationToken ct = default);
    Task<ServiceResult<ImplementAssetDto>> UpdateAsync(long tenantId, long id, UpdateImplementAssetRequest request, FileUploadInput? imageFile = null, CancellationToken ct = default);
    Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, CancellationToken ct = default);
}
