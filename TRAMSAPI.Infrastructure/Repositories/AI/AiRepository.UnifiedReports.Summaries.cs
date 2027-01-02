using Microsoft.EntityFrameworkCore;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.Services;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Infrastructure.Repositories;

public partial class AiRepository
{
    private async Task<List<UnifiedJoinedMaintenanceRow>> QueryJoinedMaintenanceAsync(
        List<long> tids,
        Dictionary<long, string> tenantMap,
        Dictionary<long, string> masterMap,
        AiUnifiedReportRequest req,
        AiUnifiedReportAccess access,
        CancellationToken ct)
    {
        var query = from m in _context.VehicleMaintenanceRecords.AsNoTracking()
                    where tids.Contains(m.TenantId)
                    select new
                    {
                        m.TenantId,
                        m.VehicleMaintenanceRecordId,
                        m.ServiceDate,
                        MaintenanceTypeName = m.MaintenanceType != null ? m.MaintenanceType.MaintenanceName : "Service",
                        m.VehicleId,
                        VehicleNumber = m.Vehicle != null ? m.Vehicle.VehicleNumber : null,
                        ModelName = m.Vehicle != null ? m.Vehicle.ModelName : null,
                        CurrentMeter = m.Vehicle != null ? m.Vehicle.CurrentKilometers : null,
                        VehicleTypeName = m.Vehicle != null && m.Vehicle.VehicleType != null ? m.Vehicle.VehicleType.TypeName : null,
                        BrandName = m.Vehicle != null && m.Vehicle.Brand != null ? m.Vehicle.Brand.BrandName : null,
                        FuelName = m.Vehicle != null && m.Vehicle.FuelType != null ? m.Vehicle.FuelType.FuelName : null,
                        m.ImplementAssetId,
                        ImplementCode = m.ImplementAsset != null ? m.ImplementAsset.ImplementCode : null,
                        ImplementName = m.ImplementAsset != null ? m.ImplementAsset.Name : null,
                        ImplementMasterId = m.ImplementAsset != null ? m.ImplementAsset.ImplementMasterId : null,
                        m.ServiceReading,
                        m.NextServiceReading,
                        m.ServiceProviderName,
                        LinkedCost = m.Expenses.Where(e => !e.IsDelete).Sum(e => (decimal?)e.Amount) ?? 0m
                    };

        if (req.FromDate.HasValue)
            query = query.Where(x => x.ServiceDate >= req.FromDate.Value);
        if (req.ToDate.HasValue)
            query = query.Where(x => x.ServiceDate <= req.ToDate.Value);
        if (req.VehicleId.HasValue)
            query = query.Where(x => x.VehicleId == req.VehicleId.Value);
        if (req.ImplementAssetId.HasValue)
            query = query.Where(x => x.ImplementAssetId == req.ImplementAssetId.Value);

        var raw = await query.OrderByDescending(x => x.ServiceDate).ThenByDescending(x => x.VehicleMaintenanceRecordId).ToListAsync(ct);

        var rows = new List<UnifiedJoinedMaintenanceRow>(raw.Count);
        foreach (var m in raw)
        {
            var impCat = m.ImplementMasterId.HasValue && masterMap.TryGetValue(m.ImplementMasterId.Value, out var mn) ? mn : null;
            var asset = m.VehicleNumber ?? m.ImplementCode ?? m.ImplementName ?? "Asset";

            if (!MatchesStringFilter(req.MaintenanceType, m.MaintenanceTypeName)) continue;
            if (!MatchesStringFilter(req.VehicleNumber, m.VehicleNumber, m.ModelName)) continue;
            if (!MatchesStringFilter(req.VehicleTypeName, m.VehicleTypeName)) continue;
            if (!MatchesStringFilter(req.BrandName, m.BrandName)) continue;
            if (!MatchesStringFilter(req.FuelTypeName, m.FuelName)) continue;
            if (!MatchesStringFilter(req.ImplementName, m.ImplementCode, m.ImplementName)) continue;
            if (!MatchesStringFilter(req.ImplementCategory, impCat)) continue;
            if (!MatchesStringFilter(req.Query, asset, m.MaintenanceTypeName, m.ServiceProviderName, m.VehicleTypeName, impCat)) continue;

            decimal? rem = m.CurrentMeter.HasValue && m.NextServiceReading.HasValue
                ? m.NextServiceReading.Value - m.CurrentMeter.Value
                : null;
            var status = !m.NextServiceReading.HasValue ? "Logged"
                : !rem.HasValue ? "Scheduled"
                : rem.Value <= 0m ? "OVERDUE"
                : rem.Value <= 250m ? "Due Soon"
                : "OK";

            rows.Add(new UnifiedJoinedMaintenanceRow
            {
                VehicleMaintenanceRecordId = m.VehicleMaintenanceRecordId,
                TenantName = access.IncludeTenantName && tenantMap.TryGetValue(m.TenantId, out var tn) ? tn : null,
                ServiceDate = m.ServiceDate,
                MaintenanceTypeName = m.MaintenanceTypeName,
                AssetLabel = asset,
                VehicleTypeName = m.VehicleTypeName,
                ImplementCategory = impCat,
                ServiceReading = m.ServiceReading,
                CurrentMeter = access.CanViewVehicles ? m.CurrentMeter : null,
                NextServiceReading = m.NextServiceReading,
                RemainingUnits = rem,
                AlertStatus = status,
                ServiceProviderName = m.ServiceProviderName,
                LinkedExpenseCost = access.CanViewExpenses ? m.LinkedCost : null
            });
        }

        return rows;
    }

