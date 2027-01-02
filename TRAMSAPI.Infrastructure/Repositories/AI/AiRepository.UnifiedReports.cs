using Microsoft.EntityFrameworkCore;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Infrastructure.Repositories;

public partial class AiRepository
{
    public async Task<AiUnifiedReportResult> QueryUnifiedReportAsync(
        IReadOnlyList<(long TenantId, string BusinessName)> targets,
        AiUnifiedReportRequest request,
        AiUnifiedReportAccess access,
        CancellationToken ct = default)
    {
        var reportType = string.IsNullOrWhiteSpace(request.ReportType)
            ? "comprehensive"
            : request.ReportType.Trim().ToLowerInvariant();
        var groupBy = string.IsNullOrWhiteSpace(request.GroupBy)
            ? "none"
            : request.GroupBy.Trim().ToLowerInvariant();

        var result = new AiUnifiedReportResult
        {
            ReportType = reportType,
            GroupBy = groupBy,
            Scope = targets.Count > 1
                ? "AllOrganizations"
                : (targets.FirstOrDefault().BusinessName ?? "Organization"),
            AppliedFilters = BuildAppliedFilters(request)
        };

        if (targets.Count == 0)
            return result;

        var tids = targets.Select(t => t.TenantId).ToList();
        var tenantMap = targets.ToDictionary(t => t.TenantId, t => t.BusinessName);
        var limit = Math.Clamp(request.Limit <= 0 ? 25 : request.Limit, 1, 100);

        var masterMap = await _context.ImplementationMasters
            .AsNoTracking()
            .Where(m => tids.Contains(m.TenantId))
            .ToDictionaryAsync(m => m.ImplementationMasterId, m => m.ImplementationName, ct);

        var (clarification, autoNotes) = await ResolveFuzzyReportFiltersAsync(tids, request, access, ct);
        if (clarification != null)
        {
            result.NeedsClarification = true;
            result.ClarificationPrompt = clarification.Value.Prompt;
            result.ClarificationOptions = clarification.Value.Options;
            return result;
        }
        if (autoNotes.Count > 0)
            result.AutoCorrectedNote = string.Join(" | ", autoNotes);

        if (!string.IsNullOrWhiteSpace(request.GapType) || reportType is "gaps" or "unmapped_rates" or "rate_by_unit")
        {
            var effectiveGap = !string.IsNullOrWhiteSpace(request.GapType)
                ? request.GapType.Trim().ToLowerInvariant()
                : reportType == "rate_by_unit" ? "assets_by_rate_unit" : "implements_without_rate";
            var (gapRows, gapNote) = await QueryGapAuditRowsAsync(tids, tenantMap, masterMap, request, access, effectiveGap, ct);
            result.ReportType = effectiveGap;
            result.GapSummaryNote = gapNote;
            result.Totals = new UnifiedReportSummaryTotals { TotalGapCount = gapRows.Count };
            result.GapRows = gapRows.Take(limit).ToList();
            return result;
        }

        bool wantAll = reportType is "comprehensive" or "all" or "profit" or "vehicle" or "implement";
        bool wantJobs = access.CanViewJobs && (wantAll || reportType is "jobs" or "unpaid" or "payments" or "client" or "crew");
        bool wantExpenses = access.CanViewExpenses && access.RestrictToDriverUserId == null &&
            (wantAll || reportType is "expenses") &&
            string.IsNullOrWhiteSpace(request.CustomerName) &&
            !request.CustomerId.HasValue &&
            !string.Equals(request.PaymentStatus, "unpaid", StringComparison.OrdinalIgnoreCase);
        bool wantMaint = access.CanViewMaintenance && access.RestrictToDriverUserId == null &&
            (wantAll || reportType is "maintenance");
        bool wantPayroll = access.CanViewFinancials &&
            (wantAll || reportType is "crew" or "payroll");

        List<UnifiedJoinedJobRow> allJobs = wantJobs
            ? await QueryJoinedJobsAsync(tids, tenantMap, masterMap, request, access, reportType, ct)
            : new();

        List<UnifiedJoinedExpenseRow> allExpenses = wantExpenses
            ? await QueryJoinedExpensesAsync(tids, tenantMap, masterMap, request, access, ct)
            : new();

        List<UnifiedJoinedMaintenanceRow> allMaintenance = wantMaint
            ? await QueryJoinedMaintenanceAsync(tids, tenantMap, masterMap, request, access, ct)
            : new();

        List<UnifiedJoinedPayrollRow> allPayroll = wantPayroll
            ? await QueryJoinedPayrollAsync(tids, tenantMap, request, access, ct)
            : new();

        PopulateUnifiedSummaries(result, allJobs, allExpenses, allMaintenance, allPayroll, access, limit);
        return result;
    }

