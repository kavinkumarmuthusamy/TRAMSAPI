using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Interfaces;

public sealed record RateCardReferenceValidationResult(
    bool VehicleTypeExists,
    bool VehicleExists,
    bool ImplementMasterExists,
    bool ImplementAssetExists,
    bool CustomerExists);

public interface IOperationsRepository
{
    // RateCards
    Task<(IReadOnlyList<RateCard> Items, int TotalCount)> GetPagedRateCardsAsync(long tenantId, RateCardFilterDto filter, CancellationToken ct = default);
    Task<RateCard?> GetRateCardByIdAsync(long tenantId, long id, bool asNoTracking = false, CancellationToken ct = default);
    Task<RateCard> AddRateCardAsync(RateCard entity, CancellationToken ct = default);
    Task UpdateRateCardAsync(RateCard entity, IReadOnlyList<RateCardItem>? replaceItems = null, CancellationToken ct = default);

    // Jobs & Multi-Log Children
    Task<(IReadOnlyList<JobDto> Items, int TotalCount)> GetPagedJobDtosAsync(long tenantId, JobFilterDto filter, CancellationToken ct = default);
    Task<Job?> GetJobByIdAsync(long tenantId, long id, bool asNoTracking = false, CancellationToken ct = default);
    Task<JobDto?> GetJobDtoByIdAsync(long tenantId, long id, CancellationToken ct = default);
    Task<Job?> GetJobByKeyAsync(long tenantId, string jobKey, CancellationToken ct = default);
    Task<bool> JobExistsAsync(long tenantId, long jobId, CancellationToken ct = default);
    Task<bool> JobVehicleLogBelongsToJobAsync(long tenantId, long jobId, long jobVehicleLogId, CancellationToken ct = default);
    Task<HashSet<long>> GetActiveAdditionalLogIdsAsync(long tenantId, long jobId, CancellationToken ct = default);
    Task<(decimal Collected, decimal Discount, int ActiveCount)> GetActiveJobPaymentTotalsAsync(long tenantId, long jobId, long? excludePaymentId = null, CancellationToken ct = default);
    Task<bool> HasActiveAmountTallyForJobAsync(long tenantId, long jobId, CancellationToken ct = default);
    Task<RateCard?> GetJobVehicleLogRateCardAsync(long tenantId, long jobId, long jobVehicleLogId, CancellationToken ct = default);
    Task<(bool VehicleConflict, bool ImplementConflict)> GetInProgressAssetConflictAsync(long tenantId, long vehicleId, long? implementAssetId, DateTime? startTimeUtc, DateTime? endTimeUtc, long? excludeJobId = null, CancellationToken ct = default);
    Task<IReadOnlyList<(long VehicleId, long? ImplementAssetId, DateTime? StartTime, DateTime? EndTime)>> GetInProgressAssetLogsAsync(long tenantId, IReadOnlyCollection<long> vehicleIds, IReadOnlyCollection<long> implementAssetIds, long? excludeJobId = null, CancellationToken ct = default);
    Task<string?> GetScheduledVehicleConflictJobKeyAsync(long tenantId, long vehicleId, DateOnly workDate, long? excludeJobId = null, CancellationToken ct = default);
    Task<Dictionary<(long VehicleId, DateOnly WorkDate), string>> GetScheduledVehicleConflictsBatchAsync(long tenantId, IReadOnlyCollection<long> vehicleIds, IReadOnlyCollection<DateOnly> workDates, long? excludeJobId = null, CancellationToken ct = default);
    Task SyncAssetAssignedStatusesAsync(long tenantId, IReadOnlyCollection<long> vehicleIds, IReadOnlyCollection<long> implementAssetIds, CancellationToken ct = default);
    Task<Job> AddJobAsync(Job entity, CancellationToken ct = default);
    Task UpdateJobAsync(Job entity, IReadOnlyList<JobVehicleLog>? newLogs = null, CancellationToken ct = default);
    Task SoftDeleteJobAsync(Job entity, CancellationToken ct = default);
    Task RecalculateJobTotalsAsync(long tenantId, long jobId, CancellationToken ct = default);
    Task<(IReadOnlyList<User> Items, int TotalCount)> GetPagedCustomersAsync(long tenantId, PaginationFilterDto filter, CancellationToken ct = default);
    Task<IReadOnlyList<CrewCandidateDropdownDto>> GetCrewCandidatesAsync(long tenantId, string? search = null, CancellationToken ct = default);
    Task<Dictionary<long, string>> GetCustomerNamesAsync(long tenantId, IReadOnlyCollection<long> customerIds, CancellationToken ct = default);

