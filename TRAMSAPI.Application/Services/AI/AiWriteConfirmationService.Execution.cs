using TRAMSAPI.Application.DTOs;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Expenses;
using TRAMSAPI.Application.DTOs.Financials;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Application.DTOs.VehicleMaintenanceRecords;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public partial class AiWriteConfirmationService
{
    private sealed record ExecutionOutcome(
        bool IsSuccess,
        ServiceErrorType ErrorType,
        string? Message,
        long? EntityId,
        object? Data,
        IReadOnlyList<string>? Errors);

    private async Task<ExecutionOutcome> ExecuteToolThroughServicesAsync(
        AiPermissionSnapshot perms,
        string toolName,
        Dictionary<string, object?> args,
        CancellationToken ct)
    {
        switch (toolName.ToLowerInvariant())
        {
            case "create_expense":
            {
                var r = await _expenseService.CreateAsync(new CreateExpenseRequestDto
                {
                    ExpenseCategoryId = AiSecurityHelper.TryGetLong(args, "ExpenseCategoryId") ?? 0,
                    IsForVehicle = AiSecurityHelper.TryGetBool(args, "IsForVehicle") ?? false,
                    VehicleId = AiSecurityHelper.TryGetLong(args, "VehicleId"),
                    ExpenseDate = AiSecurityHelper.TryGetDateOnly(args, "ExpenseDate") ?? DateOnly.FromDateTime(DateTime.UtcNow),
                    Title = AiSecurityHelper.TryGetString(args, "Title") ?? "Expense",
                    Amount = AiSecurityHelper.TryGetDecimal(args, "Amount") ?? 0,
                    PaymentMode = AiSecurityHelper.TryGetString(args, "PaymentMode") ?? "Cash",
                    VendorName = AiSecurityHelper.TryGetString(args, "VendorName"),
                    BillNumber = AiSecurityHelper.TryGetString(args, "BillNumber"),
                    Description = AiSecurityHelper.TryGetString(args, "Description")
                });
                return new(r.Success, r.ErrorType, r.Message, r.Data?.ExpenseId, r.Data, r.Errors);
            }

            case "update_expense":
            {
                var id = AiSecurityHelper.TryGetLong(args, "ExpenseId") ?? 0;
                var r = await _expenseService.UpdateAsync(id, new UpdateExpenseRequestDto
                {
                    ExpenseCategoryId = AiSecurityHelper.TryGetLong(args, "ExpenseCategoryId") ?? 0,
                    IsForVehicle = AiSecurityHelper.TryGetBool(args, "IsForVehicle") ?? false,
                    VehicleId = AiSecurityHelper.TryGetLong(args, "VehicleId"),
                    ImplementAssetId = AiSecurityHelper.TryGetLong(args, "ImplementAssetId"),
                    VehicleMaintenanceRecordId = AiSecurityHelper.TryGetLong(args, "VehicleMaintenanceRecordId"),
                    ExpenseDate = AiSecurityHelper.TryGetDateOnly(args, "ExpenseDate") ?? DateOnly.FromDateTime(DateTime.UtcNow),
                    Title = AiSecurityHelper.TryGetString(args, "Title") ?? "Expense",
                    Amount = AiSecurityHelper.TryGetDecimal(args, "Amount") ?? 0,
                    PaymentMode = AiSecurityHelper.TryGetString(args, "PaymentMode") ?? "Cash",
                    VendorName = AiSecurityHelper.TryGetString(args, "VendorName"),
                    BillNumber = AiSecurityHelper.TryGetString(args, "BillNumber"),
                    BillImageUrl = AiSecurityHelper.TryGetString(args, "BillImageUrl"),
                    Description = AiSecurityHelper.TryGetString(args, "Description")
                });
                return new(r.Success, r.ErrorType, r.Message, r.Data?.ExpenseId ?? id, r.Data, r.Errors);
            }

            case "delete_expense":
            {
                var id = AiSecurityHelper.TryGetLong(args, "ExpenseId") ?? 0;
                var r = await _expenseService.DeleteAsync(id);
                return new(r.Success, r.ErrorType, r.Message, id, r.Data, r.Errors);
            }

            case "update_vehicle_meter_reading":
            {
                var vid = AiSecurityHelper.TryGetLong(args, "VehicleId") ?? 0;
                var existing = await _vehicleService.GetByIdAsync(vid, perms.TenantId);
                if (!existing.Success || existing.Data == null)
                    return new(false, existing.ErrorType, existing.Message, vid, null, existing.Errors);

                var v = existing.Data;
                var r = await _vehicleService.UpdateAsync(vid, perms.TenantId, new UpdateVehicleDto
                {
                    VehicleTypeId = v.VehicleTypeId,
                    VehicleBrandId = v.VehicleBrandId,
                    FuelTypeId = v.FuelTypeId,
                    VehicleNumber = v.VehicleNumber,
                    ModelName = v.ModelName,
                    ManufacturingYear = v.ManufacturingYear,
                    PurchaseDate = v.PurchaseDate,
                    PurchasePrice = v.PurchasePrice,
                    CurrentKilometers = AiSecurityHelper.TryGetDecimal(args, "CurrentKilometers"),
                    TopSpeed = v.TopSpeed,
                    IsImplement = v.IsImplement,
                    OwnershipType = v.OwnershipType,
                    VehicleStatus = v.VehicleStatus,
                    ImageUrl = v.ImageUrl,
                    RcBookUrl = v.RcBookUrl,
                    InsuranceUrl = v.InsuranceUrl,
                    FitnessCertUrl = v.FitnessCertUrl,
                    PermitUrl = v.PermitUrl,
                    Description = v.Description,
                    UpdatedBy = perms.UserId
                });
                return new(r.Success, r.ErrorType, r.Message, vid, r.Data, r.Errors);
            }

            case "create_maintenance_reading":
            {
                var r = await _maintenanceService.CreateAsync(new CreateVehicleMaintenanceRecordRequest
                {
                    TenantId = perms.TenantId,
                    VehicleId = AiSecurityHelper.TryGetLong(args, "VehicleId"),
                    MaintenanceTypeId = AiSecurityHelper.TryGetLong(args, "MaintenanceTypeId") ?? 0,
                    ServiceDate = AiSecurityHelper.TryGetDateOnly(args, "ServiceDate") ?? DateOnly.FromDateTime(DateTime.UtcNow),
                    ServiceReading = AiSecurityHelper.TryGetDecimal(args, "ServiceReading"),
                    NextServiceReading = AiSecurityHelper.TryGetDecimal(args, "NextServiceReading"),
                    ServiceProviderName = AiSecurityHelper.TryGetString(args, "ServiceProviderName"),
                    Description = AiSecurityHelper.TryGetString(args, "Description"),
                    CreatedBy = perms.UserId
                }, cancellationToken: ct);
                return new(r.Success, r.ErrorType, r.Message, r.Data?.VehicleMaintenanceRecordId, r.Data, r.Errors);
            }

            case "record_job_payment":
            {
                var stStr = AiSecurityHelper.TryGetString(args, "SettlementStatus") ?? "Partially_Paid";
                var parsedStatus = Enum.TryParse<SettlementType>(stStr, true, out var st) ? st : SettlementType.Partially_Paid;
                var r = await _paymentService.CreateAsync(perms.TenantId, perms.UserId, new CreateJobPaymentRequest
                {
                    TenantId = perms.TenantId,
                    JobId = AiSecurityHelper.TryGetLong(args, "JobId"),
                    JobKey = AiSecurityHelper.TryGetString(args, "JobKey"),
                    CollectedAmount = AiSecurityHelper.TryGetDecimal(args, "CollectedAmount") ?? 0,
                    Discount = AiSecurityHelper.TryGetDecimal(args, "Discount"),
                    PaymentType = AiSecurityHelper.TryGetString(args, "PaymentType"),
                    SettlementStatus = parsedStatus
                }, ct);
                return new(r.Success, r.ErrorType, r.Message, r.Data?.JobPaymentId, r.Data, r.Errors);
            }

            case "settle_crew_payout":
            {
                var txInt = AiSecurityHelper.TryGetLong(args, "TransactionType") ?? (long)TransactionType.Salary;
                var r = await _tallyService.CreateAsync(perms.TenantId, perms.UserId, new CreateAmountTallyRequest
                {
                    TenantId = perms.TenantId,
                    UserId = AiSecurityHelper.TryGetLong(args, "UserId") ?? 0,
                    JobCrewId = AiSecurityHelper.TryGetLong(args, "JobCrewId"),
                    Amount = AiSecurityHelper.TryGetDecimal(args, "Amount") ?? 0,
                    Incentive = AiSecurityHelper.TryGetDecimal(args, "Incentive"),
                    TransactionType = (TransactionType)txInt
                }, ct);
                return new(r.Success, r.ErrorType, r.Message, r.Data?.AmountTallyId, r.Data, r.Errors);
            }

            case "update_job_status":
            {
                var jobId = AiSecurityHelper.TryGetLong(args, "JobId") ?? 0;
                var existingJob = await _jobService.GetByIdAsync(perms.TenantId, jobId, ct);
                if (!existingJob.Success || existingJob.Data == null)
                    return new(false, existingJob.ErrorType, existingJob.Message, jobId, null, existingJob.Errors);

                var j = existingJob.Data;
                var statusInt = AiSecurityHelper.TryGetLong(args, "JobStatus") ?? (long)j.JobStatus;
                var logs = j.VehicleLogs.Select(l => new UpsertJobVehicleLogRequest
                {
                    JobVehicleLogId = l.JobVehicleLogId,
                    WorkDate = l.WorkDate,
                    VehicleId = l.VehicleId,
                    ImplementAssetId = l.ImplementAssetId,
                    RateCardId = l.RateCardId,
                    StartReading = l.StartReading,
                    EndReading = l.EndReading,
                    StartTime = l.StartTime,
                    EndTime = l.EndTime,
                    Remarks = l.Remarks,
                    BillingItems = l.BillingItems.Select(b => new UpsertJobBillingItemRequest
                    {
                        JobBillingItemId = b.JobBillingItemId,
                        ChargeType = b.ChargeType,
                        UnitType = b.UnitType,
                        Quantity = b.Quantity,
                        RatePerUnit = b.RatePerUnit,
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
                }).ToList();

                var r = await _jobService.UpdateAsync(perms.TenantId, jobId, perms.UserId, new UpdateJobRequest
                {
                    CustomerId = j.CustomerId,
                    JobStartDate = j.JobStartDate,
                    JobEndDate = j.JobEndDate,
                    WorkLocation = j.WorkLocation,
                    JobStatus = (JobStatusType)statusInt,
                    Notes = j.Notes,
                    VehicleLogs = logs
                }, ct);
                return new(r.Success, r.ErrorType, r.Message, jobId, r.Data, r.Errors);
            }

            case "create_job":
            {
                var unitInt = (int)(AiSecurityHelper.TryGetLong(args, "UnitType") ?? (long)UnitsType.Hours);
                var statusInt = (int)(AiSecurityHelper.TryGetLong(args, "JobStatus") ?? (long)JobStatusType.Scheduled);
                var crewUserId = AiSecurityHelper.TryGetLong(args, "CrewUserId");
                var crewRoleId = AiSecurityHelper.TryGetLong(args, "CrewRoleId") ?? 4L;
                var startDate = AiSecurityHelper.TryGetDateOnly(args, "JobStartDate") ?? DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5.5));

                var log = new UpsertJobVehicleLogRequest
                {
                    WorkDate = startDate,
                    VehicleId = AiSecurityHelper.TryGetLong(args, "VehicleId") ?? 0,
                    ImplementAssetId = AiSecurityHelper.TryGetLong(args, "ImplementAssetId"),
                    RateCardId = AiSecurityHelper.TryGetLong(args, "RateCardId"),
                    StartReading = AiSecurityHelper.TryGetDecimal(args, "StartReading"),
                    EndReading = AiSecurityHelper.TryGetDecimal(args, "EndReading"),
                    BillingItems = new List<UpsertJobBillingItemRequest>
                    {
                        new()
                        {
                            ChargeType = ChargeType.Base_Vehicle_Charge,
                            UnitType = Enum.IsDefined(typeof(UnitsType), unitInt) ? (UnitsType)unitInt : UnitsType.Hours,
                            Quantity = AiSecurityHelper.TryGetDecimal(args, "Quantity") ?? 0m,
                            RatePerUnit = AiSecurityHelper.TryGetDecimal(args, "RatePerUnit") ?? 0m,
                            Description = AiSecurityHelper.TryGetString(args, "BillingDescription")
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

                var r = await _jobService.CreateAsync(perms.TenantId, perms.UserId, new CreateJobRequest
                {
                    TenantId = perms.TenantId,
                    CustomerId = AiSecurityHelper.TryGetLong(args, "CustomerId") ?? 0,
                    JobStartDate = startDate,
                    WorkLocation = AiSecurityHelper.TryGetString(args, "WorkLocation"),
                    JobStatus = Enum.IsDefined(typeof(JobStatusType), statusInt) ? (JobStatusType)statusInt : JobStatusType.Scheduled,
                    Notes = AiSecurityHelper.TryGetString(args, "Notes"),
                    VehicleLogs = new List<UpsertJobVehicleLogRequest> { log }
                }, ct);
                return new(r.Success, r.ErrorType, r.Message, r.Data?.JobId, r.Data, r.Errors);
            }

            case "create_rate_card":
            {
                var unitInt = (int)(AiSecurityHelper.TryGetLong(args, "UnitType") ?? (long)UnitsType.Hours);
                var chargeInt = (int)(AiSecurityHelper.TryGetLong(args, "ChargeType") ?? (long)ChargeType.Base_Vehicle_Charge);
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
                    Items = new List<UpsertRateCardItemRequest>
                    {
                        new()
                        {
                            ChargeType = Enum.IsDefined(typeof(ChargeType), chargeInt) ? (ChargeType)chargeInt : ChargeType.Base_Vehicle_Charge,
                            UnitType = Enum.IsDefined(typeof(UnitsType), unitInt) ? (UnitsType)unitInt : UnitsType.Hours,
                            UnitRate = AiSecurityHelper.TryGetDecimal(args, "RatePerUnit") ?? 0m,
                            MinUnits = AiSecurityHelper.TryGetDecimal(args, "MinUnits") ?? 0m,
                            IsMandatory = true
                        }
                    }
                }, ct);
                return new(r.Success, r.ErrorType, r.Message, r.Data?.RateCardId, r.Data, r.Errors);
            }

            default:
                return await ExecuteExtendedToolThroughServicesAsync(perms, toolName, args, ct);
        }
    }
}
