using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Financials;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Interfaces;

public interface IFinancialRepository
{
    // AccountNumber
    Task<(IReadOnlyList<AccountNumber> Items, int TotalCount)> GetPagedAccountsAsync(long tenantId, long? userId, PaginationFilterDto filter, CancellationToken ct = default);
    Task<AccountNumber?> GetAccountByIdAsync(long tenantId, long id, CancellationToken ct = default);
    Task<AccountNumber> AddAccountAsync(AccountNumber entity, CancellationToken ct = default);
    Task UpdateAccountAsync(AccountNumber entity, CancellationToken ct = default);
    Task<string?> GetUserNameByIdAsync(long tenantId, long userId, CancellationToken ct = default);

    // AmountTally & Crew Settlement
    Task<(IReadOnlyList<AmountTally> Items, int TotalCount)> GetPagedTalliesAsync(long tenantId, AmountTallyFilterDto filter, CancellationToken ct = default);
    Task<AmountTally?> GetTallyByIdAsync(long tenantId, long id, CancellationToken ct = default);
    Task<IReadOnlyList<UnsettledCrewAssignmentDto>> GetUnsettledCrewAssignmentsAsync(long tenantId, long? userId, CancellationToken ct = default);
    Task<TallyCreationContext> GetTallyCreationContextAsync(long tenantId, long userId, long? jobCrewId, CancellationToken ct = default);
    Task<JobCrewAssignment?> GetCrewAssignmentByIdAsync(long tenantId, long jobCrewId, CancellationToken ct = default);
    Task SetCrewSettledStatusAsync(long tenantId, long jobCrewId, bool isSettled, CancellationToken ct = default);
    Task<bool> HasOtherActiveTallyForCrewAsync(long tenantId, long jobCrewId, long excludeAmountTallyId, CancellationToken ct = default);
    Task<AmountTally> AddTallyAsync(AmountTally entity, CancellationToken ct = default);
    Task<AmountTally> AddTallyWithoutReloadAsync(AmountTally entity, bool settleCrew, CancellationToken ct = default);
    Task UpdateTallyAsync(AmountTally entity, CancellationToken ct = default);

    // SalaryConfig & Rule Resolution
    Task<(IReadOnlyList<SalaryConfig> Items, int TotalCount)> GetPagedSalaryConfigsAsync(long tenantId, SalaryConfigFilterDto filter, CancellationToken ct = default);
    Task<SalaryConfig?> GetSalaryConfigByIdAsync(long tenantId, long id, CancellationToken ct = default);
    Task<(IReadOnlyList<SalaryConfig> Configs, long? VehicleTypeId)> GetSalaryRuleResolutionDataAsync(long tenantId, long userId, long? vehicleId, CancellationToken ct = default);
    Task<MonthlyPayrollContextData?> GetMonthlyPayrollContextAsync(long tenantId, long userId, int year, int month, CancellationToken ct = default);
    Task<SalaryReferenceValidationResult> ValidateSalaryReferencesAsync(long tenantId, long? userId, long roleId, long? vehicleTypeId, long? vehicleId, long? implementAssetId, CancellationToken ct = default);
    Task<SalaryConfig> AddSalaryConfigAsync(SalaryConfig entity, CancellationToken ct = default);
    Task<SalaryConfig> AddSalaryConfigWithoutReloadAsync(SalaryConfig entity, CancellationToken ct = default);
    Task UpdateSalaryConfigAsync(SalaryConfig entity, CancellationToken ct = default);

    Task<bool> UserExistsAsync(long tenantId, long userId, CancellationToken ct = default);
    Task<bool> RoleExistsForCrewAsync(long tenantId, long roleId, CancellationToken ct = default);
    Task<bool> VehicleTypeExistsAsync(long tenantId, long vehicleTypeId, CancellationToken ct = default);
    Task<bool> VehicleExistsAsync(long tenantId, long vehicleId, CancellationToken ct = default);
    Task<bool> ImplementAssetExistsAsync(long tenantId, long implementAssetId, CancellationToken ct = default);

    // Reports
    Task<DashboardSummaryDto> GetDashboardSummaryAsync(long tenantId, CancellationToken ct = default);
    Task<PagedResultDto<FinancialReportRowDto>> GetFinancialReportAsync(long tenantId, ReportFilterDto filter, CancellationToken ct = default);
    Task<PagedResultDto<VehicleUtilizationReportRowDto>> GetVehicleUtilizationReportAsync(long tenantId, ReportFilterDto filter, CancellationToken ct = default);
    Task<PagedResultDto<DriverPayrollReportRowDto>> GetDriverPayrollReportAsync(long tenantId, ReportFilterDto filter, CancellationToken ct = default);
}

