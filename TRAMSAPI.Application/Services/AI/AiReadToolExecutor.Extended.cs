using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Financials;
using TRAMSAPI.Application.DTOs.Identity;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Application.DTOs.System;
using TRAMSAPI.Application.Interfaces;

namespace TRAMSAPI.Application.Services;

public partial class AiReadToolExecutor
{
    private async Task<(bool Succeeded, string OutputJson)?> TryExecuteExtendedReadToolAsync(
        AiPermissionSnapshot permissions,
        string lowerToolName,
        Dictionary<string, object?> arguments,
        string? query,
        DateOnly? fromDate,
        DateOnly? toDate,
        CancellationToken ct)
    {
        switch (lowerToolName)
        {
            case "get_client_details":
                return await ExecuteGetClientDetailsAsync(permissions, arguments, query, ct);

            case "get_ai_training_report":
                return await ExecuteGetAiTrainingReportAsync(permissions, arguments, ct);

            case "get_salary_calculation":
                return await ExecuteGetSalaryCalculationAsync(permissions, arguments, ct);

            case "get_expense_and_profit_calculation":
                return await ExecuteGetExpenseAndProfitCalculationAsync(permissions, arguments, query, fromDate, toDate, ct);

            case "get_maintenance_due_calculation":
                return await ExecuteGetMaintenanceDueCalculationAsync(permissions, arguments, query, fromDate, toDate, ct);

            case "query_unified_report":
                return await ExecuteQueryUnifiedReportAsync(permissions, arguments, query, fromDate, toDate, ct);

            case "enrich_asset_specs":
            {
                var enrichSvc = _serviceProvider.GetRequiredService<IAiAssetEnrichService>();
                var enrichRes = await enrichSvc.EnrichAssetAsync(
                    permissions.TenantId,
                    permissions.UserId,
                    permissions.IsFullAccess,
                    permissions.Roles,
                    new AiAssetEnrichRequestDto
                    {
                        AssetKind = AiSecurityHelper.TryGetString(arguments, "assetKind") ?? "auto",
                        Query = query ?? AiSecurityHelper.TryGetString(arguments, "query"),
                        VehicleNumber = AiSecurityHelper.TryGetString(arguments, "vehicleNumber"),
                        PlateColor = AiSecurityHelper.TryGetString(arguments, "plateColor"),
                        BrandName = AiSecurityHelper.TryGetString(arguments, "brandName"),
                        ModelName = AiSecurityHelper.TryGetString(arguments, "modelName"),
                        FuelName = AiSecurityHelper.TryGetString(arguments, "fuelName"),
                        UseMultiAi = AiSecurityHelper.TryGetBool(arguments, "useMultiAi") ?? true
                    },
                    ct);
                return WrapServiceResult(enrichRes);
            }

            case "search_organizations":
            {
                var tenantService = _serviceProvider.GetRequiredService<ITenantService>();
                if (!permissions.IsFullAccess)
                {
                    var single = await tenantService.GetByIdAsync(permissions.TenantId, ct);
                    if (!single.Success || single.Data == null)
                        return WrapServiceResult(single);

                    return (true, JsonSerializer.Serialize(new
                    {
                        Items = new[] { single.Data },
                        TotalCount = 1,
                        Scope = "SingleOrganization"
                    }));
                }

                var targetId = AiSecurityHelper.TryGetLong(arguments, "tenantId")
                    ?? (permissions.TenantId > 0 ? permissions.TenantId : (long?)null);

                var res = await tenantService.GetAllAsync(new PaginationFilterDto
                {
                    TenantId = targetId,
                    Search = query,
                    PageNumber = 1,
                    PageSize = 25
                }, ct);
                return WrapServiceResult(res);
            }

            case "search_users":
            {
                var userService = _serviceProvider.GetRequiredService<IUserService>();
                var roleName = AiSecurityHelper.TryGetString(arguments, "roleName");
                var normalizedRoleFilter = NormalizeRoleFilter(roleName);
                var isActive = AiSecurityHelper.TryGetBool(arguments, "isActive");

                return await ExecuteScopedReadAsync(permissions, arguments, tid =>
                    userService.GetAllAsync(tid, new UserFilterDto
                    {
                        TenantId = tid,
                        RoleName = normalizedRoleFilter,
                        IsActive = isActive,
                        Search = query,
                        PageNumber = 1,
                        PageSize = 20
                    }, ct), ct);
            }

            case "search_roles":
            {
                var roleService = _serviceProvider.GetRequiredService<IRoleService>();
                return await ExecuteScopedReadAsync(permissions, arguments, tid =>
                    roleService.GetAllAsync(tid, new PaginationFilterDto
                    {
                        TenantId = tid,
                        Search = query,
                        PageNumber = 1,
                        PageSize = 25
                    }, ct), ct);
            }

            case "search_vehicle_masters":
            {
                var masterType = (AiSecurityHelper.TryGetString(arguments, "masterType") ?? "types").Trim().ToLowerInvariant();
                var subMenu = masterType switch
                {
                    "categories" or "category" => "vehicle_categories",
                    "brands" or "brand" => "vehicle_brands",
                    "fuel_types" or "fuel" => "fuel_types",
                    _ => "vehicle_types"
                };

                if (!permissions.HasPermission(subMenu, "View"))
                    return (false, JsonSerializer.Serialize(new { error = $"Permission denied: '{subMenu}:View' is required." }));

                PaginationFilterDto BuildMasterFilter(long tid) => new()
                {
                    TenantId = tid,
                    Search = query,
                    PageNumber = 1,
                    PageSize = 25
                };

                return masterType switch
                {
                    "categories" or "category" => await ExecuteScopedReadAsync(permissions, arguments,
                        tid => _serviceProvider.GetRequiredService<IVehicleCategoryService>().GetAllAsync(tid, BuildMasterFilter(tid)), ct),
                    "brands" or "brand" => await ExecuteScopedReadAsync(permissions, arguments,
                        tid => _serviceProvider.GetRequiredService<IVehicleBrandService>().GetAllAsync(tid, BuildMasterFilter(tid)), ct),
                    "fuel_types" or "fuel" => await ExecuteScopedReadAsync(permissions, arguments,
                        tid => _serviceProvider.GetRequiredService<IFuelTypeService>().GetAllAsync(tid, BuildMasterFilter(tid)), ct),
                    _ => await ExecuteScopedReadAsync(permissions, arguments,
                        tid => _serviceProvider.GetRequiredService<IVehicleTypeService>().GetAllAsync(tid, BuildMasterFilter(tid)), ct)
                };
            }

            case "search_rate_cards":
                return await ExecuteSearchRateCardsAsync(permissions, arguments, query, ct);

            case "search_waiting_charges":
            {
                var addSvc = _serviceProvider.GetRequiredService<IAdditionalJobService>();
                var jobId = AiSecurityHelper.TryGetLong(arguments, "jobId");
                return await ExecuteScopedReadAsync(permissions, arguments, tid =>
                    addSvc.GetAllAsync(tid, jobId, new PaginationFilterDto
                    {
                        TenantId = tid,
                        Search = query,
                        PageNumber = 1,
                        PageSize = 20
                    }, ct), ct);
            }

            case "search_salary_configs":
            {
                var salSvc = _serviceProvider.GetRequiredService<ISalaryConfigService>();
                var requestedUser = permissions.IsDriverOnly
                    ? permissions.UserId
                    : AiSecurityHelper.TryGetLong(arguments, "userId");
                return await ExecuteScopedReadAsync(permissions, arguments, tid =>
                    salSvc.GetAllAsync(tid, new SalaryConfigFilterDto
                    {
                        TenantId = tid,
                        UserId = requestedUser,
                        Search = query,
                        PageNumber = 1,
                        PageSize = 20
                    }, ct), ct);
            }

            case "search_payroll_tallies":
            {
                var requestedUser = permissions.IsDriverOnly
                    ? permissions.UserId
                    : AiSecurityHelper.TryGetLong(arguments, "userId");
                return await ExecuteScopedReadAsync(permissions, arguments, tid =>
                    _tallyService.GetAllAsync(tid, new AmountTallyFilterDto
                    {
                        TenantId = tid,
                        UserId = requestedUser,
                        FromDate = fromDate?.ToDateTime(TimeOnly.MinValue),
                        ToDate = toDate?.ToDateTime(TimeOnly.MinValue),
                        Search = query,
                        PageNumber = 1,
                        PageSize = 20
                    }, ct), ct);
            }

            case "search_bank_accounts":
            {
                var accSvc = _serviceProvider.GetRequiredService<IAccountNumberService>();
                var requestedUser = permissions.IsDriverOnly
                    ? permissions.UserId
                    : AiSecurityHelper.TryGetLong(arguments, "userId");
                return await ExecuteScopedReadAsync(permissions, arguments, tid =>
                    accSvc.GetAllAsync(tid, requestedUser, new PaginationFilterDto
                    {
                        TenantId = tid,
                        Search = query,
                        PageNumber = 1,
                        PageSize = 20
                    }, ct), ct);
            }

            case "search_system_logs":
            {
                var logType = (AiSecurityHelper.TryGetString(arguments, "logType") ?? "login_history").Trim().ToLowerInvariant();
                var logSvc = _serviceProvider.GetRequiredService<ISystemLogService>();
                long? scopedTid = permissions.IsFullAccess
                    ? (permissions.TenantId > 0 ? permissions.TenantId : (long?)null)
                    : permissions.TenantId;

                if (logType is "data_audits" or "audits")
                {
                    if (!permissions.IsFullAccess || !permissions.HasPermission("data_audits", "View"))
                        return (false, "{\"error\":\"Permission denied: system Developer access is required for data audits.\"}");

                    return WrapServiceResult(await logSvc.GetDataAuditsAsync(new DataAuditFilterDto
                    {
                        TenantId = scopedTid,
                        Search = query,
                        FromDate = fromDate?.ToDateTime(TimeOnly.MinValue),
                        ToDate = toDate?.ToDateTime(TimeOnly.MinValue),
                        PageNumber = 1,
                        PageSize = 15
                    }, ct));
                }

                if (logType is "error_logs" or "errors")
                {
                    if (!permissions.IsFullAccess || !permissions.HasPermission("client_error_cache", "View"))
                        return (false, "{\"error\":\"Permission denied: system Developer access is required for error logs.\"}");

                    return WrapServiceResult(await logSvc.GetErrorLogsAsync(new ErrorLogFilterDto
                    {
                        TenantId = scopedTid,
                        Search = query,
                        FromDate = fromDate?.ToDateTime(TimeOnly.MinValue),
                        ToDate = toDate?.ToDateTime(TimeOnly.MinValue),
                        PageNumber = 1,
                        PageSize = 15
                    }, ct));
                }

                if (!permissions.HasPermission("login_history", "View"))
                    return (false, "{\"error\":\"Permission denied: 'login_history:View' is required.\"}");

                return WrapServiceResult(await logSvc.GetLoginHistoriesAsync(new UserLoginHistoryFilterDto
                {
                    TenantId = scopedTid,
                    Search = query,
                    FromDate = fromDate?.ToDateTime(TimeOnly.MinValue),
                    ToDate = toDate?.ToDateTime(TimeOnly.MinValue),
                    PageNumber = 1,
                    PageSize = 15
                }, ct));
            }

            default:
                return null;
        }
    }

    private static string? NormalizeRoleFilter(string? rawRole)
    {
        if (string.IsNullOrWhiteSpace(rawRole)) return null;
        var norm = rawRole.Trim().ToLowerInvariant();
        if (norm.Contains("load") || norm.Contains("unload")) return "Load";
        if (norm.Contains("client") || norm.Contains("customer")) return "Client";
        if (norm.Contains("driver")) return "Driver";
        if (norm.Contains("owner")) return "Owner";
        if (norm.Contains("operator")) return "Operator";
        if (norm.Contains("helper")) return "Helper";
        if (norm.Contains("conductor")) return "Conductor";
        if (norm.Contains("developer") || norm.Contains("admin")) return norm.Contains("dev") ? "Developer" : "Admin";
        return rawRole.Trim();
    }
}
