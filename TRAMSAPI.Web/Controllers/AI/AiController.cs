using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Web.Common;

namespace TRAMSAPI.Web.Controllers.AI;

[Route("api/ai")]
public class AiController : ApiControllerBase
{
    private readonly IAiChatService _chatService;
    private readonly IAiWritePreviewService _previewService;
    private readonly IAiWriteConfirmationService _confirmService;
    private readonly IAiMeterService _meterService;
    private readonly IAiAssetEnrichService _assetEnrichService;
    private readonly IAiExcelImportService _excelImportService;
    private readonly IAiFeedbackUsageService _feedbackUsageService;
    private readonly IAiPermissionChecker _permissionChecker;
    private readonly IAiKeepAliveMonitor _keepAliveMonitor;
    private readonly IAiEngineClient _engineClient;

    public AiController(
        IAiChatService chatService,
        IAiWritePreviewService previewService,
        IAiWriteConfirmationService confirmService,
        IAiMeterService meterService,
        IAiAssetEnrichService assetEnrichService,
        IAiExcelImportService excelImportService,
        IAiFeedbackUsageService feedbackUsageService,
        IAiPermissionChecker permissionChecker,
        IAiKeepAliveMonitor keepAliveMonitor,
        IAiEngineClient engineClient,
        ICurrentUser currentUser) : base(currentUser)
    {
        _chatService = chatService;
        _previewService = previewService;
        _confirmService = confirmService;
        _meterService = meterService;
        _assetEnrichService = assetEnrichService;
        _excelImportService = excelImportService;
        _feedbackUsageService = feedbackUsageService;
        _permissionChecker = permissionChecker;
        _keepAliveMonitor = keepAliveMonitor;
        _engineClient = engineClient;
    }

    private bool TryResolveAiTenantContext(long? requestedTenantId, out long tenantId, out long userId, out IActionResult? error)
    {
        tenantId = 0;
        userId = 0;
        error = null;

        if (!CurrentUser.TenantId.HasValue || CurrentUser.TenantId.Value <= 0)
        {
            error = Unauthorized(Application.DTOs.Common.ApiResponse.Fail(
                "Tenant context is missing from authentication token.",
                StatusCodes.Status401Unauthorized,
                traceId: HttpContext.TraceIdentifier));
            return false;
        }

        if (!TryResolveUserId(out userId, out error))
            return false;

        var tokenTenantId = CurrentUser.TenantId.Value;
        var effectiveRequested = requestedTenantId ?? CurrentUser.RequestedHeaderTenantId;

        if (effectiveRequested.HasValue)
        {
            if (IsDeveloper && effectiveRequested.Value >= 0)
            {
                tenantId = effectiveRequested.Value;
                return true;
            }

            if (effectiveRequested.Value != tokenTenantId)
            {
                error = FailResponse(StatusCodes.Status403Forbidden, "You are not authorized to access another tenant's resources.");
                return false;
            }
        }

        tenantId = tokenTenantId;
        return true;
    }

    [HttpGet("health-status")]
    public IActionResult GetAiEngineHealthStatus()
    {
        if (!TryResolveTenantAndUser(null, out _, out _, out var error))
            return error!;

        return FromServiceResult(Application.DTOs.Common.ServiceResult<AiKeepAliveStatusDto>.Ok(_keepAliveMonitor.GetSnapshot()));
    }

    [HttpPost("wakeup")]
    [EnableRateLimiting("AiLimiter")]
    public async Task<IActionResult> WakeUpAndTestAi([FromQuery] bool probeProvider = false, CancellationToken ct = default)
    {
        if (!TryResolveTenantAndUser(null, out _, out _, out var error))
            return error!;

        var status = await _keepAliveMonitor.CheckNowAsync(probeProvider, "ManualUiTest", ct);
        var msg = status.IsReachable
            ? (status.Message ?? "TRAMSAI is awake and healthy.")
            : (status.Message ?? "TRAMSAI did not respond cleanly.");
        return FromServiceResult(Application.DTOs.Common.ServiceResult<AiKeepAliveStatusDto>.Ok(status, msg));
    }

    [HttpGet("providers")]
    public async Task<IActionResult> GetProviders(CancellationToken ct)
    {
        if (!TryResolveTenantAndUser(null, out _, out _, out var error))
            return error!;

        var result = await _chatService.GetProvidersAsync(ct);
        return FromServiceResult(result);
    }

    [HttpGet("conversations")]
    public async Task<IActionResult> ListConversations([FromQuery] long? tenantId, CancellationToken ct)
    {
        if (!TryResolveAiTenantContext(tenantId, out var resolvedTenantId, out var userId, out var error))
            return error!;

        var result = await _chatService.ListConversationsAsync(resolvedTenantId, userId, ct);
        return FromServiceResult(result);
    }