    // AdditionalJobs (Waiting Time)
    Task<(IReadOnlyList<AdditionalJob> Items, int TotalCount)> GetPagedAdditionalJobsAsync(long tenantId, long? jobId, PaginationFilterDto filter, CancellationToken ct = default);
    Task<AdditionalJob?> GetAdditionalJobByIdAsync(long tenantId, long id, CancellationToken ct = default);
    Task<AdditionalJob> AddAdditionalJobAsync(AdditionalJob entity, CancellationToken ct = default);
    Task UpdateAdditionalJobAsync(AdditionalJob entity, CancellationToken ct = default);

    // JobPayments
    Task<(IReadOnlyList<JobPayment> Items, int TotalCount)> GetPagedJobPaymentsAsync(long tenantId, JobPaymentFilterDto filter, CancellationToken ct = default);
    Task<JobPayment?> GetJobPaymentByIdAsync(long tenantId, long id, CancellationToken ct = default);
    Task<IReadOnlyList<Job>> GetJobsWithPaymentsByIdsAsync(long tenantId, IReadOnlyCollection<long> jobIds, CancellationToken ct = default);
    Task<JobPayment> AddJobPaymentAsync(JobPayment entity, CancellationToken ct = default);
    Task AddJobPaymentsBatchAsync(IReadOnlyList<JobPayment> entities, CancellationToken ct = default);
    Task UpdateJobPaymentAsync(JobPayment entity, CancellationToken ct = default);

    // Reference Checks & Setup Lookups
    Task<Vehicle?> GetVehicleByIdAsync(long tenantId, long vehicleId, CancellationToken ct = default);
    Task<Dictionary<long, Vehicle>> GetVehiclesByIdsAsync(long tenantId, IReadOnlyCollection<long> vehicleIds, CancellationToken ct = default);
    Task<Dictionary<long, ImplementAsset>> GetImplementAssetsByIdsAsync(long tenantId, IReadOnlyCollection<long> implementAssetIds, CancellationToken ct = default);
    Task<HashSet<long>> GetCompatibleImplementIdsAsync(long tenantId, long vehicleTypeId, IReadOnlyCollection<long> implementAssetIds, CancellationToken ct = default);
    Task<Dictionary<long, HashSet<long>>> GetCompatibleImplementIdsByVehicleTypesAsync(long tenantId, IReadOnlyCollection<long> vehicleTypeIds, IReadOnlyCollection<long> implementAssetIds, CancellationToken ct = default);
    Task<RateCardReferenceValidationResult> ValidateRateCardReferencesAsync(long tenantId, long? vehicleTypeId, long? vehicleId, long? implementMasterId, long? implementAssetId, long? customerId, CancellationToken ct = default);
    Task<ImplementAsset?> GetImplementAssetByIdAsync(long tenantId, long implementAssetId, CancellationToken ct = default);
    Task<IReadOnlyList<JobImplementOptionDto>> GetCompatibleImplementsAsync(long tenantId, long vehicleTypeId, CancellationToken ct = default);
    Task<IReadOnlyList<RateCard>> GetRateCardsForVehicleSetupAsync(long tenantId, long vehicleId, long vehicleTypeId, long? implementAssetId, long? implementMasterId = null, long? customerId = null, CancellationToken ct = default);
    Task<Dictionary<long, RateCard>> GetRateCardsByIdsAsync(long tenantId, IReadOnlyCollection<long> rateCardIds, CancellationToken ct = default);
    Task<decimal?> GetLastJobEndReadingAsync(long tenantId, long vehicleId, long? implementAssetId, CancellationToken ct = default);
    Task<HashSet<long>> GetActiveUserIdsAsync(long tenantId, IReadOnlyCollection<long> userIds, CancellationToken ct = default);
    Task<HashSet<long>> GetValidCrewRoleIdsAsync(long tenantId, IReadOnlyCollection<long> roleIds, CancellationToken ct = default);
    Task<IReadOnlyList<SalaryConfig>> GetActiveSalaryConfigsForCrewResolutionAsync(long tenantId, IReadOnlyCollection<long> userIds, CancellationToken ct = default);
    Task UpdateVehicleKilometersBatchAsync(long tenantId, IReadOnlyDictionary<long, decimal> maxKilometersByVehicle, CancellationToken ct = default);
    Task<bool> VehicleTypeExistsAsync(long tenantId, long vehicleTypeId, CancellationToken ct = default);
    Task<bool> VehicleExistsAsync(long tenantId, long vehicleId, CancellationToken ct = default);
    Task<bool> ImplementMasterExistsAsync(long tenantId, long implementMasterId, CancellationToken ct = default);
    Task<bool> ImplementAssetExistsAsync(long tenantId, long implementAssetId, CancellationToken ct = default);
    Task<bool> UserExistsAsync(long tenantId, long userId, CancellationToken ct = default);
    Task<bool> CustomerExistsAsync(long tenantId, long customerId, CancellationToken ct = default);
}

