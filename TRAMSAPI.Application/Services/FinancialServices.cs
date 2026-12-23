using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Financials;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public class AccountNumberService : BaseService, IAccountNumberService
{
    private static readonly Regex AccountDigitsRegex = new(@"^\d{6,20}$", RegexOptions.Compiled);
    private readonly IFinancialRepository _repo;
    private readonly IAccountNumberProtector _protector;

    public AccountNumberService(
        IFinancialRepository repo,
        IAccountNumberProtector protector,
        ILogger<AccountNumberService> logger) : base(logger)
    {
        _repo = repo;
        _protector = protector;
    }

    public Task<ServiceResult<PagedResultDto<AccountNumberDto>>> GetAllAsync(long tenantId, long? userId, PaginationFilterDto filter, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var (items, total) = await _repo.GetPagedAccountsAsync(tenantId, userId, filter, ct);
            return ServiceResult<PagedResultDto<AccountNumberDto>>.Ok(
                PagedResultDto<AccountNumberDto>.Create(items.Select(MapAccount).ToList(), total, filter.NormalizedPageNumber, filter.NormalizedPageSize));
        }, "retrieving bank accounts", ct);

    public Task<ServiceResult<AccountNumberDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetAccountByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<AccountNumberDto>.NotFound($"Bank account {id} not found.");

            var userName = await _repo.GetUserNameByIdAsync(tenantId, entity.UserId, ct);
            return ServiceResult<AccountNumberDto>.Ok(MapAccount(entity, userName));
        }, $"retrieving bank account {id}", ct);

    public Task<ServiceResult<AccountNumberDto>> CreateAsync(long tenantId, long actorUserId, CreateAccountNumberRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            if (!await _repo.UserExistsAsync(tenantId, request.UserId, ct))
                return ServiceResult<AccountNumberDto>.NotFound($"User {request.UserId} not found.");

            var digits = request.AccountNo.Trim();
            if (!AccountDigitsRegex.IsMatch(digits))
                return ServiceResult<AccountNumberDto>.BadRequest("Enter a valid account number (6-20 digits).");

            var last4 = int.Parse(digits[^4..]);

            var entity = new AccountNumber
            {
                TenantId = tenantId,
                UserId = request.UserId,
                AccountNo = _protector.Encrypt(digits),
                Nonencrypted = last4,
                BankName = request.BankName.Trim(),
                IFSC = request.IFSC.Trim().ToUpperInvariant(),
                BranchName = request.BranchName.Trim(),
                MobileNumber = request.MobileNumber.Trim(),
                CreatedAt = DateTime.UtcNow,
                CreatedBy = actorUserId
            };

            var created = await _repo.AddAccountAsync(entity, ct);
            var userName = await _repo.GetUserNameByIdAsync(tenantId, created.UserId, ct);
            return ServiceResult<AccountNumberDto>.Created(MapAccount(created, userName), "Bank account added successfully.");
        }, "creating bank account", ct);

    public Task<ServiceResult<AccountNumberDto>> UpdateAsync(long tenantId, long id, UpdateAccountNumberRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetAccountByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<AccountNumberDto>.NotFound($"Bank account {id} not found.");

            if (!string.IsNullOrWhiteSpace(request.AccountNo))
            {
                var digits = request.AccountNo.Trim();
                if (!AccountDigitsRegex.IsMatch(digits))
                    return ServiceResult<AccountNumberDto>.BadRequest("Enter a valid account number (6-20 digits).");

                entity.AccountNo = _protector.Encrypt(digits);
                entity.Nonencrypted = int.Parse(digits[^4..]);
            }

            entity.BankName = request.BankName.Trim();
            entity.IFSC = request.IFSC.Trim().ToUpperInvariant();
            entity.BranchName = request.BranchName.Trim();
            entity.MobileNumber = request.MobileNumber.Trim();

            await _repo.UpdateAccountAsync(entity, ct);
            var userName = await _repo.GetUserNameByIdAsync(tenantId, entity.UserId, ct);
            return ServiceResult<AccountNumberDto>.Ok(MapAccount(entity, userName), "Bank account updated successfully.");
        }, $"updating bank account {id}", ct);

    public Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetAccountByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<bool>.NotFound($"Bank account {id} not found.");

            entity.IsDelete = true;
            await _repo.UpdateAccountAsync(entity, ct);
            return ServiceResult<bool>.Ok(true, "Bank account deleted successfully.");
        }, $"deleting bank account {id}", ct);

    private AccountNumberDto MapAccount(AccountNumber a) => MapAccount(a, null);

    private AccountNumberDto MapAccount(AccountNumber a, string? userName) => new()
    {
        AccountId = a.AccountId,
        TenantId = a.TenantId,
        UserId = a.UserId,
        UserName = a.User?.Name ?? userName,
        AccountNo = _protector.Mask(a),
        Nonencrypted = a.Nonencrypted,
        BankName = a.BankName,
        IFSC = a.IFSC,
        BranchName = a.BranchName,
        MobileNumber = a.MobileNumber,
        CreatedAt = a.CreatedAt
    };
}

