using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Uploads;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Interfaces;

public sealed record AiToolDescriptor(
    string Name,
    string Description,
    bool IsWrite,
    bool IsDestructive,
    string MenuKey,
    string RequiredAction,
    Dictionary<string, object> ParametersSchema);

public sealed record AiWritePreviewOutcome(
    bool Succeeded,
    bool IsPermissionDenied,
    bool NeedsClarification,
    string? ErrorMessage,
    AiActionProposalDto? Proposal,
    List<AiClarificationOptionDto> ClarificationOptions);

public sealed record AiPermissionSnapshot(
    long TenantId,
    long UserId,
    string CompanyName,
    string UserName,
    bool IsFullAccess,
    bool IsDriverOnly,
    IReadOnlyList<string> Roles,
    IReadOnlyDictionary<string, IReadOnlySet<string>> MenuActions)
{
    public bool IsAllTenantsScope => IsFullAccess && TenantId == 0;

    public bool HasPermission(string menuKey, string actionName)
    {
        if (IsFullAccess) return true;
        return MenuActions.TryGetValue(menuKey.Trim().ToLowerInvariant(), out var actions)
               && actions.Contains(actionName.Trim(), StringComparer.OrdinalIgnoreCase);
    }
}

public interface IAiPermissionChecker
{
    Task<AiPermissionSnapshot?> GetLivePermissionsAsync(
        long tenantId,
        long userId,
        bool isSystemUser,
        IReadOnlyList<string> jwtRoles,
        CancellationToken ct = default);
}

public interface IAiEngineClient
{
    Task<IReadOnlyList<AiProviderInfoDto>> GetProvidersAsync(CancellationToken ct = default);
    Task<AiEngineChatTurnResponseDto> RunChatTurnAsync(AiEngineChatTurnRequestDto request, CancellationToken ct = default);
    Task<AiEngineMeterResponseDto> ExtractMeterAsync(AiEngineMeterRequestDto request, CancellationToken ct = default);
    Task<AiEngineAssetEnrichResponseDto> EnrichAssetAsync(AiEngineAssetEnrichRequestDto request, CancellationToken ct = default);
    Task<AiExcelAnalyzeResponseDto> AnalyzeExcelAsync(AiEngineExcelAnalyzeRequestDto request, CancellationToken ct = default);
    Task<IReadOnlyList<AiOpenDataSourceItemDto>> GetOpenDataCatalogAsync(CancellationToken ct = default);
    Task<AiOpenDataLookupResponseDto> LookupOpenDataAsync(AiOpenDataLookupRequestDto request, CancellationToken ct = default);
    Task<AiKeepAliveStatusDto> CheckHealthAndWakeAsync(bool probeProvider = false, CancellationToken ct = default);
}

public interface IAiKeepAliveMonitor
{
    bool IsEnabled { get; }
    int IntervalMinutes { get; }
    bool ProbeProviderOnSchedule { get; }
    AiKeepAliveStatusDto GetSnapshot();
    Task<AiKeepAliveStatusDto> CheckNowAsync(bool probeProvider = false, string triggerSource = "Manual", CancellationToken ct = default);
    Task<AiKeepAliveStatusDto> TriggerPublicWakeIfStaleAsync(CancellationToken ct = default);
}

public interface IAiRepository
{
    Task<string> GetCompanyNameAsync(long tenantId, CancellationToken ct = default);
    Task<IReadOnlyList<(long TenantId, string BusinessName)>> GetActiveTenantListAsync(CancellationToken ct = default);
    Task<(string UserName, bool IsSystemUser, IReadOnlyList<(long RoleId, string RoleName)> Roles)?> GetActiveUserIdentityAsync(long tenantId, long userId, CancellationToken ct = default);
    Task<AiConversation> CreateConversationAsync(AiConversation entity, CancellationToken ct = default);
    Task<AiConversation?> GetConversationAsync(long tenantId, long userId, long conversationId, CancellationToken ct = default);
    Task<IReadOnlyList<AiConversation>> ListConversationsAsync(long tenantId, long userId, int take = 30, CancellationToken ct = default);
    Task UpdateConversationAsync(AiConversation entity, CancellationToken ct = default);
    Task<bool> DeleteConversationAsync(long tenantId, long userId, long conversationId, CancellationToken ct = default);