    [HttpGet("conversations/{conversationId:long}/messages")]
    public async Task<IActionResult> GetMessages(long conversationId, [FromQuery] long? tenantId, CancellationToken ct)
    {
        if (!TryResolveAiTenantContext(tenantId, out var resolvedTenantId, out var userId, out var error))
            return error!;

        var result = await _chatService.GetMessagesAsync(resolvedTenantId, userId, conversationId, ct);
        return FromServiceResult(result);
    }

    [HttpDelete("conversations/{conversationId:long}")]
    public async Task<IActionResult> DeleteConversation(long conversationId, [FromQuery] long? tenantId, CancellationToken ct)
    {
        if (!TryResolveAiTenantContext(tenantId, out var resolvedTenantId, out var userId, out var error))
            return error!;

        var result = await _chatService.DeleteConversationAsync(resolvedTenantId, userId, conversationId, ct);
        return FromServiceResult(result);
    }

    [HttpPost("chat")]
    [EnableRateLimiting("AiLimiter")]
    public async Task<IActionResult> Chat([FromBody] AiChatRequestDto request, [FromQuery] long? tenantId, CancellationToken ct)
    {
        if (!TryResolveAiTenantContext(tenantId, out var resolvedTenantId, out var userId, out var error))
            return error!;

        var result = await _chatService.ChatAsync(
            resolvedTenantId,
            userId,
            CurrentUser.IsSystemUser,
            CurrentUser.Roles,
            request,
            ct);
        return FromServiceResult(result);
    }

    [HttpPost("actions/{proposalId:long}/confirm")]
    [EnableRateLimiting("AiLimiter")]
    public async Task<IActionResult> ConfirmAction(
        long proposalId,
        [FromBody] ConfirmAiActionRequestDto request,
        [FromQuery] long? tenantId,
        CancellationToken ct)
    {
        if (!TryResolveAiTenantContext(tenantId, out var resolvedTenantId, out var userId, out var error))
            return error!;

        var result = await _confirmService.ConfirmAsync(
            resolvedTenantId,
            userId,
            CurrentUser.IsSystemUser,
            CurrentUser.Roles,
            proposalId,
            request.ConfirmationToken,
            ct);
        return FromServiceResult(result);
    }

    [HttpPost("actions/{proposalId:long}/cancel")]
    public async Task<IActionResult> CancelAction(long proposalId, [FromQuery] long? tenantId, CancellationToken ct)
    {
        if (!TryResolveAiTenantContext(tenantId, out var resolvedTenantId, out var userId, out var error))
            return error!;

        var result = await _confirmService.CancelAsync(resolvedTenantId, userId, proposalId, ct);
        return FromServiceResult(result);
    }

    [HttpPost("actions/{proposalId:long}/revise")]
    [EnableRateLimiting("AiLimiter")]
    public async Task<IActionResult> ReviseAction(
        long proposalId,
        [FromBody] ReviseAiActionRequestDto request,
        [FromQuery] long? tenantId,
        CancellationToken ct)
    {
        if (!TryResolveAiTenantContext(tenantId, out var resolvedTenantId, out var userId, out var error))
            return error!;

        var perms = await _permissionChecker.GetLivePermissionsAsync(resolvedTenantId, userId, CurrentUser.IsSystemUser, CurrentUser.Roles, ct);
        if (perms == null)
            return FailResponse(StatusCodes.Status403Forbidden, "Active user permissions could not be verified.");

        var result = await _previewService.ReviseProposalAsync(perms, proposalId, request.UpdatedArguments, ct);
        return FromServiceResult(result);
    }

    [HttpPost("assets/enrich")]
    [EnableRateLimiting("AiLimiter")]
    public async Task<IActionResult> EnrichAssetSpecs(
        [FromBody] AiAssetEnrichRequestDto request,
        [FromQuery] long? tenantId = null,
        CancellationToken ct = default)
    {
        if (!TryResolveAiTenantContext(tenantId, out var resolvedTenantId, out var userId, out var error))
            return error!;

        var result = await _assetEnrichService.EnrichAssetAsync(
            resolvedTenantId,
            userId,
            CurrentUser.IsSystemUser,
            CurrentUser.Roles,
            request,
            ct);
        return FromServiceResult(result);
    }

