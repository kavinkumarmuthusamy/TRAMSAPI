using System.Text.Json;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Expenses;
using TRAMSAPI.Application.DTOs.Financials;
using TRAMSAPI.Application.DTOs.Identity;
using TRAMSAPI.Application.DTOs.Implements;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Application.Interfaces;

namespace TRAMSAPI.Application.Services;

public class AiReadToolExecutor : IAiReadToolExecutor
{
    private readonly IExpenseService _expenseService;
    private readonly IExpenseCategoryService _expenseCategoryService;
    private readonly IVehicleService _vehicleService;
    private readonly IImplementAssetService _implementService;
    private readonly IDriverService _driverService;
    private readonly IJobService _jobService;
    private readonly IJobPaymentService _paymentService;
    private readonly IAmountTallyService _tallyService;
    private readonly IVehicleMaintenanceRecordService _maintenanceService;
    private readonly IMaintenanceTypeService _maintenanceTypeService;
    private readonly IReportService _reportService;
    private readonly IAiToolRegistry _toolRegistry;

    public AiReadToolExecutor(
        IExpenseService expenseService,
        IExpenseCategoryService expenseCategoryService,
        IVehicleService vehicleService,
        IImplementAssetService implementService,
        IDriverService driverService,
        IJobService jobService,
        IJobPaymentService paymentService,
        IAmountTallyService tallyService,
        IVehicleMaintenanceRecordService maintenanceService,
        IMaintenanceTypeService maintenanceTypeService,
        IReportService reportService,
        IAiToolRegistry toolRegistry)
    {
        _expenseService = expenseService;
        _expenseCategoryService = expenseCategoryService;
        _vehicleService = vehicleService;
        _implementService = implementService;
        _driverService = driverService;
        _jobService = jobService;
        _paymentService = paymentService;
        _tallyService = tallyService;
        _maintenanceService = maintenanceService;
        _maintenanceTypeService = maintenanceTypeService;
        _reportService = reportService;
        _toolRegistry = toolRegistry;
    }