    Task<AiMessage> AddMessageAsync(AiMessage entity, CancellationToken ct = default);
    Task<AiMessage?> GetMessageByIdAsync(long tenantId, long userId, long messageId, CancellationToken ct = default);
    Task<IReadOnlyList<AiMessage>> GetRecentMessagesAsync(long tenantId, long userId, long conversationId, int limit = 20, CancellationToken ct = default);

    Task<AiActionProposal> AddProposalAsync(AiActionProposal entity, CancellationToken ct = default);
    Task<AiActionProposal?> GetProposalAsync(long tenantId, long userId, long proposalId, CancellationToken ct = default);
    Task<bool> TryClaimProposalForExecutionAsync(long proposalId, long tenantId, long userId, CancellationToken ct = default);
    Task UpdateProposalOutcomeAsync(long proposalId, AiProposalStatus status, DateTime? executedAt, string? errorMessage, CancellationToken ct = default);

    Task<string?> ComputeTargetEntityVersionAsync(long tenantId, string targetEntityType, long? targetEntityId, CancellationToken ct = default);

    Task AddUsageLogAsync(AiUsageLog entity, CancellationToken ct = default);
    Task UpdateProposalPreviewMetadataAsync(long proposalId, string previewJson, CancellationToken ct = default);
    Task<AiUsageReportDto> GetUsageReportAsync(long tenantId, int days = 30, CancellationToken ct = default);

    Task<AiAuditLog> AddAuditLogAsync(AiAuditLog entity, CancellationToken ct = default);
    Task<IReadOnlyList<AiAuditLogDto>> GetAuditLogsAsync(long tenantId, int take = 50, CancellationToken ct = default);

    Task<AiMediaAsset> AddMediaAssetAsync(AiMediaAsset entity, CancellationToken ct = default);
    Task<AiMediaAsset?> GetMediaAssetAsync(long tenantId, long userId, long mediaAssetId, CancellationToken ct = default);
    Task UpdateMediaAssetExtractionAsync(long mediaAssetId, string extractionJson, bool injectionDetected, CancellationToken ct = default);

    Task<AiFeedback> AddFeedbackAsync(AiFeedback entity, CancellationToken ct = default);
    Task<AiFeedback?> GetFeedbackByIdAsync(long tenantId, long feedbackId, CancellationToken ct = default);
    Task UpdateFeedbackAsync(AiFeedback entity, CancellationToken ct = default);
    Task<IReadOnlyList<AiFeedbackDto>> ListFeedbackAsync(long tenantId, int take = 50, CancellationToken ct = default);
    Task<IReadOnlyList<AiEngineFeedbackHintDto>> GetApprovedFeedbackHintsAsync(long tenantId, int take = 10, CancellationToken ct = default);

    Task<int> PurgeExpiredAiDataAsync(DateTime nowUtc, int retentionDays, CancellationToken ct = default);

    Task<AiUnifiedReportResult> QueryUnifiedReportAsync(
        IReadOnlyList<(long TenantId, string BusinessName)> targets,
        AiUnifiedReportRequest request,
        AiUnifiedReportAccess access,
        CancellationToken ct = default);
}

public interface IAiToolRegistry
{
    IReadOnlyList<AiToolDescriptor> AllTools { get; }
    AiToolDescriptor? FindTool(string toolName);
    List<AiEngineToolDefinitionDto> GetPermittedEngineTools(AiPermissionSnapshot permissions, out List<string> deniedCapabilities);
}

public interface IAiReadToolExecutor
{
    Task<(bool Succeeded, string OutputJson)> ExecuteReadToolAsync(
        AiPermissionSnapshot permissions,
        string toolName,
        Dictionary<string, object?> arguments,
        CancellationToken ct = default);
}

public interface IAiWritePreviewService
{
    Task<AiWritePreviewOutcome> PrepareWriteProposalAsync(
        AiPermissionSnapshot permissions,
        long conversationId,
        string toolName,
        Dictionary<string, object?> arguments,
        CancellationToken ct = default);

    Task<ServiceResult<AiActionProposalDto>> ReviseProposalAsync(
        AiPermissionSnapshot permissions,
        long proposalId,
        Dictionary<string, object?> updatedArguments,
        CancellationToken ct = default);
}

