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
        var collected = AiSecurityHelper.TryGetDecimal(args, "collectedAmount") ?? 0m;
        var discount = AiSecurityHelper.TryGetDecimal(args, "discount");
        var paymentType = AiSecurityHelper.TryGetString(args, "paymentType") ?? "Cash";
        var settlementStr = AiSecurityHelper.TryGetString(args, "settlementStatus") ?? "Partially_Paid";

        if (collected <= 0 && (discount ?? 0) <= 0)
            return new AiWritePreviewOutcome(false, false, false, "Collected amount or discount must be greater than zero.", null, new());

        if (!jobId.HasValue && !string.IsNullOrWhiteSpace(jobKey))
        {
            var res = await _jobService.GetAllAsync(permissions.TenantId, new JobFilterDto { TenantId = permissions.TenantId, Search = jobKey, PageSize = 5 }, ct);
            jobId = res.Data?.Items.FirstOrDefault()?.JobId;
        }
        if (!jobId.HasValue)
            return new AiWritePreviewOutcome(false, false, true, "Which Job Order should receive this payment?", null, new());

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
        var jobCrewId = AiSecurityHelper.TryGetLong(args, "jobCrewId");
        var amount = AiSecurityHelper.TryGetDecimal(args, "amount") ?? 0m;
        var incentive = AiSecurityHelper.TryGetDecimal(args, "incentive");
        var txStr = AiSecurityHelper.TryGetString(args, "transactionType") ?? "Salary";

        if (userId <= 0 || amount <= 0)
            return new AiWritePreviewOutcome(false, false, false, "Valid crew userId and positive payout amount are required.", null, new());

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

        var changes = new List<AiFieldDiffDto>
        {
            new() { Field = "Crew User", Before = "-", After = $"User #{userId}" },
            new() { Field = "Transaction", Before = "-", After = $"{txType} ₹{amount:N2}" }
        };

        return await PersistProposalAsync(
            permissions, convId, tool, "AmountTally", null, $"Payout User #{userId}",
            $"Record {txType} payout of ₹{amount:N2} for User #{userId}", payload, changes, ct);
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
