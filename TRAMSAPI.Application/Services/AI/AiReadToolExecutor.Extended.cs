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

            case "search_entities":
                return await ExecuteSearchEntitiesAsync(permissions, arguments, query, ct);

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

                return await ExecuteFuzzyScopedReadAsync(permissions, arguments, query, (tid, q, size) =>
                    userService.GetAllAsync(tid, new UserFilterDto
                    {
                        TenantId = tid,
                        RoleName = normalizedRoleFilter,
                        IsActive = isActive,
                        Search = q,
                        PageNumber = 1,
                        PageSize = size
                    }, ct),
                    u => new[] { u.Name, u.PhoneNo, u.Email, u.Address }.Concat(u.Roles.Select(r => r.RoleName)),
                    ct,
                    defaultPageSize: 20);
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

                PaginationFilterDto BuildMasterFilter(long tid, string? q, int size) => new()
                {
                    TenantId = tid,
                    Search = q,
                    PageNumber = 1,
                    PageSize = size
                };

                return masterType switch
                {
                    "categories" or "category" => await ExecuteFuzzyScopedReadAsync(permissions, arguments, query,
                        (tid, q, size) => _serviceProvider.GetRequiredService<IVehicleCategoryService>().GetAllAsync(tid, BuildMasterFilter(tid, q, size)),
                        c => [c.CategoryName, c.Description], ct, defaultPageSize: 25),
                    "brands" or "brand" => await ExecuteFuzzyScopedReadAsync(permissions, arguments, query,
                        (tid, q, size) => _serviceProvider.GetRequiredService<IVehicleBrandService>().GetAllAsync(tid, BuildMasterFilter(tid, q, size)),
                        b => [b.BrandName, b.Description], ct, defaultPageSize: 25),
                    "fuel_types" or "fuel" => await ExecuteFuzzyScopedReadAsync(permissions, arguments, query,
                        (tid, q, size) => _serviceProvider.GetRequiredService<IFuelTypeService>().GetAllAsync(tid, BuildMasterFilter(tid, q, size)),
                        f => [f.FuelName], ct, defaultPageSize: 25),
                    _ => await ExecuteFuzzyScopedReadAsync(permissions, arguments, query,
                        (tid, q, size) => _serviceProvider.GetRequiredService<IVehicleTypeService>().GetAllAsync(tid, BuildMasterFilter(tid, q, size)),
                        t => [t.TypeName, t.CategoryName, t.Description], ct, defaultPageSize: 25)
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

    private async Task<(bool Succeeded, string OutputJson)> ExecuteSearchEntitiesAsync(
        AiPermissionSnapshot permissions,
        Dictionary<string, object?> arguments,
        string? query,
        CancellationToken ct)
    {
        var needle = (query ?? string.Empty).Trim();
        if (needle.Length < 2)
            return (true, JsonSerializer.Serialize(new { Items = Array.Empty<object>(), TotalCount = 0 }));

        var targets = await ResolveTargetTenantsAsync(permissions, arguments, ct);
        if (targets.Count == 0)
            return (true, JsonSerializer.Serialize(new { Items = Array.Empty<object>(), TotalCount = 0 }));

        var scored = new List<(double Score, object Row)>();

        foreach (var (tid, tName) in targets)
        {
            var tenantTag = targets.Count > 1 || permissions.IsAllTenantsScope ? tName : null;

            if (permissions.HasPermission("vehicle_brands", "View"))
            {
                var brandsRes = await _serviceProvider.GetRequiredService<IVehicleBrandService>()
                    .GetAllAsync(tid, new PaginationFilterDto { TenantId = tid, PageNumber = 1, PageSize = 150 });
                foreach (var b in brandsRes.Data?.Items ?? [])
                {
                    var s = AiFuzzyEntityMatcher.BestScore(needle, [b.BrandName, b.Description]);
                    if (s >= AiFuzzyEntityMatcher.DefaultThreshold)
                        scored.Add((s + 0.01, new { Type = "Brand", Id = b.VehicleBrandId, Title = b.BrandName, Subtitle = b.StatusLabel, TenantName = tenantTag }));
                }
            }

            if (permissions.HasPermission("vehicles", "View"))
            {
                var vehRes = await _vehicleService.GetAllAsync(tid, new PaginationFilterDto { TenantId = tid, PageNumber = 1, PageSize = 150 });
                foreach (var v in vehRes.Data?.Items ?? [])
                {
                    var s = AiFuzzyEntityMatcher.BestScore(needle, [v.VehicleNumber, v.BrandName, v.ModelName, v.TypeName, v.FuelName]);
                    if (s >= AiFuzzyEntityMatcher.DefaultThreshold)
                    {
                        var label = string.Join(" — ", new[] { v.VehicleNumber, string.Join(" ", new[] { v.BrandName, v.ModelName }.Where(x => !string.IsNullOrWhiteSpace(x))) }.Where(x => !string.IsNullOrWhiteSpace(x)));
                        var sub = string.Join(" | ", new[] { v.TypeName, v.FuelName, v.VehicleStatusLabel }.Where(x => !string.IsNullOrWhiteSpace(x)));
                        scored.Add((s, new { Type = "Vehicle", Id = v.VehicleId, Title = label, Subtitle = sub, TenantName = tenantTag }));
                    }
                }
            }

            if (permissions.HasPermission("implements", "View"))
            {
                var impRes = await _implementService.GetAllAsync(tid, new TRAMSAPI.Application.DTOs.Implements.ImplementAssetFilterDto { TenantId = tid, PageNumber = 1, PageSize = 150 }, ct);
                foreach (var i in impRes.Data?.Items ?? [])
                {
                    var s = AiFuzzyEntityMatcher.BestScore(needle, [i.Name, i.ImplementCode, i.ImplementationName]);
                    if (s >= AiFuzzyEntityMatcher.DefaultThreshold)
                        scored.Add((s, new { Type = "Implement", Id = i.ImplementAssetId, Title = $"{i.ImplementCode} — {i.Name ?? i.ImplementationName}", Subtitle = string.Join(" | ", new[] { i.ImplementationName, i.StatusLabel }.Where(x => !string.IsNullOrWhiteSpace(x))), TenantName = tenantTag }));
                }
            }

            if (!permissions.IsDriverOnly && permissions.HasPermission("jobs", "View"))
            {
                var custRes = await _jobService.GetCustomersAsync(tid, new PaginationFilterDto { TenantId = tid, PageNumber = 1, PageSize = 150 }, ct);
                foreach (var c in custRes.Data?.Items ?? [])
                {
                    var s = AiFuzzyEntityMatcher.BestScore(needle, [c.Name, c.PhoneNo, c.Email]);
                    if (s >= AiFuzzyEntityMatcher.DefaultThreshold)
                        scored.Add((s + 0.01, new { Type = "Client", Id = c.UserId, Title = c.Name, Subtitle = string.Join(" | ", new[] { c.PhoneNo, c.Email }.Where(x => !string.IsNullOrWhiteSpace(x))), TenantName = tenantTag }));
                }
            }

            if (permissions.HasPermission("drivers", "View"))
            {
                var drvRes = await _driverService.GetAllAsync(tid, new DriverFilterDto { TenantId = tid, PageNumber = 1, PageSize = 150 }, ct);
                foreach (var d in drvRes.Data?.Items ?? [])
                {
                    var s = AiFuzzyEntityMatcher.BestScore(needle, [d.DriverName, d.DriverPhone, d.LicenseNo, d.Specialization]);
                    if (s >= AiFuzzyEntityMatcher.DefaultThreshold)
                        scored.Add((s, new { Type = "Driver", Id = d.DriverOperatorId, Title = d.DriverName ?? d.LicenseNo ?? "Driver", Subtitle = string.Join(" | ", new[] { d.DriverPhone, d.LicenseNo }.Where(x => !string.IsNullOrWhiteSpace(x))), TenantName = tenantTag }));
                }
            }

            if (permissions.HasPermission("settings", "View"))
            {
                var userRes = await _serviceProvider.GetRequiredService<IUserService>()
                    .GetAllAsync(tid, new UserFilterDto { TenantId = tid, PageNumber = 1, PageSize = 150 }, ct);
                foreach (var u in userRes.Data?.Items ?? [])
                {
                    var s = AiFuzzyEntityMatcher.BestScore(needle, [u.Name, u.PhoneNo, u.Email]);
                    if (s >= AiFuzzyEntityMatcher.DefaultThreshold)
                    {
                        var roles = u.Roles.Count > 0 ? string.Join(", ", u.Roles.Select(r => r.RoleName)) : null;
                        scored.Add((s - 0.01, new { Type = "User", Id = u.UserId, Title = u.Name, Subtitle = string.Join(" | ", new[] { roles, u.PhoneNo }.Where(x => !string.IsNullOrWhiteSpace(x))), TenantName = tenantTag }));
                    }
                }
            }
        }

        var top = scored.OrderByDescending(x => x.Score).Select(x => x.Row).Take(20).ToList();
        return (true, JsonSerializer.Serialize(new
        {
            Items = top,
            TotalCount = top.Count,
            Query = needle,
            Scope = targets.Count > 1 ? "AllOrganizations" : targets[0].BusinessName
        }));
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
