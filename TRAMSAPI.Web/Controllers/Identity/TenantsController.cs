using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Identity;
using TRAMSAPI.Application.DTOs.Uploads;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Web.Common;

namespace TRAMSAPI.Web.Controllers.Identity;

[Route("api/tenants")]
public class TenantsController : ApiControllerBase
{
    private readonly ITenantService _service;

    public TenantsController(ITenantService service, ICurrentUser currentUser) : base(currentUser)
    {
        _service = service;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] PaginationFilterDto filter, CancellationToken ct)
    {
        var result = await _service.GetAllAsync(filter, ct);
        return FromServiceResult(result);
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> GetById(long id, CancellationToken ct)
    {
        var result = await _service.GetByIdAsync(id, ct);
        return FromServiceResult(result);
    }

    [HttpPost]
    [Authorize(Roles = "Developer")]
    [Consumes("application/json")]
    [ApiExplorerSettings(IgnoreApi = true)]
    public Task<IActionResult> CreateJson(
        [FromBody] CreateTenantRequest request,
        CancellationToken ct = default) =>
        CreateCoreAsync(request, null, ct);

    [HttpPost]
    [Authorize(Roles = "Developer")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public async Task<IActionResult> Create(
        [FromForm] CreateTenantRequest request,
        IFormFile? logoFile = null,
        CancellationToken ct = default)
    {
        await using var uploads = new OpenedUploadScope();
        return await CreateCoreAsync(request, uploads.Track(logoFile), ct);
    }

    [HttpPut("{id:long}")]
    [Consumes("application/json")]
    [ApiExplorerSettings(IgnoreApi = true)]
    public Task<IActionResult> UpdateJson(
        long id,
        [FromBody] UpdateTenantRequest request,
        CancellationToken ct = default) =>
        UpdateCoreAsync(id, request, null, ct);

    [HttpPut("{id:long}")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public async Task<IActionResult> Update(
        long id,
        [FromForm] UpdateTenantRequest request,
        IFormFile? logoFile = null,
        CancellationToken ct = default)
    {
        await using var uploads = new OpenedUploadScope();
        return await UpdateCoreAsync(id, request, uploads.Track(logoFile), ct);
    }

    private async Task<IActionResult> CreateCoreAsync(
        CreateTenantRequest request,
        FileUploadInput? logoFile,
        CancellationToken ct)
    {
        if (!TryResolveUserId(out var actorUserId, out var error))
            return error!;

        var result = await _service.CreateAsync(request, actorUserId, logoFile, ct);
        return CreatedFromServiceResult(result, nameof(GetById), new { id = result.Data?.TenantId });
    }

    private async Task<IActionResult> UpdateCoreAsync(
        long id,
        UpdateTenantRequest request,
        FileUploadInput? logoFile,
        CancellationToken ct)
    {
        if (!TryResolveUserId(out var actorUserId, out var error))
            return error!;

        var result = await _service.UpdateAsync(id, request, actorUserId, logoFile, ct);
        return FromServiceResult(result);
    }

    [HttpDelete("{id:long}")]
    [Authorize(Roles = "Developer")]
    public async Task<IActionResult> Delete(long id, CancellationToken ct)
    {
        var result = await _service.DeleteAsync(id, ct);
        return FromServiceResult(result);
    }
}
