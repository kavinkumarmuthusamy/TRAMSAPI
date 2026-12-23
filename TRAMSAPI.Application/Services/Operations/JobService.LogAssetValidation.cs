using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public partial class JobService
{
    private async Task<(ServiceResult<JobDto>? Error, Vehicle? Vehicle, ImplementAsset? Implement)> ValidateLogAssetsAndScheduleAsync(
        long tenantId,
        int logNum,
        DateOnly jobStartDate,
        JobStatusType jobStatus,
        UpsertJobVehicleLogRequest logReq,
        Job? existingJob,
        JobVehicleLog? matchedExistingLog,
        HashSet<long>? existingVehicles,
        HashSet<long>? existingImplements,
        Dictionary<long, Vehicle> vehicles,
        Dictionary<long, ImplementAsset> implements,
        List<long> implementIds,
        Dictionary<long, HashSet<long>> compatByVehicleType,
        IReadOnlyList<(long VehicleId, long? ImplementAssetId, DateTime? StartTime, DateTime? EndTime)> inProgressLogs,
        Dictionary<(long VehicleId, DateOnly WorkDate), string> scheduledConflicts,
        List<JobVehicleLog> builtLogs,
        CancellationToken ct)
    {
        if (logReq.EndReading.HasValue && logReq.StartReading.HasValue && logReq.EndReading.Value < logReq.StartReading.Value)
            return (ServiceResult<JobDto>.BadRequest($"Vehicle log #{logNum}: EndReading cannot be less than StartReading."), null, null);

        if (jobStatus == JobStatusType.Completed &&
            logReq.StartReading.HasValue &&
            !logReq.EndReading.HasValue &&
            !(logReq.StartTime.HasValue && logReq.EndTime.HasValue))
            return (ServiceResult<JobDto>.BadRequest($"Vehicle log #{logNum}: EndReading is required when completing a job with a StartReading."), null, null);

        if (logReq.EndTime.HasValue && logReq.StartTime.HasValue && logReq.EndTime.Value < logReq.StartTime.Value)
            return (ServiceResult<JobDto>.BadRequest($"Vehicle log #{logNum}: EndTime cannot be earlier than StartTime."), null, null);

        if (!vehicles.TryGetValue(logReq.VehicleId, out var vehicle))
            return (ServiceResult<JobDto>.NotFound($"Vehicle {logReq.VehicleId} not found (log #{logNum})."), null, null);

        if ((existingVehicles == null || !existingVehicles.Contains(logReq.VehicleId)) &&
            (vehicle.VehicleStatus == Status.Inactive || vehicle.VehicleStatus == Status.Maintenance))
        {
            return (ServiceResult<JobDto>.BadRequest($"Vehicle {vehicle.VehicleNumber} is currently {vehicle.VehicleStatus}."), null, null);
        }

        if (!vehicle.IsImplement && logReq.ImplementAssetId.HasValue)
            return (ServiceResult<JobDto>.BadRequest($"Vehicle {vehicle.VehicleNumber} does not use implements (log #{logNum})."), null, null);

        if (vehicle.IsImplement && !logReq.ImplementAssetId.HasValue)
            return (ServiceResult<JobDto>.BadRequest($"Vehicle {vehicle.VehicleNumber} requires selecting an Implement (log #{logNum})."), null, null);

        ImplementAsset? selectedImplement = null;
        if (logReq.ImplementAssetId.HasValue)
        {
            if (!implements.TryGetValue(logReq.ImplementAssetId.Value, out selectedImplement))
                return (ServiceResult<JobDto>.NotFound($"Implement asset {logReq.ImplementAssetId.Value} not found (log #{logNum})."), null, null);

            if ((existingImplements == null || !existingImplements.Contains(selectedImplement.ImplementAssetId)) &&
                (selectedImplement.Status == Status.Inactive || selectedImplement.Status == Status.Maintenance))
            {
                return (ServiceResult<JobDto>.BadRequest($"Implement {selectedImplement.ImplementCode} is currently {selectedImplement.Status}."), null, null);
            }

            if (!compatByVehicleType.TryGetValue(vehicle.VehicleTypeId, out var allowedImpls))
            {
                allowedImpls = await _repo.GetCompatibleImplementIdsAsync(tenantId, vehicle.VehicleTypeId, implementIds, ct);
                compatByVehicleType[vehicle.VehicleTypeId] = allowedImpls;
            }

            if (!allowedImpls.Contains(selectedImplement.ImplementAssetId))
                return (ServiceResult<JobDto>.BadRequest($"Implement {selectedImplement.ImplementCode} is not compatible with vehicle {vehicle.VehicleNumber}."), null, null);
        }

        if (jobStatus == JobStatusType.In_Progress)
        {
            var conflictErr = ValidateInProgressConflicts(logNum, logReq, vehicle, selectedImplement, inProgressLogs, builtLogs);
            if (conflictErr != null)
                return (conflictErr, null, null);
        }

        if (jobStatus == JobStatusType.Scheduled)
        {
            var scheduleErr = ValidateScheduledConflicts(logNum, jobStartDate, logReq, existingJob, matchedExistingLog, vehicle, scheduledConflicts, builtLogs);
            if (scheduleErr != null)
                return (scheduleErr, null, null);
        }

        return (null, vehicle, selectedImplement);
    }

    private static ServiceResult<JobDto>? ValidateInProgressConflicts(
        int logNum,
        UpsertJobVehicleLogRequest logReq,
        Vehicle vehicle,
        ImplementAsset? selectedImplement,
        IReadOnlyList<(long VehicleId, long? ImplementAssetId, DateTime? StartTime, DateTime? EndTime)> inProgressLogs,
        List<JobVehicleLog> builtLogs)
    {
        var startUtc = logReq.StartTime?.ToUniversalTime();
        var endUtc = logReq.EndTime?.ToUniversalTime();
        var hasStartEnd = startUtc.HasValue && endUtc.HasValue;

        var vehicleConflict = inProgressLogs.Any(l =>
            l.VehicleId == vehicle.VehicleId &&
            (!hasStartEnd || !l.StartTime.HasValue || !l.EndTime.HasValue ||
             (l.StartTime.Value < endUtc!.Value && l.EndTime.Value > startUtc!.Value)));

        if (vehicleConflict)
            return ServiceResult<JobDto>.Conflict($"Vehicle {vehicle.VehicleNumber} is already assigned to another active In-Progress job (log #{logNum}).");

        var implementConflict = logReq.ImplementAssetId.HasValue &&
            inProgressLogs.Any(l =>
                l.ImplementAssetId == logReq.ImplementAssetId.Value &&
                (!hasStartEnd || !l.StartTime.HasValue || !l.EndTime.HasValue ||
                 (l.StartTime.Value < endUtc!.Value && l.EndTime.Value > startUtc!.Value)));

        if (implementConflict && selectedImplement != null)
            return ServiceResult<JobDto>.Conflict($"Implement {selectedImplement.ImplementCode} is already assigned to another active In-Progress job (log #{logNum}).");

        foreach (var prev in builtLogs)
        {
            var timesOverlapOrOpenEnded = prev.StartTime.HasValue && prev.EndTime.HasValue && startUtc.HasValue && endUtc.HasValue
                ? prev.StartTime.Value < endUtc.Value && prev.EndTime.Value > startUtc.Value
                : prev.WorkDate == logReq.WorkDate;

            if (!timesOverlapOrOpenEnded)
                continue;

            if (prev.VehicleId == vehicle.VehicleId)
                return ServiceResult<JobDto>.Conflict($"Vehicle {vehicle.VehicleNumber} cannot be assigned twice in overlapping In-Progress logs (log #{logNum}).");

            if (selectedImplement != null && prev.ImplementAssetId == selectedImplement.ImplementAssetId)
                return ServiceResult<JobDto>.Conflict($"Implement {selectedImplement.ImplementCode} cannot be assigned twice in overlapping In-Progress logs (log #{logNum}).");
        }

        return null;
    }

    private static ServiceResult<JobDto>? ValidateScheduledConflicts(
        int logNum,
        DateOnly jobStartDate,
        UpsertJobVehicleLogRequest logReq,
        Job? existingJob,
        JobVehicleLog? matchedExistingLog,
        Vehicle vehicle,
        Dictionary<(long VehicleId, DateOnly WorkDate), string> scheduledConflicts,
        List<JobVehicleLog> builtLogs)
    {
        var todayUtc = DateOnly.FromDateTime(DateTime.UtcNow);
        var isNewOrChangedScheduledDate =
            (existingJob == null || existingJob.JobStartDate != jobStartDate) &&
            (matchedExistingLog == null || matchedExistingLog.WorkDate != logReq.WorkDate);
        if (isNewOrChangedScheduledDate && (jobStartDate < todayUtc || logReq.WorkDate < todayUtc))
        {
            return ServiceResult<JobDto>.BadRequest(
                $"Vehicle log #{logNum}: Scheduled Date cannot be earlier than today.");
        }

        scheduledConflicts.TryGetValue((vehicle.VehicleId, logReq.WorkDate), out var conflictingJobKey);
        if (!string.IsNullOrWhiteSpace(conflictingJobKey))
        {
            return ServiceResult<JobDto>.Conflict(
                $"Vehicle {vehicle.VehicleNumber} is already scheduled on {logReq.WorkDate:dd MMM yyyy} ({conflictingJobKey}).");
        }

        if (builtLogs.Any(prev => prev.VehicleId == vehicle.VehicleId && prev.WorkDate == logReq.WorkDate))
        {
            return ServiceResult<JobDto>.Conflict(
                $"Vehicle {vehicle.VehicleNumber} is already scheduled on {logReq.WorkDate:dd MMM yyyy} (log #{logNum}).");
        }

        return null;
    }
}