public class AmountTallyService : BaseService, IAmountTallyService
{
    private readonly IFinancialRepository _repo;

    public AmountTallyService(IFinancialRepository repo, ILogger<AmountTallyService> logger) : base(logger)
    {
        _repo = repo;
    }

    public Task<ServiceResult<PagedResultDto<AmountTallyDto>>> GetAllAsync(long tenantId, AmountTallyFilterDto filter, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            if (filter.FromDate.HasValue && filter.ToDate.HasValue && filter.FromDate > filter.ToDate)
                return ServiceResult<PagedResultDto<AmountTallyDto>>.BadRequest("FromDate cannot be later than ToDate.");

            var (items, total) = await _repo.GetPagedTalliesAsync(tenantId, filter, ct);
            return ServiceResult<PagedResultDto<AmountTallyDto>>.Ok(
                PagedResultDto<AmountTallyDto>.Create(items.Select(MapTally).ToList(), total, filter.NormalizedPageNumber, filter.NormalizedPageSize));
        }, "retrieving amount tallies", ct);

    public Task<ServiceResult<AmountTallyDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetTallyByIdAsync(tenantId, id, ct);
            return entity == null
                ? ServiceResult<AmountTallyDto>.NotFound($"Amount tally {id} not found.")
                : ServiceResult<AmountTallyDto>.Ok(MapTally(entity));
        }, $"retrieving amount tally {id}", ct);

    public Task<ServiceResult<IReadOnlyList<UnsettledCrewAssignmentDto>>> GetUnsettledCrewAsync(
        long tenantId,
        long? userId = null,
        CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var items = await _repo.GetUnsettledCrewAssignmentsAsync(tenantId, userId, ct);
            return ServiceResult<IReadOnlyList<UnsettledCrewAssignmentDto>>.Ok(items);
        }, "retrieving unsettled crew assignments", ct);

    public Task<ServiceResult<AmountTallyDto>> CreateAsync(long tenantId, long actorUserId, CreateAmountTallyRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            if (!await _repo.UserExistsAsync(tenantId, request.UserId, ct))
                return ServiceResult<AmountTallyDto>.NotFound($"User {request.UserId} not found.");

            if (request.JobCrewId.HasValue)
            {
                var crew = await _repo.GetCrewAssignmentByIdAsync(tenantId, request.JobCrewId.Value, ct);
                if (crew == null || crew.JobVehicleLog == null || crew.JobVehicleLog.IsDelete || crew.JobVehicleLog.Job == null || crew.JobVehicleLog.Job.IsDelete)
                    return ServiceResult<AmountTallyDto>.NotFound($"Crew assignment {request.JobCrewId.Value} not found.");
                if (crew.JobVehicleLog.Job.JobStatus == JobStatusType.Cancelled)
                    return ServiceResult<AmountTallyDto>.Conflict("Cannot settle crew wage assignment for a cancelled job.");
                if (crew.UserId != request.UserId)
                    return ServiceResult<AmountTallyDto>.BadRequest("Selected crew assignment belongs to a different staff user.");
                if (crew.IsSettled)
                    return ServiceResult<AmountTallyDto>.Conflict("Selected crew wage assignment has already been settled.");
            }

            var entity = new AmountTally
            {
                TenantId = tenantId,
                UserId = request.UserId,
                JobCrewId = request.JobCrewId,
                Amount = request.Amount,
                TransactionType = request.TransactionType,
                Incentive = request.Incentive,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = actorUserId
            };

            var created = await _repo.AddTallyAsync(entity, ct);

            if (request.JobCrewId.HasValue)
                await _repo.SetCrewSettledStatusAsync(tenantId, request.JobCrewId.Value, isSettled: true, ct);

            return ServiceResult<AmountTallyDto>.Created(MapTally(created), "Amount tally entry recorded successfully.");
        }, "creating amount tally", ct);

    public Task<ServiceResult<AmountTallyDto>> UpdateAsync(long tenantId, long id, UpdateAmountTallyRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetTallyByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<AmountTallyDto>.NotFound($"Amount tally {id} not found.");

            entity.Amount = request.Amount;
            entity.TransactionType = request.TransactionType;
            entity.Incentive = request.Incentive;

            await _repo.UpdateTallyAsync(entity, ct);
            return ServiceResult<AmountTallyDto>.Ok(MapTally(entity), "Amount tally updated successfully.");
        }, $"updating amount tally {id}", ct);

    public Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetTallyByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<bool>.NotFound($"Amount tally {id} not found.");

            var linkedCrewId = entity.JobCrewId;
            entity.IsDelete = true;
            await _repo.UpdateTallyAsync(entity, ct);

            if (linkedCrewId.HasValue && !await _repo.HasOtherActiveTallyForCrewAsync(tenantId, linkedCrewId.Value, id, ct))
            {
                await _repo.SetCrewSettledStatusAsync(tenantId, linkedCrewId.Value, isSettled: false, ct);
            }

            return ServiceResult<bool>.Ok(true, "Amount tally deleted successfully.");
        }, $"deleting amount tally {id}", ct);

    private static AmountTallyDto MapTally(AmountTally t) => new()
    {
        AmountTallyId = t.AmountTallyId,
        TenantId = t.TenantId,
        UserId = t.UserId,
        UserName = t.User?.Name,
        JobCrewId = t.JobCrewId,
        JobKey = t.JobCrewAssignment?.JobVehicleLog?.Job?.JobKey,
        WorkDate = t.JobCrewAssignment?.JobVehicleLog?.WorkDate,
        VehicleNumber = t.JobCrewAssignment?.JobVehicleLog?.Vehicle?.VehicleNumber,
        RoleId = t.JobCrewAssignment?.RoleId,
        CrewRoleLabel = t.JobCrewAssignment?.Role?.RoleName,
        Amount = t.Amount,
        TransactionType = t.TransactionType,
        Incentive = t.Incentive,
        CreatedAt = t.CreatedAt
    };
}

