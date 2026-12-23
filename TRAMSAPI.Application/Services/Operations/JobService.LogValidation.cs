using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public partial class JobService
{
    private async Task<(
        ServiceResult<JobDto>? Error,
        List<JobVehicleLog>? Logs,
        Dictionary<long, decimal> MaxKilometersByVehicle,
        HashSet<long> TouchedVehicleIds,
        HashSet<long> TouchedImplementIds)> BuildValidatedLogsAsync(
        long tenantId,
        long actorUserId,
        long customerId,
        DateOnly jobStartDate,
        DateOnly? jobEndDate,
        JobStatusType jobStatus,
        IReadOnlyList<UpsertJobVehicleLogRequest> logRequests,
        Job? existingJob,
        CancellationToken ct)
    {
        var maxKm = new Dictionary<long, decimal>();
        var touchedVehicles = new HashSet<long>();
        var touchedImplements = new HashSet<long>();

        if (jobEndDate.HasValue && jobEndDate.Value < jobStartDate)
            return (ServiceResult<JobDto>.BadRequest("JobEndDate cannot be earlier than JobStartDate."), null, maxKm, touchedVehicles, touchedImplements);

        if (logRequests == null || logRequests.Count == 0)
            return (ServiceResult<JobDto>.BadRequest("Add at least one vehicle work log."), null, maxKm, touchedVehicles, touchedImplements);

        if (!await _repo.CustomerExistsAsync(tenantId, customerId, ct))
            return (ServiceResult<JobDto>.NotFound($"Customer user {customerId} not found or does not have an active Customer/Client role."), null, maxKm, touchedVehicles, touchedImplements);

        var existingLogsById = existingJob?.VehicleLogs.ToDictionary(l => l.JobVehicleLogId) ?? new Dictionary<long, JobVehicleLog>();
        var existingVehicles = existingJob?.VehicleLogs.Select(l => l.VehicleId).ToHashSet();
        var existingImplements = existingJob?.VehicleLogs.Where(l => l.ImplementAssetId.HasValue).Select(l => l.ImplementAssetId!.Value).ToHashSet();

        foreach (var existingLog in existingLogsById.Values)
        {
            touchedVehicles.Add(existingLog.VehicleId);
            if (existingLog.ImplementAssetId.HasValue)
                touchedImplements.Add(existingLog.ImplementAssetId.Value);
        }

        if (existingJob != null)
        {
            var removalError = await ValidateExistingJobLogChangesAsync(tenantId, existingJob, existingLogsById, logRequests, ct);
            if (removalError != null)
                return (removalError, null, maxKm, touchedVehicles, touchedImplements);
        }

        var vehicleIds = logRequests.Select(l => l.VehicleId).Distinct().ToList();
        var implementIds = logRequests.Where(l => l.ImplementAssetId.HasValue).Select(l => l.ImplementAssetId!.Value).Distinct().ToList();
        var rateCardIds = logRequests.Where(l => l.RateCardId.HasValue).Select(l => l.RateCardId!.Value).Distinct().ToList();
        var crewUserIds = logRequests.SelectMany(l => l.CrewAssignments).Select(c => c.UserId).Distinct().ToList();
        var crewRoleIds = logRequests.SelectMany(l => l.CrewAssignments).Select(c => c.RoleId).Distinct().ToList();

        foreach (var vId in vehicleIds) touchedVehicles.Add(vId);
        foreach (var iId in implementIds) touchedImplements.Add(iId);

        var vehicles = await _repo.GetVehiclesByIdsAsync(tenantId, vehicleIds, ct);
        var implements = implementIds.Count > 0
            ? await _repo.GetImplementAssetsByIdsAsync(tenantId, implementIds, ct)
            : new Dictionary<long, ImplementAsset>();
        var rateCards = rateCardIds.Count > 0
            ? await _repo.GetRateCardsByIdsAsync(tenantId, rateCardIds, ct)
            : new Dictionary<long, RateCard>();
        var activeUsers = crewUserIds.Count > 0
            ? await _repo.GetActiveUserIdsAsync(tenantId, crewUserIds, ct)
            : new HashSet<long>();
        var validCrewRoles = crewRoleIds.Count > 0
            ? await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.Roles,
                tenantId,
                () => _repo.GetValidCrewRoleIdsAsync(tenantId, crewRoleIds, ct),
                VersionedCacheHelper.DefaultReadTtl,
                $"crew-roles:{string.Join(",", crewRoleIds.OrderBy(id => id))}")
            : new HashSet<long>();
        var salaryConfigs = crewUserIds.Count > 0
            ? await _repo.GetActiveSalaryConfigsForCrewResolutionAsync(tenantId, crewUserIds, ct)
            : Array.Empty<SalaryConfig>();

        // Pre-batch implement compatibility & conflict lookups across all logs in one round-trip each
        var implementVehicleTypeIds = implementIds.Count > 0
            ? vehicles.Values.Where(v => v.IsImplement).Select(v => v.VehicleTypeId).Distinct().ToList()
            : new List<long>();
        var compatByVehicleType = implementIds.Count > 0 && implementVehicleTypeIds.Count > 0
            ? await _repo.GetCompatibleImplementIdsByVehicleTypesAsync(tenantId, implementVehicleTypeIds, implementIds, ct)
            : new Dictionary<long, HashSet<long>>();
        var inProgressLogs = jobStatus == JobStatusType.In_Progress
            ? await _repo.GetInProgressAssetLogsAsync(tenantId, vehicleIds, implementIds, existingJob?.JobId, ct)
            : Array.Empty<(long VehicleId, long? ImplementAssetId, DateTime? StartTime, DateTime? EndTime)>();
        var scheduledDates = jobStatus == JobStatusType.Scheduled
            ? logRequests.Select(l => l.WorkDate).Distinct().ToList()
            : new List<DateOnly>();
        var scheduledConflicts = jobStatus == JobStatusType.Scheduled
            ? await _repo.GetScheduledVehicleConflictsBatchAsync(tenantId, vehicleIds, scheduledDates, existingJob?.JobId, ct)
            : new Dictionary<(long VehicleId, DateOnly WorkDate), string>();

        var now = DateTime.UtcNow;
        var builtLogs = new List<JobVehicleLog>(logRequests.Count);

        for (var idx = 0; idx < logRequests.Count; idx++)
        {
            var logReq = logRequests[idx];
            var logNum = idx + 1;

            JobVehicleLog? matchedExistingLog = null;
            if (logReq.JobVehicleLogId.HasValue)
                existingLogsById.TryGetValue(logReq.JobVehicleLogId.Value, out matchedExistingLog);

            var (assetErr, vehicle, selectedImplement) = await ValidateLogAssetsAndScheduleAsync(
                tenantId,
                logNum,
                jobStartDate,
                jobStatus,
                logReq,
                existingJob,
                matchedExistingLog,
                existingVehicles,
                existingImplements,
                vehicles,
                implements,
                implementIds,
                compatByVehicleType,
                inProgressLogs,
                scheduledConflicts,
                builtLogs,
                ct);

            if (assetErr != null)
                return (assetErr, null, maxKm, touchedVehicles, touchedImplements);

            var (rcErr, selectedRateCard) = ValidateLogRateCard(
                logNum, customerId, logReq, matchedExistingLog, vehicle!, selectedImplement, rateCards);
            if (rcErr != null)
                return (rcErr, null, maxKm, touchedVehicles, touchedImplements);

            var (billingErr, billingItems, lineTotal) = BuildBillingItems(
                tenantId, logNum, logReq, matchedExistingLog, selectedRateCard);
            if (billingErr != null)
                return (billingErr, null, maxKm, touchedVehicles, touchedImplements);

            if (logReq.EndReading.HasValue && billingItems!.Any(b => b.UnitType == UnitsType.Kilometers))
            {
                if (!maxKm.TryGetValue(vehicle!.VehicleId, out var curMax) || logReq.EndReading.Value > curMax)
                    maxKm[vehicle.VehicleId] = logReq.EndReading.Value;
            }

            var (crewErr, crewEntities) = BuildCrewAssignments(
                tenantId, actorUserId, now, logNum, logReq, matchedExistingLog, vehicle!,
                activeUsers, validCrewRoles, salaryConfigs, billingItems!, lineTotal);
            if (crewErr != null)
                return (crewErr, null, maxKm, touchedVehicles, touchedImplements);

            var (waitingErr, waitingEntities) = BuildWaitingCharges(
                tenantId, actorUserId, now, logNum, existingJob, matchedExistingLog, logReq, selectedRateCard);
            if (waitingErr != null)
                return (waitingErr, null, maxKm, touchedVehicles, touchedImplements);

            builtLogs.Add(new JobVehicleLog
            {
                JobVehicleLogId = logReq.JobVehicleLogId ?? 0,
                TenantId = tenantId,
                WorkDate = logReq.WorkDate,
                VehicleId = logReq.VehicleId,
                ImplementAssetId = logReq.ImplementAssetId,
                RateCardId = logReq.RateCardId,
                StartReading = logReq.StartReading,
                EndReading = logReq.EndReading,
                StartTime = logReq.StartTime?.ToUniversalTime(),
                EndTime = logReq.EndTime?.ToUniversalTime(),
                LineTotalAmount = lineTotal,
                Remarks = NormalizeOptional(logReq.Remarks),
                CreatedAt = matchedExistingLog?.CreatedAt ?? now,
                CreatedBy = matchedExistingLog?.CreatedBy ?? actorUserId,
                BillingItems = billingItems!,
                AdditionalJobs = waitingEntities!,
                CrewAssignments = crewEntities!
            });
        }

        return (null, builtLogs, maxKm, touchedVehicles, touchedImplements);
    }

    private async Task<ServiceResult<JobDto>?> ValidateExistingJobLogChangesAsync(
        long tenantId,
        Job existingJob,
        Dictionary<long, JobVehicleLog> existingLogsById,
        IReadOnlyList<UpsertJobVehicleLogRequest> logRequests,
        CancellationToken ct)
    {
        var requestedLogIds = new HashSet<long>();
        foreach (var r in logRequests)
        {
            if (r.JobVehicleLogId.HasValue)
            {
                if (!existingLogsById.ContainsKey(r.JobVehicleLogId.Value))
                    return ServiceResult<JobDto>.BadRequest($"Vehicle log {r.JobVehicleLogId.Value} does not belong to Job {existingJob.JobId}.");
                if (!requestedLogIds.Add(r.JobVehicleLogId.Value))
                    return ServiceResult<JobDto>.BadRequest($"Duplicate JobVehicleLogId {r.JobVehicleLogId.Value} in request.");
            }
        }

        var linkedAdditionalLogs = await _repo.GetActiveAdditionalLogIdsAsync(tenantId, existingJob.JobId, ct);
        foreach (var oldLog in existingLogsById.Values)
        {
            if (!requestedLogIds.Contains(oldLog.JobVehicleLogId))
            {
                if (linkedAdditionalLogs.Contains(oldLog.JobVehicleLogId))
                    return ServiceResult<JobDto>.BadRequest($"Cannot remove vehicle log #{oldLog.JobVehicleLogId} because waiting charges are linked to it.");

                if (oldLog.CrewAssignments.Any(c => c.IsSettled))
                    return ServiceResult<JobDto>.Conflict($"Cannot remove vehicle log #{oldLog.JobVehicleLogId} because one or more crew wage assignments are already settled.");
            }
        }

        return null;
    }

    private static (ServiceResult<JobDto>? Error, RateCard? RateCard) ValidateLogRateCard(
        int logNum,
        long customerId,
        UpsertJobVehicleLogRequest logReq,
        JobVehicleLog? matchedExistingLog,
        Vehicle vehicle,
        ImplementAsset? selectedImplement,
        Dictionary<long, RateCard> rateCards)
    {
        if (!logReq.RateCardId.HasValue)
            return (null, null);

        if (!rateCards.TryGetValue(logReq.RateCardId.Value, out var selectedRateCard))
            return (ServiceResult<JobDto>.NotFound($"Rate card {logReq.RateCardId.Value} not found (log #{logNum})."), null);

        var keepingExistingCard = matchedExistingLog?.RateCardId == selectedRateCard.RateCardId;
        if (!selectedRateCard.IsActive && !keepingExistingCard)
            return (ServiceResult<JobDto>.BadRequest($"Rate card '{selectedRateCard.RateCardName}' is inactive (log #{logNum})."), null);

        if (selectedRateCard.ImplementAssetId.HasValue && selectedRateCard.ImplementAssetId.Value != logReq.ImplementAssetId)
            return (ServiceResult<JobDto>.BadRequest($"Rate card '{selectedRateCard.RateCardName}' is for a different implement asset (log #{logNum})."), null);

        if (selectedRateCard.ImplementMasterId.HasValue &&
            (selectedImplement == null || selectedImplement.ImplementMasterId != selectedRateCard.ImplementMasterId.Value))
            return (ServiceResult<JobDto>.BadRequest($"Rate card '{selectedRateCard.RateCardName}' is for a different implement master (log #{logNum})."), null);

        if (selectedRateCard.VehicleId.HasValue && selectedRateCard.VehicleId.Value != logReq.VehicleId)
            return (ServiceResult<JobDto>.BadRequest($"Rate card '{selectedRateCard.RateCardName}' is for a different vehicle (log #{logNum})."), null);

        if (!selectedRateCard.VehicleId.HasValue &&
            !selectedRateCard.ImplementAssetId.HasValue &&
            !selectedRateCard.ImplementMasterId.HasValue &&
            selectedRateCard.VehicleTypeId.HasValue &&
            selectedRateCard.VehicleTypeId.Value != vehicle.VehicleTypeId)
            return (ServiceResult<JobDto>.BadRequest($"Rate card '{selectedRateCard.RateCardName}' does not match vehicle type for {vehicle.VehicleNumber} (log #{logNum})."), null);

        if (selectedRateCard.CustomerId.HasValue && selectedRateCard.CustomerId.Value != customerId)
            return (ServiceResult<JobDto>.BadRequest($"Rate card '{selectedRateCard.RateCardName}' belongs to a different customer contract (log #{logNum})."), null);

        return (null, selectedRateCard);
    }
}