    private async Task<List<UnifiedJoinedJobRow>> QueryJoinedJobsAsync(
        List<long> tids,
        Dictionary<long, string> tenantMap,
        Dictionary<long, string> masterMap,
        AiUnifiedReportRequest req,
        AiUnifiedReportAccess access,
        string reportType,
        CancellationToken ct)
    {
        var query = from j in _context.Jobs.AsNoTracking()
                    join c in _context.Users.AsNoTracking() on j.CustomerId equals c.UserId
                    where tids.Contains(j.TenantId)
                    select new UnifiedJobJoinProjection
                    {
                        TenantId = j.TenantId,
                        JobId = j.JobId,
                        JobKey = j.JobKey,
                        JobStartDate = j.JobStartDate,
                        JobEndDate = j.JobEndDate,
                        JobStatus = j.JobStatus,
                        WorkLocation = j.WorkLocation,
                        CustomerId = j.CustomerId,
                        CustomerName = c.Name,
                        CustomerPhone = c.PhoneNo,
                        SubtotalAmount = j.SubtotalAmount,
                        AdditionalAmount = j.AdditionalAmount,
                        TotalAmount = j.TotalAmount,
                        Logs = j.VehicleLogs.Where(l => !l.IsDelete).Select(l => new UnifiedJobLogProjection
                        {
                            VehicleId = l.VehicleId,
                            VehicleNumber = l.Vehicle != null ? l.Vehicle.VehicleNumber : null,
                            ModelName = l.Vehicle != null ? l.Vehicle.ModelName : null,
                            VehicleTypeName = l.Vehicle != null && l.Vehicle.VehicleType != null ? l.Vehicle.VehicleType.TypeName : null,
                            BrandName = l.Vehicle != null && l.Vehicle.Brand != null ? l.Vehicle.Brand.BrandName : null,
                            FuelName = l.Vehicle != null && l.Vehicle.FuelType != null ? l.Vehicle.FuelType.FuelName : null,
                            ImplementAssetId = l.ImplementAssetId,
                            ImplementCode = l.ImplementAsset != null ? l.ImplementAsset.ImplementCode : null,
                            ImplementName = l.ImplementAsset != null ? l.ImplementAsset.Name : null,
                            ImplementMasterId = l.ImplementAsset != null ? l.ImplementAsset.ImplementMasterId : null,
                            Billing = l.BillingItems.Where(b => !b.IsDelete).Select(b => new UnifiedBillingProjection
                            {
                                UnitType = b.UnitType,
                                Quantity = b.Quantity,
                                RatePerUnit = b.RatePerUnit
                            }).ToList(),
                            Crew = l.CrewAssignments.Where(ca => !ca.IsDelete).Select(ca => new UnifiedCrewProjection
                            {
                                UserId = ca.UserId,
                                CrewName = ca.User != null ? ca.User.Name : "Crew",
                                RoleName = ca.Role != null ? ca.Role.RoleName : "Crew",
                                EarnedAmount = ca.EarnedAmount,
                                BataAllowance = ca.BataAllowance
                            }).ToList()
                        }).ToList(),
                        Payments = j.JobPayments.Where(p => !p.IsDelete).Select(p => new UnifiedPaymentProjection
                        {
                            CollectedAmount = p.CollectedAmount,
                            Discount = p.Discount,
                            PaymentType = p.PaymentType
                        }).ToList()
                    };

        if (req.FromDate.HasValue)
            query = query.Where(x => (x.JobEndDate ?? x.JobStartDate) >= req.FromDate.Value);
        if (req.ToDate.HasValue)
            query = query.Where(x => x.JobStartDate <= req.ToDate.Value);
        if (req.CustomerId.HasValue)
            query = query.Where(x => x.CustomerId == req.CustomerId.Value);
        if (access.RestrictToDriverUserId.HasValue)
        {
            var drvId = access.RestrictToDriverUserId.Value;
            query = query.Where(x => x.Logs.Any(l => l.Crew.Any(ca => ca.UserId == drvId)));
        }

        var raw = await query.OrderByDescending(x => x.JobStartDate).ThenByDescending(x => x.JobId).ToListAsync(ct);

        var rows = new List<UnifiedJoinedJobRow>(raw.Count);
        foreach (var j in raw)
        {
            var impCats = j.Logs
                .Select(l => l.ImplementMasterId.HasValue && masterMap.TryGetValue(l.ImplementMasterId.Value, out var mn) ? mn : null)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Cast<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var impNames = j.Logs
                .SelectMany(l => new[] { l.ImplementCode, l.ImplementName })
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Cast<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var vehs = j.Logs.Select(l => l.VehicleNumber).Where(s => !string.IsNullOrWhiteSpace(s)).Cast<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var vTypes = j.Logs.Select(l => l.VehicleTypeName).Where(s => !string.IsNullOrWhiteSpace(s)).Cast<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var brands = j.Logs.Select(l => l.BrandName).Where(s => !string.IsNullOrWhiteSpace(s)).Cast<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var fuels = j.Logs.Select(l => l.FuelName).Where(s => !string.IsNullOrWhiteSpace(s)).Cast<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var crewPairs = j.Logs.SelectMany(l => l.Crew).ToList();
            var crewLabels = crewPairs.Select(c => $"{c.CrewName} ({c.RoleName})").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var billingLabels = j.Logs.SelectMany(l => l.Billing).Select(b => $"{b.Quantity:0.##} {b.UnitType} × ₹{b.RatePerUnit:N0}").ToList();
            var pModes = j.Payments.Select(p => p.PaymentType).Where(s => !string.IsNullOrWhiteSpace(s)).Cast<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            decimal collected = j.Payments.Sum(p => p.CollectedAmount);
            decimal discount = j.Payments.Sum(p => p.Discount ?? 0m);
            decimal balance = Math.Max(0m, j.TotalAmount - collected - discount);

            if (!MatchesJobFilter(req, reportType, j, vehs, vTypes, brands, fuels, impNames, impCats, crewPairs.Select(c => (c.UserId, c.CrewName, c.RoleName)).ToList(), pModes, collected, balance))
                continue;

            bool showPayments = access.CanViewPayments && access.RestrictToDriverUserId == null;
            bool showFin = access.CanViewFinancials || access.RestrictToDriverUserId.HasValue;

            rows.Add(new UnifiedJoinedJobRow
            {
                JobId = j.JobId,
                JobKey = j.JobKey,
                TenantName = access.IncludeTenantName && tenantMap.TryGetValue(j.TenantId, out var tn) ? tn : null,
                JobStartDate = j.JobStartDate,
                JobEndDate = j.JobEndDate,
                JobStatus = j.JobStatus.ToString(),
                WorkLocation = j.WorkLocation,
                CustomerId = j.CustomerId,
                CustomerName = j.CustomerName,
                CustomerPhone = access.RestrictToDriverUserId == null ? j.CustomerPhone : null,
                Vehicles = access.CanViewVehicles ? vehs : new(),
                VehicleTypes = access.CanViewVehicles ? vTypes : new(),
                Brands = access.CanViewVehicles ? brands : new(),
                FuelTypes = access.CanViewVehicles ? fuels : new(),
                Implements = access.CanViewImplements ? impNames : new(),
                ImplementCategories = access.CanViewImplements ? impCats : new(),
                CrewMembers = (access.CanViewDrivers || access.CanViewFinancials || access.RestrictToDriverUserId.HasValue) ? crewLabels : new(),
                BillingSummary = access.RestrictToDriverUserId == null ? billingLabels : new(),
                SubtotalAmount = access.RestrictToDriverUserId == null ? j.SubtotalAmount : 0m,
                WaitingAmount = access.RestrictToDriverUserId == null ? j.AdditionalAmount : 0m,
                TotalAmount = access.RestrictToDriverUserId == null ? j.TotalAmount : 0m,
                CollectedAmount = showPayments ? collected : null,
                DiscountAmount = showPayments ? discount : null,
                BalanceAmount = showPayments ? balance : null,
                PaymentModes = showPayments ? pModes : new(),
                CrewEarnedTotal = showFin ? crewPairs.Where(c => !access.RestrictToDriverUserId.HasValue || c.UserId == access.RestrictToDriverUserId.Value).Sum(c => c.EarnedAmount) : null,
                CrewBataTotal = showFin ? crewPairs.Where(c => !access.RestrictToDriverUserId.HasValue || c.UserId == access.RestrictToDriverUserId.Value).Sum(c => c.BataAllowance ?? 0m) : null
            });
        }

        return rows;
    }

