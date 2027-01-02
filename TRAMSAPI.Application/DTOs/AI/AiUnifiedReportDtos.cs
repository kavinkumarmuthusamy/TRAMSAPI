namespace TRAMSAPI.Application.DTOs.AI;

public sealed class AiUnifiedReportRequest
{
    public string ReportType { get; set; } = "comprehensive";
    public string GroupBy { get; set; } = "none";
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
    public long? CustomerId { get; set; }
    public string? CustomerName { get; set; }
    public long? VehicleId { get; set; }
    public string? VehicleNumber { get; set; }
    public string? VehicleTypeName { get; set; }
    public string? BrandName { get; set; }
    public string? FuelTypeName { get; set; }
    public long? ImplementAssetId { get; set; }
    public string? ImplementName { get; set; }
    public string? ImplementCategory { get; set; }
    public long? UserId { get; set; }
    public string? CrewName { get; set; }
    public string? RoleName { get; set; }
    public string? JobKey { get; set; }
    public string? JobStatus { get; set; }
    public string? PaymentStatus { get; set; }
    public string? PaymentMode { get; set; }
    public string? ExpenseCategory { get; set; }
    public string? MaintenanceType { get; set; }
    public string? WorkLocation { get; set; }
    public string? UnitType { get; set; }
    public string? GapType { get; set; }
    public string? Query { get; set; }
    public int Limit { get; set; } = 25;
}

public sealed record AiUnifiedReportAccess(
    bool CanViewJobs,
    bool CanViewPayments,
    bool CanViewVehicles,
    bool CanViewImplements,
    bool CanViewDrivers,
    bool CanViewExpenses,
    bool CanViewMaintenance,
    bool CanViewFinancials,
    bool CanViewRateCards,
    bool CanViewSalaryConfigs,
    long? RestrictToDriverUserId,
    bool IncludeTenantName);

public sealed class UnifiedAssetGapRow
{
    public string Category { get; set; } = string.Empty;
    public string CodeOrPlate { get; set; } = string.Empty;
    public string NameOrLabel { get; set; } = string.Empty;
    public string StatusLabel { get; set; } = string.Empty;
    public string? Detail { get; set; }
    public string? TenantName { get; set; }
}

