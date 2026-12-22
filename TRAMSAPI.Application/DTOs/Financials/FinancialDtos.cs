using System.ComponentModel.DataAnnotations;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.DTOs.Financials;

public class AccountNumberDto
{
    public long AccountId { get; set; }
    public long TenantId { get; set; }
    public long UserId { get; set; }
    public string? UserName { get; set; }
    public string AccountNo { get; set; } = string.Empty;
    public int Nonencrypted { get; set; }
    public string BankName { get; set; } = string.Empty;
    public string IFSC { get; set; } = string.Empty;
    public string BranchName { get; set; } = string.Empty;
    public string MobileNumber { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}

public class IfscLookupDto
{
    public string Ifsc { get; set; } = string.Empty;
    public string Bank { get; set; } = string.Empty;
    public string Branch { get; set; } = string.Empty;
    public string? City { get; set; }
    public string? District { get; set; }
    public string? State { get; set; }
    public string? Address { get; set; }
}

public class CreateAccountNumberRequest
{
    public long TenantId { get; set; }

    [Range(1, long.MaxValue)]
    public long UserId { get; set; }

    [Required, RegularExpression(@"^\d{6,20}$", ErrorMessage = "Enter a valid account number (6-20 digits).")]
    public string AccountNo { get; set; } = string.Empty;

    public int? Nonencrypted { get; set; }

    [Required, MaxLength(100)]
    public string BankName { get; set; } = string.Empty;

    [Required, MaxLength(20)]
    public string IFSC { get; set; } = string.Empty;

    [Required, MaxLength(100)]
    public string BranchName { get; set; } = string.Empty;

    [Required, MaxLength(20)]
    public string MobileNumber { get; set; } = string.Empty;
}

public class UpdateAccountNumberRequest
{
    [RegularExpression(@"^\d{6,20}$", ErrorMessage = "Enter a valid account number (6-20 digits).")]
    public string? AccountNo { get; set; }

    public int? Nonencrypted { get; set; }

    [Required, MaxLength(100)]
    public string BankName { get; set; } = string.Empty;

    [Required, MaxLength(20)]
    public string IFSC { get; set; } = string.Empty;

    [Required, MaxLength(100)]
    public string BranchName { get; set; } = string.Empty;

