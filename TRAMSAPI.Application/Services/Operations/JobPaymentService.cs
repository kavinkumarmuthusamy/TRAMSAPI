using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public class JobPaymentService : BaseService, IJobPaymentService
{
    private readonly IOperationsRepository _repo;
    private readonly IMemoryCache _memoryCache;

    public JobPaymentService(
        IOperationsRepository repo,
        IMemoryCache memoryCache,
        ILogger<JobPaymentService> logger) : base(logger)
    {
        _repo = repo;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<PagedResultDto<JobPaymentDto>>> GetAllAsync(long tenantId, JobPaymentFilterDto filter, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var ttl = VersionedCacheHelper.ResolveQueryTtl(filter.NormalizedSearch);
            var suffix = $"job:{filter.JobId?.ToString() ?? "all"}:c:{filter.CustomerId?.ToString() ?? "all"}:jk:{filter.JobKey?.Trim().ToUpperInvariant() ?? "all"}:st:{filter.SettlementStatus?.ToString() ?? "all"}:p:{filter.NormalizedPageNumber}:s:{filter.NormalizedPageSize}:q:{filter.NormalizedSearch ?? string.Empty}";
            var paged = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.JobPayments,
                tenantId,
                async () =>
                {
                    var (items, total) = await _repo.GetPagedJobPaymentsAsync(tenantId, filter, ct);
                    var customerIds = items.Where(p => p.Job != null).Select(p => p.Job!.CustomerId).Distinct().ToList();
                    var customerNames = await _repo.GetCustomerNamesAsync(tenantId, customerIds, ct);
                    return PagedResultDto<JobPaymentDto>.Create(
                        items.Select(p => MapPayment(p, p.Job != null ? customerNames.GetValueOrDefault(p.Job.CustomerId) : null)).ToList(),
                        total,
                        filter.NormalizedPageNumber,
                        filter.NormalizedPageSize);
                },
                ttl,
                suffix);

            return ServiceResult<PagedResultDto<JobPaymentDto>>.Ok(paged);
        }, "retrieving job payments", ct);

    public Task<ServiceResult<JobPaymentDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var dto = await VersionedCacheHelper.GetOrCreateNullableAsync(
                _memoryCache,
                CacheScopes.JobPayments,
                tenantId,
                async () =>
                {
                    var entity = await _repo.GetJobPaymentByIdAsync(tenantId, id, ct);
                    if (entity == null)
                        return null;

                    var customerNames = entity.Job != null
                        ? await _repo.GetCustomerNamesAsync(tenantId, [entity.Job.CustomerId], ct)
                        : new Dictionary<long, string>();

                    return MapPayment(entity, entity.Job != null ? customerNames.GetValueOrDefault(entity.Job.CustomerId) : null);
                },
                VersionedCacheHelper.DefaultReadTtl,
                $"id:{id}");

            return dto == null
                ? ServiceResult<JobPaymentDto>.NotFound($"Job payment {id} not found.")
                : ServiceResult<JobPaymentDto>.Ok(dto);
        }, $"retrieving job payment {id}", ct);

    public Task<ServiceResult<JobPaymentDto>> CreateAsync(long tenantId, long actorUserId, CreateJobPaymentRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var job = await ResolveJobAsync(tenantId, request.JobId, request.JobKey, ct);
            if (job == null)
                return ServiceResult<JobPaymentDto>.NotFound("Referenced Job was not found.");

            if (await ValidatePaymentAsync(tenantId, job, request.CollectedAmount, request.Discount, excludePaymentId: null, ct) is { } validationError)
                return validationError;

            var entity = new JobPayment
            {
                TenantId = tenantId,
                JobId = job.JobId,
                JobKey = job.JobKey,
                CollectedAmount = request.CollectedAmount,
                Discount = request.Discount,
                SettlementStatus = request.SettlementStatus,
                PaymentType = NormalizeOptional(request.PaymentType),
                CreatedAt = DateTime.UtcNow,
                CreatedBy = actorUserId
            };

            var created = await _repo.AddJobPaymentAsync(entity, ct);
            TramsCacheInvalidator.OnJobMutation(_memoryCache, tenantId);
            var customerNames = await _repo.GetCustomerNamesAsync(tenantId, [job.CustomerId], ct);
            return ServiceResult<JobPaymentDto>.Created(
                MapPayment(created, customerNames.GetValueOrDefault(job.CustomerId)),
                "Job payment recorded successfully.");
        }, "recording job payment", ct);

    public Task<ServiceResult<IReadOnlyList<JobPaymentDto>>> CreateClientBatchAsync(
        long tenantId,
        long actorUserId,
        CreateClientBatchJobPaymentRequest request,
        CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            if (!await _repo.CustomerExistsAsync(tenantId, request.CustomerId, ct))
                return ServiceResult<IReadOnlyList<JobPaymentDto>>.NotFound($"Customer user {request.CustomerId} not found.");

            var orderedDistinctJobIds = new List<long>();
            var seen = new HashSet<long>();
            foreach (var jobId in request.JobIds)
            {
                if (jobId > 0 && seen.Add(jobId))
                    orderedDistinctJobIds.Add(jobId);
            }

            if (orderedDistinctJobIds.Count == 0)
                return ServiceResult<IReadOnlyList<JobPaymentDto>>.BadRequest("Select at least one valid job.");

            var discountTotal = request.Discount ?? 0m;
            var totalToApply = request.CollectedAmount + discountTotal;
            if (totalToApply <= 0m)
                return ServiceResult<IReadOnlyList<JobPaymentDto>>.BadRequest("CollectedAmount or Discount must be greater than zero.");

            var jobs = await _repo.GetJobsWithPaymentsByIdsAsync(tenantId, orderedDistinctJobIds, ct);
            var jobsById = jobs.ToDictionary(j => j.JobId);

            var selectedRows = new List<(Job Job, decimal RemainingDue)>(orderedDistinctJobIds.Count);
            foreach (var jobId in orderedDistinctJobIds)
            {
                if (!jobsById.TryGetValue(jobId, out var job))
                    return ServiceResult<IReadOnlyList<JobPaymentDto>>.NotFound($"Job {jobId} was not found.");

                if (job.CustomerId != request.CustomerId)
                    return ServiceResult<IReadOnlyList<JobPaymentDto>>.BadRequest($"Job {job.JobKey} does not belong to the selected client.");

                if (job.JobStatus == JobStatusType.Cancelled)
                    return ServiceResult<IReadOnlyList<JobPaymentDto>>.Conflict($"Cannot record payments for cancelled job {job.JobKey}.");

                var existingApplied = job.JobPayments
                    .Where(p => !p.IsDelete)
                    .Sum(p => p.CollectedAmount + (p.Discount ?? 0m));

                var remainingDue = Math.Max(0m, job.TotalAmount - existingApplied);
                if (remainingDue <= 0.01m)
                    return ServiceResult<IReadOnlyList<JobPaymentDto>>.Conflict($"Job {job.JobKey} is already fully paid.");

                selectedRows.Add((job, remainingDue));
            }

            var totalSelectedDue = selectedRows.Sum(r => r.RemainingDue);
            if (totalToApply > totalSelectedDue + 0.01m)
            {
                return ServiceResult<IReadOnlyList<JobPaymentDto>>.BadRequest(
                    $"Collected + discount ({totalToApply:0.00}) exceeds the selected jobs' total due ({totalSelectedDue:0.00}).");
            }

            var remainingCollected = request.CollectedAmount;
            var remainingDiscount = discountTotal;
            var now = DateTime.UtcNow;
            var paymentType = NormalizeOptional(request.PaymentType);
            var newPayments = new List<JobPayment>();

            foreach (var (job, due) in selectedRows)
            {
                if (remainingCollected <= 0m && remainingDiscount <= 0m)
                    break;

                var allocCollected = Math.Min(due, remainingCollected);
                var dueAfterCash = due - allocCollected;
                var allocDiscount = Math.Min(dueAfterCash, remainingDiscount);
                var appliedForJob = allocCollected + allocDiscount;

                if (appliedForJob <= 0m)
                    continue;

                remainingCollected -= allocCollected;
                remainingDiscount -= allocDiscount;

                var remainingAfter = due - appliedForJob;
                var settlementStatus = remainingAfter <= 0.01m
                    ? SettlementType.Fully_Paid
                    : SettlementType.Partially_Paid;

                newPayments.Add(new JobPayment
                {
                    TenantId = tenantId,
                    JobId = job.JobId,
                    JobKey = job.JobKey,
                    CollectedAmount = Math.Round(allocCollected, 2, MidpointRounding.AwayFromZero),
                    Discount = allocDiscount > 0m ? Math.Round(allocDiscount, 2, MidpointRounding.AwayFromZero) : null,
                    SettlementStatus = settlementStatus,
                    PaymentType = paymentType,
                    CreatedAt = now,
                    CreatedBy = actorUserId
                });
            }

            if (newPayments.Count == 0)
                return ServiceResult<IReadOnlyList<JobPaymentDto>>.BadRequest("Payment amount could not be applied to any selected job.");

            var customerNames = await _repo.GetCustomerNamesAsync(tenantId, [request.CustomerId], ct);
            var customerName = customerNames.GetValueOrDefault(request.CustomerId);

            await _repo.AddJobPaymentsBatchAsync(newPayments, ct);
            TramsCacheInvalidator.OnJobMutation(_memoryCache, tenantId);
            foreach (var p in newPayments)
            {
                p.Job = jobsById[p.JobId];
            }

            var dtos = newPayments.Select(p => MapPayment(p, customerName)).ToList();
            return ServiceResult<IReadOnlyList<JobPaymentDto>>.Created(
                dtos,
                $"Recorded payment across {dtos.Count} job(s).");
        }, "recording client batch job payment", ct);

    public Task<ServiceResult<JobPaymentDto>> UpdateAsync(long tenantId, long id, long actorUserId, UpdateJobPaymentRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetJobPaymentByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<JobPaymentDto>.NotFound($"Job payment {id} not found.");

            var job = await ResolveJobAsync(tenantId, request.JobId, request.JobKey, ct);
            if (job == null)
                return ServiceResult<JobPaymentDto>.NotFound("Referenced Job was not found.");

            if (await ValidatePaymentAsync(tenantId, job, request.CollectedAmount, request.Discount, excludePaymentId: id, ct) is { } validationError)
                return validationError;

            entity.JobId = job.JobId;
            entity.JobKey = job.JobKey;
            entity.CollectedAmount = request.CollectedAmount;
            entity.Discount = request.Discount;
            entity.SettlementStatus = request.SettlementStatus;
            entity.PaymentType = NormalizeOptional(request.PaymentType);
            entity.UpdatedAt = DateTime.UtcNow;
            entity.UpdatedBy = actorUserId;

            await _repo.UpdateJobPaymentAsync(entity, ct);
            TramsCacheInvalidator.OnJobMutation(_memoryCache, tenantId);
            var reloaded = await _repo.GetJobPaymentByIdAsync(tenantId, id, ct) ?? entity;
            var customerNames = await _repo.GetCustomerNamesAsync(tenantId, [job.CustomerId], ct);
            return ServiceResult<JobPaymentDto>.Ok(
                MapPayment(reloaded, customerNames.GetValueOrDefault(job.CustomerId)),
                "Job payment updated successfully.");
        }, $"updating job payment {id}", ct);

    public Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetJobPaymentByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<bool>.NotFound($"Job payment {id} not found.");

            if (entity.Job == null || entity.Job.JobStatus == JobStatusType.Cancelled)
                return ServiceResult<bool>.Conflict("Cannot delete payments on a deleted or cancelled job.");

            entity.IsDelete = true;
            await _repo.UpdateJobPaymentAsync(entity, ct);
            TramsCacheInvalidator.OnJobMutation(_memoryCache, tenantId);
            return ServiceResult<bool>.Ok(true, "Job payment deleted successfully.");
        }, $"deleting job payment {id}", ct);

    private async Task<ServiceResult<JobPaymentDto>?> ValidatePaymentAsync(
        long tenantId,
        Job job,
        decimal collectedAmount,
        decimal? discount,
        long? excludePaymentId,
        CancellationToken ct)
    {
        if (job.JobStatus == JobStatusType.Cancelled)
            return ServiceResult<JobPaymentDto>.Conflict("Cannot record or modify payments for a cancelled job.");

        var discountAmt = discount ?? 0m;
        if (collectedAmount == 0m && discountAmt == 0m)
            return ServiceResult<JobPaymentDto>.BadRequest("CollectedAmount or Discount must be greater than zero.");

        var (existingCollected, existingDiscount, _) = await _repo.GetActiveJobPaymentTotalsAsync(tenantId, job.JobId, excludePaymentId, ct);
        var cumulativeApplied = existingCollected + existingDiscount + collectedAmount + discountAmt;
        if (job.TotalAmount > 0m && cumulativeApplied > job.TotalAmount + 0.01m)
        {
            var remaining = Math.Max(0m, job.TotalAmount - existingCollected - existingDiscount);
            return ServiceResult<JobPaymentDto>.BadRequest(
                $"Collected + discount ({collectedAmount + discountAmt:0.00}) exceeds the remaining job balance ({remaining:0.00}).");
        }

        return null;
    }

    private async Task<Job?> ResolveJobAsync(long tenantId, long? jobId, string? jobKey, CancellationToken ct)
    {
        if (jobId.HasValue)
            return await _repo.GetJobByIdAsync(tenantId, jobId.Value, asNoTracking: true, ct);

        if (!string.IsNullOrWhiteSpace(jobKey))
            return await _repo.GetJobByKeyAsync(tenantId, jobKey.Trim().ToUpperInvariant(), ct);

        return null;
    }

    private static JobPaymentDto MapPayment(JobPayment p, string? customerName = null) => new()
    {
        JobPaymentId = p.JobPaymentId,
        TenantId = p.TenantId,
        JobId = p.JobId,
        JobKey = p.Job?.JobKey ?? p.JobKey,
        CustomerId = p.Job?.CustomerId,
        CustomerName = customerName,
        JobTotalAmount = p.Job?.TotalAmount,
        CollectedAmount = p.CollectedAmount,
        Discount = p.Discount,
        SettlementStatus = p.SettlementStatus,
        PaymentType = p.PaymentType,
        CreatedAt = p.CreatedAt,
        UpdatedAt = p.UpdatedAt
    };
}