public sealed class UnifiedJoinedJobRow
{
    public long JobId { get; set; }
    public string JobKey { get; set; } = string.Empty;
    public string? TenantName { get; set; }
    public DateOnly JobStartDate { get; set; }
    public DateOnly? JobEndDate { get; set; }
    public string JobStatus { get; set; } = string.Empty;
    public string? WorkLocation { get; set; }
    public long CustomerId { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public string? CustomerPhone { get; set; }
    public List<string> Vehicles { get; set; } = new();
    public List<string> VehicleTypes { get; set; } = new();
    public List<string> Brands { get; set; } = new();
    public List<string> FuelTypes { get; set; } = new();
    public List<string> Implements { get; set; } = new();
    public List<string> ImplementCategories { get; set; } = new();
    public List<string> CrewMembers { get; set; } = new();
    public List<string> BillingSummary { get; set; } = new();
    public decimal SubtotalAmount { get; set; }
    public decimal WaitingAmount { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal? CollectedAmount { get; set; }
    public decimal? DiscountAmount { get; set; }
    public decimal? BalanceAmount { get; set; }
    public List<string> PaymentModes { get; set; } = new();
    public decimal? CrewEarnedTotal { get; set; }
    public decimal? CrewBataTotal { get; set; }
}

public sealed class UnifiedJoinedExpenseRow
{
    public long ExpenseId { get; set; }
    public string? TenantName { get; set; }
    public DateOnly ExpenseDate { get; set; }
    public string Title { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string PaymentMode { get; set; } = string.Empty;
    public string? VendorName { get; set; }
    public string? BillNumber { get; set; }
    public string? VehicleNumber { get; set; }
    public string? VehicleTypeName { get; set; }
    public string? BrandName { get; set; }
    public string? FuelTypeName { get; set; }
    public string? ImplementName { get; set; }
    public string? ImplementCategory { get; set; }
    public long? VehicleMaintenanceRecordId { get; set; }
    public string? MaintenanceTypeName { get; set; }
    public string? RecordedByName { get; set; }
}

public sealed class UnifiedJoinedMaintenanceRow
{
    public long VehicleMaintenanceRecordId { get; set; }
    public string? TenantName { get; set; }
    public DateOnly ServiceDate { get; set; }
    public string MaintenanceTypeName { get; set; } = string.Empty;
    public string AssetLabel { get; set; } = string.Empty;
    public string? VehicleTypeName { get; set; }
    public string? ImplementCategory { get; set; }
    public decimal? ServiceReading { get; set; }
    public decimal? CurrentMeter { get; set; }
    public decimal? NextServiceReading { get; set; }
    public decimal? RemainingUnits { get; set; }
    public string AlertStatus { get; set; } = string.Empty;
    public string? ServiceProviderName { get; set; }
    public decimal? LinkedExpenseCost { get; set; }
}

public sealed class UnifiedJoinedPayrollRow
{
    public long AmountTallyId { get; set; }
    public string? TenantName { get; set; }
    public DateTime TransactionDateUtc { get; set; }
    public long UserId { get; set; }
    public string StaffName { get; set; } = string.Empty;
    public string RoleName { get; set; } = string.Empty;
    public string TransactionType { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public decimal Incentive { get; set; }
    public string? JobKey { get; set; }
    public string? VehicleNumber { get; set; }
    public string? SalaryBasis { get; set; }
}

public sealed class UnifiedGroupedSummaryRow
{
    public string GroupKey { get; set; } = string.Empty;
    public int JobsCount { get; set; }
    public int UnpaidJobsCount { get; set; }
    public int ExpensesCount { get; set; }
    public int MaintenanceCount { get; set; }
    public decimal? TotalBilled { get; set; }
    public decimal? TotalCollected { get; set; }
    public decimal? PendingBalance { get; set; }
    public decimal? TotalExpenses { get; set; }
    public decimal? TotalPayrollPaid { get; set; }
    public decimal? NetAmount { get; set; }
}

public sealed class UnifiedReportSummaryTotals
{
    public int TotalJobsCount { get; set; }
    public int UnpaidJobsCount { get; set; }
    public int TotalExpensesCount { get; set; }
    public int TotalMaintenanceCount { get; set; }
    public int OverdueMaintenanceCount { get; set; }
    public int TotalPayrollTalliesCount { get; set; }
    public int TotalGapCount { get; set; }
    public decimal? TotalBilled { get; set; }
    public decimal? TotalWaitingCharges { get; set; }
    public decimal? TotalCollected { get; set; }
    public decimal? TotalDiscount { get; set; }
    public decimal? TotalPendingBalance { get; set; }
    public decimal? TotalExpenses { get; set; }
    public decimal? FuelExpenses { get; set; }
    public decimal? MaintenanceExpenses { get; set; }
    public decimal? TotalPayrollPaid { get; set; }
    public decimal? TotalPayrollDeductions { get; set; }
    public decimal? NetOperatingProfit { get; set; }
}

public sealed class AiUnifiedReportResult
{
    public string CalcType => "unified_cross_table_report";
    public string ReportType { get; set; } = "comprehensive";
    public string GroupBy { get; set; } = "none";
    public string Scope { get; set; } = string.Empty;
    public Dictionary<string, string> AppliedFilters { get; set; } = new();
    public UnifiedReportSummaryTotals Totals { get; set; } = new();
    public List<UnifiedGroupedSummaryRow> GroupedSummaries { get; set; } = new();
    public List<UnifiedJoinedJobRow> JobRows { get; set; } = new();
    public List<UnifiedJoinedExpenseRow> ExpenseRows { get; set; } = new();
    public List<UnifiedJoinedMaintenanceRow> MaintenanceRows { get; set; } = new();
    public List<UnifiedJoinedPayrollRow> PayrollRows { get; set; } = new();
    public List<UnifiedAssetGapRow> GapRows { get; set; } = new();
    public string? GapSummaryNote { get; set; }
    public string? AutoCorrectedNote { get; set; }
    public bool NeedsClarification { get; set; }
    public string? ClarificationPrompt { get; set; }
    public List<AiClarificationOptionDto> ClarificationOptions { get; set; } = new();
}