    public async Task<(bool Succeeded, string OutputJson)> ExecuteReadToolAsync(
        AiPermissionSnapshot permissions,
        string toolName,
        Dictionary<string, object?> arguments,
        CancellationToken ct = default)
    {
        var tool = _toolRegistry.FindTool(toolName);
        if (tool == null || tool.IsWrite)
        {
            return (false, JsonSerializer.Serialize(new { error = $"Unknown or non-read tool '{toolName}'." }));
        }

        if (!permissions.HasPermission(tool.MenuKey, tool.RequiredAction))
        {
            return (false, JsonSerializer.Serialize(new
            {
                error = $"Permission denied: '{tool.MenuKey}:{tool.RequiredAction}' is required."
            }));
        }

        var tenantId = permissions.TenantId;
        var query = AiSecurityHelper.TryGetString(arguments, "query");
        var fromDate = AiSecurityHelper.TryGetDateOnly(arguments, "fromDate");
        var toDate = AiSecurityHelper.TryGetDateOnly(arguments, "toDate");

        switch (tool.Name.ToLowerInvariant())
        {
            case "search_expenses":
            {
                var res = await _expenseService.GetAllAsync(new ExpenseFilterDto
                {
                    TenantId = tenantId,
                    VehicleId = AiSecurityHelper.TryGetLong(arguments, "vehicleId"),
                    FromDate = fromDate,
                    ToDate = toDate,
                    PaymentMode = AiSecurityHelper.TryGetString(arguments, "paymentMode"),
                    Search = query,
                    PageNumber = 1,
                    PageSize = 15
                });
                return WrapServiceResult(res);
            }

            case "get_expense_summary":
            {
                var res = await _expenseService.GetSummaryAsync(new ExpenseFilterDto
                {
                    TenantId = tenantId,
                    VehicleId = AiSecurityHelper.TryGetLong(arguments, "vehicleId"),
                    FromDate = fromDate,
                    ToDate = toDate,
                    Search = query
                });
                return WrapServiceResult(res);
            }

            case "search_expense_categories":
            {
                var res = await _expenseCategoryService.GetAllAsync(new ExpenseCategoryFilterDto
                {
                    TenantId = tenantId,
                    Search = query,
                    PageNumber = 1,
                    PageSize = 25
                });
                return WrapServiceResult(res);
            }

            case "search_vehicles":
            {
                var res = await _vehicleService.GetAllAsync(tenantId, new PaginationFilterDto
                {
                    TenantId = tenantId,
                    Search = query,
                    PageNumber = 1,
                    PageSize = 15
                });
                return WrapServiceResult(res);
            }

            case "get_vehicle_details":
            {
                var vehicleId = AiSecurityHelper.TryGetLong(arguments, "vehicleId") ?? 0;
                if (vehicleId <= 0) return (false, "{\"error\":\"vehicleId is required.\"}");
                var res = await _vehicleService.GetByIdAsync(vehicleId, tenantId);
                return WrapServiceResult(res);
            }

            case "search_implements":
            {
                var res = await _implementService.GetAllAsync(tenantId, new ImplementAssetFilterDto
                {
                    TenantId = tenantId,
                    Search = query,
                    PageNumber = 1,
                    PageSize = 15
                }, ct);
                return WrapServiceResult(res);
            }

            case "search_drivers":
            {
                var res = await _driverService.GetAllAsync(tenantId, new DriverFilterDto
                {
                    TenantId = tenantId,
                    Search = query,
                    PageNumber = 1,
                    PageSize = 15
                }, ct);
                return WrapServiceResult(res);
            }

            case "search_customers":
            {
                var res = await _jobService.GetCustomersAsync(tenantId, new PaginationFilterDto
                {
                    TenantId = tenantId,
                    Search = query,
                    PageNumber = 1,
                    PageSize = 15
                }, ct);
                return WrapServiceResult(res);
            }

            case "search_maintenance_types":
            {
                var res = await _maintenanceTypeService.GetAllAsync(tenantId, true, new PaginationFilterDto
                {
                    TenantId = tenantId,
                    Search = query,
                    PageNumber = 1,
                    PageSize = 25
                }, ct);
                return WrapServiceResult(res);
            }

            case "search_jobs":
            {
                var driverScope = permissions.IsDriverOnly ? permissions.UserId : (long?)null;
                var res = await _jobService.GetAllAsync(tenantId, new JobFilterDto
                {
                    TenantId = tenantId,
                    VehicleId = AiSecurityHelper.TryGetLong(arguments, "vehicleId"),
                    DriverId = driverScope,
                    FromDate = fromDate?.ToDateTime(TimeOnly.MinValue),
                    ToDate = toDate?.ToDateTime(TimeOnly.MinValue),
                    Search = query,
                    PageNumber = 1,
                    PageSize = 15
                }, ct);
                return WrapServiceResult(res);
            }

            case "get_job_details":
            {
                var jobId = AiSecurityHelper.TryGetLong(arguments, "jobId") ?? 0;
                if (jobId <= 0) return (false, "{\"error\":\"jobId is required.\"}");
                var res = await _jobService.GetByIdAsync(tenantId, jobId, ct);
                if (res.Success && res.Data != null && permissions.IsDriverOnly)
                {
                    var assigned = res.Data.VehicleLogs.Any(l => l.CrewAssignments.Any(c => c.UserId == permissions.UserId));
                    if (!assigned)
                        return (false, "{\"error\":\"You are only authorized to inspect jobs assigned to you.\"}");
                }
                return WrapServiceResult(res);
            }

            case "search_job_payments":
            {
                var res = await _paymentService.GetAllAsync(tenantId, new JobPaymentFilterDto
                {
                    TenantId = tenantId,
                    JobId = AiSecurityHelper.TryGetLong(arguments, "jobId"),
                    Search = query,
                    PageNumber = 1,
                    PageSize = 15
                }, ct);
                return WrapServiceResult(res);
            }

            case "get_unsettled_crew":
            {
                var requestedUser = permissions.IsDriverOnly
                    ? permissions.UserId
                    : AiSecurityHelper.TryGetLong(arguments, "userId");
                var res = await _tallyService.GetUnsettledCrewAsync(tenantId, requestedUser, ct);
                return WrapServiceResult(res);
            }

            case "get_maintenance_records":
            {
                var res = await _maintenanceService.GetAllAsync(
                    tenantId,
                    vehicleId: AiSecurityHelper.TryGetLong(arguments, "vehicleId"),
                    fromDate: fromDate,
                    toDate: toDate,
                    filter: new PaginationFilterDto
                    {
                        TenantId = tenantId,
                        Search = query,
                        PageNumber = 1,
                        PageSize = 15
                    },
                    cancellationToken: ct);
                return WrapServiceResult(res);
            }

            case "get_reports_summary":
            {
                var reportType = (AiSecurityHelper.TryGetString(arguments, "reportType") ?? "dashboard").ToLowerInvariant();
                var filter = new ReportFilterDto
                {
                    TenantId = tenantId,
                    FromDate = fromDate,
                    ToDate = toDate,
                    PageNumber = 1,
                    PageSize = 15
                };

                return reportType switch
                {
                    "financial" => WrapServiceResult(await _reportService.GetFinancialReportAsync(tenantId, filter, ct)),
                    "vehicle_utilization" => WrapServiceResult(await _reportService.GetVehicleUtilizationReportAsync(tenantId, filter, ct)),
                    "driver_payroll" => WrapServiceResult(await _reportService.GetDriverPayrollReportAsync(tenantId, filter, ct)),
                    _ => WrapServiceResult(await _reportService.GetDashboardSummaryAsync(tenantId, ct))
                };
            }

            default:
                return (false, "{\"error\":\"Unsupported read tool.\"}");
        }
    }

    private static (bool Succeeded, string OutputJson) WrapServiceResult<T>(ServiceResult<T> result)
    {
        if (!result.Success)
        {
            return (false, JsonSerializer.Serialize(new { error = result.Message ?? "Request failed." }));
        }

        return (true, JsonSerializer.Serialize(result.Data));
    }
}