public class SalaryConfigService : BaseService, ISalaryConfigService
{
    private readonly IFinancialRepository _repo;

    public SalaryConfigService(IFinancialRepository repo, ILogger<SalaryConfigService> logger) : base(logger)
    {
        _repo = repo;
    }

    public Task<ServiceResult<PagedResultDto<SalaryConfigDto>>> GetAllAsync(long tenantId, SalaryConfigFilterDto filter, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var (items, total) = await _repo.GetPagedSalaryConfigsAsync(tenantId, filter, ct);
            return ServiceResult<PagedResultDto<SalaryConfigDto>>.Ok(
                PagedResultDto<SalaryConfigDto>.Create(items.Select(MapSalary).ToList(), total, filter.NormalizedPageNumber, filter.NormalizedPageSize));
        }, "retrieving salary configurations", ct);

    public Task<ServiceResult<SalaryConfigDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetSalaryConfigByIdAsync(tenantId, id, ct);
            return entity == null
                ? ServiceResult<SalaryConfigDto>.NotFound($"Salary config {id} not found.")
                : ServiceResult<SalaryConfigDto>.Ok(MapSalary(entity));
        }, $"retrieving salary config {id}", ct);

    public Task<ServiceResult<ResolveSalaryRuleDto>> ResolveRuleAsync(
        long tenantId,
        long userId,
        long? vehicleId,
        long? implementAssetId,
        long roleId,
        DateOnly? workDate = null,
        CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var effectiveDate = workDate ?? DateOnly.FromDateTime(DateTime.UtcNow);
            var (configs, vehicleTypeId) = await _repo.GetSalaryRuleResolutionDataAsync(tenantId, userId, vehicleId, ct);
            var result = SalaryRuleResolver.Resolve(
                configs,
                userId,
                roleId,
                vehicleId,
                vehicleTypeId,
                implementAssetId,
                effectiveDate);

            return ServiceResult<ResolveSalaryRuleDto>.Ok(result);
        }, "resolving salary rule", ct);

    public Task<ServiceResult<MonthlyPayrollSummaryDto>> GetMonthlyProrationAsync(
        long tenantId,
        long userId,
        int year,
        int month,
        CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            if (year < 2000 || year > 2100 || month < 1 || month > 12)
                return ServiceResult<MonthlyPayrollSummaryDto>.BadRequest("Specify a valid Year and Month (1-12).");

            var data = await _repo.GetMonthlyPayrollContextAsync(tenantId, userId, year, month, ct);
            if (data == null)
                return ServiceResult<MonthlyPayrollSummaryDto>.NotFound($"User {userId} not found.");

            var daysInMonth = DateTime.DaysInMonth(year, month);
            var monthStart = new DateOnly(year, month, 1);
            var monthEnd = new DateOnly(year, month, daysInMonth);

            // Resolve active Monthly_Fixed configuration intersecting this month
            var monthlyConfig = data.Configs
                .Where(c => c.IsActive
                            && !c.IsTemporaryOverride
                            && c.SalaryBasis == SalaryBasisType.Monthly_Fixed
                            && c.EffectiveFrom <= monthEnd
                            && (!c.EffectiveTo.HasValue || c.EffectiveTo.Value >= monthStart))
                .OrderByDescending(c => c.UserId.HasValue ? 1 : 0)
                .ThenByDescending(c => c.EffectiveFrom)
                .ThenByDescending(c => c.SalaryConfigId)
                .FirstOrDefault();

            var monthlyBase = monthlyConfig?.SalaryAmount ?? 0m;

            // Count distinct work days in this month paid under Daily_Wage so Monthly_Fixed prevents double-payment
            var dailyWageDaysCount = data.CrewAssignments
                .Where(c => c.SalaryConfig?.SalaryBasis == SalaryBasisType.Daily_Wage && c.JobVehicleLog != null)
                .Select(c => c.JobVehicleLog!.WorkDate)
                .Distinct()
                .Count();

            var effectiveMonthlyDays = Math.Max(0, daysInMonth - dailyWageDaysCount);
            var proratedMonthlyPay = monthlyBase > 0
                ? Math.Round(monthlyBase * effectiveMonthlyDays / daysInMonth, 2, MidpointRounding.AwayFromZero)
                : 0m;

            var dailyWageEarned = data.CrewAssignments
                .Where(c => c.SalaryConfig?.SalaryBasis == SalaryBasisType.Daily_Wage)
                .Sum(c => c.EarnedAmount);

            var otherJobWagesEarned = data.CrewAssignments
                .Where(c => c.SalaryConfig?.SalaryBasis != SalaryBasisType.Daily_Wage && c.SalaryConfig?.SalaryBasis != SalaryBasisType.Monthly_Fixed)
                .Sum(c => c.EarnedAmount);

            var bataTotal = data.CrewAssignments.Sum(c => c.BataAllowance ?? 0m);
            var gross = proratedMonthlyPay + dailyWageEarned + otherJobWagesEarned + bataTotal;
            var balance = Math.Max(0m, gross - data.PaidSoFar);

            return ServiceResult<MonthlyPayrollSummaryDto>.Ok(new MonthlyPayrollSummaryDto
            {
                UserId = userId,
                UserName = data.UserName,
                Year = year,
                Month = month,
                DaysInMonth = daysInMonth,
                MonthlyFixedBase = monthlyBase,
                DailyWageOverrideDays = dailyWageDaysCount,
                ProratedMonthlyPay = proratedMonthlyPay,
                DailyWageEarned = dailyWageEarned,
                OtherJobWagesEarned = otherJobWagesEarned,
                BataTotal = bataTotal,
                GrossCalculatedPay = gross,
                PaidSoFar = data.PaidSoFar,
                NetBalanceDue = balance
            });
        }, "calculating monthly payroll proration", ct);

    public Task<ServiceResult<SalaryConfigDto>> CreateAsync(long tenantId, long actorUserId, CreateSalaryConfigRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            if (await ValidateSalaryScopeAsync(tenantId, request.UserId, request.RoleId, request.VehicleTypeId, request.VehicleId, request.ImplementAssetId, request.EffectiveFrom, request.EffectiveTo, request.IsTemporaryOverride, ct) is { } error)
                return error;

            var entity = new SalaryConfig
            {
                TenantId = tenantId,
                UserId = request.UserId,
                RoleId = request.RoleId,
                VehicleTypeId = request.VehicleTypeId,
                VehicleId = request.VehicleId,
                ImplementAssetId = request.ImplementAssetId,
                SalaryBasis = request.SalaryBasis,
                SalaryAmount = request.SalaryAmount,
                DefaultBata = request.DefaultBata ?? 0m,
                EffectiveFrom = request.EffectiveFrom,
                EffectiveTo = request.EffectiveTo,
                IsTemporaryOverride = request.IsTemporaryOverride,
                Notes = NormalizeOptional(request.Notes),
                IsActive = request.IsActive,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = actorUserId
            };

            var created = await _repo.AddSalaryConfigAsync(entity, ct);
            return ServiceResult<SalaryConfigDto>.Created(MapSalary(created), "Salary configuration created successfully.");
        }, "creating salary config", ct);

    public Task<ServiceResult<SalaryConfigDto>> UpdateAsync(long tenantId, long id, UpdateSalaryConfigRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetSalaryConfigByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<SalaryConfigDto>.NotFound($"Salary config {id} not found.");

            if (await ValidateSalaryScopeAsync(tenantId, request.UserId, request.RoleId, request.VehicleTypeId, request.VehicleId, request.ImplementAssetId, request.EffectiveFrom, request.EffectiveTo, request.IsTemporaryOverride, ct) is { } error)
                return error;

            entity.UserId = request.UserId;
            entity.RoleId = request.RoleId;
            entity.VehicleTypeId = request.VehicleTypeId;
            entity.VehicleId = request.VehicleId;
            entity.ImplementAssetId = request.ImplementAssetId;
            entity.SalaryBasis = request.SalaryBasis;
            entity.SalaryAmount = request.SalaryAmount;
            entity.DefaultBata = request.DefaultBata ?? 0m;
            entity.EffectiveFrom = request.EffectiveFrom;
            entity.EffectiveTo = request.EffectiveTo;
            entity.IsTemporaryOverride = request.IsTemporaryOverride;
            entity.Notes = NormalizeOptional(request.Notes);
            entity.IsActive = request.IsActive;

            await _repo.UpdateSalaryConfigAsync(entity, ct);
            var reloaded = await _repo.GetSalaryConfigByIdAsync(tenantId, id, ct) ?? entity;
            return ServiceResult<SalaryConfigDto>.Ok(MapSalary(reloaded), "Salary configuration updated successfully.");
        }, $"updating salary config {id}", ct);

    public Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetSalaryConfigByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<bool>.NotFound($"Salary config {id} not found.");

            entity.IsDelete = true;
            entity.IsActive = false;
            await _repo.UpdateSalaryConfigAsync(entity, ct);
            return ServiceResult<bool>.Ok(true, "Salary config deleted successfully.");
        }, $"deleting salary config {id}", ct);

    private async Task<ServiceResult<SalaryConfigDto>?> ValidateSalaryScopeAsync(
        long tenantId,
        long? userId,
        long roleId,
        long? vehicleTypeId,
        long? vehicleId,
        long? implementAssetId,
        DateOnly effectiveFrom,
        DateOnly? effectiveTo,
        bool isTemporaryOverride,
        CancellationToken ct)
    {
        if (effectiveTo.HasValue && effectiveTo.Value < effectiveFrom)
            return ServiceResult<SalaryConfigDto>.BadRequest("EffectiveTo cannot be earlier than EffectiveFrom.");

        if (isTemporaryOverride && (!userId.HasValue || !effectiveTo.HasValue))
            return ServiceResult<SalaryConfigDto>.BadRequest("Temporary overrides require both a Staff User and an EffectiveTo end date.");

        if (userId.HasValue && !await _repo.UserExistsAsync(tenantId, userId.Value, ct))
            return ServiceResult<SalaryConfigDto>.NotFound($"User {userId.Value} not found.");

        if (!await _repo.RoleExistsForCrewAsync(tenantId, roleId, ct))
            return ServiceResult<SalaryConfigDto>.NotFound($"Crew role {roleId} not found or inactive.");

        if (vehicleTypeId.HasValue && !await _repo.VehicleTypeExistsAsync(tenantId, vehicleTypeId.Value, ct))
            return ServiceResult<SalaryConfigDto>.NotFound($"Vehicle type {vehicleTypeId.Value} not found.");

        if (vehicleId.HasValue && !await _repo.VehicleExistsAsync(tenantId, vehicleId.Value, ct))
            return ServiceResult<SalaryConfigDto>.NotFound($"Vehicle {vehicleId.Value} not found.");

        if (implementAssetId.HasValue && !await _repo.ImplementAssetExistsAsync(tenantId, implementAssetId.Value, ct))
            return ServiceResult<SalaryConfigDto>.NotFound($"Implement asset {implementAssetId.Value} not found.");

        return null;
    }

    private static SalaryConfigDto MapSalary(SalaryConfig s) => new()
    {
        SalaryConfigId = s.SalaryConfigId,
        TenantId = s.TenantId,
        UserId = s.UserId,
        UserName = s.User?.Name,
        RoleId = s.RoleId,
        RoleName = s.Role?.RoleName,
        VehicleTypeId = s.VehicleTypeId,
        VehicleTypeName = s.VehicleType?.TypeName,
        VehicleId = s.VehicleId,
        VehicleNumber = s.Vehicle?.VehicleNumber,
        ImplementAssetId = s.ImplementAssetId,
        ImplementCode = s.ImplementAsset?.ImplementCode,
        SalaryBasis = s.SalaryBasis,
        SalaryAmount = s.SalaryAmount,
        DefaultBata = s.DefaultBata,
        EffectiveFrom = s.EffectiveFrom,
        EffectiveTo = s.EffectiveTo,
        IsTemporaryOverride = s.IsTemporaryOverride,
        Notes = s.Notes,
        IsActive = s.IsActive,
        CreatedAt = s.CreatedAt
    };
}