    private async Task<List<UnifiedJoinedPayrollRow>> QueryJoinedPayrollAsync(
        List<long> tids,
        Dictionary<long, string> tenantMap,
        AiUnifiedReportRequest req,
        AiUnifiedReportAccess access,
        CancellationToken ct)
    {
        var query = from t in _context.AmountTallies.AsNoTracking()
                    join u in _context.Users.AsNoTracking() on t.UserId equals u.UserId
                    where tids.Contains(t.TenantId)
                    select new
                    {
                        t.TenantId,
                        t.AmountTallyId,
                        t.CreatedAt,
                        t.UserId,
                        StaffName = u.Name,
                        RoleName = t.JobCrewAssignment != null && t.JobCrewAssignment.Role != null
                            ? t.JobCrewAssignment.Role.RoleName : "Staff",
                        t.TransactionType,
                        t.Amount,
                        Incentive = t.Incentive ?? 0m,
                        JobKey = t.JobCrewAssignment != null && t.JobCrewAssignment.JobVehicleLog != null && t.JobCrewAssignment.JobVehicleLog.Job != null
                            ? t.JobCrewAssignment.JobVehicleLog.Job.JobKey : null,
                        VehicleNumber = t.JobCrewAssignment != null && t.JobCrewAssignment.JobVehicleLog != null && t.JobCrewAssignment.JobVehicleLog.Vehicle != null
                            ? t.JobCrewAssignment.JobVehicleLog.Vehicle.VehicleNumber : null,
                        SalaryBasis = t.JobCrewAssignment != null && t.JobCrewAssignment.SalaryConfig != null
                            ? t.JobCrewAssignment.SalaryConfig.SalaryBasis.ToString() : null
                    };

        if (access.RestrictToDriverUserId.HasValue)
            query = query.Where(x => x.UserId == access.RestrictToDriverUserId.Value);
        else if (req.UserId.HasValue)
            query = query.Where(x => x.UserId == req.UserId.Value);

        if (req.FromDate.HasValue)
        {
            var fromDt = req.FromDate.Value.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            query = query.Where(x => x.CreatedAt >= fromDt);
        }
        if (req.ToDate.HasValue)
        {
            var toDt = req.ToDate.Value.ToDateTime(TimeOnly.MaxValue, DateTimeKind.Utc);
            query = query.Where(x => x.CreatedAt <= toDt);
        }

        var raw = await query.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.AmountTallyId).ToListAsync(ct);

