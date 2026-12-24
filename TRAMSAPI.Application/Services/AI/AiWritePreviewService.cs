using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using TRAMSAPI.Application.DTOs;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Expenses;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public partial class AiWritePreviewService : IAiWritePreviewService
{
    private readonly IAiRepository _aiRepo;
    private readonly IAiToolRegistry _toolRegistry;
    private readonly IExpenseService _expenseService;
    private readonly IExpenseCategoryService _expenseCategoryService;
    private readonly IVehicleService _vehicleService;
    private readonly IMaintenanceTypeService _maintenanceTypeService;
    private readonly IJobService _jobService;
    private readonly IJobPaymentService _paymentService;
    private readonly IAmountTallyService _tallyService;
    private readonly int _expiryMinutes;

    public AiWritePreviewService(
        IAiRepository aiRepo,
        IAiToolRegistry toolRegistry,
        IExpenseService expenseService,
        IExpenseCategoryService expenseCategoryService,
        IVehicleService vehicleService,
        IMaintenanceTypeService maintenanceTypeService,
        IJobService jobService,
        IJobPaymentService paymentService,
        IAmountTallyService tallyService,
        IConfiguration configuration)
    {
        _aiRepo = aiRepo;
        _toolRegistry = toolRegistry;
        _expenseService = expenseService;
        _expenseCategoryService = expenseCategoryService;
        _vehicleService = vehicleService;
        _maintenanceTypeService = maintenanceTypeService;
        _jobService = jobService;
        _paymentService = paymentService;
        _tallyService = tallyService;
        _expiryMinutes = int.TryParse(configuration["AiSettings:ProposalExpiryMinutes"], out var m) && m > 0 ? m : 10;
    }

    public async Task<AiWritePreviewOutcome> PrepareWriteProposalAsync(
        AiPermissionSnapshot permissions,
        long conversationId,
        string toolName,
        Dictionary<string, object?> arguments,
        CancellationToken ct = default)
    {
        var tool = _toolRegistry.FindTool(toolName);
        if (tool == null || !tool.IsWrite)
        {
            return new AiWritePreviewOutcome(false, false, false, $"Unsupported write tool '{toolName}'.", null, new());
        }

        if (!permissions.HasPermission(tool.MenuKey, tool.RequiredAction))
        {
            await _aiRepo.AddAuditLogAsync(new AiAuditLog
            {
                TenantId = permissions.TenantId,
                UserId = permissions.UserId,
                ConversationId = conversationId,
                EventType = "PermissionDenied",
                ToolName = tool.Name,
                MenuKey = tool.MenuKey,
                RequiredAction = tool.RequiredAction,
                Outcome = "Denied",
                Detail = $"Missing permission {tool.MenuKey}:{tool.RequiredAction}",
                CreatedAt = DateTime.UtcNow
            }, ct);

            return new AiWritePreviewOutcome(
                false,
                true,
                false,
                $"Permission denied: your role lacks '{tool.RequiredAction}' access on '{tool.MenuKey}'.",
                null,
                new());
        }

        return tool.Name.ToLowerInvariant() switch
        {
            "create_expense" => await PrepareCreateExpenseAsync(permissions, conversationId, tool, arguments, ct),
            "update_expense" => await PrepareUpdateOrDeleteExpenseAsync(permissions, conversationId, tool, arguments, isDelete: false, ct),
            "delete_expense" => await PrepareUpdateOrDeleteExpenseAsync(permissions, conversationId, tool, arguments, isDelete: true, ct),
            "update_vehicle_meter_reading" => await PrepareVehicleMeterAsync(permissions, conversationId, tool, arguments, ct),
            "create_maintenance_reading" => await PrepareCreateMaintenanceAsync(permissions, conversationId, tool, arguments, ct),
            "record_job_payment" => await PrepareRecordJobPaymentAsync(permissions, conversationId, tool, arguments, ct),
            "settle_crew_payout" => await PrepareCrewPayoutAsync(permissions, conversationId, tool, arguments, ct),
            "update_job_status" => await PrepareUpdateJobStatusAsync(permissions, conversationId, tool, arguments, ct),
            _ => new AiWritePreviewOutcome(false, false, false, $"No preview handler for '{toolName}'.", null, new())
        };
    }

    private async Task<AiWritePreviewOutcome> PersistProposalAsync(
        AiPermissionSnapshot permissions,
        long conversationId,
        AiToolDescriptor tool,
        string targetEntityType,
        long? targetEntityId,
        string recordLabel,
        string summary,
        object normalizedPayload,
        List<AiFieldDiffDto> changes,
        CancellationToken ct)
    {
        var version = targetEntityId.HasValue
            ? await _aiRepo.ComputeTargetEntityVersionAsync(permissions.TenantId, targetEntityType, targetEntityId.Value, ct)
            : "CREATE_NEW";

        if (targetEntityId.HasValue && version == null)
        {
            return new AiWritePreviewOutcome(false, false, false, $"{targetEntityType} #{targetEntityId} was not found.", null, new());
        }

        var payloadJson = JsonSerializer.Serialize(normalizedPayload);
        var payloadHash = AiSecurityHelper.ComputeSha256Hex($"{permissions.TenantId}|{permissions.UserId}|{tool.Name}|{targetEntityType}|{targetEntityId}|{payloadJson}");
        var rawToken = AiSecurityHelper.GenerateSecureToken();
        var tokenHash = AiSecurityHelper.ComputeSha256Hex(rawToken);
        var expiresAt = DateTime.UtcNow.AddMinutes(_expiryMinutes);

        var previewMeta = JsonSerializer.Serialize(new { recordLabel, summary, changes });

        var proposal = await _aiRepo.AddProposalAsync(new AiActionProposal
        {
            ConversationId = conversationId,
            TenantId = permissions.TenantId,
            UserId = permissions.UserId,
            ToolName = tool.Name,
            MenuKey = tool.MenuKey,
            RequiredAction = tool.RequiredAction,
            TargetEntityType = targetEntityType,
            TargetEntityId = targetEntityId,
            TargetRecordVersion = version ?? "CREATE_NEW",
            PayloadJson = payloadJson,
            PayloadHash = payloadHash,
            PreviewJson = previewMeta,
            ConfirmationTokenHash = tokenHash,
            IsDestructive = tool.IsDestructive,
            Status = AiProposalStatus.Pending,
            ExpiresAt = expiresAt,
            CreatedAt = DateTime.UtcNow
        }, ct);

        await _aiRepo.AddAuditLogAsync(new AiAuditLog
        {
            TenantId = permissions.TenantId,
            UserId = permissions.UserId,
            ConversationId = conversationId,
            ProposalId = proposal.ProposalId,
            EventType = "ProposalCreated",
            ToolName = tool.Name,
            MenuKey = tool.MenuKey,
            RequiredAction = tool.RequiredAction,
            TargetEntityType = targetEntityType,
            TargetEntityId = targetEntityId,
            Outcome = "PendingConfirmation",
            Detail = summary,
            CreatedAt = DateTime.UtcNow
        }, ct);

        var dto = new AiActionProposalDto
        {
            ProposalId = proposal.ProposalId,
            ConversationId = conversationId,
            CompanyName = permissions.CompanyName,
            ToolName = tool.Name,
            MenuKey = tool.MenuKey,
            RequiredAction = tool.RequiredAction,
            TargetEntityType = targetEntityType,
            TargetEntityId = targetEntityId,
            RecordLabel = recordLabel,
            Summary = summary,
            IsDestructive = tool.IsDestructive,
            Status = AiProposalStatus.Pending,
            ConfirmationToken = rawToken,
            ExpiresAt = expiresAt,
            Changes = changes
        };

        return new AiWritePreviewOutcome(true, false, false, null, dto, new());
    }
}
