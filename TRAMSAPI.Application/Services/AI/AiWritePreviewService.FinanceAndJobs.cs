using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public partial class AiWritePreviewService
{
    private async Task<AiWritePreviewOutcome> PrepareRecordJobPaymentAsync(
        AiPermissionSnapshot permissions, long convId, AiToolDescriptor tool, Dictionary<string, object?> args, CancellationToken ct)
    {
        var jobId = AiSecurityHelper.TryGetLong(args, "jobId");
        var jobKey = AiSecurityHelper.TryGetString(args, "jobKey");
        var customerName = AiSecurityHelper.TryGetString(args, "customerName");
        var collected = AiSecurityHelper.TryGetDecimal(args, "collectedAmount") ?? 0m;
        var discount = AiSecurityHelper.TryGetDecimal(args, "discount");
        var paymentType = AiSecurityHelper.TryGetString(args, "paymentType") ?? "Cash";
        var settlementArg = AiSecurityHelper.TryGetString(args, "settlementStatus");

        if (collected < 0m || (discount ?? 0m) < 0m)
            return ValidationError("Collected amount and discount cannot be negative.");

        if (ValidateLength(paymentType, 100, "Payment method") is { } ptLenErr)
            return ValidationError(ptLenErr);

        if (!TryParseStrictEnum<SettlementType>(settlementArg, SettlementType.Partially_Paid, out var settlementStatus))
            return ValidationError("Invalid settlement status. Use Partially_Paid or Fully_Paid.");

        if (collected <= 0m && (discount ?? 0m) <= 0m)
            return new AiWritePreviewOutcome(
                false,
                false,
                true,
                "To record a job payment in TRAMS, please provide:\n\n" +
                "1. **Job Key or Customer Name** (e.g., JOB-0001 or Sample Client)\n" +
                "2. **Collected Amount (INR)** *(e.g., 5000)*\n" +
                "3. **Payment Method** *(Cash, UPI, Bank Transfer, Card, Cheque)*\n" +
                "4. **Settlement Status** *(Partially_Paid or Fully_Paid; optional discount)*",
                null,
                new());

        var searchTerm = !string.IsNullOrWhiteSpace(jobKey) ? jobKey : customerName;
        if (!jobId.HasValue && !string.IsNullOrWhiteSpace(searchTerm))
        {
            var res = await _jobService.GetAllAsync(permissions.TenantId, new JobFilterDto { TenantId = permissions.TenantId, Search = searchTerm, PageSize = 8 }, ct);
            var matches = (res.Data?.Items ?? Array.Empty<JobDto>()).Where(j => j.JobStatus != JobStatusType.Cancelled).ToList();
            if (matches.Count > 1)
            {
                return new AiWritePreviewOutcome(false, false, true, "Multiple matching jobs found. Select which job receives this payment:", null,
                    matches.Select(j => new AiClarificationOptionDto
                    {
                        Label = $"{j.JobKey} - {j.CustomerName ?? "Client"} (Balance ₹{j.BalanceAmount:N2})",
                        Value = $"Record ₹{collected:0.##} {paymentType} payment for jobId {j.JobId} ({j.JobKey})"
                    }).ToList());
            }
            jobId = matches.FirstOrDefault()?.JobId;
        }
        if (!jobId.HasValue)
            return new AiWritePreviewOutcome(false, false, true, "Which Job Order (e.g. JOB-0005) or Customer should receive this payment?", null, new());

        var jobRes = await _jobService.GetByIdAsync(permissions.TenantId, jobId.Value, ct);
        if (!jobRes.Success || jobRes.Data == null)
            return new AiWritePreviewOutcome(false, false, false, $"Job #{jobId.Value} not found.", null, new());

        var job = jobRes.Data;
        if (job.JobStatus == JobStatusType.Cancelled)
            return ValidationError($"Cannot record payments for cancelled job {job.JobKey}.");

        var discountAmt = discount ?? 0m;
        var applied = collected + discountAmt;
        if (job.BalanceAmount <= 0.01m)
            return ValidationError($"Job {job.JobKey} is already fully settled (remaining balance ₹0.00).");

        if (applied > job.BalanceAmount + 0.01m)
            return ValidationError($"Collected + discount (₹{applied:N2}) exceeds the remaining balance due (₹{job.BalanceAmount:N2}) on {job.JobKey}.");

        if (string.IsNullOrWhiteSpace(settlementArg) && applied >= job.BalanceAmount - 0.01m)
            settlementStatus = SettlementType.Fully_Paid;

        var payload = new
        {
            JobId = job.JobId,
            JobKey = job.JobKey,
            CollectedAmount = collected,
            Discount = discount,
            PaymentType = paymentType.Trim(),
            SettlementStatus = settlementStatus.ToString()
        };

        var changes = new List<AiFieldDiffDto>
        {
            new() { Field = "Job / Customer", Before = job.JobKey, After = $"{job.JobKey} ({job.CustomerName ?? "Client"})" },
            new() { Field = "Job Paid Amount", Before = $"₹{job.PaidAmount:N2}", After = $"₹{job.PaidAmount + collected:N2}" },
            new() { Field = "Remaining Balance", Before = $"₹{job.BalanceAmount:N2}", After = $"₹{Math.Max(0m, job.BalanceAmount - applied):N2}" },
            new() { Field = "Settlement", Before = "-", After = settlementStatus.ToString().Replace('_', ' ') },
            new() { Field = "Payment Method", Before = "-", After = paymentType.Trim() }
        };
        if (discountAmt > 0m)
            changes.Add(new() { Field = "Discount", Before = "-", After = $"₹{discountAmt:N2}" });

        return await PersistProposalAsync(
            permissions, convId, tool, "Job", job.JobId, job.JobKey,
            $"Record ₹{collected:N2} payment for {job.JobKey} ({job.CustomerName})", payload, changes, ct);
    }

    private async Task<AiWritePreviewOutcome> PrepareCrewPayoutAsync(
        AiPermissionSnapshot permissions, long convId, AiToolDescriptor tool, Dictionary<string, object?> args, CancellationToken ct)
    {
        var userId = AiSecurityHelper.TryGetLong(args, "userId") ?? 0;
        var crewNameArg = AiSecurityHelper.TryGetString(args, "crewName");
        var jobCrewId = AiSecurityHelper.TryGetLong(args, "jobCrewId");
        var amount = AiSecurityHelper.TryGetDecimal(args, "amount") ?? 0m;
        var incentive = AiSecurityHelper.TryGetDecimal(args, "incentive");
        var txArg = AiSecurityHelper.TryGetString(args, "transactionType");

        if (incentive is < 0m)
            return ValidationError("Incentive / bata cannot be negative.");

        if (!TryParseStrictEnum<TransactionType>(txArg, TransactionType.Salary, out var txType))
            return ValidationError("Invalid transaction type. Use Salary, Bonus, Withdrawal, or Fine.");

        if (amount < 0.01m)
            return new AiWritePreviewOutcome(
                false,
                false,
                true,
                "To record a crew salary / wage payout, please provide:\n\n" +
                "1. **Driver / Loader / Staff Name** (e.g., Ravi or Mani)\n" +
                "2. **Transaction Type** *(Salary, Bonus, Withdrawal, or Fine)*\n" +
                "3. **Amount (INR)** *(at least ₹0.01, e.g., 1500)*\n" +
                "4. **Incentive / Bata (INR)** *(optional, >= 0, e.g., 200)*",
                null,
                new());

        var resolvedCrewName = crewNameArg;
        if (userId <= 0 && !string.IsNullOrWhiteSpace(crewNameArg))
        {
            var crewRes = await _jobService.GetCrewCandidatesAsync(permissions.TenantId, crewNameArg, ct);
            var matches = crewRes.Data ?? Array.Empty<CrewCandidateDropdownDto>();
            if (matches.Count > 1)
            {
                return new AiWritePreviewOutcome(false, false, true, "Multiple drivers / crew matched. Select the person:", null,
                    matches.Select(c => new AiClarificationOptionDto
                    {
                        Label = $"{c.Name} ({string.Join(", ", c.Roles)})",
                        Value = $"Settle {txType} payout ₹{amount:0.##} for userId {c.UserId} ({c.Name})"
                    }).ToList());
            }
            if (matches.Count == 1)
            {
                userId = matches[0].UserId;
                resolvedCrewName = matches[0].Name;
            }
        }

        if (userId <= 0)
            return new AiWritePreviewOutcome(false, false, true, "Which driver or crew member should receive this payout?", null, new());

        if (jobCrewId.HasValue && jobCrewId.Value > 0)
        {
            var unsettled = await _tallyService.GetUnsettledCrewAsync(permissions.TenantId, userId, ct);
            var matchedCrew = unsettled.Data?.FirstOrDefault(c => c.JobCrewId == jobCrewId.Value);
            if (matchedCrew == null)
                return ValidationError($"Crew assignment #{jobCrewId.Value} is not pending settlement or belongs to another staff user.");
        }

        var payload = new
        {
            UserId = userId,
            JobCrewId = jobCrewId,
            Amount = amount,
            Incentive = incentive,
            TransactionType = (int)txType
        };

        var crewLabel = string.IsNullOrWhiteSpace(resolvedCrewName) ? $"User #{userId}" : $"{resolvedCrewName} (#{userId})";
        var changes = new List<AiFieldDiffDto>
        {
            new() { Field = "Crew Member", Before = "-", After = crewLabel },
            new() { Field = "Transaction", Before = "-", After = $"{txType} ₹{amount:N2}" }
        };
        if (incentive.HasValue && incentive.Value > 0)
            changes.Add(new() { Field = "Bata / Incentive", Before = "-", After = $"₹{incentive.Value:N2}" });

        return await PersistProposalAsync(
            permissions, convId, tool, "AmountTally", null, $"Payout {crewLabel}",
            $"Record {txType} payout of ₹{amount:N2} for {crewLabel}", payload, changes, ct);
    }

    private async Task<AiWritePreviewOutcome> PrepareUpdateJobStatusAsync(
        AiPermissionSnapshot permissions, long convId, AiToolDescriptor tool, Dictionary<string, object?> args, CancellationToken ct)
    {
        var jobId = AiSecurityHelper.TryGetLong(args, "jobId");
        var jobKey = AiSecurityHelper.TryGetString(args, "jobKey");
        var statusStr = AiSecurityHelper.TryGetString(args, "jobStatus");

        if (!Enum.TryParse<JobStatusType>(statusStr, true, out var nextStatus))
            return new AiWritePreviewOutcome(false, false, false, "Specify a valid Job Status (Scheduled, In_Progress, Completed, Cancelled).", null, new());

        if (!jobId.HasValue && !string.IsNullOrWhiteSpace(jobKey))
        {
            var found = await _jobService.GetAllAsync(permissions.TenantId, new JobFilterDto { TenantId = permissions.TenantId, Search = jobKey, PageSize = 5 }, ct);
            jobId = found.Data?.Items.FirstOrDefault()?.JobId;
        }
        if (!jobId.HasValue)
            return new AiWritePreviewOutcome(false, false, true, "Which job should have its status changed?", null, new());

        var jobRes = await _jobService.GetByIdAsync(permissions.TenantId, jobId.Value, ct);
        if (!jobRes.Success || jobRes.Data == null)
            return new AiWritePreviewOutcome(false, false, false, $"Job #{jobId.Value} not found.", null, new());

        var job = jobRes.Data;
        if (job.JobStatus == JobStatusType.Cancelled)
            return ValidationError($"Cancelled job {job.JobKey} cannot be modified.");

        if (job.JobStatus == nextStatus)
            return ValidationError($"Job {job.JobKey} is already in {job.JobStatus} status.");

        if (nextStatus == JobStatusType.Cancelled)
        {
            if (job.PaidAmount > 0m)
                return ValidationError($"Cannot cancel job {job.JobKey} because payments have already been recorded.");

            if (job.VehicleLogs.SelectMany(l => l.CrewAssignments).Any(c => c.IsSettled))
                return ValidationError($"Cannot cancel job {job.JobKey} because crew wages have already been settled.");
        }

        if (nextStatus == JobStatusType.Completed &&
            job.VehicleLogs.Any(l => l.StartReading.HasValue && !l.EndReading.HasValue && !(l.StartTime.HasValue && l.EndTime.HasValue)))
        {
            return ValidationError($"Cannot mark job {job.JobKey} Completed because a vehicle log has a Start Reading without an End Reading.");
        }

        var payload = new { JobId = job.JobId, JobStatus = (int)nextStatus };
        var changes = new List<AiFieldDiffDto>
        {
            new() { Field = "Job Status", Before = job.JobStatus.ToString(), After = nextStatus.ToString() }
        };

        return await PersistProposalAsync(
            permissions, convId, tool, "Job", job.JobId, job.JobKey,
            $"Change {job.JobKey} status: {job.JobStatus} → {nextStatus}", payload, changes, ct);
    }
}
