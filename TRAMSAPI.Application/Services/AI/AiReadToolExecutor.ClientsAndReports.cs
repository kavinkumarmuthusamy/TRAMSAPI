using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Expenses;
using TRAMSAPI.Application.DTOs.Identity;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public partial class AiReadToolExecutor
{
    private sealed record ClientOverviewRow(
        long UserId,
        string Name,
        string PhoneNo,
        string? Email,
        int TotalJobs,
        int UnpaidJobsCount,
        decimal PendingBalance,
        List<string> UnpaidJobKeys,
        string? TenantName);

    private async Task<(bool Succeeded, string OutputJson)> ExecuteSearchJobsEnhancedAsync(
        AiPermissionSnapshot permissions,
        Dictionary<string, object?> arguments,
        string? query,
        DateOnly? fromDate,
        DateOnly? toDate,
        CancellationToken ct)
    {
        var driverScope = permissions.IsDriverOnly ? permissions.UserId : (long?)null;
        var vehicleId = AiSecurityHelper.TryGetLong(arguments, "vehicleId");
        var customerIdArg = AiSecurityHelper.TryGetLong(arguments, "customerId");
        var customerNameArg = AiSecurityHelper.TryGetString(arguments, "customerName");
        var unpaidOnly = AiSecurityHelper.TryGetBool(arguments, "unpaidOnly") == true;

        var targets = await ResolveTargetTenantsAsync(permissions, arguments, ct);
        if (targets.Count == 0)
            return (true, "{\"Items\":[],\"TotalCount\":0}");

        var allItems = new List<object>();
        var totalCount = 0;
        decimal totalUnpaid = 0m;

        foreach (var (tid, tName) in targets)
        {
            long? resolvedCustId = customerIdArg;
            if (!resolvedCustId.HasValue && !string.IsNullOrWhiteSpace(customerNameArg) && !permissions.IsDriverOnly)
            {
                var custNeedle = customerNameArg.Trim();
                var custRes = await _jobService.GetCustomersAsync(tid, new PaginationFilterDto
                {
                    TenantId = tid, Search = custNeedle, PageSize = 15
                }, ct);
                var matches = (custRes.Data?.Items ?? Array.Empty<CustomerDropdownDto>()).ToList();
                if (matches.Count == 0)
                {
                    var allCustRes = await _jobService.GetCustomersAsync(tid, new PaginationFilterDto
                    {
                        TenantId = tid, PageSize = 150
                    }, ct);
                    matches = AiFuzzyEntityMatcher.FilterAndRank(
                        allCustRes.Data?.Items ?? Array.Empty<CustomerDropdownDto>(),
                        custNeedle,
                        c => [c.Name, c.PhoneNo, c.Email],
                        maxResults: 10);
                }

                var exact = matches.FirstOrDefault(c => string.Equals(c.Name, custNeedle, StringComparison.OrdinalIgnoreCase));
                if (exact != null)
                    resolvedCustId = exact.UserId;
                else if (matches.Count == 1)
                    resolvedCustId = matches[0].UserId;
                else if (matches.Count == 0)
                    continue;
            }

            var effectiveSearch = resolvedCustId.HasValue ? query : (!string.IsNullOrWhiteSpace(query) ? query : customerNameArg);
            var res = await _jobService.GetAllAsync(tid, new JobFilterDto
            {
                TenantId = tid,
                VehicleId = vehicleId,
                DriverId = driverScope,
                CustomerId = resolvedCustId,
                FromDate = fromDate?.ToDateTime(TimeOnly.MinValue),
                ToDate = toDate?.ToDateTime(TimeOnly.MinValue),
                Search = effectiveSearch,
                PageNumber = 1,
                PageSize = unpaidOnly ? 50 : 15
            }, ct);
            if (!res.Success || res.Data == null) continue;

            var sourceItems = res.Data.Items.ToList();
            if (sourceItems.Count == 0 && !string.IsNullOrWhiteSpace(effectiveSearch))
            {
                var broadJobs = await _jobService.GetAllAsync(tid, new JobFilterDto
                {
                    TenantId = tid,
                    VehicleId = vehicleId,
                    DriverId = driverScope,
                    CustomerId = resolvedCustId,
                    FromDate = fromDate?.ToDateTime(TimeOnly.MinValue),
                    ToDate = toDate?.ToDateTime(TimeOnly.MinValue),
                    PageNumber = 1,
                    PageSize = 150
                }, ct);
                if (broadJobs.Success && broadJobs.Data != null)
                {
                    sourceItems = AiFuzzyEntityMatcher.FilterAndRank(
                        broadJobs.Data.Items,
                        effectiveSearch,
                        j => [j.JobKey, j.CustomerName, j.WorkLocation, j.VehicleSummary, j.CrewSummary],
                        maxResults: unpaidOnly ? 50 : 15);
                }
            }

            var rows = unpaidOnly
                ? sourceItems.Where(j => j.JobStatus != JobStatusType.Cancelled && j.BalanceAmount > 0.01m).ToList()
                : sourceItems;

            totalCount += unpaidOnly ? rows.Count : (sourceItems.Count != res.Data.Items.Count ? rows.Count : res.Data.TotalCount);
            totalUnpaid += rows.Where(j => j.JobStatus != JobStatusType.Cancelled && j.BalanceAmount > 0.01m).Sum(j => j.BalanceAmount);

            foreach (var job in rows.Take(25 - allItems.Count))
            {
                allItems.Add(new
                {
                    job.JobId,
                    job.JobKey,
                    job.CustomerId,
                    job.CustomerName,
                    job.JobStartDate,
                    job.JobEndDate,
                    job.WorkLocation,
                    job.JobStatusLabel,
                    job.SubtotalAmount,
                    job.AdditionalAmount,
                    job.TotalAmount,
                    job.PaidAmount,
                    job.BalanceAmount,
                    job.VehicleSummary,
                    job.CrewSummary,
                    TenantName = permissions.IsAllTenantsScope ? tName : null
                });
            }
            if (allItems.Count >= 25) break;
        }

        return (true, JsonSerializer.Serialize(new
        {
            Items = allItems,
            TotalCount = totalCount,
            UnpaidOnly = unpaidOnly,
            TotalUnpaidBalance = totalUnpaid
        }));
    }

    private async Task<(bool Succeeded, string OutputJson)> ExecuteGetClientDetailsAsync(
        AiPermissionSnapshot permissions,
        Dictionary<string, object?> arguments,
        string? query,
        CancellationToken ct)
    {
        if (permissions.IsDriverOnly)
            return (false, "{\"error\":\"Permission denied: customer account statements are restricted to dispatch and accounts roles.\"}");

        var customerIdArg = AiSecurityHelper.TryGetLong(arguments, "customerId");
        var customerName = AiSecurityHelper.TryGetString(arguments, "customerName") ?? query;
        var unpaidOnly = AiSecurityHelper.TryGetBool(arguments, "unpaidOnly") == true;
        var targets = await ResolveTargetTenantsAsync(permissions, arguments, ct);
        if (targets.Count == 0)
            return (true, "{\"Items\":[],\"TotalCount\":0}");

        var userService = _serviceProvider.GetRequiredService<IUserService>();
        var rateService = _serviceProvider.GetRequiredService<IRateCardService>();

        // 1. Specific Customer Profile + Full Statement + Unpaid/Not-Paid Job List
        if (customerIdArg.HasValue || !string.IsNullOrWhiteSpace(customerName))
        {
            var candidates = new List<(long TenantId, string TenantName, CustomerDropdownDto Customer)>();
            foreach (var (tid, tName) in targets)
            {
                var custRes = await _jobService.GetCustomersAsync(tid, new PaginationFilterDto
                {
                    TenantId = tid, Search = customerName?.Trim(), PageNumber = 1, PageSize = 25
                }, ct);
                var found = (custRes.Data?.Items ?? Array.Empty<CustomerDropdownDto>()).ToList();
                if (found.Count == 0 && !customerIdArg.HasValue && !string.IsNullOrWhiteSpace(customerName))
                {
                    var broadCust = await _jobService.GetCustomersAsync(tid, new PaginationFilterDto
                    {
                        TenantId = tid, PageNumber = 1, PageSize = 150
                    }, ct);
                    found = AiFuzzyEntityMatcher.FilterAndRank(
                        broadCust.Data?.Items ?? Array.Empty<CustomerDropdownDto>(),
                        customerName,
                        c => [c.Name, c.PhoneNo, c.Email],
                        maxResults: 10);
                }

                foreach (var c in found)
                {
                    if (!customerIdArg.HasValue || c.UserId == customerIdArg.Value)
                        candidates.Add((tid, tName, c));
                }
            }

            if (candidates.Count == 0)
                return (true, JsonSerializer.Serialize(new { Message = $"No active customer found matching '{customerName ?? customerIdArg?.ToString()}'.", Items = Array.Empty<object>(), TotalCount = 0 }));

            var selected = customerIdArg.HasValue
                ? candidates[0]
                : candidates.FirstOrDefault(x => string.Equals(x.Customer.Name, customerName?.Trim(), StringComparison.OrdinalIgnoreCase));

            if (selected.Customer == null && candidates.Count > 1 && !string.IsNullOrWhiteSpace(customerName))
            {
                var ranked = candidates
                    .Select(x => (Cand: x, Score: AiFuzzyEntityMatcher.BestScore(customerName, [x.Customer.Name, x.Customer.PhoneNo, x.Customer.Email])))
                    .OrderByDescending(x => x.Score)
                    .ToList();
                if (ranked[0].Score >= 0.90 && ranked[0].Score - ranked[1].Score >= 0.12)
                    selected = ranked[0].Cand;
            }

            if (selected.Customer == null && candidates.Count > 1)
            {
                return (true, JsonSerializer.Serialize(new
                {
                    MultipleMatches = true,
                    Items = candidates.Take(10).Select(x => new
                    {
                        x.Customer.UserId,
                        x.Customer.Name,
                        x.Customer.PhoneNo,
                        x.Customer.Email,
                        TenantName = permissions.IsAllTenantsScope ? x.TenantName : null
                    }),
                    TotalCount = candidates.Count
                }));
            }

            if (selected.Customer == null) selected = candidates[0];
            var (stTid, stTenantName, cust) = selected;

            var userRes = await userService.GetByIdAsync(stTid, cust.UserId, ct);
            var jobsRes = await _jobService.GetAllAsync(stTid, new JobFilterDto
            {
                TenantId = stTid, CustomerId = cust.UserId, PageNumber = 1, PageSize = 100
            }, ct);
            var rateRes = await rateService.GetAllAsync(stTid, new RateCardFilterDto
            {
                TenantId = stTid, CustomerId = cust.UserId, IsActive = true, PageNumber = 1, PageSize = 15
            }, ct);

            var allJobs = jobsRes.Data?.Items ?? Array.Empty<JobDto>();
            var activeJobs = allJobs.Where(j => j.JobStatus != JobStatusType.Cancelled).ToList();
            var unpaidJobs = activeJobs.Where(j => j.BalanceAmount > 0.01m).OrderByDescending(j => j.JobStartDate).ToList();
            var rateItems = (rateRes.Data?.Items ?? Array.Empty<RateCardDto>()).Where(r => r.CustomerId == cust.UserId).ToList();

            var statement = new
            {
                ClientProfile = new
                {
                    cust.UserId,
                    cust.Name,
                    PhoneNo = userRes.Data?.PhoneNo ?? cust.PhoneNo,
                    AlternatePhoneNo = userRes.Data?.AlternatePhoneNo,
                    Email = userRes.Data?.Email ?? cust.Email,
                    Address = userRes.Data?.Address,
                    IsActive = userRes.Data?.IsActive ?? true,
                    TenantName = permissions.IsAllTenantsScope ? stTenantName : null
                },
                TotalJobs = allJobs.Count,
                UnpaidJobsCount = unpaidJobs.Count,
                TotalBilled = activeJobs.Sum(j => j.TotalAmount),
                TotalPaid = activeJobs.Sum(j => j.PaidAmount),
                TotalPendingBalance = unpaidJobs.Sum(j => j.BalanceAmount),
                CustomRateCardsCount = rateItems.Count,
                UnpaidJobs = unpaidJobs.Select(j => new
                {
                    j.JobId,
                    j.JobKey,
                    j.JobStartDate,
                    j.JobEndDate,
                    j.WorkLocation,
                    j.JobStatusLabel,
                    j.VehicleSummary,
                    j.TotalAmount,
                    j.PaidAmount,
                    j.BalanceAmount
                }).ToList(),
                RecentJobs = (unpaidOnly ? unpaidJobs : allJobs).Take(10).Select(j => new
                {
                    j.JobId,
                    j.JobKey,
                    j.JobStartDate,
                    j.JobEndDate,
                    j.JobStatusLabel,
                    j.TotalAmount,
                    j.PaidAmount,
                    j.BalanceAmount
                }).ToList(),
                RateCards = rateItems.Select(r => new { r.RateCardId, r.RateCardName, r.WaitingChargePerHour }).ToList()
            };
            return (true, JsonSerializer.Serialize(statement));
        }

        // 2. All Clients + Pending Receivables Overview
        var overviewRows = new List<ClientOverviewRow>();
        decimal grandTotalPending = 0m;
        foreach (var (tid, tName) in targets)
        {
            var custRes = await _jobService.GetCustomersAsync(tid, new PaginationFilterDto { TenantId = tid, PageSize = 50 }, ct);
            var jobsRes = await _jobService.GetAllAsync(tid, new JobFilterDto { TenantId = tid, PageSize = 200 }, ct);
            var jobsByCust = (jobsRes.Data?.Items ?? Array.Empty<JobDto>())
                .Where(j => j.JobStatus != JobStatusType.Cancelled)
                .GroupBy(j => j.CustomerId)
                .ToDictionary(g => g.Key, g => g.ToList());

            foreach (var c in custRes.Data?.Items ?? Array.Empty<CustomerDropdownDto>())
            {
                jobsByCust.TryGetValue(c.UserId, out var cJobs);
                var unpaid = (cJobs ?? new()).Where(j => j.BalanceAmount > 0.01m).ToList();
                var pending = unpaid.Sum(j => j.BalanceAmount);
                if (unpaidOnly && pending <= 0.01m) continue;
                grandTotalPending += pending;
                overviewRows.Add(new ClientOverviewRow(
                    c.UserId,
                    c.Name,
                    c.PhoneNo,
                    c.Email,
                    cJobs?.Count ?? 0,
                    unpaid.Count,
                    pending,
                    unpaid.Take(4).Select(u => u.JobKey).ToList(),
                    permissions.IsAllTenantsScope ? tName : null));
            }
        }

        var sorted = unpaidOnly
            ? overviewRows.OrderByDescending(r => r.PendingBalance).ToList()
            : overviewRows;
        return (true, JsonSerializer.Serialize(new
        {
            Items = sorted.Take(25).ToList(),
            TotalCount = sorted.Count,
            TotalPending = grandTotalPending,
            UnpaidOnly = unpaidOnly
        }));
    }

    private async Task<(bool Succeeded, string OutputJson)?> TryExecuteExtendedReportAsync(
        AiPermissionSnapshot permissions,
        string reportType,
        long reportTid,
        DateOnly? fromDate,
        DateOnly? toDate,
        string? query,
        CancellationToken ct)
    {
        if (reportType is "customer_outstanding" or "client_outstanding" or "unpaid" or "receivables")
        {
            if (permissions.IsDriverOnly || !permissions.HasPermission("jobs", "View"))
                return (false, "{\"error\":\"Permission denied: 'jobs:View' is required for client receivables report.\"}");

            var jobsRes = await _jobService.GetAllAsync(reportTid, new JobFilterDto
            {
                TenantId = reportTid,
                FromDate = fromDate?.ToDateTime(TimeOnly.MinValue),
                ToDate = toDate?.ToDateTime(TimeOnly.MinValue),
                Search = query,
                PageNumber = 1,
                PageSize = 200
            }, ct);
            if (!jobsRes.Success || jobsRes.Data == null)
                return WrapServiceResult(jobsRes);

            var unpaid = jobsRes.Data.Items
                .Where(j => j.JobStatus != JobStatusType.Cancelled && j.BalanceAmount > 0.01m)
                .ToList();
            var grouped = unpaid
                .GroupBy(j => new { j.CustomerId, Name = j.CustomerName ?? $"Client #{j.CustomerId}" })
                .Select(g => new
                {
                    g.Key.CustomerId,
                    CustomerName = g.Key.Name,
                    UnpaidJobsCount = g.Count(),
                    TotalBilled = g.Sum(x => x.TotalAmount),
                    TotalPaid = g.Sum(x => x.PaidAmount),
                    PendingBalance = g.Sum(x => x.BalanceAmount),
                    UnpaidJobKeys = g.Select(x => $"{x.JobKey} (₹{x.BalanceAmount:N0})").ToList()
                })
                .OrderByDescending(x => x.PendingBalance)
                .ToList();

            return (true, JsonSerializer.Serialize(new
            {
                ReportType = "customer_outstanding",
                Items = grouped.Take(20).ToList(),
                TotalCount = grouped.Count,
                TotalPendingReceivables = unpaid.Sum(x => x.BalanceAmount),
                TotalUnpaidJobs = unpaid.Count
            }));
        }

        if (reportType is "expenses" or "expense_summary")
        {
            if (!permissions.HasPermission("expenses", "View"))
                return (false, "{\"error\":\"Permission denied: 'expenses:View' is required for the expense report.\"}");
            return WrapServiceResult(await _expenseService.GetSummaryAsync(new ExpenseFilterDto
            {
                TenantId = reportTid,
                FromDate = fromDate,
                ToDate = toDate,
                Search = query
            }));
        }

        return null;
    }

    private async Task<(bool Succeeded, string OutputJson)> ExecuteGetAiTrainingReportAsync(
        AiPermissionSnapshot permissions,
        Dictionary<string, object?> arguments,
        CancellationToken ct)
    {
        var days = (int)Math.Clamp(AiSecurityHelper.TryGetLong(arguments, "days") ?? 30, 1, 365);
        var targets = await ResolveTargetTenantsAsync(permissions, arguments, ct);
        var reportTid = targets.FirstOrDefault().TenantId;
        if (reportTid <= 0) reportTid = permissions.TenantId;

        var usageSvc = _serviceProvider.GetRequiredService<IAiFeedbackUsageService>();
        var usageRes = await usageSvc.GetUsageReportAsync(reportTid, days, ct);
        var fbRes = await usageSvc.ListFeedbackAsync(reportTid, ct);
        var feedbacks = fbRes.Data ?? Array.Empty<AiFeedbackDto>();

        var approved = feedbacks.Where(f => f.ApprovalStatus == AiFeedbackStatus.Approved).ToList();
        var pending = feedbacks.Where(f => f.ApprovalStatus == AiFeedbackStatus.Pending).ToList();
        var localSkills = approved.Count(f => f.CorrectedGuidance?.Contains("[LOCAL_SKILL]", StringComparison.OrdinalIgnoreCase) == true);
        var localQa = approved.Count(f => f.CorrectedGuidance?.Contains("[LOCAL_QA]", StringComparison.OrdinalIgnoreCase) == true);
        var usage = usageRes.Data;
        var zeroTokenCalls = usage?.Breakdown
            .Where(b => b.ProviderKey.StartsWith("local", StringComparison.OrdinalIgnoreCase))
            .Sum(b => b.RequestCount) ?? 0;

        return (true, JsonSerializer.Serialize(new
        {
            ReportType = "ai_training_report",
            WindowDays = days,
            TotalAiRequests = usage?.TotalRequests ?? 0,
            ZeroTokenLocalCalls = zeroTokenCalls,
            TotalTokens = usage?.TotalTokens ?? 0,
            TotalEstimatedCostUsd = usage?.TotalEstimatedCostUsd ?? 0m,
            ApprovedTrainingRules = approved.Count,
            LocalSkillRecipes = localSkills,
            LocalStaticQaRules = localQa,
            PendingReviewCount = pending.Count,
            RecentApprovedRules = approved.Take(8).Select(f => new
            {
                f.FeedbackId,
                f.UserPrompt,
                f.ApprovedAt
            }).ToList()
        }));
    }
}
