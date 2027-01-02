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
    private readonly IRateCardService _rateCardService;
    private readonly IJobPaymentService _paymentService;
    private readonly IAmountTallyService _tallyService;
    private readonly IVehicleTypeService _vehicleTypeService;
    private readonly IVehicleCategoryService _vehicleCategoryService;
    private readonly IVehicleBrandService _vehicleBrandService;
    private readonly IFuelTypeService _fuelTypeService;
    private readonly IImplementationMasterService _implementMasterService;
    private readonly IImplementAssetService _implementAssetService;
    private readonly IRoleService _roleService;
    private readonly IUserService _userService;
    private readonly IDriverService _driverService;
    private readonly ISalaryConfigService _salaryConfigService;
    private readonly int _expiryMinutes;

    public AiWritePreviewService(
        IAiRepository aiRepo,
        IAiToolRegistry toolRegistry,
        IExpenseService expenseService,
        IExpenseCategoryService expenseCategoryService,
        IVehicleService vehicleService,
        IMaintenanceTypeService maintenanceTypeService,
        IJobService jobService,
        IRateCardService rateCardService,
        IJobPaymentService paymentService,
        IAmountTallyService tallyService,
        IVehicleTypeService vehicleTypeService,
        IVehicleCategoryService vehicleCategoryService,
        IVehicleBrandService vehicleBrandService,
        IFuelTypeService fuelTypeService,
        IImplementationMasterService implementMasterService,
        IImplementAssetService implementAssetService,
        IRoleService roleService,
        IUserService userService,
        IDriverService driverService,
        ISalaryConfigService salaryConfigService,
        IConfiguration configuration)
    {
        _aiRepo = aiRepo;
        _toolRegistry = toolRegistry;
        _expenseService = expenseService;
        _expenseCategoryService = expenseCategoryService;
        _vehicleService = vehicleService;
        _maintenanceTypeService = maintenanceTypeService;
        _jobService = jobService;
        _rateCardService = rateCardService;
        _paymentService = paymentService;
        _tallyService = tallyService;
        _vehicleTypeService = vehicleTypeService;
        _vehicleCategoryService = vehicleCategoryService;
        _vehicleBrandService = vehicleBrandService;
        _fuelTypeService = fuelTypeService;
        _implementMasterService = implementMasterService;
        _implementAssetService = implementAssetService;
        _roleService = roleService;
        _userService = userService;
        _driverService = driverService;
        _salaryConfigService = salaryConfigService;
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

        var outcome = tool.Name.ToLowerInvariant() switch
        {
            "create_expense" => await PrepareCreateExpenseAsync(permissions, conversationId, tool, arguments, ct),
            "update_expense" => await PrepareUpdateOrDeleteExpenseAsync(permissions, conversationId, tool, arguments, isDelete: false, ct),
            "delete_expense" => await PrepareUpdateOrDeleteExpenseAsync(permissions, conversationId, tool, arguments, isDelete: true, ct),
            "update_vehicle_meter_reading" => await PrepareVehicleMeterAsync(permissions, conversationId, tool, arguments, ct),
            "create_maintenance_reading" => await PrepareCreateMaintenanceAsync(permissions, conversationId, tool, arguments, ct),
            "create_job" => await PrepareCreateJobAsync(permissions, conversationId, tool, arguments, ct),
            "update_job" => await PrepareUpdateJobAsync(permissions, conversationId, tool, arguments, ct),
            "record_job_payment" => await PrepareRecordJobPaymentAsync(permissions, conversationId, tool, arguments, ct),
            "settle_crew_payout" => await PrepareCrewPayoutAsync(permissions, conversationId, tool, arguments, ct),
            "update_job_status" => await PrepareUpdateJobStatusAsync(permissions, conversationId, tool, arguments, ct),
            "create_rate_card" => await PrepareCreateRateCardAsync(permissions, conversationId, tool, arguments, ct),
            "create_user" => await PrepareCreateUserAsync(permissions, conversationId, tool, arguments, ct),
            "create_salary_config" => await PrepareCreateSalaryConfigAsync(permissions, conversationId, tool, arguments, ct),
            "create_vehicle" => await PrepareCreateVehicleAsync(permissions, conversationId, tool, arguments, ct),
            "update_vehicle" => await PrepareUpdateVehicleAsync(permissions, conversationId, tool, arguments, ct),
            "create_implement" => await PrepareCreateImplementAsync(permissions, conversationId, tool, arguments, ct),
            "update_implement" => await PrepareUpdateImplementAsync(permissions, conversationId, tool, arguments, ct),
            "create_implements_batch" => await PrepareCreateImplementsBatchAsync(permissions, conversationId, tool, arguments, ct),
            "update_rate_card" => await PrepareUpdateRateCardAsync(permissions, conversationId, tool, arguments, ct),
            "update_user" => await PrepareUpdateUserAsync(permissions, conversationId, tool, arguments, ct),
            _ => new AiWritePreviewOutcome(false, false, false, $"No preview handler for '{toolName}'.", null, new())
        };

        if (outcome.Succeeded && outcome.Proposal != null)
        {
            await AttachEditableMetadataAsync(outcome.Proposal, arguments, ct);
        }

        return outcome;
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

    private static DateOnly IstToday() => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5.5));

    private async Task<(long? VehicleId, string? VehicleNumber, AiWritePreviewOutcome? ErrorOrClarification)> ResolveVehicleAsync(
        long tenantId,
        long? vehicleId,
        string? vehicleNumber,
        string actionContext,
        CancellationToken ct)
    {
        if (vehicleId.HasValue && vehicleId.Value > 0)
        {
            var byId = await _vehicleService.GetByIdAsync(vehicleId.Value, tenantId);
            if (!byId.Success || byId.Data == null)
                return (null, null, new AiWritePreviewOutcome(false, false, false, $"Vehicle #{vehicleId.Value} was not found.", null, new()));
            return (vehicleId.Value, byId.Data.VehicleNumber, null);
        }

        if (string.IsNullOrWhiteSpace(vehicleNumber))
            return (null, null, null);

        var search = await _vehicleService.GetAllAsync(
            tenantId,
            new DTOs.Common.PaginationFilterDto { TenantId = tenantId, Search = vehicleNumber, PageSize = 5 });
        var matches = search.Data?.Items ?? Array.Empty<VehicleResponseDto>();
        if (matches.Count == 0)
            return (null, null, new AiWritePreviewOutcome(false, false, false, $"No vehicle found matching '{vehicleNumber}'.", null, new()));

        if (matches.Count > 1)
        {
            var opts = matches.Select(v => new AiClarificationOptionDto
            {
                Label = $"{v.VehicleNumber} ({v.ModelName ?? v.TypeName})",
                Value = $"{actionContext} using vehicleId {v.VehicleId} ({v.VehicleNumber})"
            }).ToList();
            return (null, null, new AiWritePreviewOutcome(false, false, true, "Multiple vehicles matched. Select the exact vehicle:", null, opts));
        }

        return (matches[0].VehicleId, matches[0].VehicleNumber, null);
    }
}