    [HttpPost("meter-readings/analyze")]
    [EnableRateLimiting("AiLimiter")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(30 * 1024 * 1024)]
    public async Task<IActionResult> AnalyzeMeterPhoto(
        IFormFile? file = null,
        List<IFormFile>? files = null,
        [FromForm] string expectedKind = "auto",
        [FromForm] string? vehicleHint = null,
        [FromForm] string? preferredProvider = null,
        [FromForm] string language = "en",
        [FromForm] long? conversationId = null,
        [FromQuery] long? tenantId = null,
        CancellationToken ct = default)
    {
        if (!TryResolveAiTenantContext(tenantId, out var resolvedTenantId, out var userId, out var error))
            return error!;

        await using var uploads = new OpenedUploadScope();
        var trackedFiles = new List<Application.DTOs.Uploads.FileUploadInput>();
        var rawList = (files != null && files.Count > 0)
            ? files
            : (file != null ? new List<IFormFile> { file } : new List<IFormFile>());

        if (rawList.Count == 0)
            return FailResponse(StatusCodes.Status400BadRequest, "Please upload 1 to 3 valid photos.");
        if (rawList.Count > 3)
            return FailResponse(StatusCodes.Status400BadRequest, "You can upload a maximum of 3 photos at once.");

        foreach (var f in rawList)
        {
            var t = uploads.Track(f);
            if (t != null) trackedFiles.Add(t);
        }
        if (trackedFiles.Count == 0)
            return FailResponse(StatusCodes.Status400BadRequest, "Please upload 1 to 3 valid photos.");

        var result = await _meterService.AnalyzeMetersAsync(
            resolvedTenantId,
            userId,
            CurrentUser.IsSystemUser,
            CurrentUser.Roles,
            trackedFiles,
            expectedKind,
            vehicleHint,
            preferredProvider,
            language,
            conversationId,
            ct);
        return FromServiceResult(result);
    }

    [HttpPost("meter-readings/prepare-save")]
    [EnableRateLimiting("AiLimiter")]
    public async Task<IActionResult> PrepareMeterSave(
        [FromBody] AiMeterPrepareSaveRequestDto request,
        [FromQuery] long? tenantId,
        CancellationToken ct)
    {
        if (!TryResolveAiTenantContext(tenantId, out var resolvedTenantId, out var userId, out var error))
            return error!;

        var result = await _meterService.PrepareSavePreviewAsync(
            resolvedTenantId,
            userId,
            CurrentUser.IsSystemUser,
            CurrentUser.Roles,
            request,
            ct);
        return FromServiceResult(result);
    }

