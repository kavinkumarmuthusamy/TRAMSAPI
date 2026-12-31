using System.Globalization;
using System.Text.Json;
using TRAMSAPI.Application.DTOs;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Expenses;
using TRAMSAPI.Application.DTOs.Financials;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Application.DTOs.VehicleMaintenanceRecords;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public partial class AiWriteConfirmationService : IAiWriteConfirmationService
{
    private readonly IAiRepository _aiRepo;
    private readonly IAiPermissionChecker _permissionChecker;
    private readonly IExpenseService _expenseService;
    private readonly IVehicleService _vehicleService;
    private readonly IVehicleCategoryService _vehicleCategoryService;
    private readonly IVehicleTypeService _vehicleTypeService;
    private readonly IVehicleBrandService _vehicleBrandService;
    private readonly IFuelTypeService _fuelTypeService;
    private readonly IImplementationMasterService _implementMasterService;
    private readonly IImplementAssetService _implementAssetService;
    private readonly ICloudinaryService _cloudinary;
    private readonly IVehicleMaintenanceRecordService _maintenanceService;
    private readonly IJobPaymentService _paymentService;
    private readonly IAmountTallyService _tallyService;
    private readonly IJobService _jobService;
    private readonly IRateCardService _rateCardService;
    private readonly IUserService _userService;
    private readonly IDriverService _driverService;
    private readonly ISalaryConfigService _salaryConfigService;

    public AiWriteConfirmationService(
        IAiRepository aiRepo,
        IAiPermissionChecker permissionChecker,
        IExpenseService expenseService,
        IVehicleService vehicleService,
        IVehicleCategoryService vehicleCategoryService,
        IVehicleTypeService vehicleTypeService,
        IVehicleBrandService vehicleBrandService,
        IFuelTypeService fuelTypeService,
        IImplementationMasterService implementMasterService,
        IImplementAssetService implementAssetService,
        ICloudinaryService cloudinary,
        IVehicleMaintenanceRecordService maintenanceService,
        IJobPaymentService paymentService,
        IAmountTallyService tallyService,
        IJobService jobService,
        IRateCardService rateCardService,
        IUserService userService,
        IDriverService driverService,
        ISalaryConfigService salaryConfigService)
    {
        _aiRepo = aiRepo;
        _permissionChecker = permissionChecker;
        _expenseService = expenseService;
        _vehicleService = vehicleService;
        _vehicleCategoryService = vehicleCategoryService;
        _vehicleTypeService = vehicleTypeService;
        _vehicleBrandService = vehicleBrandService;
        _fuelTypeService = fuelTypeService;
        _implementMasterService = implementMasterService;
        _implementAssetService = implementAssetService;
        _cloudinary = cloudinary;
        _maintenanceService = maintenanceService;
        _paymentService = paymentService;
        _tallyService = tallyService;
        _jobService = jobService;
        _rateCardService = rateCardService;
        _userService = userService;
        _driverService = driverService;
        _salaryConfigService = salaryConfigService;
    }

    public async Task<ServiceResult<AiConfirmActionResponseDto>> ConfirmAsync(
        long tenantId,
        long actorUserId,
        bool isSystemUser,
        IReadOnlyList<string> jwtRoles,
        long proposalId,
        string confirmationToken,
        CancellationToken ct = default)
    {
        var proposal = await _aiRepo.GetProposalAsync(tenantId, actorUserId, proposalId, ct);
        if (proposal == null)
        {
            return ServiceResult<AiConfirmActionResponseDto>.NotFound("Pending AI action proposal was not found for your account.");
        }

        if (proposal.Status != AiProposalStatus.Pending)
        {
            return ServiceResult<AiConfirmActionResponseDto>.Conflict(
                $"This proposal cannot be executed because its current status is '{proposal.Status}'. Duplicate execution is blocked.");
        }

        if (!AiSecurityHelper.FixedTimeHashEquals(confirmationToken, proposal.ConfirmationTokenHash))
        {
            await _aiRepo.AddAuditLogAsync(new AiAuditLog
            {
                TenantId = tenantId,
                UserId = actorUserId,
                ConversationId = proposal.ConversationId,
                ProposalId = proposal.ProposalId,
                EventType = "InvalidConfirmationToken",
                ToolName = proposal.ToolName,
                MenuKey = proposal.MenuKey,
                RequiredAction = proposal.RequiredAction,
                TargetEntityType = proposal.TargetEntityType,
                TargetEntityId = proposal.TargetEntityId,
                Outcome = "Rejected",
                Detail = "Confirmation token mismatch.",
                CreatedAt = DateTime.UtcNow
            }, ct);
            return ServiceResult<AiConfirmActionResponseDto>.Forbidden("Invalid confirmation token for this action.");
        }

        if (proposal.ExpiresAt <= DateTime.UtcNow)
        {
            await _aiRepo.UpdateProposalOutcomeAsync(proposal.ProposalId, AiProposalStatus.Expired, null, "Confirmation expired.", ct);
            return ServiceResult<AiConfirmActionResponseDto>.Conflict("This action preview has expired. Please ask TRAMS AI to prepare a fresh preview.");
        }

        // Verify payload hash integrity
        var expectedHash = AiSecurityHelper.ComputeSha256Hex(
            $"{tenantId}|{actorUserId}|{proposal.ToolName}|{proposal.TargetEntityType}|{proposal.TargetEntityId}|{proposal.PayloadJson}");
        if (!string.Equals(expectedHash, proposal.PayloadHash, StringComparison.OrdinalIgnoreCase))
        {
            return ServiceResult<AiConfirmActionResponseDto>.Forbidden("Action payload integrity verification failed.");
        }

        // Atomic transition Pending -> Executing prevents duplicate concurrent submissions
        var claimed = await _aiRepo.TryClaimProposalForExecutionAsync(proposal.ProposalId, tenantId, actorUserId, ct);
        if (!claimed)
        {
            return ServiceResult<AiConfirmActionResponseDto>.Conflict(
                "This confirmation has already been claimed or executed.");
        }

        // Recheck LIVE permissions directly from database right before execution
        var livePerms = await _permissionChecker.GetLivePermissionsAsync(tenantId, actorUserId, isSystemUser, jwtRoles, ct);
        if (livePerms == null || !livePerms.HasPermission(proposal.MenuKey, proposal.RequiredAction))
        {
            const string deniedMsg = "Your permission to perform this action was revoked after the preview was created.";
            await _aiRepo.UpdateProposalOutcomeAsync(proposal.ProposalId, AiProposalStatus.Denied, null, deniedMsg, ct);
            await _aiRepo.AddAuditLogAsync(new AiAuditLog
            {
                TenantId = tenantId,
                UserId = actorUserId,
                ConversationId = proposal.ConversationId,
                ProposalId = proposal.ProposalId,
                EventType = "RevokedPermissionBlocked",
                ToolName = proposal.ToolName,
                MenuKey = proposal.MenuKey,
                RequiredAction = proposal.RequiredAction,
                TargetEntityType = proposal.TargetEntityType,
                TargetEntityId = proposal.TargetEntityId,
                Outcome = "Denied",
                Detail = deniedMsg,
                CreatedAt = DateTime.UtcNow
            }, ct);
            return ServiceResult<AiConfirmActionResponseDto>.Forbidden(deniedMsg);
        }

        // Recheck target record version to block stale writes when record changed/deleted after preview
        if (proposal.TargetEntityId.HasValue)
        {
            var currentVersion = await _aiRepo.ComputeTargetEntityVersionAsync(
                tenantId,
                proposal.TargetEntityType,
                proposal.TargetEntityId.Value,
                ct);

            if (currentVersion == null || !string.Equals(currentVersion, proposal.TargetRecordVersion, StringComparison.Ordinal))
            {
                const string staleMsg = "The target record was modified or deleted after the preview was generated. Please create a fresh preview.";
                await _aiRepo.UpdateProposalOutcomeAsync(proposal.ProposalId, AiProposalStatus.Stale, null, staleMsg, ct);
                await _aiRepo.AddAuditLogAsync(new AiAuditLog
                {
                    TenantId = tenantId,
                    UserId = actorUserId,
                    ConversationId = proposal.ConversationId,
                    ProposalId = proposal.ProposalId,
                    EventType = "StaleRecordBlocked",
                    ToolName = proposal.ToolName,
                    MenuKey = proposal.MenuKey,
                    RequiredAction = proposal.RequiredAction,
                    TargetEntityType = proposal.TargetEntityType,
                    TargetEntityId = proposal.TargetEntityId,
                    Outcome = "StaleConflict",
                    Detail = staleMsg,
                    CreatedAt = DateTime.UtcNow
                }, ct);
                return ServiceResult<AiConfirmActionResponseDto>.Conflict(staleMsg);
            }
        }

        var args = JsonSerializer.Deserialize<Dictionary<string, object?>>(proposal.PayloadJson) ?? new();
        var execResult = await ExecuteToolThroughServicesAsync(livePerms, proposal.ToolName, args, ct);

        if (!execResult.IsSuccess)
        {
            var errMsg = execResult.Message ?? "Action execution failed.";
            await _aiRepo.UpdateProposalOutcomeAsync(proposal.ProposalId, AiProposalStatus.Failed, null, errMsg, ct);
            await _aiRepo.AddAuditLogAsync(new AiAuditLog
            {
                TenantId = tenantId,
                UserId = actorUserId,
                ConversationId = proposal.ConversationId,
                ProposalId = proposal.ProposalId,
                EventType = "ActionExecutionFailed",
                ToolName = proposal.ToolName,
                MenuKey = proposal.MenuKey,
                RequiredAction = proposal.RequiredAction,
                TargetEntityType = proposal.TargetEntityType,
                TargetEntityId = proposal.TargetEntityId,
                Outcome = "Failed",
                Detail = errMsg,
                CreatedAt = DateTime.UtcNow
            }, ct);
            return ServiceResult<AiConfirmActionResponseDto>.Fail(
                execResult.ErrorType == ServiceErrorType.None ? ServiceErrorType.Validation : execResult.ErrorType,
                errMsg,
                execResult.Errors);
        }

        var executedAt = DateTime.UtcNow;
        await _aiRepo.UpdateProposalOutcomeAsync(proposal.ProposalId, AiProposalStatus.Executed, executedAt, null, ct);
        var audit = await _aiRepo.AddAuditLogAsync(new AiAuditLog
        {
            TenantId = tenantId,
            UserId = actorUserId,
            ConversationId = proposal.ConversationId,
            ProposalId = proposal.ProposalId,
            EventType = "ActionExecuted",
            ToolName = proposal.ToolName,
            MenuKey = proposal.MenuKey,
            RequiredAction = proposal.RequiredAction,
            TargetEntityType = proposal.TargetEntityType,
            TargetEntityId = execResult.EntityId ?? proposal.TargetEntityId,
            Outcome = "Success",
            Detail = execResult.Message ?? "Completed successfully.",
            CreatedAt = executedAt
        }, ct);

        return ServiceResult<AiConfirmActionResponseDto>.Ok(new AiConfirmActionResponseDto
        {
            ProposalId = proposal.ProposalId,
            Status = AiProposalStatus.Executed,
            Message = execResult.Message ?? "Action executed successfully.",
            TargetEntityType = proposal.TargetEntityType,
            TargetEntityId = execResult.EntityId ?? proposal.TargetEntityId,
            AuditLogId = audit.AiAuditLogId,
            UpdatedRecord = execResult.Data
        }, execResult.Message ?? "Action executed successfully.");
    }

    public async Task<ServiceResult<bool>> CancelAsync(long tenantId, long actorUserId, long proposalId, CancellationToken ct = default)
    {
        var proposal = await _aiRepo.GetProposalAsync(tenantId, actorUserId, proposalId, ct);
        if (proposal == null)
            return ServiceResult<bool>.NotFound("Action proposal not found.");

        if (proposal.Status != AiProposalStatus.Pending)
            return ServiceResult<bool>.Conflict($"Proposal is already '{proposal.Status}'.");

        await _aiRepo.UpdateProposalOutcomeAsync(proposalId, AiProposalStatus.Cancelled, null, "Cancelled by user.", ct);
        await _aiRepo.AddAuditLogAsync(new AiAuditLog
        {
            TenantId = tenantId,
            UserId = actorUserId,
            ConversationId = proposal.ConversationId,
            ProposalId = proposalId,
            EventType = "ProposalCancelled",
            ToolName = proposal.ToolName,
            MenuKey = proposal.MenuKey,
            RequiredAction = proposal.RequiredAction,
            TargetEntityType = proposal.TargetEntityType,
            TargetEntityId = proposal.TargetEntityId,
            Outcome = "Cancelled",
            Detail = "Cancelled by user before execution.",
            CreatedAt = DateTime.UtcNow
        }, ct);

        return ServiceResult<bool>.Ok(true, "Action cancelled.");
    }
}
