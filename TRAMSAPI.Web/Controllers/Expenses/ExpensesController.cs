using Microsoft.AspNetCore.Mvc;
using TRAMSAPI.Application.DTOs.Expenses;
using TRAMSAPI.Application.DTOs.Uploads;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Web.Common;

namespace TRAMSAPI.Web.Controllers.Expenses;

[Route("api/expenses")]
public class ExpensesController : ApiControllerBase
{
    private readonly IExpenseService _service;

    public ExpensesController(
        IExpenseService service,
        ICurrentUser currentUser)
        : base(currentUser)
    {
        _service = service;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] ExpenseFilterDto filter)
    {
        if (!TryResolveTenantId(filter.TenantId, out var resolvedTenantId, out var error))
            return error!;

        filter.TenantId = resolvedTenantId;
        var result = await _service.GetAllAsync(filter);
        return FromServiceResult(result);
    }

    [HttpGet("summary")]
    public async Task<IActionResult> GetSummary([FromQuery] ExpenseFilterDto filter)
    {
        if (!TryResolveTenantId(filter.TenantId, out var resolvedTenantId, out var error))
            return error!;

        filter.TenantId = resolvedTenantId;
        var result = await _service.GetSummaryAsync(filter);
        return FromServiceResult(result);
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> GetById(long id)
    {
        var result = await _service.GetByIdAsync(id);
        return FromServiceResult(result);
    }

    [HttpPost]
    [Consumes("application/json")]
    [ApiExplorerSettings(IgnoreApi = true)]
    public Task<IActionResult> CreateJson([FromBody] CreateExpenseRequestDto request) =>
        CreateCoreAsync(request, null);

    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public async Task<IActionResult> Create(
        [FromForm] CreateExpenseRequestDto request,
        IFormFile? billImageFile = null)
    {
        await using var uploads = new OpenedUploadScope();
        return await CreateCoreAsync(request, uploads.Track(billImageFile));
    }

    [HttpPut("{id:long}")]
    [Consumes("application/json")]
    [ApiExplorerSettings(IgnoreApi = true)]
    public Task<IActionResult> UpdateJson(long id, [FromBody] UpdateExpenseRequestDto request) =>
        UpdateCoreAsync(id, request, null);

    [HttpPut("{id:long}")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public async Task<IActionResult> Update(
        long id,
        [FromForm] UpdateExpenseRequestDto request,
        IFormFile? billImageFile = null)
    {
        await using var uploads = new OpenedUploadScope();
        return await UpdateCoreAsync(id, request, uploads.Track(billImageFile));
    }

    private async Task<IActionResult> CreateCoreAsync(CreateExpenseRequestDto request, FileUploadInput? billImageFile)
    {
        var result = await _service.CreateAsync(request, billImageFile);
        return CreatedFromServiceResult(result, nameof(GetById), new { id = result.Data?.ExpenseId });
    }

    private async Task<IActionResult> UpdateCoreAsync(long id, UpdateExpenseRequestDto request, FileUploadInput? billImageFile)
    {
        var result = await _service.UpdateAsync(id, request, billImageFile);
        return FromServiceResult(result);
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(long id)
    {
        var result = await _service.DeleteAsync(id);
        return FromServiceResult(result);
    }
}
