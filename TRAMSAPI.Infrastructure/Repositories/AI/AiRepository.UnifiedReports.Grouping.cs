using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Infrastructure.Repositories;

public partial class AiRepository
{
    private sealed class UnifiedJobJoinProjection
    {
        public long TenantId { get; init; }
        public long JobId { get; init; }
        public string JobKey { get; init; } = string.Empty;
        public DateOnly JobStartDate { get; init; }
        public DateOnly? JobEndDate { get; init; }
        public JobStatusType JobStatus { get; init; }
        public string? WorkLocation { get; init; }
        public long CustomerId { get; init; }
        public string CustomerName { get; init; } = string.Empty;
        public string? CustomerPhone { get; init; }
        public decimal SubtotalAmount { get; init; }
        public decimal AdditionalAmount { get; init; }
        public decimal TotalAmount { get; init; }
        public List<UnifiedJobLogProjection> Logs { get; init; } = new();
        public List<UnifiedPaymentProjection> Payments { get; init; } = new();
    }

    private sealed class UnifiedJobLogProjection
    {
        public long VehicleId { get; init; }
        public string? VehicleNumber { get; init; }
        public string? ModelName { get; init; }
        public string? VehicleTypeName { get; init; }
        public string? BrandName { get; init; }
        public string? FuelName { get; init; }
        public long? ImplementAssetId { get; init; }
        public string? ImplementCode { get; init; }
        public string? ImplementName { get; init; }
        public long? ImplementMasterId { get; init; }
        public List<UnifiedBillingProjection> Billing { get; init; } = new();
        public List<UnifiedCrewProjection> Crew { get; init; } = new();
    }

    private sealed class UnifiedBillingProjection
    {
        public UnitsType UnitType { get; init; }
        public decimal Quantity { get; init; }
        public decimal RatePerUnit { get; init; }
    }

    private sealed class UnifiedCrewProjection
    {
        public long UserId { get; init; }
        public string CrewName { get; init; } = string.Empty;
        public string RoleName { get; init; } = string.Empty;
        public decimal EarnedAmount { get; init; }
        public decimal? BataAllowance { get; init; }
    }

    private sealed class UnifiedPaymentProjection
    {
        public decimal CollectedAmount { get; init; }
        public decimal? Discount { get; init; }
        public string? PaymentType { get; init; }
    }

