using Microsoft.AspNetCore.Mvc;
using TRAMSAPI.Application.DTOs.Identity;
using TRAMSAPI.Application.DTOs.Uploads;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Web.Common;

namespace TRAMSAPI.Web.Controllers.Identity;

[Route("api/drivers")]
public class DriversController : ApiControllerBase
{
    private readonly IDriverService _service;

    public DriversController(IDriverService service, ICurrentUser currentUser) : base(currentUser)
    {
        _service = service;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] DriverFilterDto filter, CancellationToken ct)
    {
        if (!TryResolveTenantId(filter.TenantId, out var tenantId, out var error))
            return error!;

        var result = await _service.GetAllAsync(tenantId, filter, ct);
        return FromServiceResult(result);
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> GetById(long id, [FromQuery] long? tenantId, CancellationToken ct)
    {
        if (!TryResolveTenantId(tenantId, out var resolvedTenantId, out var error))
            return error!;

        var result = await _service.GetByIdAsync(resolvedTenantId, id, ct);
        return FromServiceResult(result);
    }

    [HttpPost]
    [Consumes("application/json")]
    [ApiExplorerSettings(IgnoreApi = true)]
    public Task<IActionResult> CreateJson(
        [FromBody] CreateDriverOperatorRequest request,
        CancellationToken ct = default) =>
        CreateCoreAsync(request, null, ct);

    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(25 * 1024 * 1024)]
    public async Task<IActionResult> Create(
        [FromForm] CreateDriverOperatorRequest request,
        IFormFile? licenseFrontFile = null,
        IFormFile? licenseBackFile = null,
        CancellationToken ct = default)
    {
        await using var uploads = new OpenedUploadScope();
        var files = new DriverMediaFiles(
            LicenseFront: uploads.Track(licenseFrontFile),
            LicenseBack: uploads.Track(licenseBackFile));

        return await CreateCoreAsync(request, files, ct);
    }

    [HttpPut("{id:long}")]
    [Consumes("application/json")]
    [ApiExplorerSettings(IgnoreApi = true)]
    public Task<IActionResult> UpdateJson(
        long id,
        [FromQuery] long? tenantId,
        [FromBody] UpdateDriverOperatorRequest request,
        CancellationToken ct = default) =>
        UpdateCoreAsync(id, tenantId, request, null, ct);

    [HttpPut("{id:long}")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(25 * 1024 * 1024)]
    public async Task<IActionResult> Update(
        long id,
        [FromQuery] long? tenantId,
        [FromForm] UpdateDriverOperatorRequest request,
        IFormFile? licenseFrontFile = null,
        IFormFile? licenseBackFile = null,
        CancellationToken ct = default)
    {
        await using var uploads = new OpenedUploadScope();
        var files = new DriverMediaFiles(
            LicenseFront: uploads.Track(licenseFrontFile),
            LicenseBack: uploads.Track(licenseBackFile));

        return await UpdateCoreAsync(id, tenantId, request, files, ct);
    }

    private async Task<IActionResult> CreateCoreAsync(
        CreateDriverOperatorRequest request,
        DriverMediaFiles? files,
        CancellationToken ct)
    {
        if (!TryResolveTenantAndUser(request.TenantId, out var tenantId, out var actorUserId, out var error))
            return error!;

        var result = await _service.CreateAsync(tenantId, actorUserId, request, files, ct);
        return CreatedFromServiceResult(result, nameof(GetById), new { id = result.Data?.DriverOperatorId, tenantId });
    }

    private async Task<IActionResult> UpdateCoreAsync(
        long id,
        long? tenantId,
        UpdateDriverOperatorRequest request,
        DriverMediaFiles? files,
        CancellationToken ct)
    {
        if (!TryResolveTenantId(tenantId, out var resolvedTenantId, out var error))
            return error!;

        var result = await _service.UpdateAsync(resolvedTenantId, id, request, files, ct);
        return FromServiceResult(result);
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(long id, [FromQuery] long? tenantId, CancellationToken ct)
    {
        if (!TryResolveTenantId(tenantId, out var resolvedTenantId, out var error))
            return error!;

        var result = await _service.DeleteAsync(resolvedTenantId, id, ct);
        return FromServiceResult(result);
    }
}