public sealed class MonthlyPayrollContextData
{
    public required string UserName { get; init; }
    public IReadOnlyList<SalaryConfig> Configs { get; init; } = Array.Empty<SalaryConfig>();
    public IReadOnlyList<JobCrewAssignment> CrewAssignments { get; init; } = Array.Empty<JobCrewAssignment>();
    public decimal PaidSoFar { get; init; }
}

public sealed record TallyCreationContext(
    string? UserName,
    JobCrewAssignment? CrewAssignment,
    JobStatusType? JobStatus,
    string? JobKey,
    DateOnly? WorkDate,
    string? VehicleNumber,
    string? RoleName);

public sealed record SalaryReferenceValidationResult(
    bool UserExists,
    string? UserName,
    bool RoleExists,
    string? RoleName,
    bool VehicleTypeExists,
    string? VehicleTypeName,
    bool VehicleExists,
    string? VehicleNumber,
    bool ImplementExists,
    string? ImplementCode);

public interface IIfscLookupService
{
    Task<ServiceResult<IfscLookupDto>> LookupAsync(string ifsc, CancellationToken ct = default);
}

public interface IAccountNumberProtector
{
    string Encrypt(string plainAccountNo);
    string Mask(AccountNumber account);
}

public interface IAccountNumberService
{
    Task<ServiceResult<PagedResultDto<AccountNumberDto>>> GetAllAsync(long tenantId, long? userId, PaginationFilterDto filter, CancellationToken ct = default);
    Task<ServiceResult<AccountNumberDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default);
    Task<ServiceResult<AccountNumberDto>> CreateAsync(long tenantId, long actorUserId, CreateAccountNumberRequest request, CancellationToken ct = default);
    Task<ServiceResult<AccountNumberDto>> UpdateAsync(long tenantId, long id, UpdateAccountNumberRequest request, CancellationToken ct = default);
    Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, CancellationToken ct = default);
}

public interface IAmountTallyService
{
    Task<ServiceResult<PagedResultDto<AmountTallyDto>>> GetAllAsync(long tenantId, AmountTallyFilterDto filter, CancellationToken ct = default);
    Task<ServiceResult<AmountTallyDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default);
    Task<ServiceResult<IReadOnlyList<UnsettledCrewAssignmentDto>>> GetUnsettledCrewAsync(long tenantId, long? userId = null, CancellationToken ct = default);
    Task<ServiceResult<AmountTallyDto>> CreateAsync(long tenantId, long actorUserId, CreateAmountTallyRequest request, CancellationToken ct = default);
    Task<ServiceResult<AmountTallyDto>> UpdateAsync(long tenantId, long id, UpdateAmountTallyRequest request, CancellationToken ct = default);
    Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, CancellationToken ct = default);
}

public interface ISalaryConfigService
{
    Task<ServiceResult<PagedResultDto<SalaryConfigDto>>> GetAllAsync(long tenantId, SalaryConfigFilterDto filter, CancellationToken ct = default);
    Task<ServiceResult<SalaryConfigDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default);
    Task<ServiceResult<ResolveSalaryRuleDto>> ResolveRuleAsync(long tenantId, long userId, long? vehicleId, long? implementAssetId, long roleId, DateOnly? workDate = null, CancellationToken ct = default);
    Task<ServiceResult<MonthlyPayrollSummaryDto>> GetMonthlyProrationAsync(long tenantId, long userId, int year, int month, CancellationToken ct = default);
    Task<ServiceResult<SalaryConfigDto>> CreateAsync(long tenantId, long actorUserId, CreateSalaryConfigRequest request, CancellationToken ct = default);
    Task<ServiceResult<SalaryConfigDto>> UpdateAsync(long tenantId, long id, UpdateSalaryConfigRequest request, CancellationToken ct = default);
    Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, CancellationToken ct = default);
}

public interface IReportService
{
    Task<ServiceResult<DashboardSummaryDto>> GetDashboardSummaryAsync(long tenantId, CancellationToken ct = default);
    Task<ServiceResult<PagedResultDto<FinancialReportRowDto>>> GetFinancialReportAsync(long tenantId, ReportFilterDto filter, CancellationToken ct = default);
    Task<ServiceResult<PagedResultDto<VehicleUtilizationReportRowDto>>> GetVehicleUtilizationReportAsync(long tenantId, ReportFilterDto filter, CancellationToken ct = default);
    Task<ServiceResult<PagedResultDto<DriverPayrollReportRowDto>>> GetDriverPayrollReportAsync(long tenantId, ReportFilterDto filter, CancellationToken ct = default);
}