    [Required, MaxLength(20)]
    public string MobileNumber { get; set; } = string.Empty;
}

// ── Amount Tallies & Crew Wage Settlement ─────────────────────────────────────

public class AmountTallyFilterDto : PaginationFilterDto
{
    public long? UserId { get; set; }
    public long? JobCrewId { get; set; }
    public TransactionType? TransactionType { get; set; }
    public DateTime? FromDate { get; set; }
    public DateTime? ToDate { get; set; }
}

public class AmountTallyDto
{
    public long AmountTallyId { get; set; }
    public long TenantId { get; set; }
    public long UserId { get; set; }
    public string? UserName { get; set; }
    public long? JobCrewId { get; set; }
    public string? JobKey { get; set; }
    public DateOnly? WorkDate { get; set; }
    public string? VehicleNumber { get; set; }
    public long? RoleId { get; set; }
    public string? CrewRoleLabel { get; set; }
    public decimal Amount { get; set; }
    public TransactionType TransactionType { get; set; }
    public string TransactionTypeLabel => TransactionType.ToString();
    public decimal? Incentive { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class UnsettledCrewAssignmentDto
{
    public long JobCrewId { get; set; }
    public long JobId { get; set; }
    public string JobKey { get; set; } = string.Empty;
    public long JobVehicleLogId { get; set; }
    public DateOnly WorkDate { get; set; }
    public string? VehicleNumber { get; set; }
    public long UserId { get; set; }
    public string? UserName { get; set; }
    public long RoleId { get; set; }
    public string? RoleName { get; set; }
    public long? SalaryConfigId { get; set; }
    public decimal EarnedAmount { get; set; }
    public decimal BataAllowance { get; set; }
    public decimal TotalPayable => EarnedAmount + BataAllowance;
}

public class CreateAmountTallyRequest
{
    public long TenantId { get; set; }

    [Range(1, long.MaxValue)]
    public long UserId { get; set; }

    [Range(1, long.MaxValue)]
    public long? JobCrewId { get; set; }

    [Range(typeof(decimal), "0.01", "999999999999.99")]
    public decimal Amount { get; set; }

    public TransactionType TransactionType { get; set; } = TransactionType.Salary;

    [Range(typeof(decimal), "0", "999999999999.99")]
    public decimal? Incentive { get; set; }
}

public class UpdateAmountTallyRequest
{
    [Range(typeof(decimal), "0.01", "999999999999.99")]
    public decimal Amount { get; set; }

    public TransactionType TransactionType { get; set; }

    [Range(typeof(decimal), "0", "999999999999.99")]
    public decimal? Incentive { get; set; }
}

// ── Salary Config v2 (Rule Engine + Temporary Overrides) ──────────────────────

public class SalaryConfigFilterDto : PaginationFilterDto
{
    public long? UserId { get; set; }
    public long? RoleId { get; set; }
    public long? VehicleTypeId { get; set; }
    public long? VehicleId { get; set; }
    public SalaryBasisType? SalaryBasis { get; set; }
    public bool? IsTemporaryOverride { get; set; }
    public bool? IsActive { get; set; }
}

public class SalaryConfigDto
{
    public long SalaryConfigId { get; set; }
    public long TenantId { get; set; }
    public long? UserId { get; set; }
    public string? UserName { get; set; }
    public long RoleId { get; set; }
    public string? RoleName { get; set; }
    public long? VehicleTypeId { get; set; }
    public string? VehicleTypeName { get; set; }
    public long? VehicleId { get; set; }
    public string? VehicleNumber { get; set; }
    public long? ImplementAssetId { get; set; }
    public string? ImplementCode { get; set; }
    public SalaryBasisType SalaryBasis { get; set; }
    public string SalaryBasisLabel => SalaryBasis.ToString();
    public decimal SalaryAmount { get; set; }
    public decimal? DefaultBata { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public bool IsTemporaryOverride { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class ResolveSalaryRuleDto
{
    public bool Matched { get; set; }
    public long? SalaryConfigId { get; set; }
    public string MatchTier { get; set; } = "None";
    public SalaryBasisType SalaryBasis { get; set; } = SalaryBasisType.Daily_Wage;
    public string SalaryBasisLabel => SalaryBasis.ToString();
    public decimal RateApplied { get; set; }
    public decimal DefaultBata { get; set; }
    public bool IsTemporaryOverride { get; set; }
    public DateOnly? EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public string? Notes { get; set; }
}

public class MonthlyPayrollSummaryDto
{
    public long UserId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public int Year { get; set; }
    public int Month { get; set; }
    public int DaysInMonth { get; set; }
    public decimal MonthlyFixedBase { get; set; }
    public int DailyWageOverrideDays { get; set; }
    public decimal ProratedMonthlyPay { get; set; }
    public decimal DailyWageEarned { get; set; }
    public decimal OtherJobWagesEarned { get; set; }
    public decimal BataTotal { get; set; }
    public decimal GrossCalculatedPay { get; set; }
    public decimal PaidSoFar { get; set; }
    public decimal NetBalanceDue { get; set; }
}

public class CreateSalaryConfigRequest : IValidatableObject
{
    public long TenantId { get; set; }

    [Range(1, long.MaxValue)]
    public long? UserId { get; set; }

    [Range(1, long.MaxValue)]
    public long RoleId { get; set; } = 4L;

    [Range(1, long.MaxValue)]
    public long? VehicleTypeId { get; set; }

    [Range(1, long.MaxValue)]
    public long? VehicleId { get; set; }

    [Range(1, long.MaxValue)]
    public long? ImplementAssetId { get; set; }

    public SalaryBasisType SalaryBasis { get; set; } = SalaryBasisType.Daily_Wage;

    [Range(typeof(decimal), "0.01", "999999999999.99")]
    public decimal SalaryAmount { get; set; }

    [Range(typeof(decimal), "0", "999999999999.99")]
    public decimal? DefaultBata { get; set; } = 0m;

    public DateOnly EffectiveFrom { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow);
    public DateOnly? EffectiveTo { get; set; }
    public bool IsTemporaryOverride { get; set; }

    [MaxLength(255)]
    public string? Notes { get; set; }

    public bool IsActive { get; set; } = true;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (EffectiveTo.HasValue && EffectiveTo.Value < EffectiveFrom)
            yield return new ValidationResult("EffectiveTo cannot be earlier than EffectiveFrom.", new[] { nameof(EffectiveTo) });

        if (IsTemporaryOverride)
        {
            if (!UserId.HasValue)
                yield return new ValidationResult("Temporary override must specify a UserId.", new[] { nameof(UserId) });
            if (!EffectiveTo.HasValue)
                yield return new ValidationResult("Temporary override must specify an EffectiveTo end date.", new[] { nameof(EffectiveTo) });
        }
    }
}

public class UpdateSalaryConfigRequest : IValidatableObject
{
    [Range(1, long.MaxValue)]
    public long? UserId { get; set; }

    [Range(1, long.MaxValue)]
    public long RoleId { get; set; } = 4L;

    [Range(1, long.MaxValue)]
    public long? VehicleTypeId { get; set; }

    [Range(1, long.MaxValue)]
    public long? VehicleId { get; set; }

    [Range(1, long.MaxValue)]
    public long? ImplementAssetId { get; set; }

    public SalaryBasisType SalaryBasis { get; set; } = SalaryBasisType.Daily_Wage;

    [Range(typeof(decimal), "0.01", "999999999999.99")]
    public decimal SalaryAmount { get; set; }

    [Range(typeof(decimal), "0", "999999999999.99")]
    public decimal? DefaultBata { get; set; } = 0m;

    public DateOnly EffectiveFrom { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow);
    public DateOnly? EffectiveTo { get; set; }
    public bool IsTemporaryOverride { get; set; }

    [MaxLength(255)]
    public string? Notes { get; set; }

    public bool IsActive { get; set; } = true;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (EffectiveTo.HasValue && EffectiveTo.Value < EffectiveFrom)
            yield return new ValidationResult("EffectiveTo cannot be earlier than EffectiveFrom.", new[] { nameof(EffectiveTo) });

        if (IsTemporaryOverride)
        {
            if (!UserId.HasValue)
                yield return new ValidationResult("Temporary override must specify a UserId.", new[] { nameof(UserId) });
            if (!EffectiveTo.HasValue)
                yield return new ValidationResult("Temporary override must specify an EffectiveTo end date.", new[] { nameof(EffectiveTo) });
        }
    }
}

// ── Reports ───────────────────────────────────────────────────────────────────

public class ReportFilterDto : PaginationFilterDto
{
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
}

public class DashboardSummaryDto
{
    public int TotalVehicles { get; set; }
    public int ActiveDrivers { get; set; }
    public int TotalJobs { get; set; }
    public decimal TotalJobRevenue { get; set; }
    public decimal TotalCollectedPayments { get; set; }
    public decimal PendingReceivables { get; set; }
    public decimal TotalExpenses { get; set; }
    public int MaintenanceRecordsCount { get; set; }
    public decimal NetOperatingBalance { get; set; }
}

public class FinancialReportRowDto
{
    public string JobKey { get; set; } = string.Empty;
    public DateTime JobDate { get; set; }
    public string? VehicleNumber { get; set; }
    public string? DriverName { get; set; }
    public decimal JobAmount { get; set; }
    public decimal WaitingCharges { get; set; }
    public decimal CollectedAmount { get; set; }
    public decimal Discount { get; set; }
    public decimal BalanceAmount { get; set; }
    public string SettlementStatus { get; set; } = "Pending";
}

public class VehicleUtilizationReportRowDto
{
    public long VehicleId { get; set; }
    public string VehicleNumber { get; set; } = string.Empty;
    public string? ModelName { get; set; }
    public int JobsCount { get; set; }
    public decimal TotalJobRevenue { get; set; }
    public decimal TotalExpenses { get; set; }
    public int MaintenanceCount { get; set; }
    public decimal NetProfit { get; set; }
}

public class DriverPayrollReportRowDto
{
    public long UserId { get; set; }
    public string DriverName { get; set; } = string.Empty;
    public string PhoneNo { get; set; } = string.Empty;
    public decimal? ConfiguredSalary { get; set; }
    public string? SalaryType { get; set; }
    public int CompletedJobs { get; set; }
    public decimal TotalEarnedWages { get; set; }
    public decimal TotalPaidSalaryAndBonuses { get; set; }
    public decimal TotalIncentives { get; set; }
    public decimal TotalDeductions { get; set; }
}
