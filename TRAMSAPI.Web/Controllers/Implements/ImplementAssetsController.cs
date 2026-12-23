using Microsoft.AspNetCore.Mvc;
using TRAMSAPI.Application.DTOs.Implements;
using TRAMSAPI.Application.DTOs.Uploads;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Web.Common;

namespace TRAMSAPI.Web.Controllers.Implements;

[Route("api/implement-assets")]
public class ImplementAssetsController : ApiControllerBase
{
    private readonly IImplementAssetService _service;

    public ImplementAssetsController(IImplementAssetService service, ICurrentUser currentUser)
        : base(currentUser)
    {
        _service = service;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] ImplementAssetFilterDto filter, CancellationToken ct)
    {
        if (!TryResolveTenantId(filter.TenantId, out var tenantId, out var error))
            return error!;

        var result = await _service.GetAllAsync(tenantId, filter, ct);
        return FromServiceResult(result);
    }

    [HttpGet("next-code")]
    public async Task<IActionResult> GetNextCode([FromQuery] long? tenantId, CancellationToken ct)
    {
        if (!TryResolveTenantId(tenantId, out var resolvedTenantId, out var error))
            return error!;

        var result = await _service.GetNextCodeAsync(resolvedTenantId, ct);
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
        [FromBody] CreateImplementAssetRequest request,
        CancellationToken ct = default) =>
        CreateCoreAsync(request, null, ct);

    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public async Task<IActionResult> Create(
        [FromForm] CreateImplementAssetRequest request,
        IFormFile? imageFile = null,
        CancellationToken ct = default)
    {
        await using var uploads = new OpenedUploadScope();
        return await CreateCoreAsync(request, uploads.Track(imageFile), ct);
    }

    [HttpPut("{id:long}")]
    [Consumes("application/json")]
    [ApiExplorerSettings(IgnoreApi = true)]
    public Task<IActionResult> UpdateJson(
        long id,
        [FromQuery] long? tenantId,
        [FromBody] UpdateImplementAssetRequest request,
        CancellationToken ct = default) =>
        UpdateCoreAsync(id, tenantId, request, null, ct);

    [HttpPut("{id:long}")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public async Task<IActionResult> Update(
        long id,
        [FromQuery] long? tenantId,
        [FromForm] UpdateImplementAssetRequest request,
        IFormFile? imageFile = null,
        CancellationToken ct = default)
    {
        await using var uploads = new OpenedUploadScope();
        return await UpdateCoreAsync(id, tenantId, request, uploads.Track(imageFile), ct);
    }

    private async Task<IActionResult> CreateCoreAsync(
        CreateImplementAssetRequest request,
        FileUploadInput? imageFile,
        CancellationToken ct)
    {
        if (!TryResolveTenantAndUser(request.TenantId, out var tenantId, out var actorUserId, out var error))
            return error!;

        var result = await _service.CreateAsync(tenantId, actorUserId, request, imageFile, ct);
        return CreatedFromServiceResult(result, nameof(GetById), new { id = result.Data?.ImplementAssetId, tenantId });
    }

    private async Task<IActionResult> UpdateCoreAsync(
        long id,
        long? tenantId,
        UpdateImplementAssetRequest request,
        FileUploadInput? imageFile,
        CancellationToken ct)
    {
        if (!TryResolveTenantId(tenantId, out var resolvedTenantId, out var error))
            return error!;

        var result = await _service.UpdateAsync(resolvedTenantId, id, request, imageFile, ct);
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
