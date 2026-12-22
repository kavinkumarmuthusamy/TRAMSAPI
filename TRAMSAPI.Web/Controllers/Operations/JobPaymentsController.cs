using Microsoft.AspNetCore.Mvc;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Web.Common;

namespace TRAMSAPI.Web.Controllers.Operations;

[Route("api/job-payments")]
public class JobPaymentsController : ApiControllerBase
{
    private readonly IJobPaymentService _service;

    public JobPaymentsController(IJobPaymentService service, ICurrentUser currentUser) : base(currentUser)
    {
        _service = service;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] JobPaymentFilterDto filter, CancellationToken ct)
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
    public async Task<IActionResult> Create([FromBody] CreateJobPaymentRequest request, CancellationToken ct)
    {
        if (!TryResolveTenantAndUser(request.TenantId, out var tenantId, out var actorUserId, out var error))
            return error!;

        var result = await _service.CreateAsync(tenantId, actorUserId, request, ct);
        return CreatedFromServiceResult(result, nameof(GetById), new { id = result.Data?.JobPaymentId, tenantId });
    }

    [HttpPost("client-batch")]
    public async Task<IActionResult> CreateClientBatch([FromBody] CreateClientBatchJobPaymentRequest request, CancellationToken ct)
    {
        if (!TryResolveTenantAndUser(request.TenantId, out var tenantId, out var actorUserId, out var error))
            return error!;

        var result = await _service.CreateClientBatchAsync(tenantId, actorUserId, request, ct);
        return FromServiceResult(result);
    }

    [HttpPut("{id:long}")]
    public async Task<IActionResult> Update(long id, [FromQuery] long? tenantId, [FromBody] UpdateJobPaymentRequest request, CancellationToken ct)
    {
        if (!TryResolveTenantAndUser(tenantId, out var resolvedTenantId, out var actorUserId, out var error))
            return error!;

        var result = await _service.UpdateAsync(resolvedTenantId, id, actorUserId, request, ct);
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