        var rows = new List<UnifiedJoinedPayrollRow>(raw.Count);
        foreach (var p in raw)
        {
            if (!MatchesStringFilter(req.CrewName, p.StaffName)) continue;
            if (!MatchesStringFilter(req.RoleName, p.RoleName)) continue;
            if (!MatchesStringFilter(req.JobKey, p.JobKey)) continue;
            if (!MatchesStringFilter(req.VehicleNumber, p.VehicleNumber)) continue;
            if (!MatchesStringFilter(req.Query, p.StaffName, p.RoleName, p.JobKey, p.VehicleNumber, p.TransactionType.ToString())) continue;

            rows.Add(new UnifiedJoinedPayrollRow
            {
                AmountTallyId = p.AmountTallyId,
                TenantName = access.IncludeTenantName && tenantMap.TryGetValue(p.TenantId, out var tn) ? tn : null,
                TransactionDateUtc = p.CreatedAt,
                UserId = p.UserId,
                StaffName = p.StaffName,
                RoleName = p.RoleName,
                TransactionType = p.TransactionType.ToString(),
                Amount = p.Amount,
                Incentive = p.Incentive,
                JobKey = p.JobKey,
                VehicleNumber = p.VehicleNumber,
                SalaryBasis = p.SalaryBasis
            });
        }