    private async Task<List<UnifiedJoinedExpenseRow>> QueryJoinedExpensesAsync(
        List<long> tids,
        Dictionary<long, string> tenantMap,
        Dictionary<long, string> masterMap,
        AiUnifiedReportRequest req,
        AiUnifiedReportAccess access,
        CancellationToken ct)
    {
        var query = from e in _context.Expenses.AsNoTracking()
                    join u in _context.Users.AsNoTracking() on e.CreatedBy equals u.UserId into uGrp
                    from recBy in uGrp.DefaultIfEmpty()
                    where tids.Contains(e.TenantId)
                    select new
                    {
                        e.TenantId,
                        e.ExpenseId,
                        e.ExpenseDate,
                        e.Title,
                        CategoryName = e.ExpenseCategory != null ? e.ExpenseCategory.CategoryName : "Uncategorized",
                        e.Amount,
                        e.PaymentMode,
                        e.VendorName,
                        e.BillNumber,
                        e.VehicleId,
                        VehicleNumber = e.Vehicle != null ? e.Vehicle.VehicleNumber : null,
                        ModelName = e.Vehicle != null ? e.Vehicle.ModelName : null,
                        VehicleTypeName = e.Vehicle != null && e.Vehicle.VehicleType != null ? e.Vehicle.VehicleType.TypeName : null,
                        BrandName = e.Vehicle != null && e.Vehicle.Brand != null ? e.Vehicle.Brand.BrandName : null,
                        FuelName = e.Vehicle != null && e.Vehicle.FuelType != null ? e.Vehicle.FuelType.FuelName : null,
                        e.ImplementAssetId,
                        ImplementCode = e.ImplementAsset != null ? e.ImplementAsset.ImplementCode : null,
                        ImplementName = e.ImplementAsset != null ? e.ImplementAsset.Name : null,
                        ImplementMasterId = e.ImplementAsset != null ? e.ImplementAsset.ImplementMasterId : null,
                        e.VehicleMaintenanceRecordId,
                        MaintenanceTypeName = e.VehicleMaintenanceRecord != null && e.VehicleMaintenanceRecord.MaintenanceType != null
                            ? e.VehicleMaintenanceRecord.MaintenanceType.MaintenanceName : null,
                        RecordedByName = recBy != null ? recBy.Name : null,
                        e.CreatedBy
                    };

        if (req.FromDate.HasValue)
            query = query.Where(x => x.ExpenseDate >= req.FromDate.Value);
        if (req.ToDate.HasValue)
            query = query.Where(x => x.ExpenseDate <= req.ToDate.Value);
        if (req.VehicleId.HasValue)
            query = query.Where(x => x.VehicleId == req.VehicleId.Value);
        if (req.ImplementAssetId.HasValue)
            query = query.Where(x => x.ImplementAssetId == req.ImplementAssetId.Value);

        var raw = await query.OrderByDescending(x => x.ExpenseDate).ThenByDescending(x => x.ExpenseId).ToListAsync(ct);

        var rows = new List<UnifiedJoinedExpenseRow>(raw.Count);
        foreach (var e in raw)
        {
            var impCat = e.ImplementMasterId.HasValue && masterMap.TryGetValue(e.ImplementMasterId.Value, out var mn) ? mn : null;
            var impDisplay = e.ImplementName ?? e.ImplementCode;

            if (!MatchesStringFilter(req.PaymentMode, e.PaymentMode)) continue;
            if (!MatchesStringFilter(req.ExpenseCategory, e.CategoryName, e.Title)) continue;
            if (!MatchesStringFilter(req.MaintenanceType, e.MaintenanceTypeName, e.Title)) continue;
            if (!MatchesStringFilter(req.VehicleNumber, e.VehicleNumber, e.ModelName)) continue;
            if (!MatchesStringFilter(req.VehicleTypeName, e.VehicleTypeName)) continue;
            if (!MatchesStringFilter(req.BrandName, e.BrandName)) continue;
            if (!MatchesStringFilter(req.FuelTypeName, e.FuelName)) continue;
            if (!MatchesStringFilter(req.ImplementName, e.ImplementCode, e.ImplementName)) continue;
            if (!MatchesStringFilter(req.ImplementCategory, impCat)) continue;
            if (!MatchesStringFilter(req.CrewName, e.RecordedByName)) continue;
            if (!MatchesStringFilter(req.Query, e.Title, e.CategoryName, e.VendorName, e.BillNumber, e.VehicleNumber, impDisplay, impCat, e.MaintenanceTypeName)) continue;

            rows.Add(new UnifiedJoinedExpenseRow
            {
                ExpenseId = e.ExpenseId,
                TenantName = access.IncludeTenantName && tenantMap.TryGetValue(e.TenantId, out var tn) ? tn : null,
                ExpenseDate = e.ExpenseDate,
                Title = e.Title,
                CategoryName = e.CategoryName,
                Amount = e.Amount,
                PaymentMode = e.PaymentMode,
                VendorName = e.VendorName,
                BillNumber = e.BillNumber,
                VehicleNumber = e.VehicleNumber,
                VehicleTypeName = e.VehicleTypeName,
                BrandName = e.BrandName,
                FuelTypeName = e.FuelName,
                ImplementName = impDisplay,
                ImplementCategory = impCat,
                VehicleMaintenanceRecordId = e.VehicleMaintenanceRecordId,
                MaintenanceTypeName = e.MaintenanceTypeName,
                RecordedByName = e.RecordedByName
            });
        }

        return rows;
    }
}
