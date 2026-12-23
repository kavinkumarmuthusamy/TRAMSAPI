using Microsoft.AspNetCore.Mvc;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Uploads;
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
    [Consumes("application/json")]
    [ApiExplorerSettings(IgnoreApi = true)]
    public Task<IActionResult> CreateJson(
        [FromBody] CreateVehicleMaintenanceRecordRequest request,
        CancellationToken cancellationToken = default) =>
        CreateCoreAsync(request, null, cancellationToken);

    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public async Task<IActionResult> Create(
        [FromForm] CreateVehicleMaintenanceRecordRequest request,
        IFormFile? invoiceFile = null,
        CancellationToken cancellationToken = default)
    {
        await using var uploads = new OpenedUploadScope();
        return await CreateCoreAsync(request, uploads.Track(invoiceFile), cancellationToken);
    }

    [HttpPut("{id:long}")]
    [Consumes("application/json")]
    [ApiExplorerSettings(IgnoreApi = true)]
    public Task<IActionResult> UpdateJson(
        long id,
        [FromBody] UpdateVehicleMaintenanceRecordRequest request,
        CancellationToken cancellationToken = default) =>
        UpdateCoreAsync(id, request, null, cancellationToken);

    [HttpPut("{id:long}")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public async Task<IActionResult> Update(
        long id,
        [FromForm] UpdateVehicleMaintenanceRecordRequest request,
        IFormFile? invoiceFile = null,
        CancellationToken cancellationToken = default)
    {
        await using var uploads = new OpenedUploadScope();
        return await UpdateCoreAsync(id, request, uploads.Track(invoiceFile), cancellationToken);
    }

    private async Task<IActionResult> CreateCoreAsync(
        CreateVehicleMaintenanceRecordRequest request,
        FileUploadInput? invoiceFile,
        CancellationToken cancellationToken)
    {
        if (!TryResolveTenantAndUser(request.TenantId, out var resolvedTenantId, out var resolvedUserId, out var error))
            return error!;

        request.TenantId = resolvedTenantId;
        request.CreatedBy = resolvedUserId;

        var result = await _recordService.CreateAsync(request, invoiceFile, cancellationToken);
        return CreatedFromServiceResult(
            result,
            nameof(GetById),
            new { id = result.Response.Data?.VehicleMaintenanceRecordId });
    }

    private async Task<IActionResult> UpdateCoreAsync(
        long id,
        UpdateVehicleMaintenanceRecordRequest request,
        FileUploadInput? invoiceFile,
        CancellationToken cancellationToken)
    {
        var existing = await _recordService.GetByIdAsync(id, cancellationToken);
        if (existing.Response.Data != null && !TryResolveTenantId(existing.Response.Data.TenantId, out _, out var error))
            return error!;

        var result = await _recordService.UpdateAsync(id, request, invoiceFile, cancellationToken);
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
