using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.Interfaces;

namespace TRAMSAPI.Application.Services;

public partial class AiReadToolExecutor
{
    private async Task<(bool Succeeded, string OutputJson)> ExecuteQueryUnifiedReportAsync(
        AiPermissionSnapshot permissions,
        Dictionary<string, object?> arguments,
        string? query,
        DateOnly? fromDate,
        DateOnly? toDate,
        CancellationToken ct)
    {
        if (fromDate.HasValue && toDate.HasValue && fromDate.Value > toDate.Value)
            return (false, "{\"error\":\"fromDate cannot be later than toDate.\"}");

        var targets = await ResolveTargetTenantsAsync(permissions, arguments, ct);
        if (targets.Count == 0)
            return (true, JsonSerializer.Serialize(new AiUnifiedReportResult()));

        var request = new AiUnifiedReportRequest
        {
            ReportType = AiSecurityHelper.TryGetString(arguments, "reportType") ?? "comprehensive",
            GroupBy = AiSecurityHelper.TryGetString(arguments, "groupBy") ?? "none",
            FromDate = fromDate,
            ToDate = toDate,
            CustomerId = AiSecurityHelper.TryGetLong(arguments, "customerId"),
            CustomerName = AiSecurityHelper.TryGetString(arguments, "customerName"),
            VehicleId = AiSecurityHelper.TryGetLong(arguments, "vehicleId"),
            VehicleNumber = AiSecurityHelper.TryGetString(arguments, "vehicleNumber"),
            VehicleTypeName = AiSecurityHelper.TryGetString(arguments, "vehicleTypeName"),
            BrandName = AiSecurityHelper.TryGetString(arguments, "brandName"),
            FuelTypeName = AiSecurityHelper.TryGetString(arguments, "fuelTypeName"),
            ImplementAssetId = AiSecurityHelper.TryGetLong(arguments, "implementAssetId"),
            ImplementName = AiSecurityHelper.TryGetString(arguments, "implementName"),
            ImplementCategory = AiSecurityHelper.TryGetString(arguments, "implementCategory"),
            UserId = AiSecurityHelper.TryGetLong(arguments, "userId"),
            CrewName = AiSecurityHelper.TryGetString(arguments, "crewName") ?? AiSecurityHelper.TryGetString(arguments, "driverName"),
            RoleName = AiSecurityHelper.TryGetString(arguments, "roleName"),
            JobKey = AiSecurityHelper.TryGetString(arguments, "jobKey"),
            JobStatus = AiSecurityHelper.TryGetString(arguments, "jobStatus"),
            PaymentStatus = AiSecurityHelper.TryGetString(arguments, "paymentStatus"),
            PaymentMode = AiSecurityHelper.TryGetString(arguments, "paymentMode"),
            ExpenseCategory = AiSecurityHelper.TryGetString(arguments, "expenseCategory"),
            MaintenanceType = AiSecurityHelper.TryGetString(arguments, "maintenanceType"),
            WorkLocation = AiSecurityHelper.TryGetString(arguments, "workLocation"),
            UnitType = AiSecurityHelper.TryGetString(arguments, "unitType"),
            GapType = AiSecurityHelper.TryGetString(arguments, "gapType"),
            Query = query,
            Limit = (int)(AiSecurityHelper.TryGetLong(arguments, "limit") ?? 25L)
        };

        var access = new AiUnifiedReportAccess(
            CanViewJobs: permissions.HasPermission("jobs", "View"),
            CanViewPayments: permissions.HasPermission("job_payments", "View"),
            CanViewVehicles: permissions.HasPermission("vehicles", "View"),
            CanViewImplements: permissions.HasPermission("implements", "View"),
            CanViewDrivers: permissions.HasPermission("drivers", "View"),
            CanViewExpenses: permissions.HasPermission("expenses", "View"),
            CanViewMaintenance: permissions.HasPermission("maintenance", "View"),
            CanViewFinancials: permissions.HasPermission("financials", "View"),
            CanViewRateCards: permissions.HasPermission("rate_cards", "View"),
            CanViewSalaryConfigs: permissions.HasPermission("salary_configs", "View"),
            RestrictToDriverUserId: permissions.IsDriverOnly ? permissions.UserId : null,
            IncludeTenantName: permissions.IsAllTenantsScope || targets.Count > 1);

        var aiRepo = _serviceProvider.GetRequiredService<IAiRepository>();
        var result = await aiRepo.QueryUnifiedReportAsync(targets, request, access, ct);
        return (true, JsonSerializer.Serialize(result));
    }
}