public interface IRateCardService
{
    Task<ServiceResult<PagedResultDto<RateCardDto>>> GetAllAsync(long tenantId, RateCardFilterDto filter, CancellationToken ct = default);
    Task<ServiceResult<RateCardDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default);
    Task<ServiceResult<RateCardDto>> CreateAsync(long tenantId, long actorUserId, CreateRateCardRequest request, CancellationToken ct = default);
    Task<ServiceResult<RateCardDto>> UpdateAsync(long tenantId, long id, long actorUserId, UpdateRateCardRequest request, CancellationToken ct = default);
    Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, CancellationToken ct = default);
}

public interface IJobService
{
    Task<ServiceResult<PagedResultDto<JobDto>>> GetAllAsync(long tenantId, JobFilterDto filter, CancellationToken ct = default);
    Task<ServiceResult<JobDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default);
    Task<ServiceResult<JobVehicleSetupDto>> GetVehicleSetupAsync(long tenantId, long vehicleId, long? implementAssetId = null, long? customerId = null, CancellationToken ct = default);
    Task<ServiceResult<PagedResultDto<CustomerDropdownDto>>> GetCustomersAsync(long tenantId, PaginationFilterDto filter, CancellationToken ct = default);
    Task<ServiceResult<IReadOnlyList<CrewCandidateDropdownDto>>> GetCrewCandidatesAsync(long tenantId, string? search = null, CancellationToken ct = default);
    Task<ServiceResult<JobDto>> CreateAsync(long tenantId, long actorUserId, CreateJobRequest request, CancellationToken ct = default);
    Task<ServiceResult<JobDto>> UpdateAsync(long tenantId, long id, long actorUserId, UpdateJobRequest request, CancellationToken ct = default);
    Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, CancellationToken ct = default);
}

public interface IAdditionalJobService
{
    Task<ServiceResult<PagedResultDto<AdditionalJobDto>>> GetAllAsync(long tenantId, long? jobId, PaginationFilterDto filter, CancellationToken ct = default);
    Task<ServiceResult<AdditionalJobDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default);
    Task<ServiceResult<AdditionalJobDto>> CreateAsync(long tenantId, long actorUserId, CreateAdditionalJobRequest request, CancellationToken ct = default);
    Task<ServiceResult<AdditionalJobDto>> UpdateAsync(long tenantId, long id, UpdateAdditionalJobRequest request, CancellationToken ct = default);
    Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, CancellationToken ct = default);
}

public interface IJobPaymentService
{
    Task<ServiceResult<PagedResultDto<JobPaymentDto>>> GetAllAsync(long tenantId, JobPaymentFilterDto filter, CancellationToken ct = default);
    Task<ServiceResult<JobPaymentDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default);
    Task<ServiceResult<JobPaymentDto>> CreateAsync(long tenantId, long actorUserId, CreateJobPaymentRequest request, CancellationToken ct = default);
    Task<ServiceResult<IReadOnlyList<JobPaymentDto>>> CreateClientBatchAsync(long tenantId, long actorUserId, CreateClientBatchJobPaymentRequest request, CancellationToken ct = default);
    Task<ServiceResult<JobPaymentDto>> UpdateAsync(long tenantId, long id, long actorUserId, UpdateJobPaymentRequest request, CancellationToken ct = default);
    Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, CancellationToken ct = default);
}
