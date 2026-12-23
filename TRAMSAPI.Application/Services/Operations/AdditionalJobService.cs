using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public class AdditionalJobService : BaseService, IAdditionalJobService
{
    private readonly IOperationsRepository _repo;
    private readonly IMemoryCache _memoryCache;

    public AdditionalJobService(
        IOperationsRepository repo,
        IMemoryCache memoryCache,
        ILogger<AdditionalJobService> logger) : base(logger)
    {
        _repo = repo;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<PagedResultDto<AdditionalJobDto>>> GetAllAsync(long tenantId, long? jobId, PaginationFilterDto filter, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var ttl = VersionedCacheHelper.ResolveQueryTtl(filter.NormalizedSearch);
            var suffix = $"job:{jobId?.ToString() ?? "all"}:p:{filter.NormalizedPageNumber}:s:{filter.NormalizedPageSize}:q:{filter.NormalizedSearch ?? string.Empty}";
            var paged = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.WaitingCharges,
                tenantId,
                async () =>
                {
                    var (items, total) = await _repo.GetPagedAdditionalJobsAsync(tenantId, jobId, filter, ct);
                    return PagedResultDto<AdditionalJobDto>.Create(items.Select(MapWaiting).ToList(), total, filter.NormalizedPageNumber, filter.NormalizedPageSize);
                },
                ttl,
                suffix);

            return ServiceResult<PagedResultDto<AdditionalJobDto>>.Ok(paged);
        }, "retrieving waiting charges", ct);

    public Task<ServiceResult<AdditionalJobDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var dto = await VersionedCacheHelper.GetOrCreateNullableAsync(
                _memoryCache,
                CacheScopes.WaitingCharges,
                tenantId,
                async () =>
                {
                    var entity = await _repo.GetAdditionalJobByIdAsync(tenantId, id, ct);
                    return entity == null ? null : MapWaiting(entity);
                },
                VersionedCacheHelper.DefaultReadTtl,
                $"id:{id}");

            return dto == null
                ? ServiceResult<AdditionalJobDto>.NotFound($"Additional job entry {id} not found.")
                : ServiceResult<AdditionalJobDto>.Ok(dto);
        }, $"retrieving additional job entry {id}", ct);

    public Task<ServiceResult<AdditionalJobDto>> CreateAsync(long tenantId, long actorUserId, CreateAdditionalJobRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            if (request.WaitingEndTime < request.WaitingStartTime)
                return ServiceResult<AdditionalJobDto>.BadRequest("WaitingEndTime cannot be earlier than WaitingStartTime.");

            var job = await _repo.GetJobByIdAsync(tenantId, request.JobId, asNoTracking: true, ct);
            if (job == null)
                return ServiceResult<AdditionalJobDto>.NotFound($"Job {request.JobId} not found.");

            if (job.JobStatus == JobStatusType.Cancelled)
                return ServiceResult<AdditionalJobDto>.Conflict("Cannot add waiting charges to a cancelled job.");

            if (request.JobVehicleLogId.HasValue && job.VehicleLogs.All(l => l.JobVehicleLogId != request.JobVehicleLogId.Value))
                return ServiceResult<AdditionalJobDto>.BadRequest($"Vehicle log {request.JobVehicleLogId.Value} does not belong to Job {request.JobId}.");

            var (amountError, resolvedAmount) = await ResolveWaitingAmountAsync(
                tenantId, request.JobId, request.JobVehicleLogId, request.WaitingStartTime, request.WaitingEndTime, request.Amount, ct);
            if (amountError != null)
                return amountError;

            var entity = new AdditionalJob
            {
                TenantId = tenantId,
                JobId = request.JobId,
                JobVehicleLogId = request.JobVehicleLogId,
                WaitingStartTime = request.WaitingStartTime.ToUniversalTime(),
                WaitingEndTime = request.WaitingEndTime.ToUniversalTime(),
                Amount = resolvedAmount,
                Reason = NormalizeOptional(request.Reason),
                CreatedAt = DateTime.UtcNow,
                CreatedBy = actorUserId
            };

            var created = await _repo.AddAdditionalJobAsync(entity, ct);
            await _repo.RecalculateJobTotalsAsync(tenantId, request.JobId, ct);
            TramsCacheInvalidator.OnJobMutation(_memoryCache, tenantId);
            return ServiceResult<AdditionalJobDto>.Created(MapWaiting(created), "Waiting time entry added successfully.");
        }, "creating additional job entry", ct);

    public Task<ServiceResult<AdditionalJobDto>> UpdateAsync(long tenantId, long id, UpdateAdditionalJobRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            if (request.WaitingEndTime < request.WaitingStartTime)
                return ServiceResult<AdditionalJobDto>.BadRequest("WaitingEndTime cannot be earlier than WaitingStartTime.");

            var entity = await _repo.GetAdditionalJobByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<AdditionalJobDto>.NotFound($"Additional job entry {id} not found.");

            if (entity.Job == null || entity.Job.JobStatus == JobStatusType.Cancelled)
                return ServiceResult<AdditionalJobDto>.Conflict("Cannot modify waiting charges on a deleted or cancelled job.");

            if (request.JobVehicleLogId.HasValue && !await _repo.JobVehicleLogBelongsToJobAsync(tenantId, entity.JobId, request.JobVehicleLogId.Value, ct))
                return ServiceResult<AdditionalJobDto>.BadRequest($"Vehicle log {request.JobVehicleLogId.Value} does not belong to Job {entity.JobId}.");

            var (amountError, resolvedAmount) = await ResolveWaitingAmountAsync(
                tenantId, entity.JobId, request.JobVehicleLogId, request.WaitingStartTime, request.WaitingEndTime, request.Amount, ct);
            if (amountError != null)
                return amountError;

            entity.JobVehicleLogId = request.JobVehicleLogId;
            entity.WaitingStartTime = request.WaitingStartTime.ToUniversalTime();
            entity.WaitingEndTime = request.WaitingEndTime.ToUniversalTime();
            entity.Amount = resolvedAmount;
            entity.Reason = NormalizeOptional(request.Reason);

            await _repo.UpdateAdditionalJobAsync(entity, ct);
            await _repo.RecalculateJobTotalsAsync(tenantId, entity.JobId, ct);
            TramsCacheInvalidator.OnJobMutation(_memoryCache, tenantId);
            var reloaded = await _repo.GetAdditionalJobByIdAsync(tenantId, id, ct) ?? entity;
            return ServiceResult<AdditionalJobDto>.Ok(MapWaiting(reloaded), "Waiting time entry updated successfully.");
        }, $"updating additional job entry {id}", ct);

    public Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetAdditionalJobByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<bool>.NotFound($"Additional job entry {id} not found.");

            if (entity.Job == null || entity.Job.JobStatus == JobStatusType.Cancelled)
                return ServiceResult<bool>.Conflict("Cannot delete waiting charges on a deleted or cancelled job.");

            entity.IsDelete = true;
            await _repo.UpdateAdditionalJobAsync(entity, ct);
            await _repo.RecalculateJobTotalsAsync(tenantId, entity.JobId, ct);
            TramsCacheInvalidator.OnJobMutation(_memoryCache, tenantId);
            return ServiceResult<bool>.Ok(true, "Waiting time entry deleted successfully.");
        }, $"deleting additional job entry {id}", ct);

    private async Task<(ServiceResult<AdditionalJobDto>? Error, decimal Amount)> ResolveWaitingAmountAsync(
        long tenantId,
        long jobId,
        long? jobVehicleLogId,
        DateTime startTime,
        DateTime endTime,
        decimal? requestedAmount,
        CancellationToken ct)
    {
        if (requestedAmount.HasValue)
            return (null, Math.Round(requestedAmount.Value, 2, MidpointRounding.AwayFromZero));

        if (!jobVehicleLogId.HasValue)
            return (ServiceResult<AdditionalJobDto>.BadRequest("Amount is required when no vehicle log with WaitingChargePerHour is selected."), 0m);

        var rateCard = await _repo.GetJobVehicleLogRateCardAsync(tenantId, jobId, jobVehicleLogId.Value, ct);
        if (rateCard?.WaitingChargePerHour is not > 0)
            return (ServiceResult<AdditionalJobDto>.BadRequest("Amount is required when the linked vehicle log has no WaitingChargePerHour configured."), 0m);

        var hours = (decimal)(endTime - startTime).TotalHours;
        return (null, Math.Round(hours * rateCard.WaitingChargePerHour.Value, 2, MidpointRounding.AwayFromZero));
    }

    private static AdditionalJobDto MapWaiting(AdditionalJob a) => new()
    {
        WaitingId = a.WaitingId,
        TenantId = a.TenantId,
        JobId = a.JobId,
        JobKey = a.Job?.JobKey,
        JobVehicleLogId = a.JobVehicleLogId,
        VehicleNumber = a.JobVehicleLog?.Vehicle?.VehicleNumber,
        WorkDate = a.JobVehicleLog?.WorkDate,
        WaitingStartTime = a.WaitingStartTime,
        WaitingEndTime = a.WaitingEndTime,
        Amount = a.Amount,
        Reason = a.Reason,
        CreatedAt = a.CreatedAt
    };
}
