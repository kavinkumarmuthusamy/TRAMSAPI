using System.Text.Json;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Expenses;
using TRAMSAPI.Application.DTOs.Financials;
using TRAMSAPI.Application.DTOs.Identity;
using TRAMSAPI.Application.DTOs.Implements;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Application.Interfaces;

namespace TRAMSAPI.Application.Services;

public partial class AiReadToolExecutor : IAiReadToolExecutor
{
    private readonly IServiceProvider _serviceProvider;
    private readonly IExpenseService _expenseService;
    private readonly IExpenseCategoryService _expenseCategoryService;
    private readonly IVehicleService _vehicleService;
    private readonly IImplementAssetService _implementService;
    private readonly IImplementationMasterService _implementationMasterService;
    private readonly IDriverService _driverService;
    private readonly IJobService _jobService;
    private readonly IJobPaymentService _paymentService;
    private readonly IAmountTallyService _tallyService;
    private readonly IVehicleMaintenanceRecordService _maintenanceService;
    private readonly IMaintenanceTypeService _maintenanceTypeService;
    private readonly IReportService _reportService;
    private readonly IAiToolRegistry _toolRegistry;

    public AiReadToolExecutor(
        IServiceProvider serviceProvider,
        IExpenseService expenseService,
        IExpenseCategoryService expenseCategoryService,
        IVehicleService vehicleService,
        IImplementAssetService implementService,
        IImplementationMasterService implementationMasterService,
        IDriverService driverService,
        IJobService jobService,
        IJobPaymentService paymentService,
        IAmountTallyService tallyService,
        IVehicleMaintenanceRecordService maintenanceService,
        IMaintenanceTypeService maintenanceTypeService,
        IReportService reportService,
        IAiToolRegistry toolRegistry)
    {
        _serviceProvider = serviceProvider;
        _expenseService = expenseService;
        _expenseCategoryService = expenseCategoryService;
        _vehicleService = vehicleService;
        _implementService = implementService;
        _implementationMasterService = implementationMasterService;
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

        var rawQuery = AiSecurityHelper.TryGetString(arguments, "query");
        var query = string.Equals(tool.Name, "search_rate_cards", StringComparison.OrdinalIgnoreCase)
            ? rawQuery
            : NormalizePastedEntityQuery(rawQuery);
        var fromDate = AiSecurityHelper.TryGetDateOnly(arguments, "fromDate");
        var toDate = AiSecurityHelper.TryGetDateOnly(arguments, "toDate");

        var extResult = await TryExecuteExtendedReadToolAsync(
            permissions, tool.Name.ToLowerInvariant(), arguments, query, fromDate, toDate, ct);
        if (extResult.HasValue)
            return extResult.Value;

        switch (tool.Name.ToLowerInvariant())
        {
            case "search_expenses":
            {
                return await ExecuteFuzzyScopedReadAsync(permissions, arguments, query, (tid, q, size) =>
                    _expenseService.GetAllAsync(new ExpenseFilterDto
                    {
                        TenantId = tid,
                        VehicleId = AiSecurityHelper.TryGetLong(arguments, "vehicleId"),
                        FromDate = fromDate,
                        ToDate = toDate,
                        PaymentMode = AiSecurityHelper.TryGetString(arguments, "paymentMode"),
                        Search = q,
                        PageNumber = 1,
                        PageSize = size
                    }),
                    e => [e.Title, e.CategoryName, e.VendorName, e.BillNumber, e.VehicleNumber, e.ImplementName, e.ImplementCode, e.Description],
                    ct);
            }

            case "get_expense_summary":
            {
                var targets = await ResolveTargetTenantsAsync(permissions, arguments, ct);
                if (targets.Count == 1 && !permissions.IsAllTenantsScope)
                {
                    var res = await _expenseService.GetSummaryAsync(new ExpenseFilterDto
                    {
                        TenantId = targets[0].TenantId,
                        VehicleId = AiSecurityHelper.TryGetLong(arguments, "vehicleId"),
                        FromDate = fromDate,
                        ToDate = toDate,
                        Search = query
                    });
                    return WrapServiceResult(res);
                }

                decimal grandTotal = 0m;
                int grandCount = 0;
                foreach (var (tid, _) in targets)
                {
                    var r = await _expenseService.GetSummaryAsync(new ExpenseFilterDto
                    {
                        TenantId = tid,
                        VehicleId = AiSecurityHelper.TryGetLong(arguments, "vehicleId"),
                        FromDate = fromDate,
                        ToDate = toDate,
                        Search = query
                    });
                    if (r.Success && r.Data != null)
                    {
                        grandTotal += r.Data.TotalAmount;
                        grandCount += r.Data.TotalCount;
                    }
                }
                return (true, JsonSerializer.Serialize(new
                {
                    TotalAmount = grandTotal,
                    TotalCount = grandCount,
                    Scope = targets.Count > 1 ? "AllOrganizations" : (targets.FirstOrDefault().BusinessName ?? "Organization")
                }));
            }

            case "search_expense_categories":
            {
                return await ExecuteScopedReadAsync(permissions, arguments, tid =>
                    _expenseCategoryService.GetAllAsync(new ExpenseCategoryFilterDto
                    {
                        TenantId = tid,
                        Search = query,
                        PageNumber = 1,
                        PageSize = 25
                    }), ct);
            }

            case "search_vehicles":
            {
                return await ExecuteFuzzyScopedReadAsync(permissions, arguments, query, (tid, q, size) =>
                    _vehicleService.GetAllAsync(tid, new PaginationFilterDto
                    {
                        TenantId = tid,
                        Search = q,
                        PageNumber = 1,
                        PageSize = size
                    }),
                    v => [v.VehicleNumber, v.BrandName, v.ModelName, v.TypeName, v.FuelName, v.Description],
                    ct);
            }

            case "get_vehicle_details":
            {
                var vehicleId = AiSecurityHelper.TryGetLong(arguments, "vehicleId") ?? 0;
                if (vehicleId <= 0) return (false, "{\"error\":\"vehicleId is required.\"}");
                var targets = await ResolveTargetTenantsAsync(permissions, arguments, ct);
                foreach (var (tid, _) in targets)
                {
                    var res = await _vehicleService.GetByIdAsync(vehicleId, tid);
                    if (res.Success && res.Data != null) return WrapServiceResult(res);
                }
                return (false, "{\"error\":\"Vehicle not found.\"}");
            }

            case "search_implements":
            {
                var kind = AiSecurityHelper.TryGetString(arguments, "kind");
                if (string.Equals(kind, "masters", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(kind, "master", StringComparison.OrdinalIgnoreCase))
                {
                    return await ExecuteFuzzyScopedReadAsync(permissions, arguments, query, (tid, q, size) =>
                        _implementationMasterService.GetAllAsync(tid, new PaginationFilterDto
                        {
                            TenantId = tid,
                            Search = q,
                            PageNumber = 1,
                            PageSize = size
                        }, ct: ct),
                        m => [m.ImplementationName, m.TypeName, m.Description],
                        ct,
                        defaultPageSize: 25);
                }

                return await ExecuteFuzzyScopedReadAsync(permissions, arguments, query, (tid, q, size) =>
                    _implementService.GetAllAsync(tid, new ImplementAssetFilterDto
                    {
                        TenantId = tid,
                        Search = q,
                        PageNumber = 1,
                        PageSize = size
                    }, ct),
                    i => [i.Name, i.ImplementCode, i.ImplementationName, i.Description],
                    ct);
            }

            case "search_drivers":
            {
                return await ExecuteFuzzyScopedReadAsync(permissions, arguments, query, (tid, q, size) =>
                    _driverService.GetAllAsync(tid, new DriverFilterDto
                    {
                        TenantId = tid,
                        Search = q,
                        PageNumber = 1,
                        PageSize = size
                    }, ct),
                    d => [d.DriverName, d.DriverPhone, d.DriverEmail, d.LicenseNo, d.Specialization],
                    ct);
            }

            case "search_customers":
            {
                return await ExecuteFuzzyScopedReadAsync(permissions, arguments, query, (tid, q, size) =>
                    _jobService.GetCustomersAsync(tid, new PaginationFilterDto
                    {
                        TenantId = tid,
                        Search = q,
                        PageNumber = 1,
                        PageSize = size
                    }, ct),
                    c => [c.Name, c.PhoneNo, c.Email],
                    ct);
            }

            case "search_maintenance_types":
            {
                return await ExecuteScopedReadAsync(permissions, arguments, tid =>
                    _maintenanceTypeService.GetAllAsync(tid, true, new PaginationFilterDto
                    {
                        TenantId = tid,
                        Search = query,
                        PageNumber = 1,
                        PageSize = 25
                    }, ct), ct);
            }

            case "search_jobs":
                return await ExecuteSearchJobsEnhancedAsync(permissions, arguments, query, fromDate, toDate, ct);

            case "get_job_details":
            {
                var jobId = AiSecurityHelper.TryGetLong(arguments, "jobId") ?? 0;
                if (jobId <= 0) return (false, "{\"error\":\"jobId is required.\"}");
                var targets = await ResolveTargetTenantsAsync(permissions, arguments, ct);
                foreach (var (tid, _) in targets)
                {
                    var res = await _jobService.GetByIdAsync(tid, jobId, ct);
                    if (res.Success && res.Data != null)
                    {
                        if (permissions.IsDriverOnly)
                        {
                            var assigned = res.Data.VehicleLogs.Any(l => l.CrewAssignments.Any(c => c.UserId == permissions.UserId));
                            if (!assigned)
                                return (false, "{\"error\":\"You are only authorized to inspect jobs assigned to you.\"}");
                        }
                        return WrapServiceResult(res);
                    }
                }
                return (false, "{\"error\":\"Job not found.\"}");
            }

            case "search_job_payments":
            {
                return await ExecuteFuzzyScopedReadAsync(permissions, arguments, query, (tid, q, size) =>
                    _paymentService.GetAllAsync(tid, new JobPaymentFilterDto
                    {
                        TenantId = tid,
                        JobId = AiSecurityHelper.TryGetLong(arguments, "jobId"),
                        Search = q,
                        PageNumber = 1,
                        PageSize = size
                    }, ct),
                    p => [p.JobKey, p.CustomerName, p.PaymentType],
                    ct);
            }

            case "get_unsettled_crew":
            {
                var requestedUser = permissions.IsDriverOnly
                    ? permissions.UserId
                    : AiSecurityHelper.TryGetLong(arguments, "userId");
                return await ExecuteScopedListReadAsync(permissions, arguments,
                    tid => _tallyService.GetUnsettledCrewAsync(tid, requestedUser, ct), ct);
            }

            case "get_maintenance_records":
            {
                return await ExecuteFuzzyScopedReadAsync(permissions, arguments, query, (tid, q, size) =>
                    _maintenanceService.GetAllAsync(
                        tid,
                        vehicleId: AiSecurityHelper.TryGetLong(arguments, "vehicleId"),
                        fromDate: fromDate,
                        toDate: toDate,
                        filter: new PaginationFilterDto
                        {
                            TenantId = tid,
                            Search = q,
                            PageNumber = 1,
                            PageSize = size
                        },
                        cancellationToken: ct),
                    m => [m.VehicleNumber, m.ImplementCode, m.ImplementName, m.MaintenanceName, m.ServiceProviderName, m.ServicePerformedBy, m.Description],
                    ct);
            }

            case "get_reports_summary":
            {
                var reportType = (AiSecurityHelper.TryGetString(arguments, "reportType") ?? "dashboard").ToLowerInvariant();
                var reportTid = permissions.IsFullAccess && AiSecurityHelper.TryGetLong(arguments, "tenantId") is long explicitTid && explicitTid > 0
                    ? explicitTid
                    : permissions.TenantId;
                if (reportTid <= 0)
                {
                    var targets = await ResolveTargetTenantsAsync(permissions, arguments, ct);
                    reportTid = targets.FirstOrDefault().TenantId;
                }
                var filter = new ReportFilterDto
                {
                    TenantId = reportTid,
                    FromDate = fromDate,
                    ToDate = toDate,
                    Search = query,
                    PageNumber = 1,
                    PageSize = 15
                };

                var customRep = await TryExecuteExtendedReportAsync(permissions, reportType, reportTid, fromDate, toDate, query, ct);
                if (customRep.HasValue)
                    return customRep.Value;

                return reportType switch
                {
                    "financial" => WrapServiceResult(await _reportService.GetFinancialReportAsync(reportTid, filter, ct)),
                    "vehicle_utilization" => WrapServiceResult(await _reportService.GetVehicleUtilizationReportAsync(reportTid, filter, ct)),
                    "driver_payroll" => WrapServiceResult(await _reportService.GetDriverPayrollReportAsync(reportTid, filter, ct)),
                    _ => WrapServiceResult(await _reportService.GetDashboardSummaryAsync(reportTid, ct))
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

    private static string? NormalizePastedEntityQuery(string? rawQuery)
    {
        if (string.IsNullOrWhiteSpace(rawQuery)) return rawQuery;
        var trimmed = rawQuery.Trim();
        var dashIdx = trimmed.IndexOf(" \u2014 ", StringComparison.Ordinal);
        if (dashIdx <= 0) return trimmed;
        var prefix = trimmed[..dashIdx].Trim();
        var compact = new string(prefix.Where(char.IsLetterOrDigit).ToArray());
        if (compact.Length is >= 4 and <= 20 && compact.Any(char.IsDigit) && !prefix.Contains(' '))
            return prefix;
        return trimmed;
    }
}