public class ReportService : BaseService, IReportService
{
    private readonly IFinancialRepository _repo;

    public ReportService(IFinancialRepository repo, ILogger<ReportService> logger) : base(logger)
    {
        _repo = repo;
    }

    public Task<ServiceResult<DashboardSummaryDto>> GetDashboardSummaryAsync(long tenantId, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var summary = await _repo.GetDashboardSummaryAsync(tenantId, ct);
            return ServiceResult<DashboardSummaryDto>.Ok(summary);
        }, "generating dashboard summary", ct);

    public Task<ServiceResult<PagedResultDto<FinancialReportRowDto>>> GetFinancialReportAsync(long tenantId, ReportFilterDto filter, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            if (filter.FromDate.HasValue && filter.ToDate.HasValue && filter.FromDate > filter.ToDate)
                return ServiceResult<PagedResultDto<FinancialReportRowDto>>.BadRequest("FromDate cannot be later than ToDate.");

            var report = await _repo.GetFinancialReportAsync(tenantId, filter, ct);
            return ServiceResult<PagedResultDto<FinancialReportRowDto>>.Ok(report);
        }, "generating financial report", ct);

    public Task<ServiceResult<PagedResultDto<VehicleUtilizationReportRowDto>>> GetVehicleUtilizationReportAsync(long tenantId, ReportFilterDto filter, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var report = await _repo.GetVehicleUtilizationReportAsync(tenantId, filter, ct);
            return ServiceResult<PagedResultDto<VehicleUtilizationReportRowDto>>.Ok(report);
        }, "generating vehicle utilization report", ct);

    public Task<ServiceResult<PagedResultDto<DriverPayrollReportRowDto>>> GetDriverPayrollReportAsync(long tenantId, ReportFilterDto filter, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var report = await _repo.GetDriverPayrollReportAsync(tenantId, filter, ct);
            return ServiceResult<PagedResultDto<DriverPayrollReportRowDto>>.Ok(report);
        }, "generating driver payroll report", ct);
}