public interface IAiWriteConfirmationService
{
    Task<ServiceResult<AiConfirmActionResponseDto>> ConfirmAsync(
        long tenantId,
        long actorUserId,
        bool isSystemUser,
        IReadOnlyList<string> jwtRoles,
        long proposalId,
        string confirmationToken,
        CancellationToken ct = default);

    Task<ServiceResult<bool>> CancelAsync(
        long tenantId,
        long actorUserId,
        long proposalId,
        CancellationToken ct = default);
}

public interface IAiChatService
{
    Task<ServiceResult<IReadOnlyList<AiProviderInfoDto>>> GetProvidersAsync(CancellationToken ct = default);
    Task<ServiceResult<IReadOnlyList<AiConversationDto>>> ListConversationsAsync(long tenantId, long userId, CancellationToken ct = default);
    Task<ServiceResult<IReadOnlyList<AiMessageDto>>> GetMessagesAsync(long tenantId, long userId, long conversationId, CancellationToken ct = default);
    Task<ServiceResult<bool>> DeleteConversationAsync(long tenantId, long userId, long conversationId, CancellationToken ct = default);
    Task<ServiceResult<AiChatResponseDto>> ChatAsync(
        long tenantId,
        long userId,
        bool isSystemUser,
        IReadOnlyList<string> jwtRoles,
        AiChatRequestDto request,
        CancellationToken ct = default);
}

public interface IAiMeterService
{
    Task<ServiceResult<AiMeterAnalyzeResponseDto>> AnalyzeMeterAsync(
        long tenantId,
        long userId,
        bool isSystemUser,
        IReadOnlyList<string> jwtRoles,
        FileUploadInput file,
        string expectedKind,
        string? vehicleHint,
        string? preferredProvider,
        string language,
        long? conversationId,
        CancellationToken ct = default);

    Task<ServiceResult<AiMeterAnalyzeResponseDto>> AnalyzeMetersAsync(
        long tenantId,
        long userId,
        bool isSystemUser,
        IReadOnlyList<string> jwtRoles,
        IReadOnlyList<FileUploadInput> files,
        string expectedKind,
        string? vehicleHint,
        string? preferredProvider,
        string language,
        long? conversationId,
        CancellationToken ct = default);

    Task<ServiceResult<AiActionProposalDto>> PrepareSavePreviewAsync(
        long tenantId,
        long userId,
        bool isSystemUser,
        IReadOnlyList<string> jwtRoles,
        AiMeterPrepareSaveRequestDto request,
        CancellationToken ct = default);
}

public interface IAiFeedbackUsageService
{
    Task<ServiceResult<AiFeedbackDto>> SubmitFeedbackAsync(long tenantId, long userId, AiFeedbackCreateDto request, CancellationToken ct = default, bool isSystemUser = false, IReadOnlyList<string>? jwtRoles = null);
    Task<ServiceResult<AiFeedbackDto>> CreateTrainingExampleAsync(long tenantId, long actorUserId, bool isSystemUser, IReadOnlyList<string> jwtRoles, AiTrainingExampleCreateDto request, CancellationToken ct = default);
    Task<ServiceResult<AiFeedbackDto>> ReviewFeedbackAsync(long tenantId, long actorUserId, bool isSystemUser, IReadOnlyList<string> jwtRoles, long feedbackId, bool approve, CancellationToken ct = default);
    Task<ServiceResult<IReadOnlyList<AiFeedbackDto>>> ListFeedbackAsync(long tenantId, CancellationToken ct = default);
    Task<ServiceResult<AiUsageReportDto>> GetUsageReportAsync(long tenantId, int days, CancellationToken ct = default);
    Task<ServiceResult<IReadOnlyList<AiAuditLogDto>>> GetAuditLogsAsync(long tenantId, CancellationToken ct = default);
}

public interface IAiAssetEnrichService
{
    Task<ServiceResult<AiAssetEnrichResponseDto>> EnrichAssetAsync(
        long tenantId,
        long userId,
        bool isSystemUser,
        IReadOnlyList<string> jwtRoles,
        AiAssetEnrichRequestDto request,
        CancellationToken ct = default);
}
