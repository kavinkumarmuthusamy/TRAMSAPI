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
        var settlementStr = AiSecurityHelper.TryGetString(args, "settlementStatus") ?? "Partially_Paid";

        if (collected <= 0 && (discount ?? 0) <= 0)
            return new AiWritePreviewOutcome(
                false,
                false,
                true,
                "To record a job payment in TRAMS, please provide:\n\n" +
                "1. **Job Key or Customer Name** (e.g., JOB-0005 or Murugan)\n" +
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
        var payload = new
        {
            JobId = job.JobId,
            JobKey = job.JobKey,
            CollectedAmount = collected,
            Discount = discount,
            PaymentType = paymentType,
            SettlementStatus = settlementStr
        };

        var changes = new List<AiFieldDiffDto>
        {
            new() { Field = "Job / Customer", Before = job.JobKey, After = $"{job.JobKey} ({job.CustomerName ?? "Client"})" },
            new() { Field = "Job Paid Amount", Before = $"₹{job.PaidAmount:N2}", After = $"₹{job.PaidAmount + collected:N2}" },
            new() { Field = "Payment Method", Before = "-", After = paymentType }
        };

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
        var txStr = AiSecurityHelper.TryGetString(args, "transactionType") ?? "Salary";

        if (amount <= 0)
            return new AiWritePreviewOutcome(
                false,
                false,
                true,
                "To record a crew salary / wage payout, please provide:\n\n" +
                "1. **Driver / Loader / Staff Name** (e.g., Ravi or Mani)\n" +
                "2. **Transaction Type** *(Salary, Bonus, Withdrawal, or Fine)*\n" +
                "3. **Amount (INR)** *(e.g., 1500)*\n" +
                "4. **Incentive / Bata (INR)** *(optional, e.g., 200)*",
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
                        Value = $"Settle {txStr} payout ₹{amount:0.##} for userId {c.UserId} ({c.Name})"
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

        if (!Enum.TryParse<TransactionType>(txStr, true, out var txType))
            txType = TransactionType.Salary;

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
