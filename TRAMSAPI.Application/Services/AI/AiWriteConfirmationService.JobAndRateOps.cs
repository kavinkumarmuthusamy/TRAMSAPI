using System.Globalization;
using System.Text.Json;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public partial class AiWriteConfirmationService
{
    private async Task<ExecutionOutcome> ExecuteJobOrRateToolThroughServicesAsync(
        AiPermissionSnapshot perms,
        string toolName,
        Dictionary<string, object?> args,
        CancellationToken ct)
    {
        switch (toolName.ToLowerInvariant())
        {
            case "create_job":
            {
                var unitInt = (int)(AiSecurityHelper.TryGetLong(args, "UnitType") ?? (long)UnitsType.Hours);
                var statusInt = (int)(AiSecurityHelper.TryGetLong(args, "JobStatus") ?? (long)JobStatusType.Scheduled);
                var crewUserId = AiSecurityHelper.TryGetLong(args, "CrewUserId");
                var crewRoleId = AiSecurityHelper.TryGetLong(args, "CrewRoleId") ?? 4L;
                var startDate = AiSecurityHelper.TryGetDateOnly(args, "JobStartDate") ?? DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5.5));
                var endDate = AiSecurityHelper.TryGetDateOnly(args, "JobEndDate");
                var dayCount = Math.Clamp((int)(AiSecurityHelper.TryGetLong(args, "DayCount") ?? (endDate.HasValue && endDate.Value >= startDate ? endDate.Value.DayNumber - startDate.DayNumber + 1 : 1)), 1, 31);
                var vehicleId = AiSecurityHelper.TryGetLong(args, "VehicleId") ?? 0;
                var implementId = AiSecurityHelper.TryGetLong(args, "ImplementAssetId");
                var rateCardId = AiSecurityHelper.TryGetLong(args, "RateCardId");
                var quantity = AiSecurityHelper.TryGetDecimal(args, "Quantity") ?? 0m;
                var ratePerUnit = AiSecurityHelper.TryGetDecimal(args, "RatePerUnit") ?? 0m;
                var desc = AiSecurityHelper.TryGetString(args, "BillingDescription");
                var resolvedUnit = Enum.IsDefined(typeof(UnitsType), unitInt) ? (UnitsType)unitInt : UnitsType.Hours;

                var logs = new List<UpsertJobVehicleLogRequest>(dayCount);
                for (var d = 0; d < dayCount; d++)
                {
                    var log = new UpsertJobVehicleLogRequest
                    {
                        WorkDate = startDate.AddDays(d),
                        VehicleId = vehicleId,
                        ImplementAssetId = implementId,
                        RateCardId = rateCardId,
                        StartReading = d == 0 ? AiSecurityHelper.TryGetDecimal(args, "StartReading") : null,
                        EndReading = d == dayCount - 1 ? AiSecurityHelper.TryGetDecimal(args, "EndReading") : null,
                        BillingItems = new List<UpsertJobBillingItemRequest>
                        {
                            new()
                            {
                                ChargeType = ChargeType.Base_Vehicle_Charge,
                                UnitType = resolvedUnit,
                                Quantity = quantity,
                                RatePerUnit = ratePerUnit,
                                Description = desc
                            }
                        }
                    };
                    if (crewUserId.HasValue && crewUserId.Value > 0)
                    {
                        log.CrewAssignments.Add(new UpsertJobCrewAssignmentRequest
                        {
                            UserId = crewUserId.Value,
                            RoleId = crewRoleId
                        });
                    }
                    logs.Add(log);
                }

                var r = await _jobService.CreateAsync(perms.TenantId, perms.UserId, new CreateJobRequest
                {
                    TenantId = perms.TenantId,
                    CustomerId = AiSecurityHelper.TryGetLong(args, "CustomerId") ?? 0,
                    JobStartDate = startDate,
                    JobEndDate = endDate ?? (dayCount > 1 ? startDate.AddDays(dayCount - 1) : null),
                    WorkLocation = AiSecurityHelper.TryGetString(args, "WorkLocation"),
                    JobStatus = Enum.IsDefined(typeof(JobStatusType), statusInt) ? (JobStatusType)statusInt : JobStatusType.Scheduled,
                    Notes = AiSecurityHelper.TryGetString(args, "Notes"),
                    VehicleLogs = logs
                }, ct);
                return new(r.Success, r.ErrorType, r.Message, r.Data?.JobId, r.Data, r.Errors);
            }

            case "update_job":
            {
                var jobId = AiSecurityHelper.TryGetLong(args, "JobId") ?? 0;
                var existingJob = await _jobService.GetByIdAsync(perms.TenantId, jobId, ct);
                if (!existingJob.Success || existingJob.Data == null)
                    return new(false, existingJob.ErrorType, existingJob.Message, jobId, null, existingJob.Errors);

                var j = existingJob.Data;
                var statusInt = (int)(AiSecurityHelper.TryGetLong(args, "JobStatus") ?? (long)j.JobStatus);
                var qtyOverride = AiSecurityHelper.TryGetDecimal(args, "Quantity");
                var rateOverride = AiSecurityHelper.TryGetDecimal(args, "RatePerUnit");
                var unitIntArg = AiSecurityHelper.TryGetLong(args, "UnitType");
                var startReadArg = AiSecurityHelper.TryGetDecimal(args, "StartReading");
                var endReadArg = AiSecurityHelper.TryGetDecimal(args, "EndReading");

                var logs = j.VehicleLogs.Select((l, idx) =>
                {
                    var isTargetLog = idx == j.VehicleLogs.Count - 1;
                    return new UpsertJobVehicleLogRequest
                    {
                        JobVehicleLogId = l.JobVehicleLogId,
                        WorkDate = l.WorkDate,
                        VehicleId = l.VehicleId,
                        ImplementAssetId = l.ImplementAssetId,
                        RateCardId = l.RateCardId,
                        StartReading = isTargetLog && startReadArg.HasValue ? startReadArg : l.StartReading,
                        EndReading = isTargetLog && endReadArg.HasValue ? endReadArg : l.EndReading,
                        StartTime = l.StartTime,
                        EndTime = l.EndTime,
                        Remarks = l.Remarks,
                        BillingItems = l.BillingItems.Select((b, bIdx) => new UpsertJobBillingItemRequest
                        {
                            JobBillingItemId = b.JobBillingItemId,
                            ChargeType = b.ChargeType,
                            UnitType = isTargetLog && bIdx == 0 && unitIntArg.HasValue && Enum.IsDefined(typeof(UnitsType), (int)unitIntArg.Value)
                                ? (UnitsType)unitIntArg.Value
                                : b.UnitType,
                            Quantity = isTargetLog && bIdx == 0 && qtyOverride.HasValue ? qtyOverride.Value : b.Quantity,
                            RatePerUnit = isTargetLog && bIdx == 0 && rateOverride.HasValue ? rateOverride.Value : b.RatePerUnit,
                            Description = b.Description
                        }).ToList(),
                        WaitingCharges = l.WaitingCharges.Select(w => new UpsertJobWaitingChargeRequest
                        {
                            WaitingId = w.WaitingId,
                            WaitingStartTime = w.WaitingStartTime,
                            WaitingEndTime = w.WaitingEndTime,
                            Amount = w.Amount,
                            Reason = w.Reason
                        }).ToList(),
                        CrewAssignments = l.CrewAssignments.Select(c => new UpsertJobCrewAssignmentRequest
                        {
                            JobCrewId = c.JobCrewId,
                            UserId = c.UserId,
                            RoleId = c.RoleId,
                            SalaryConfigId = c.SalaryConfigId,
                            EarnedAmount = c.EarnedAmount,
                            BataAllowance = c.BataAllowance
                        }).ToList()
                    };
                }).ToList();

                if (args.TryGetValue("AddedWorkDates", out var rawAdded) && rawAdded is JsonElement addedEl && addedEl.ValueKind == JsonValueKind.Array)
                {
                    var addUnitInt = (int)(AiSecurityHelper.TryGetLong(args, "AddedUnitType") ?? (long)UnitsType.Hours);
                    var addUnit = Enum.IsDefined(typeof(UnitsType), addUnitInt) ? (UnitsType)addUnitInt : UnitsType.Hours;
                    var addQty = AiSecurityHelper.TryGetDecimal(args, "AddedQuantity") ?? 1m;
                    var addRate = AiSecurityHelper.TryGetDecimal(args, "AddedRatePerUnit") ?? 0m;
                    var addVeh = AiSecurityHelper.TryGetLong(args, "TemplateVehicleId") ?? (j.VehicleLogs.LastOrDefault()?.VehicleId ?? 0);
                    var addImp = AiSecurityHelper.TryGetLong(args, "TemplateImplementAssetId");
                    var addRc = AiSecurityHelper.TryGetLong(args, "TemplateRateCardId");
                    var addCrew = AiSecurityHelper.TryGetLong(args, "OverrideCrewUserId")
                                  ?? j.VehicleLogs.LastOrDefault()?.CrewAssignments.FirstOrDefault()?.UserId;
                    var addCrewRole = AiSecurityHelper.TryGetLong(args, "OverrideCrewRoleId")
                                      ?? (j.VehicleLogs.LastOrDefault()?.CrewAssignments.FirstOrDefault()?.RoleId ?? 4L);

                    foreach (var dEl in addedEl.EnumerateArray())
                    {
                        if (dEl.ValueKind != JsonValueKind.String) continue;
                        if (!DateOnly.TryParse(dEl.GetString(), CultureInfo.InvariantCulture, out var newDate)) continue;
                        if (logs.Any(x => x.WorkDate == newDate && x.VehicleId == addVeh)) continue;

                        var newLog = new UpsertJobVehicleLogRequest
                        {
                            WorkDate = newDate,
                            VehicleId = addVeh,
                            ImplementAssetId = addImp,
                            RateCardId = addRc,
                            BillingItems = new List<UpsertJobBillingItemRequest>
                            {
                                new()
                                {
                                    ChargeType = ChargeType.Base_Vehicle_Charge,
                                    UnitType = addUnit,
                                    Quantity = addQty,
                                    RatePerUnit = addRate,
                                    Description = $"{addUnit} billing via TRAMS AI"
                                }
                            }
                        };
                        if (addCrew is > 0)
                        {
                            newLog.CrewAssignments.Add(new UpsertJobCrewAssignmentRequest
                            {
                                UserId = addCrew.Value,
                                RoleId = addCrewRole
                            });
                        }
                        logs.Add(newLog);
                    }
                }

                var r = await _jobService.UpdateAsync(perms.TenantId, jobId, perms.UserId, new UpdateJobRequest
                {
                    CustomerId = j.CustomerId,
                    JobStartDate = AiSecurityHelper.TryGetDateOnly(args, "JobStartDate") ?? j.JobStartDate,
                    JobEndDate = AiSecurityHelper.TryGetDateOnly(args, "JobEndDate") ?? j.JobEndDate,
                    WorkLocation = AiSecurityHelper.TryGetString(args, "WorkLocation") ?? j.WorkLocation,
                    JobStatus = Enum.IsDefined(typeof(JobStatusType), statusInt) ? (JobStatusType)statusInt : j.JobStatus,
                    Notes = AiSecurityHelper.TryGetString(args, "Notes") ?? j.Notes,
                    VehicleLogs = logs
                }, ct);
                return new(r.Success, r.ErrorType, r.Message, jobId, r.Data, r.Errors);
            }

            case "create_rate_card":
            {
                var items = new List<UpsertRateCardItemRequest>();
                if (args.TryGetValue("Items", out var rawItemsObj) &&
                    rawItemsObj is JsonElement itemsEl &&
                    itemsEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in itemsEl.EnumerateArray())
                    {
                        if (el.ValueKind != JsonValueKind.Object) continue;
                        var itemDict = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                        foreach (var prop in el.EnumerateObject())
                            itemDict[prop.Name] = prop.Value;

                        var uInt = (int)(AiSecurityHelper.TryGetLong(itemDict, "UnitType") ?? (long)UnitsType.Hours);
                        var cInt = (int)(AiSecurityHelper.TryGetLong(itemDict, "ChargeType") ?? (long)ChargeType.Base_Vehicle_Charge);
                        var uRate = AiSecurityHelper.TryGetDecimal(itemDict, "UnitRate") ?? 0m;
                        if (uRate > 0)
                        {
                            items.Add(new UpsertRateCardItemRequest
                            {
                                ChargeType = Enum.IsDefined(typeof(ChargeType), cInt) ? (ChargeType)cInt : ChargeType.Base_Vehicle_Charge,
                                UnitType = Enum.IsDefined(typeof(UnitsType), uInt) ? (UnitsType)uInt : UnitsType.Hours,
                                UnitRate = uRate,
                                MinUnits = AiSecurityHelper.TryGetDecimal(itemDict, "MinUnits") ?? 0m,
                                IsMandatory = items.Count == 0
                            });
                        }
                    }
                }

                if (items.Count == 0)
                {
                    var unitInt = (int)(AiSecurityHelper.TryGetLong(args, "UnitType") ?? (long)UnitsType.Hours);
                    var chargeInt = (int)(AiSecurityHelper.TryGetLong(args, "ChargeType") ?? (long)ChargeType.Base_Vehicle_Charge);
                    items.Add(new UpsertRateCardItemRequest
                    {
                        ChargeType = Enum.IsDefined(typeof(ChargeType), chargeInt) ? (ChargeType)chargeInt : ChargeType.Base_Vehicle_Charge,
                        UnitType = Enum.IsDefined(typeof(UnitsType), unitInt) ? (UnitsType)unitInt : UnitsType.Hours,
                        UnitRate = AiSecurityHelper.TryGetDecimal(args, "RatePerUnit") ?? 0m,
                        MinUnits = AiSecurityHelper.TryGetDecimal(args, "MinUnits") ?? 0m,
                        IsMandatory = true
                    });
                }

                var r = await _rateCardService.CreateAsync(perms.TenantId, perms.UserId, new CreateRateCardRequest
                {
                    TenantId = perms.TenantId,
                    RateCardName = AiSecurityHelper.TryGetString(args, "RateCardName") ?? "Rate Card",
                    VehicleTypeId = AiSecurityHelper.TryGetLong(args, "VehicleTypeId"),
                    VehicleId = AiSecurityHelper.TryGetLong(args, "VehicleId"),
                    ImplementMasterId = AiSecurityHelper.TryGetLong(args, "ImplementMasterId"),
                    ImplementAssetId = AiSecurityHelper.TryGetLong(args, "ImplementAssetId"),
                    CustomerId = AiSecurityHelper.TryGetLong(args, "CustomerId"),
                    WaitingChargePerHour = AiSecurityHelper.TryGetDecimal(args, "WaitingChargePerHour"),
                    IsActive = true,
                    Description = AiSecurityHelper.TryGetString(args, "Description"),
                    Items = items
                }, ct);
                return new(r.Success, r.ErrorType, r.Message, r.Data?.RateCardId, r.Data, r.Errors);
            }

            default:
                return await ExecuteExtendedToolThroughServicesAsync(perms, toolName, args, ct);
        }
    }
}