        return rows;
    }

    private static bool MatchesJobFilter(
        AiUnifiedReportRequest req,
        string reportType,
        UnifiedJobJoinProjection j,
        List<string> vehs,
        List<string> vTypes,
        List<string> brands,
        List<string> fuels,
        List<string> impNames,
        List<string> impCats,
        List<(long UserId, string CrewName, string RoleName)> crewPairs,
        List<string> pModes,
        decimal collected,
        decimal balance)
    {
        string jobKey = j.JobKey;
        string custName = j.CustomerName;
        string custPhone = j.CustomerPhone ?? string.Empty;
        string statusStr = j.JobStatus.ToString();
        string? workLoc = j.WorkLocation;

        if (!MatchesStringFilter(req.CustomerName, custName, custPhone)) return false;
        if (!MatchesStringFilter(req.JobKey, jobKey)) return false;
        if (!MatchesStringFilter(req.WorkLocation, workLoc)) return false;
        if (!string.IsNullOrWhiteSpace(req.JobStatus) &&
            !statusStr.Contains(req.JobStatus.Trim().Replace(" ", "_"), StringComparison.OrdinalIgnoreCase))
            return false;

        if (req.VehicleId.HasValue && !j.Logs.Any(l => l.VehicleId == req.VehicleId.Value)) return false;
        if (req.ImplementAssetId.HasValue && !j.Logs.Any(l => l.ImplementAssetId == req.ImplementAssetId.Value)) return false;
        if (!string.IsNullOrWhiteSpace(req.VehicleNumber) &&
            !vehs.Any(v => v.Contains(req.VehicleNumber.Trim(), StringComparison.OrdinalIgnoreCase)) &&
            !j.Logs.Any(l => l.ModelName != null && l.ModelName.Contains(req.VehicleNumber.Trim(), StringComparison.OrdinalIgnoreCase)))
            return false;
        if (!string.IsNullOrWhiteSpace(req.VehicleTypeName) && !vTypes.Any(v => v.Contains(req.VehicleTypeName.Trim(), StringComparison.OrdinalIgnoreCase))) return false;
        if (!string.IsNullOrWhiteSpace(req.BrandName) && !brands.Any(v => v.Contains(req.BrandName.Trim(), StringComparison.OrdinalIgnoreCase))) return false;
        if (!string.IsNullOrWhiteSpace(req.FuelTypeName) && !fuels.Any(v => v.Contains(req.FuelTypeName.Trim(), StringComparison.OrdinalIgnoreCase))) return false;
        if (!string.IsNullOrWhiteSpace(req.ImplementName) && !impNames.Any(v => v.Contains(req.ImplementName.Trim(), StringComparison.OrdinalIgnoreCase))) return false;
        if (!string.IsNullOrWhiteSpace(req.ImplementCategory) && !impCats.Any(v => v.Contains(req.ImplementCategory.Trim(), StringComparison.OrdinalIgnoreCase))) return false;
        if (req.UserId.HasValue && !crewPairs.Any(c => c.UserId == req.UserId.Value)) return false;
        if (!string.IsNullOrWhiteSpace(req.CrewName) && !crewPairs.Any(c => c.CrewName.Contains(req.CrewName.Trim(), StringComparison.OrdinalIgnoreCase))) return false;
        if (!string.IsNullOrWhiteSpace(req.RoleName) && !crewPairs.Any(c => c.RoleName.Contains(req.RoleName.Trim(), StringComparison.OrdinalIgnoreCase))) return false;
        if (!string.IsNullOrWhiteSpace(req.PaymentMode) && !pModes.Any(m => m.Contains(req.PaymentMode.Trim(), StringComparison.OrdinalIgnoreCase))) return false;

        var pStat = string.IsNullOrWhiteSpace(req.PaymentStatus)
            ? (reportType == "unpaid" ? "unpaid" : null)
            : req.PaymentStatus.Trim().ToLowerInvariant();
        if (pStat == "unpaid" && (balance <= 0.01m || j.JobStatus == JobStatusType.Cancelled)) return false;
        if (pStat == "paid" && balance > 0.01m) return false;
        if (pStat == "partial" && (collected <= 0.01m || balance <= 0.01m)) return false;

        if (!string.IsNullOrWhiteSpace(req.Query))
        {
            var q = req.Query.Trim();
            bool hit = jobKey.Contains(q, StringComparison.OrdinalIgnoreCase)
                || custName.Contains(q, StringComparison.OrdinalIgnoreCase)
                || (workLoc?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)
                || vehs.Any(v => v.Contains(q, StringComparison.OrdinalIgnoreCase))
                || impNames.Any(v => v.Contains(q, StringComparison.OrdinalIgnoreCase))
                || impCats.Any(v => v.Contains(q, StringComparison.OrdinalIgnoreCase))
                || crewPairs.Any(c => c.CrewName.Contains(q, StringComparison.OrdinalIgnoreCase));
            if (!hit) return false;
        }
        return true;
    }

    private static bool MatchesStringFilter(string? filter, params string?[] values)
    {
        if (string.IsNullOrWhiteSpace(filter)) return true;
        var needle = filter.Trim();
        return values.Any(v => !string.IsNullOrWhiteSpace(v) && v.Contains(needle, StringComparison.OrdinalIgnoreCase))
               || AiFuzzyEntityMatcher.IsAnyMatch(needle, candidates: values);
    }

    private static Dictionary<string, string> BuildAppliedFilters(AiUnifiedReportRequest req)
    {
        var d = new Dictionary<string, string>();
        void Add(string k, string? v) { if (!string.IsNullOrWhiteSpace(v)) d[k] = v.Trim(); }
        if (req.FromDate.HasValue) d["FromDate"] = req.FromDate.Value.ToString("yyyy-MM-dd");
        if (req.ToDate.HasValue) d["ToDate"] = req.ToDate.Value.ToString("yyyy-MM-dd");
        Add("Customer", req.CustomerName);
        Add("Vehicle", req.VehicleNumber);
        Add("VehicleType", req.VehicleTypeName);
        Add("Brand", req.BrandName);
        Add("FuelType", req.FuelTypeName);
        Add("Implement", req.ImplementName);
        Add("ImplementCategory", req.ImplementCategory);
        Add("Crew", req.CrewName);
        Add("Role", req.RoleName);
        Add("JobKey", req.JobKey);
        Add("JobStatus", req.JobStatus);
        Add("PaymentStatus", req.PaymentStatus);
        Add("PaymentMode", req.PaymentMode);
        Add("ExpenseCategory", req.ExpenseCategory);
        Add("MaintenanceType", req.MaintenanceType);
        Add("WorkLocation", req.WorkLocation);
        Add("UnitType", req.UnitType);
        Add("GapType", req.GapType);
        Add("Query", req.Query);
        return d;
    }
}
