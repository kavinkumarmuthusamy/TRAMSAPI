using Microsoft.AspNetCore.Mvc;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.VehicleMaintenanceRecords;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Web.Common;

namespace TRAMSAPI.Web.Controllers.Maintenance;

[Route("api/vehicle-maintenance-records")]
public class VehicleMaintenanceRecordsController : ApiControllerBase
{
    private readonly IVehicleMaintenanceRecordService _recordService;

    public VehicleMaintenanceRecordsController(
        IVehicleMaintenanceRecordService recordService,
        ICurrentUser currentUser)
        : base(currentUser)
    {
        _recordService = recordService;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll(
        [FromQuery] PaginationFilterDto filter,
        [FromQuery] long? vehicleId,
        [FromQuery] long? implementAssetId,
        [FromQuery] long? maintenanceTypeId,
        [FromQuery] DateOnly? fromDate,
        [FromQuery] DateOnly? toDate,
        CancellationToken cancellationToken)
    {
        if (!TryResolveTenantId(filter.TenantId, out var resolvedTenantId, out var error))
            return error!;

        var result = await _recordService.GetAllAsync(
            resolvedTenantId,
            vehicleId,
            implementAssetId,
            maintenanceTypeId,
            fromDate,
            toDate,
            filter,
            cancellationToken);

        return FromServiceResult(result);
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> GetById(
        long id,
        CancellationToken cancellationToken)
    {
        var result = await _recordService.GetByIdAsync(id, cancellationToken);
        if (result.Response.Data != null && !TryResolveTenantId(result.Response.Data.TenantId, out _, out var error))
            return error!;

        return FromServiceResult(result);
    }

    [HttpPost]
    public async Task<IActionResult> Create(
        [FromBody] CreateVehicleMaintenanceRecordRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryResolveTenantAndUser(request.TenantId, out var resolvedTenantId, out var resolvedUserId, out var error))
            return error!;

        request.TenantId = resolvedTenantId;
        request.CreatedBy = resolvedUserId;

        var result = await _recordService.CreateAsync(request, cancellationToken);
        return CreatedFromServiceResult(
            result,
            nameof(GetById),
            new { id = result.Response.Data?.VehicleMaintenanceRecordId });
    }

    [HttpPut("{id:long}")]
    public async Task<IActionResult> Update(
        long id,
        [FromBody] UpdateVehicleMaintenanceRecordRequest request,
        CancellationToken cancellationToken)
    {
        var existing = await _recordService.GetByIdAsync(id, cancellationToken);
        if (existing.Response.Data != null && !TryResolveTenantId(existing.Response.Data.TenantId, out _, out var error))
            return error!;

        var result = await _recordService.UpdateAsync(id, request, cancellationToken);
        return FromServiceResult(result);
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(
        long id,
        CancellationToken cancellationToken)
    {
        var existing = await _recordService.GetByIdAsync(id, cancellationToken);
        if (existing.Response.Data != null && !TryResolveTenantId(existing.Response.Data.TenantId, out _, out var error))
            return error!;

        var result = await _recordService.DeleteAsync(id, cancellationToken);
        return FromServiceResult(result);
    }
}
