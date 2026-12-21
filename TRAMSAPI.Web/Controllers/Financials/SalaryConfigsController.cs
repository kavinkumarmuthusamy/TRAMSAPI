using Microsoft.AspNetCore.Mvc;
using TRAMSAPI.Application.DTOs.Financials;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Web.Common;

namespace TRAMSAPI.Web.Controllers.Financials;

[Route("api/salary-configs")]
public class SalaryConfigsController : ApiControllerBase
{
    private readonly ISalaryConfigService _service;

    public SalaryConfigsController(ISalaryConfigService service, ICurrentUser currentUser) : base(currentUser)
    {
        _service = service;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] SalaryConfigFilterDto filter, CancellationToken ct)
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

    [HttpGet("resolve")]
    public async Task<IActionResult> ResolveRule(
        [FromQuery] long userId,
        [FromQuery] long? vehicleId,
        [FromQuery] long? implementAssetId,
        [FromQuery] long roleId = 4L,
        [FromQuery] DateOnly? workDate = null,
        [FromQuery] long? tenantId = null,
        CancellationToken ct = default)
    {
        if (userId <= 0)
            return FailResponse(StatusCodes.Status400BadRequest, "UserId must be greater than zero.");

        if (roleId <= 0)
            return FailResponse(StatusCodes.Status400BadRequest, "RoleId must be greater than zero.");

        if (!TryResolveTenantId(tenantId, out var resolvedTenantId, out var error))
            return error!;

        var result = await _service.ResolveRuleAsync(resolvedTenantId, userId, vehicleId, implementAssetId, roleId, workDate, ct);
        return FromServiceResult(result);
    }

    [HttpGet("monthly-proration")]
    public async Task<IActionResult> GetMonthlyProration(
        [FromQuery] long userId,
        [FromQuery] int year,
        [FromQuery] int month,
        [FromQuery] long? tenantId = null,
        CancellationToken ct = default)
    {
        if (userId <= 0)
            return FailResponse(StatusCodes.Status400BadRequest, "UserId must be greater than zero.");

        if (!TryResolveTenantId(tenantId, out var resolvedTenantId, out var error))
            return error!;

        var result = await _service.GetMonthlyProrationAsync(resolvedTenantId, userId, year, month, ct);
        return FromServiceResult(result);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateSalaryConfigRequest request, CancellationToken ct)
    {
        if (!TryResolveTenantAndUser(request.TenantId, out var tenantId, out var actorUserId, out var error))
            return error!;

        var result = await _service.CreateAsync(tenantId, actorUserId, request, ct);
        return CreatedFromServiceResult(result, nameof(GetById), new { id = result.Data?.SalaryConfigId, tenantId });
    }

    [HttpPut("{id:long}")]
    public async Task<IActionResult> Update(long id, [FromQuery] long? tenantId, [FromBody] UpdateSalaryConfigRequest request, CancellationToken ct)
    {
        if (!TryResolveTenantId(tenantId, out var resolvedTenantId, out var error))
            return error!;

        var result = await _service.UpdateAsync(resolvedTenantId, id, request, ct);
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
