using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Expenses;
using TRAMSAPI.Application.DTOs.Financials;
using TRAMSAPI.Application.DTOs.Identity;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public partial class AiReadToolExecutor
{
    private async Task<(bool Succeeded, string OutputJson)> ExecuteGetSalaryCalculationAsync(
        AiPermissionSnapshot permissions,
        Dictionary<string, object?> arguments,
        CancellationToken ct)
    {
        var nowIst = DateTime.UtcNow.AddHours(5.5);
        var year = (int)Math.Clamp(AiSecurityHelper.TryGetLong(arguments, "year") ?? nowIst.Year, 2000, 2100);
        var month = (int)Math.Clamp(AiSecurityHelper.TryGetLong(arguments, "month") ?? nowIst.Month, 1, 12);
        var userIdArg = AiSecurityHelper.TryGetLong(arguments, "userId");
        var staffNameArg = AiSecurityHelper.TryGetString(arguments, "staffName") ?? AiSecurityHelper.TryGetString(arguments, "crewName") ?? AiSecurityHelper.TryGetString(arguments, "query");

        var targets = await ResolveTargetTenantsAsync(permissions, arguments, ct);
        if (targets.Count == 0)
            return (true, "{\"Items\":[],\"TotalCount\":0}");
        var tid = targets[0].TenantId;

        var salarySvc = _serviceProvider.GetRequiredService<ISalaryConfigService>();
        var userSvc = _serviceProvider.GetRequiredService<IUserService>();

        if (permissions.IsDriverOnly)
        {
            userIdArg = permissions.UserId;
            staffNameArg = null;
        }

        if (!userIdArg.HasValue && !string.IsNullOrWhiteSpace(staffNameArg))
        {
            var crewRes = await _jobService.GetCrewCandidatesAsync(tid, staffNameArg.Trim(), ct);
            var candidates = crewRes.Data ?? Array.Empty<DTOs.Operations.CrewCandidateDropdownDto>();
            if (candidates.Count == 0)
            {
                var uSearch = await userSvc.GetAllAsync(tid, new UserFilterDto { TenantId = tid, Search = staffNameArg.Trim(), PageSize = 10 }, ct);
                var matchedUsers = uSearch.Data?.Items ?? Array.Empty<UserDto>();
                if (matchedUsers.Count == 1)
                    userIdArg = matchedUsers[0].UserId;
                else if (matchedUsers.Count > 1)
                    return (true, JsonSerializer.Serialize(new { MultipleMatches = true, Items = matchedUsers.Select(u => new { u.UserId, u.Name, u.PhoneNo }), TotalCount = matchedUsers.Count }));
                else
                    return (true, JsonSerializer.Serialize(new { Message = $"No staff/driver found matching '{staffNameArg}'.", Items = Array.Empty<object>(), TotalCount = 0 }));
            }
            else if (candidates.Count == 1)
            {
                userIdArg = candidates[0].UserId;
            }
            else
            {
                var exact = candidates.FirstOrDefault(c => string.Equals(c.Name, staffNameArg.Trim(), StringComparison.OrdinalIgnoreCase));
                if (exact != null)
                    userIdArg = exact.UserId;
                else
                    return (true, JsonSerializer.Serialize(new { MultipleMatches = true, Items = candidates.Select(c => new { c.UserId, c.Name, c.PhoneNo, Roles = c.Roles }), TotalCount = candidates.Count }));
            }
        }

        var monthStart = new DateOnly(year, month, 1);
        var monthEnd = new DateOnly(year, month, DateTime.DaysInMonth(year, month));

        // Single-staff detailed calculation
        if (userIdArg is > 0)
        {
            var prorateRes = await salarySvc.GetMonthlyProrationAsync(tid, userIdArg.Value, year, month, ct);
            if (!prorateRes.Success || prorateRes.Data == null)
                return WrapServiceResult(prorateRes);

            var p = prorateRes.Data;
            var talliesRes = await _tallyService.GetAllAsync(tid, new AmountTallyFilterDto
            {
                TenantId = tid,
                UserId = userIdArg.Value,
                FromDate = monthStart.ToDateTime(TimeOnly.MinValue),
                ToDate = monthEnd.ToDateTime(TimeOnly.MaxValue),
                PageSize = 100
            }, ct);
            var tallies = talliesRes.Data?.Items ?? Array.Empty<AmountTallyDto>();
            var salaryPaid = tallies.Where(t => t.TransactionType == TransactionType.Salary).Sum(t => t.Amount);
            var bonusPaid = tallies.Where(t => t.TransactionType == TransactionType.Bonus).Sum(t => t.Amount);
            var withdrawals = tallies.Where(t => t.TransactionType == TransactionType.Withdrawal).Sum(t => t.Amount);
            var fines = tallies.Where(t => t.TransactionType == TransactionType.Fine).Sum(t => t.Amount);
            var incentives = tallies.Sum(t => t.Incentive ?? 0m);

            var unsettledRes = await _tallyService.GetUnsettledCrewAsync(tid, userIdArg.Value, ct);
            var unsettled = unsettledRes.Data ?? Array.Empty<UnsettledCrewAssignmentDto>();

            return (true, JsonSerializer.Serialize(new
            {
                CalcType = "salary_calculation",
                p.UserId,
                p.UserName,
                p.Year,
                p.Month,
                p.DaysInMonth,
                p.MonthlyFixedBase,
                p.DailyWageOverrideDays,
                EffectiveMonthlyDays = Math.Max(0, p.DaysInMonth - p.DailyWageOverrideDays),
                p.ProratedMonthlyPay,
                p.DailyWageEarned,
                p.OtherJobWagesEarned,
                p.BataTotal,
                p.GrossCalculatedPay,
                SalaryPaid = salaryPaid,
                BonusPaid = bonusPaid,
                IncentivesPaid = incentives,
                Withdrawals = withdrawals,
                Fines = fines,
                NetDeductions = withdrawals + fines,
                TotalPaidAndDeducted = p.PaidSoFar,
                NetBalanceDue = p.NetBalanceDue,
                UnsettledJobsCount = unsettled.Count,
                UnsettledPendingAmount = unsettled.Sum(u => u.TotalPayable)
            }));
        }

        // Fleet-wide staff payroll calculation
        var payrollRep = await _reportService.GetDriverPayrollReportAsync(tid, new ReportFilterDto
        {
            TenantId = tid,
            FromDate = monthStart,
            ToDate = monthEnd,
            PageSize = 50
        }, ct);
        if (!payrollRep.Success || payrollRep.Data == null)
            return WrapServiceResult(payrollRep);

        var rows = payrollRep.Data.Items;
        var allUnsettled = await _tallyService.GetUnsettledCrewAsync(tid, null, ct);
        var unsettledTotal = (allUnsettled.Data ?? Array.Empty<UnsettledCrewAssignmentDto>()).Sum(u => u.TotalPayable);

        return (true, JsonSerializer.Serialize(new
        {
            CalcType = "fleet_salary_calculation",
            Year = year,
            Month = month,
            StaffCount = rows.Count,
            TotalEarnedWages = rows.Sum(r => r.TotalEarnedWages),
            TotalPaidSalaryAndBonuses = rows.Sum(r => r.TotalPaidSalaryAndBonuses),
            TotalIncentives = rows.Sum(r => r.TotalIncentives),
            TotalDeductions = rows.Sum(r => r.TotalDeductions),
            TotalUnsettledJobWages = unsettledTotal,
            Items = rows.Take(20).ToList()
        }));
    }

    private async Task<(bool Succeeded, string OutputJson)> ExecuteGetExpenseAndProfitCalculationAsync(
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
            return (true, "{\"TotalExpenseAmount\":0}");
        var tid = targets[0].TenantId;

        var vehicleNum = AiSecurityHelper.TryGetString(arguments, "vehicleNumber");
        long? vehicleId = AiSecurityHelper.TryGetLong(arguments, "vehicleId");
        string? resolvedVehNumber = vehicleNum;
        if (!vehicleId.HasValue && !string.IsNullOrWhiteSpace(vehicleNum) && permissions.HasPermission("vehicles", "View"))
        {
            var vSearch = await _vehicleService.GetAllAsync(tid, new PaginationFilterDto { TenantId = tid, Search = vehicleNum.Trim(), PageSize = 5 });
            var firstV = vSearch.Data?.Items.FirstOrDefault();
            if (firstV != null)
            {
                vehicleId = firstV.VehicleId;
                resolvedVehNumber = firstV.VehicleNumber;
            }
        }

        var expRes = await _expenseService.GetAllAsync(new ExpenseFilterDto
        {
            TenantId = tid,
            VehicleId = vehicleId,
            FromDate = fromDate,
            ToDate = toDate,
            Search = vehicleId.HasValue ? null : query,
            PageNumber = 1,
            PageSize = 500
        });
        if (!expRes.Success || expRes.Data == null)
            return WrapServiceResult(expRes);

        var items = expRes.Data.Items;
        var totalExp = items.Sum(e => e.Amount);
        var maintExp = items.Where(e =>
            e.VehicleMaintenanceRecordId.HasValue ||
            (e.CategoryName?.Contains("maint", StringComparison.OrdinalIgnoreCase) ?? false) ||
            (e.CategoryName?.Contains("repair", StringComparison.OrdinalIgnoreCase) ?? false) ||
            (e.CategoryName?.Contains("spare", StringComparison.OrdinalIgnoreCase) ?? false) ||
            (e.CategoryName?.Contains("service", StringComparison.OrdinalIgnoreCase) ?? false) ||
            e.Title.Contains("oil", StringComparison.OrdinalIgnoreCase) ||
            e.Title.Contains("service", StringComparison.OrdinalIgnoreCase)).Sum(e => e.Amount);
        var fuelExp = items.Where(e =>
            !e.VehicleMaintenanceRecordId.HasValue &&
            ((e.CategoryName?.Contains("fuel", StringComparison.OrdinalIgnoreCase) ?? false) ||
             e.Title.Contains("diesel", StringComparison.OrdinalIgnoreCase) ||
             e.Title.Contains("petrol", StringComparison.OrdinalIgnoreCase))).Sum(e => e.Amount);

        var byCategory = items
            .GroupBy(e => e.CategoryName ?? "Uncategorized")
            .Select(g => new { Category = g.Key, Total = g.Sum(x => x.Amount), Count = g.Count() })
            .OrderByDescending(x => x.Total)
            .Take(8)
            .ToList();

        var byMode = items
            .GroupBy(e => string.IsNullOrWhiteSpace(e.PaymentMode) ? "Other" : e.PaymentMode)
            .Select(g => new { PaymentMode = g.Key, Total = g.Sum(x => x.Amount), Count = g.Count() })
            .OrderByDescending(x => x.Total)
            .ToList();

        decimal? jobRevenue = null;
        decimal? collectedAmt = null;
        decimal? pendingReceivables = null;
        decimal? crewPaidTotal = null;
        decimal? estimatedNetProfit = null;

        if (!permissions.IsDriverOnly && permissions.HasPermission("reports", "View"))
        {
            if (vehicleId.HasValue)
            {
                var utilRes = await _reportService.GetVehicleUtilizationReportAsync(tid, new ReportFilterDto
                {
                    TenantId = tid, FromDate = fromDate, ToDate = toDate, Search = resolvedVehNumber, PageSize = 10
                }, ct);
                var vRow = utilRes.Success ? utilRes.Data?.Items.FirstOrDefault(r => r.VehicleId == vehicleId.Value) : null;
                if (vRow != null)
                {
                    jobRevenue = vRow.TotalJobRevenue;
                    estimatedNetProfit = vRow.TotalJobRevenue - totalExp;
                }
            }
            else if (!fromDate.HasValue && !toDate.HasValue)
            {
                var dashRes = await _reportService.GetDashboardSummaryAsync(tid, ct);
                if (dashRes.Success && dashRes.Data != null)
                {
                    jobRevenue = dashRes.Data.TotalJobRevenue;
                    collectedAmt = dashRes.Data.TotalCollectedPayments;
                    pendingReceivables = dashRes.Data.PendingReceivables;
                    estimatedNetProfit = dashRes.Data.TotalJobRevenue - totalExp;
                }
            }
            else
            {
                var finRes = await _reportService.GetFinancialReportAsync(tid, new ReportFilterDto
                {
                    TenantId = tid, FromDate = fromDate, ToDate = toDate, PageSize = 200
                }, ct);
                if (finRes.Success && finRes.Data != null)
                {
                    jobRevenue = finRes.Data.Items.Sum(r => r.JobAmount + r.WaitingCharges);
                    collectedAmt = finRes.Data.Items.Sum(r => r.CollectedAmount);
                    pendingReceivables = finRes.Data.Items.Sum(r => r.BalanceAmount);
                    estimatedNetProfit = jobRevenue.Value - totalExp;
                }
            }

            if (!jobRevenue.HasValue)
            {
                var jobsRes = await _jobService.GetAllAsync(tid, new DTOs.Operations.JobFilterDto
                {
                    TenantId = tid,
                    FromDate = fromDate?.ToDateTime(TimeOnly.MinValue),
                    ToDate = toDate?.ToDateTime(TimeOnly.MinValue),
                    Search = resolvedVehNumber,
                    PageNumber = 1,
                    PageSize = 500
                }, ct);
                if (jobsRes.Success && jobsRes.Data != null)
                {
                    var activeJobs = jobsRes.Data.Items.Where(j => j.JobStatus != JobStatusType.Cancelled).ToList();
                    jobRevenue = activeJobs.Sum(j => j.TotalAmount);
                    collectedAmt = activeJobs.Sum(j => j.PaidAmount);
                    pendingReceivables = activeJobs.Sum(j => j.BalanceAmount);
                    estimatedNetProfit = jobRevenue.Value - totalExp;
                }
            }

            if (!vehicleId.HasValue && permissions.HasPermission("financials", "View"))
            {
                var payRes = await _reportService.GetDriverPayrollReportAsync(tid, new ReportFilterDto
                {
                    TenantId = tid, FromDate = fromDate, ToDate = toDate, PageSize = 100
                }, ct);
                if (payRes.Success && payRes.Data != null)
                {
                    crewPaidTotal = payRes.Data.Items.Sum(r => r.TotalPaidSalaryAndBonuses + r.TotalIncentives - r.TotalDeductions);
                    if (estimatedNetProfit.HasValue)
                        estimatedNetProfit -= crewPaidTotal.Value;
                }
            }
        }

        return (true, JsonSerializer.Serialize(new
        {
            CalcType = "expense_and_profit_calculation",
            VehicleNumber = resolvedVehNumber,
            FromDate = fromDate?.ToString("yyyy-MM-dd"),
            ToDate = toDate?.ToString("yyyy-MM-dd"),
            ExpenseCount = items.Count,
            TotalExpenseAmount = totalExp,
            FuelExpenseTotal = fuelExp,
            MaintenanceExpenseTotal = maintExp,
            OtherExpenseTotal = Math.Max(0m, totalExp - fuelExp - maintExp),
            ByCategory = byCategory,
            ByPaymentMode = byMode,
            TotalJobRevenue = jobRevenue,
            TotalCollectedPayments = collectedAmt,
            PendingReceivables = pendingReceivables,
            CrewPayrollNetPaid = crewPaidTotal,
            NetOperatingProfit = estimatedNetProfit
        }));
    }

    private async Task<(bool Succeeded, string OutputJson)> ExecuteGetMaintenanceDueCalculationAsync(
        AiPermissionSnapshot permissions,
        Dictionary<string, object?> arguments,
        string? query,
        DateOnly? fromDate,
        DateOnly? toDate,
        CancellationToken ct)
    {
        var targets = await ResolveTargetTenantsAsync(permissions, arguments, ct);
        if (targets.Count == 0)
            return (true, "{\"TotalMaintenanceRecords\":0}");
        var tid = targets[0].TenantId;

        var vehicleIdArg = AiSecurityHelper.TryGetLong(arguments, "vehicleId");
        var vehicleNum = AiSecurityHelper.TryGetString(arguments, "vehicleNumber");
        var recordsRes = await _maintenanceService.GetAllAsync(
            tid, vehicleIdArg, null, null, fromDate, toDate,
            new PaginationFilterDto { TenantId = tid, Search = vehicleNum ?? query, PageSize = 100 }, ct);
        if (!recordsRes.Success || recordsRes.Data == null)
            return WrapServiceResult(recordsRes);

        var records = recordsRes.Data.Items;
        var currentKmMap = new Dictionary<long, decimal>();
        if (permissions.HasPermission("vehicles", "View"))
        {
            var vehs = await _vehicleService.GetAllAsync(tid, new PaginationFilterDto { TenantId = tid, PageSize = 100 });
            foreach (var v in vehs.Data?.Items ?? Array.Empty<DTOs.VehicleResponseDto>())
            {
                if (v.CurrentKilometers.HasValue)
                    currentKmMap[v.VehicleId] = v.CurrentKilometers.Value;
            }
        }

        decimal? linkedMaintCost = null;
        if (permissions.HasPermission("expenses", "View"))
        {
            var expRes = await _expenseService.GetAllAsync(new ExpenseFilterDto
            {
                TenantId = tid, FromDate = fromDate, ToDate = toDate, VehicleId = vehicleIdArg, PageSize = 300
            });
            if (expRes.Success && expRes.Data != null)
            {
                linkedMaintCost = expRes.Data.Items
                    .Where(e => e.VehicleMaintenanceRecordId.HasValue ||
                                (e.CategoryName?.Contains("maint", StringComparison.OrdinalIgnoreCase) ?? false) ||
                                (e.CategoryName?.Contains("repair", StringComparison.OrdinalIgnoreCase) ?? false) ||
                                (e.CategoryName?.Contains("service", StringComparison.OrdinalIgnoreCase) ?? false))
                    .Sum(e => e.Amount);
            }
        }

        var schedules = records
            .Where(r => r.NextServiceReading.HasValue)
            .GroupBy(r => new
            {
                Key = r.VehicleId.HasValue ? $"V:{r.VehicleId}" : $"I:{r.ImplementAssetId}",
                AssetLabel = r.VehicleNumber ?? r.ImplementCode ?? r.ImplementName ?? "Asset",
                r.VehicleId
            })
            .Select(g =>
            {
                var latest = g.OrderByDescending(x => x.ServiceDate).ThenByDescending(x => x.VehicleMaintenanceRecordId).First();
                decimal? current = g.Key.VehicleId.HasValue && currentKmMap.TryGetValue(g.Key.VehicleId.Value, out var cur) ? cur : null;
                decimal? remaining = current.HasValue && latest.NextServiceReading.HasValue
                    ? latest.NextServiceReading.Value - current.Value
                    : null;
                var status = !remaining.HasValue ? "Scheduled"
                    : remaining.Value <= 0m ? "OVERDUE"
                    : remaining.Value <= 250m ? "Due Soon"
                    : "OK";
                return new
                {
                    g.Key.AssetLabel,
                    latest.MaintenanceName,
                    ServiceDate = latest.ServiceDate.ToString("yyyy-MM-dd"),
                    latest.ServiceReading,
                    CurrentMeter = current,
                    NextServiceReading = latest.NextServiceReading,
                    RemainingUnits = remaining,
                    AlertStatus = status
                };
            })
            .OrderBy(x => x.RemainingUnits ?? decimal.MaxValue)
            .ToList();

        return (true, JsonSerializer.Serialize(new
        {
            CalcType = "maintenance_due_calculation",
            TotalMaintenanceRecords = records.Count,
            TotalMaintenanceExpenseCost = linkedMaintCost,
            OverdueCount = schedules.Count(s => s.AlertStatus == "OVERDUE"),
            DueSoonCount = schedules.Count(s => s.AlertStatus == "Due Soon"),
            Items = schedules.Take(15).ToList()
        }));
    }
}