    [HttpPost("excel/analyze")]
    [EnableRateLimiting("AiLimiter")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> AnalyzeExcel(
        IFormFile? file = null,
        [FromForm] string? sheetName = null,
        [FromForm] string? targetModule = null,
        [FromForm] string? columnMappingJson = null,
        [FromForm] string? rawText = null,
        [FromForm] string? fileName = null,
        [FromQuery] long? tenantId = null,
        CancellationToken ct = default)
    {
        if (!TryResolveAiTenantContext(tenantId, out var resolvedTenantId, out var userId, out var error))
            return error!;

        if ((file == null || file.Length == 0) && string.IsNullOrWhiteSpace(rawText))
            return FailResponse(StatusCodes.Status400BadRequest, "Please upload a supported file (.xlsx, .csv, .tsv, .txt, .md, .json, .docx, .pdf) or paste text notes.");

        Dictionary<string, string>? colMap = null;
        if (!string.IsNullOrWhiteSpace(columnMappingJson))
        {
            try
            {
                colMap = global::System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(columnMappingJson);
            }
            catch
            {
                return FailResponse(StatusCodes.Status400BadRequest, "Invalid column mapping payload.");
            }
        }

        await using var uploads = new OpenedUploadScope();
        var tracked = file != null && file.Length > 0 ? uploads.Track(file) : null;
        if (tracked == null && string.IsNullOrWhiteSpace(rawText))
            return FailResponse(StatusCodes.Status400BadRequest, "Unable to read uploaded file.");

        var result = await _excelImportService.AnalyzeExcelAsync(
            resolvedTenantId,
            userId,
            CurrentUser.IsSystemUser,
            CurrentUser.Roles,
            tracked,
            sheetName,
            targetModule,
            colMap,
            rawText,
            fileName,
            ct);
        return FromServiceResult(result);
    }

    [HttpPost("excel/prepare-import")]
    [EnableRateLimiting("AiLimiter")]
    public async Task<IActionResult> PrepareExcelImport(
        [FromBody] AiExcelPrepareImportRequestDto request,
        [FromQuery] long? tenantId = null,
        CancellationToken ct = default)
    {
        if (!TryResolveAiTenantContext(tenantId, out var resolvedTenantId, out var userId, out var error))
            return error!;

        var result = await _excelImportService.PrepareImportPreviewAsync(
            resolvedTenantId,
            userId,
            CurrentUser.IsSystemUser,
            CurrentUser.Roles,
            request,
            ct);
        return FromServiceResult(result);
    }

    [HttpPost("feedback")]
    public async Task<IActionResult> SubmitFeedback([FromBody] AiFeedbackCreateDto request, [FromQuery] long? tenantId, CancellationToken ct)
    {
        if (!TryResolveAiTenantContext(tenantId, out var resolvedTenantId, out var userId, out var error))
            return error!;

        var result = await _feedbackUsageService.SubmitFeedbackAsync(
            resolvedTenantId,
            userId,
            request,
            ct,
            CurrentUser.IsSystemUser,
            CurrentUser.Roles);
        return FromServiceResult(result);
    }

    [HttpPost("training-examples")]
    public async Task<IActionResult> AddTrainingExample([FromBody] AiTrainingExampleCreateDto request, [FromQuery] long? tenantId, CancellationToken ct)
    {
        if (!TryResolveAiTenantContext(tenantId, out var resolvedTenantId, out var userId, out var error))
            return error!;

        var result = await _feedbackUsageService.CreateTrainingExampleAsync(
            resolvedTenantId,
            userId,
            CurrentUser.IsSystemUser,
            CurrentUser.Roles,
            request,
            ct);
        return FromServiceResult(result);
    }

    [HttpPatch("feedback/{feedbackId:long}/review")]
    public async Task<IActionResult> ReviewFeedback(long feedbackId, [FromQuery] bool approve, [FromQuery] long? tenantId, CancellationToken ct)
    {
        if (!TryResolveAiTenantContext(tenantId, out var resolvedTenantId, out var userId, out var error))
            return error!;

        var result = await _feedbackUsageService.ReviewFeedbackAsync(
            resolvedTenantId,
            userId,
            CurrentUser.IsSystemUser,
            CurrentUser.Roles,
            feedbackId,
            approve,
            ct);
        return FromServiceResult(result);
    }

    [HttpGet("feedback")]
    public async Task<IActionResult> ListFeedback([FromQuery] long? tenantId, CancellationToken ct)
    {
        if (!TryResolveAiTenantContext(tenantId, out var resolvedTenantId, out var userId, out var error))
            return error!;

        var perms = await _permissionChecker.GetLivePermissionsAsync(resolvedTenantId, userId, CurrentUser.IsSystemUser, CurrentUser.Roles, ct);
        if (perms == null || (!perms.HasPermission("ai_usage", "View") && !perms.HasPermission("settings", "View")))
            return FailResponse(StatusCodes.Status403Forbidden, "You do not have permission to review AI feedback.");

        var result = await _feedbackUsageService.ListFeedbackAsync(resolvedTenantId, ct);
        return FromServiceResult(result);
    }

    [HttpGet("usage")]
    public async Task<IActionResult> GetUsage([FromQuery] int days = 30, [FromQuery] long? tenantId = null, CancellationToken ct = default)
    {
        if (!TryResolveAiTenantContext(tenantId, out var resolvedTenantId, out _, out var error))
            return error!;

        if (!IsDeveloper)
            return FailResponse(StatusCodes.Status403Forbidden, "Only system developers can view AI usage metrics.");

        var result = await _feedbackUsageService.GetUsageReportAsync(resolvedTenantId, days, ct);
        return FromServiceResult(result);
    }

    [HttpGet("audits")]
    public async Task<IActionResult> GetAudits([FromQuery] long? tenantId = null, CancellationToken ct = default)
    {
        if (!TryResolveAiTenantContext(tenantId, out var resolvedTenantId, out _, out var error))
            return error!;

        if (!IsDeveloper)
            return FailResponse(StatusCodes.Status403Forbidden, "Only system developers can view AI audit logs.");

        var result = await _feedbackUsageService.GetAuditLogsAsync(resolvedTenantId, ct);
        return FromServiceResult(result);
    }

    [HttpGet("open-data/catalog")]
    public async Task<IActionResult> GetOpenDataCatalog([FromQuery] long? tenantId = null, CancellationToken ct = default)
    {
        if (!TryResolveAiTenantContext(tenantId, out _, out _, out var error))
            return error!;

        var items = await _engineClient.GetOpenDataCatalogAsync(ct);
        return FromServiceResult(Application.DTOs.Common.ServiceResult<IReadOnlyList<AiOpenDataSourceItemDto>>.Ok(items));
    }

    [HttpPost("open-data/lookup")]
    [EnableRateLimiting("AiLimiter")]
    public async Task<IActionResult> LookupOpenData(
        [FromBody] AiOpenDataLookupRequestDto request,
        [FromQuery] long? tenantId = null,
        CancellationToken ct = default)
    {
        if (!TryResolveAiTenantContext(tenantId, out _, out _, out var error))
            return error!;

        var res = await _engineClient.LookupOpenDataAsync(request, ct);
        return FromServiceResult(Application.DTOs.Common.ServiceResult<AiOpenDataLookupResponseDto>.Ok(res));
    }
}
