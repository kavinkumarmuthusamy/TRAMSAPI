using Microsoft.AspNetCore.Mvc;
using TRAMSAPI.Application.DTOs;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Uploads;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Web.Common;

namespace TRAMSAPI.Web.Controllers.VehicleMaster;

[Route("api/vehicle-master/vehicles")]
public class VehiclesController : ApiControllerBase
{
    private readonly IVehicleService _service;

    public VehiclesController(IVehicleService service, ICurrentUser currentUser)
        : base(currentUser)
    {
        _service = service;
    }

    [HttpPost]
    [Consumes("application/json")]
    [ApiExplorerSettings(IgnoreApi = true)]
    public Task<IActionResult> CreateJson([FromBody] CreateVehicleDto dto) =>
        CreateCoreAsync(dto, null);

    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(55 * 1024 * 1024)]
    public async Task<IActionResult> Create(
        [FromForm] CreateVehicleDto dto,
        IFormFile? imageFile = null,
        IFormFile? rcBookFile = null,
        IFormFile? insuranceFile = null,
        IFormFile? fitnessCertFile = null,
        IFormFile? permitFile = null)
    {
        await using var uploads = new OpenedUploadScope();
        var files = new VehicleMediaFiles(
            Image: uploads.Track(imageFile),
            RcBook: uploads.Track(rcBookFile),
            Insurance: uploads.Track(insuranceFile),
            FitnessCert: uploads.Track(fitnessCertFile),
            Permit: uploads.Track(permitFile));

        return await CreateCoreAsync(dto, files);
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] PaginationFilterDto filter)
    {
        if (!TryResolveTenantId(filter.TenantId, out var resolvedTenantId, out var error))
            return error!;

        var result = await _service.GetAllAsync(resolvedTenantId, filter);
        return FromServiceResult(result);
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> GetById(long id, [FromQuery] long? tenantId = null)
    {
        if (!TryResolveTenantId(tenantId, out var resolvedTenantId, out var error))
            return error!;

        var result = await _service.GetByIdAsync(id, resolvedTenantId);
        return FromServiceResult(result);
    }

    [HttpPut("{id:long}")]
    [Consumes("application/json")]
    [ApiExplorerSettings(IgnoreApi = true)]
    public Task<IActionResult> UpdateJson(
        long id,
        [FromQuery] long? tenantId,
        [FromBody] UpdateVehicleDto dto) =>
        UpdateCoreAsync(id, tenantId, dto, null);

    [HttpPut("{id:long}")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(55 * 1024 * 1024)]
    public async Task<IActionResult> Update(
        long id,
        [FromQuery] long? tenantId,
        [FromForm] UpdateVehicleDto dto,
        IFormFile? imageFile = null,
        IFormFile? rcBookFile = null,
        IFormFile? insuranceFile = null,
        IFormFile? fitnessCertFile = null,
        IFormFile? permitFile = null)
    {
        await using var uploads = new OpenedUploadScope();
        var files = new VehicleMediaFiles(
            Image: uploads.Track(imageFile),
            RcBook: uploads.Track(rcBookFile),
            Insurance: uploads.Track(insuranceFile),
            FitnessCert: uploads.Track(fitnessCertFile),
            Permit: uploads.Track(permitFile));

        return await UpdateCoreAsync(id, tenantId, dto, files);
    }

    private async Task<IActionResult> CreateCoreAsync(CreateVehicleDto dto, VehicleMediaFiles? files)
    {
        if (!TryResolveTenantAndUser(dto.TenantId, out var resolvedTenantId, out var resolvedUserId, out var error))
            return error!;

        dto.TenantId = resolvedTenantId;
        dto.CreatedBy = resolvedUserId;

        var result = await _service.CreateAsync(dto, files);
        return CreatedFromServiceResult(result, nameof(GetById), new { id = result.Data?.VehicleId, tenantId = resolvedTenantId });
    }

    private async Task<IActionResult> UpdateCoreAsync(long id, long? tenantId, UpdateVehicleDto dto, VehicleMediaFiles? files)
    {
        if (!TryResolveTenantAndUser(tenantId, out var resolvedTenantId, out var resolvedUserId, out var error))
            return error!;

        dto.UpdatedBy = resolvedUserId;

        var result = await _service.UpdateAsync(id, resolvedTenantId, dto, files);
        return FromServiceResult(result);
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(long id, [FromQuery] long? tenantId = null)
    {
        if (!TryResolveTenantId(tenantId, out var resolvedTenantId, out var error))
            return error!;

        var result = await _service.DeleteAsync(id, resolvedTenantId);
        return FromServiceResult(result);
    }
}
