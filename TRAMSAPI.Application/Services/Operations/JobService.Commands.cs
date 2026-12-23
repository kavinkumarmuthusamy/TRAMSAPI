using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public partial class JobService
{
    public Task<ServiceResult<JobDto>> CreateAsync(long tenantId, long actorUserId, CreateJobRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var buildResult = await BuildValidatedLogsAsync(
                tenantId,
                actorUserId,
                request.CustomerId,
                request.JobStartDate,
                request.JobEndDate,
                request.JobStatus,
                request.VehicleLogs,
                existingJob: null,
                ct);

            if (buildResult.Error != null)
                return buildResult.Error;

            var logs = buildResult.Logs!;
            var subtotal = logs.Sum(l => l.LineTotalAmount);
            var additional = logs.SelectMany(l => l.AdditionalJobs).Sum(w => w.Amount);

            var entity = new Job
            {
                TenantId = tenantId,
                CustomerId = request.CustomerId,
                JobStartDate = request.JobStartDate,
                JobEndDate = request.JobEndDate,
                WorkLocation = NormalizeOptional(request.WorkLocation),
                JobStatus = request.JobStatus,
                SubtotalAmount = subtotal,
                AdditionalAmount = additional,
                TotalAmount = subtotal + additional,
                Notes = NormalizeOptional(request.Notes),
                CreatedAt = DateTime.UtcNow,
                CreatedBy = actorUserId,
                VehicleLogs = logs
            };

            foreach (var w in logs.SelectMany(l => l.AdditionalJobs))
            {
                w.Job = entity;
                entity.AdditionalJobs.Add(w);
            }

            var created = await _repo.AddJobAsync(entity, ct);

            if (buildResult.MaxKilometersByVehicle.Count > 0)
                await _repo.UpdateVehicleKilometersBatchAsync(tenantId, buildResult.MaxKilometersByVehicle, ct);

            if (entity.JobStatus == JobStatusType.In_Progress)
                await _repo.SyncAssetAssignedStatusesAsync(tenantId, buildResult.TouchedVehicleIds, buildResult.TouchedImplementIds, ct);

            TramsCacheInvalidator.OnJobMutation(_memoryCache, tenantId);

            var dto = await _repo.GetJobDtoByIdAsync(tenantId, created.JobId, ct);
            var label = dto?.VehicleSummary ?? $"{logs.Count} vehicle log(s)";
            return ServiceResult<JobDto>.Created(
                dto!,
                $"Job {created.JobKey} created ({label}, Client: {dto?.CustomerName ?? $"Client #{created.CustomerId}"}).");
        }, "creating job", ct);

    public Task<ServiceResult<JobDto>> UpdateAsync(long tenantId, long id, long actorUserId, UpdateJobRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetJobByIdAsync(tenantId, id, asNoTracking: false, ct);
            if (entity == null)
                return ServiceResult<JobDto>.NotFound($"Job {id} not found.");

            if (entity.JobStatus == JobStatusType.Cancelled)
                return ServiceResult<JobDto>.Conflict("Cancelled jobs cannot be modified.");

            var (collected, discount, paymentCount) = await _repo.GetActiveJobPaymentTotalsAsync(tenantId, id, null, ct);

            if (request.JobStatus == JobStatusType.Cancelled)
            {
                if (paymentCount > 0)
                    return ServiceResult<JobDto>.Conflict("Cannot cancel a job that has recorded payments.");

                if (await _repo.HasActiveAmountTallyForJobAsync(tenantId, id, ct))
                    return ServiceResult<JobDto>.Conflict("Cannot cancel a job that has settled crew wage payouts.");
            }

            var buildResult = await BuildValidatedLogsAsync(
                tenantId,
                actorUserId,
                request.CustomerId,
                request.JobStartDate,
                request.JobEndDate,
                request.JobStatus,
                request.VehicleLogs,
                existingJob: entity,
                ct);

            if (buildResult.Error != null)
                return buildResult.Error;

            var logs = buildResult.Logs!;
            var subtotal = logs.Sum(l => l.LineTotalAmount);
            var unlinkedAdditional = entity.AdditionalJobs
                .Where(a => !a.IsDelete && !a.JobVehicleLogId.HasValue)
                .Sum(a => a.Amount);
            var logAdditional = logs.SelectMany(l => l.AdditionalJobs).Sum(w => w.Amount);
            var additional = unlinkedAdditional + logAdditional;
            var newTotal = subtotal + additional;

            if (paymentCount > 0 && newTotal + 0.01m < collected + discount)
            {
                return ServiceResult<JobDto>.Conflict(
                    $"Cannot reduce job total ({newTotal:0.00}) below already recorded payments and discounts ({collected + discount:0.00}).");
            }

            var previousStatus = entity.JobStatus;
            entity.CustomerId = request.CustomerId;
            entity.JobStartDate = request.JobStartDate;
            entity.JobEndDate = request.JobEndDate;
            entity.WorkLocation = NormalizeOptional(request.WorkLocation);
            entity.JobStatus = request.JobStatus;
            entity.SubtotalAmount = subtotal;
            entity.AdditionalAmount = additional;
            entity.TotalAmount = newTotal;
            entity.Notes = NormalizeOptional(request.Notes);
            entity.UpdatedAt = DateTime.UtcNow;
            entity.UpdatedBy = actorUserId;

            await _repo.UpdateJobAsync(entity, logs, ct);

            if (buildResult.MaxKilometersByVehicle.Count > 0)
                await _repo.UpdateVehicleKilometersBatchAsync(tenantId, buildResult.MaxKilometersByVehicle, ct);

            if (previousStatus == JobStatusType.In_Progress || request.JobStatus == JobStatusType.In_Progress)
                await _repo.SyncAssetAssignedStatusesAsync(tenantId, buildResult.TouchedVehicleIds, buildResult.TouchedImplementIds, ct);

            TramsCacheInvalidator.OnJobMutation(_memoryCache, tenantId);

            var reloaded = await _repo.GetJobDtoByIdAsync(tenantId, id, ct);
            return ServiceResult<JobDto>.Ok(reloaded!, "Job updated successfully.");
        }, $"updating job {id}", ct);

    public Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetJobByIdAsync(tenantId, id, asNoTracking: false, ct);
            if (entity == null)
                return ServiceResult<bool>.NotFound($"Job {id} not found.");

            var (_, _, paymentCount) = await _repo.GetActiveJobPaymentTotalsAsync(tenantId, id, null, ct);
            if (paymentCount > 0)
                return ServiceResult<bool>.Conflict("Cannot delete a job that has recorded payments. Delete payments first.");

            if (await _repo.HasActiveAmountTallyForJobAsync(tenantId, id, ct))
                return ServiceResult<bool>.Conflict("Cannot delete a job that has settled crew wage payouts.");

            var previousStatus = entity.JobStatus;
            var touchedVehicles = entity.VehicleLogs.Select(l => l.VehicleId).Distinct().ToList();
            var touchedImplements = entity.VehicleLogs.Where(l => l.ImplementAssetId.HasValue).Select(l => l.ImplementAssetId!.Value).Distinct().ToList();

            await _repo.SoftDeleteJobAsync(entity, ct);
            if (previousStatus == JobStatusType.In_Progress)
                await _repo.SyncAssetAssignedStatusesAsync(tenantId, touchedVehicles, touchedImplements, ct);

            TramsCacheInvalidator.OnJobMutation(_memoryCache, tenantId);
            return ServiceResult<bool>.Ok(true, "Job deleted successfully.");
        }, $"deleting job {id}", ct);
}