    private static void PopulateUnifiedSummaries(
        AiUnifiedReportResult result,
        List<UnifiedJoinedJobRow> allJobs,
        List<UnifiedJoinedExpenseRow> allExpenses,
        List<UnifiedJoinedMaintenanceRow> allMaintenance,
        List<UnifiedJoinedPayrollRow> allPayroll,
        AiUnifiedReportAccess access,
        int limit)
    {
        var nonCancelledJobs = allJobs
            .Where(j => !string.Equals(j.JobStatus, nameof(JobStatusType.Cancelled), StringComparison.OrdinalIgnoreCase))
            .ToList();

        decimal? billed = access.CanViewJobs && access.RestrictToDriverUserId == null ? nonCancelledJobs.Sum(j => j.TotalAmount) : null;
        decimal? waiting = access.CanViewJobs && access.RestrictToDriverUserId == null ? nonCancelledJobs.Sum(j => j.WaitingAmount) : null;
        decimal? collected = access.CanViewJobs && access.CanViewPayments && access.RestrictToDriverUserId == null
            ? nonCancelledJobs.Sum(j => j.CollectedAmount ?? 0m) : null;
        decimal? discount = access.CanViewJobs && access.CanViewPayments && access.RestrictToDriverUserId == null
            ? nonCancelledJobs.Sum(j => j.DiscountAmount ?? 0m) : null;
        decimal? pending = access.CanViewJobs && access.CanViewPayments && access.RestrictToDriverUserId == null
            ? nonCancelledJobs.Sum(j => j.BalanceAmount ?? 0m) : null;

        decimal? totalExp = access.CanViewExpenses && access.RestrictToDriverUserId == null ? allExpenses.Sum(e => e.Amount) : null;
        decimal? maintExp = access.CanViewExpenses && access.RestrictToDriverUserId == null
            ? allExpenses.Where(e =>
                e.VehicleMaintenanceRecordId.HasValue ||
                e.CategoryName.Contains("maint", StringComparison.OrdinalIgnoreCase) ||
                e.CategoryName.Contains("repair", StringComparison.OrdinalIgnoreCase) ||
                e.CategoryName.Contains("service", StringComparison.OrdinalIgnoreCase)).Sum(e => e.Amount)
            : null;
        decimal? fuelExp = access.CanViewExpenses && access.RestrictToDriverUserId == null
            ? allExpenses.Where(e =>
                !e.VehicleMaintenanceRecordId.HasValue &&
                (e.CategoryName.Contains("fuel", StringComparison.OrdinalIgnoreCase) ||
                 e.Title.Contains("diesel", StringComparison.OrdinalIgnoreCase) ||
                 e.Title.Contains("petrol", StringComparison.OrdinalIgnoreCase))).Sum(e => e.Amount)
            : null;

        decimal? payrollPaid = access.CanViewFinancials
            ? allPayroll.Where(p => p.TransactionType is nameof(TransactionType.Salary) or nameof(TransactionType.Bonus))
                .Sum(p => p.Amount + p.Incentive)
            : null;
        decimal? payrollDed = access.CanViewFinancials
            ? allPayroll.Where(p => p.TransactionType is nameof(TransactionType.Withdrawal) or nameof(TransactionType.Fine))
                .Sum(p => p.Amount)
            : null;

        decimal? netProfit = (billed.HasValue && totalExp.HasValue && access.RestrictToDriverUserId == null)
            ? billed.Value - totalExp.Value - ((payrollPaid ?? 0m) - (payrollDed ?? 0m))
            : null;

        result.Totals = new UnifiedReportSummaryTotals
        {
            TotalJobsCount = allJobs.Count,
            UnpaidJobsCount = nonCancelledJobs.Count(j => (j.BalanceAmount ?? 0m) > 0.01m),
            TotalExpensesCount = allExpenses.Count,
            TotalMaintenanceCount = allMaintenance.Count,
            OverdueMaintenanceCount = allMaintenance.Count(m => m.AlertStatus == "OVERDUE"),
            TotalPayrollTalliesCount = allPayroll.Count,
            TotalBilled = billed,
            TotalWaitingCharges = waiting,
            TotalCollected = collected,
            TotalDiscount = discount,
            TotalPendingBalance = pending,
            TotalExpenses = totalExp,
            FuelExpenses = fuelExp,
            MaintenanceExpenses = maintExp,
            TotalPayrollPaid = payrollPaid,
            TotalPayrollDeductions = payrollDed,
            NetOperatingProfit = netProfit
        };

        result.GroupedSummaries = BuildGroupedSummaries(result.GroupBy, nonCancelledJobs, allExpenses, allMaintenance, allPayroll, access, limit);
        result.JobRows = allJobs.Take(limit).ToList();
        result.ExpenseRows = allExpenses.Take(limit).ToList();
        result.MaintenanceRows = allMaintenance.Take(limit).ToList();
        result.PayrollRows = allPayroll.Take(limit).ToList();
    }

