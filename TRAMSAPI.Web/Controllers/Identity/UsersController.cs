using Microsoft.AspNetCore.Mvc;
using TRAMSAPI.Application.DTOs.Identity;
using TRAMSAPI.Application.DTOs.Uploads;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Web.Common;

namespace TRAMSAPI.Web.Controllers.Identity;

[Route("api/users")]
public class UsersController : ApiControllerBase
{
    private readonly IUserService _service;

    public UsersController(IUserService service, ICurrentUser currentUser) : base(currentUser)
    {
        _service = service;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] UserFilterDto filter, CancellationToken ct)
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
        [FromBody] CreateUserRequest request,
        CancellationToken ct = default) =>
        CreateCoreAsync(request, null, ct);

    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public async Task<IActionResult> Create(
        [FromForm] CreateUserRequest request,
        IFormFile? profileImageFile = null,
        CancellationToken ct = default)
    {
        await using var uploads = new OpenedUploadScope();
        return await CreateCoreAsync(request, uploads.Track(profileImageFile), ct);
    }

    [HttpPut("{id:long}")]
    [Consumes("application/json")]
    [ApiExplorerSettings(IgnoreApi = true)]
    public Task<IActionResult> UpdateJson(
        long id,
        [FromQuery] long? tenantId,
        [FromBody] UpdateUserRequest request,
        CancellationToken ct = default) =>
        UpdateCoreAsync(id, tenantId, request, null, ct);

    [HttpPut("{id:long}")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public async Task<IActionResult> Update(
        long id,
        [FromQuery] long? tenantId,
        [FromForm] UpdateUserRequest request,
        IFormFile? profileImageFile = null,
        CancellationToken ct = default)
    {
        await using var uploads = new OpenedUploadScope();
        return await UpdateCoreAsync(id, tenantId, request, uploads.Track(profileImageFile), ct);
    }

    private async Task<IActionResult> CreateCoreAsync(
        CreateUserRequest request,
        FileUploadInput? profileImageFile,
        CancellationToken ct)
    {
        if (!TryResolveTenantAndUser(request.TenantId, out var tenantId, out var actorUserId, out var error))
            return error!;

        var result = await _service.CreateAsync(tenantId, actorUserId, request, profileImageFile, ct);
        return CreatedFromServiceResult(result, nameof(GetById), new { id = result.Data?.UserId, tenantId });
    }

    private async Task<IActionResult> UpdateCoreAsync(
        long id,
        long? tenantId,
        UpdateUserRequest request,
        FileUploadInput? profileImageFile,
        CancellationToken ct)
    {
        if (!TryResolveTenantAndUser(tenantId, out var resolvedTenantId, out var actorUserId, out var error))
            return error!;

        var result = await _service.UpdateAsync(resolvedTenantId, id, actorUserId, request, profileImageFile, ct);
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