    private static List<UnifiedGroupedSummaryRow> BuildGroupedSummaries(
        string groupBy,
        List<UnifiedJoinedJobRow> jobs,
        List<UnifiedJoinedExpenseRow> expenses,
        List<UnifiedJoinedMaintenanceRow> maint,
        List<UnifiedJoinedPayrollRow> payroll,
        AiUnifiedReportAccess access,
        int limit)
    {
        if (groupBy == "none") return new();
        bool showMoney = access.RestrictToDriverUserId == null;
        var map = new Dictionary<string, UnifiedGroupedSummaryRow>(StringComparer.OrdinalIgnoreCase);

        UnifiedGroupedSummaryRow GetOrAdd(string key)
        {
            var cleanKey = string.IsNullOrWhiteSpace(key) ? "Unspecified" : key.Trim();
            if (!map.TryGetValue(cleanKey, out var row))
            {
                row = new UnifiedGroupedSummaryRow { GroupKey = cleanKey };
                map[cleanKey] = row;
            }
            return row;
        }

        foreach (var j in jobs)
        {
            var keys = groupBy switch
            {
                "client" => new[] { j.CustomerName },
                "vehicle" => j.Vehicles.Count > 0 ? j.Vehicles.ToArray() : new[] { "Unassigned" },
                "implement" => j.Implements.Count > 0 ? j.Implements.ToArray() : new[] { "Vehicle Only" },
                "driver" => j.CrewMembers.Count > 0 ? j.CrewMembers.ToArray() : new[] { "Unassigned" },
                "date" => new[] { j.JobStartDate.ToString("yyyy-MM-dd") },
                _ => Array.Empty<string>()
            };
            foreach (var k in keys)
            {
                var g = GetOrAdd(k);
                g.JobsCount++;
                if ((j.BalanceAmount ?? 0m) > 0.01m) g.UnpaidJobsCount++;
                if (showMoney)
                {
                    g.TotalBilled = (g.TotalBilled ?? 0m) + j.TotalAmount;
                    if (access.CanViewPayments)
                    {
                        g.TotalCollected = (g.TotalCollected ?? 0m) + (j.CollectedAmount ?? 0m);
                        g.PendingBalance = (g.PendingBalance ?? 0m) + (j.BalanceAmount ?? 0m);
                    }
                }
            }
        }

        if (showMoney && access.CanViewExpenses)
        {
            foreach (var e in expenses)
            {
                string? key = groupBy switch
                {
                    "vehicle" => e.VehicleNumber ?? "General / Workshop",
                    "implement" => e.ImplementName ?? e.ImplementCategory ?? "General",
                    "category" => e.CategoryName,
                    "date" => e.ExpenseDate.ToString("yyyy-MM-dd"),
                    "driver" => e.RecordedByName,
                    _ => null
                };
                if (key == null) continue;
                var g = GetOrAdd(key);
                g.ExpensesCount++;
                g.TotalExpenses = (g.TotalExpenses ?? 0m) + e.Amount;
            }
        }

        if (showMoney && access.CanViewMaintenance)
        {
            foreach (var m in maint)
            {
                string? key = groupBy switch
                {
                    "vehicle" or "implement" => m.AssetLabel,
                    "category" => m.MaintenanceTypeName,
                    "date" => m.ServiceDate.ToString("yyyy-MM-dd"),
                    _ => null
                };
                if (key == null) continue;
                GetOrAdd(key).MaintenanceCount++;
            }
        }

        if (access.CanViewFinancials && groupBy == "driver")
        {
            foreach (var p in payroll)
            {
                var g = GetOrAdd(p.StaffName);
                var delta = p.TransactionType is nameof(TransactionType.Withdrawal) or nameof(TransactionType.Fine)
                    ? -p.Amount
                    : (p.Amount + p.Incentive);
                g.TotalPayrollPaid = (g.TotalPayrollPaid ?? 0m) + delta;
            }
        }

        foreach (var g in map.Values)
        {
            if (g.TotalBilled.HasValue || g.TotalExpenses.HasValue || g.TotalPayrollPaid.HasValue)
                g.NetAmount = (g.TotalBilled ?? 0m) - (g.TotalExpenses ?? 0m) - (g.TotalPayrollPaid ?? 0m);
        }

        return map.Values
            .OrderByDescending(x => x.TotalBilled ?? x.TotalExpenses ?? x.TotalPayrollPaid ?? 0m)
            .Take(limit)
            .ToList();
    }
}
