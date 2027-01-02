using Microsoft.EntityFrameworkCore;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.Services;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Infrastructure.Repositories;

public partial class AiRepository
{
    private async Task<((string Prompt, List<AiClarificationOptionDto> Options)? Clarification, List<string> AutoNotes)> ResolveFuzzyReportFiltersAsync(
        List<long> tids,
        AiUnifiedReportRequest req,
        AiUnifiedReportAccess access,
        CancellationToken ct)
    {
        var notes = new List<string>();
        bool isUnpaid = string.Equals(req.PaymentStatus, "unpaid", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(req.ReportType, "unpaid", StringComparison.OrdinalIgnoreCase);

        // 1. Disambiguate fuzzy CustomerName when CustomerId is not yet pinned
        if (access.CanViewJobs && !req.CustomerId.HasValue && !string.IsNullOrWhiteSpace(req.CustomerName))
        {
            var needle = req.CustomerName.Trim();
            var customers = await _context.Users.AsNoTracking()
                .Where(u => tids.Contains(u.TenantId) && _context.Jobs.Any(j => j.TenantId == u.TenantId && j.CustomerId == u.UserId))
                .Select(u => new { u.UserId, u.Name, u.PhoneNo })
                .Distinct()
                .ToListAsync(ct);

            var ranked = AiFuzzyEntityMatcher.FilterAndRank(
                customers, needle, c => new[] { c.Name, c.PhoneNo }, maxResults: 8, threshold: 0.72);
            var exact = ranked.FirstOrDefault(c => string.Equals(c.Name, needle, StringComparison.OrdinalIgnoreCase));
            if (exact != null)
            {
                req.CustomerId = exact.UserId;
                req.CustomerName = exact.Name;
            }
            else if (ranked.Count == 1)
            {
                notes.Add($"Matched client '{needle}' → '{ranked[0].Name}'");
                req.CustomerId = ranked[0].UserId;
                req.CustomerName = ranked[0].Name;
            }
            else if (ranked.Count > 1)
            {
                var action = isUnpaid ? "unpaid jobs" : "report";
                return ((
                    $"Multiple clients matched '{needle}'. Please select which one you mean:",
                    ranked.Select(c => new AiClarificationOptionDto
                    {
                        Label = string.IsNullOrWhiteSpace(c.PhoneNo) ? c.Name : $"{c.Name} ({c.PhoneNo})",
                        Value = $"Show {action} for customerId {c.UserId} client {c.Name}"
                    }).ToList()
                ), notes);
            }
        }

        // 2. Disambiguate fuzzy VehicleNumber when VehicleId is not yet pinned
        if (access.CanViewVehicles && !req.VehicleId.HasValue && !string.IsNullOrWhiteSpace(req.VehicleNumber))
        {
            var needle = req.VehicleNumber.Trim();
            var vehicles = await _context.Vehicles.AsNoTracking()
                .Where(v => tids.Contains(v.TenantId))
                .Select(v => new { v.VehicleId, v.VehicleNumber, v.ModelName })
                .ToListAsync(ct);
            var ranked = AiFuzzyEntityMatcher.FilterAndRank(
                vehicles, needle, v => new[] { v.VehicleNumber, v.ModelName }, maxResults: 8, threshold: 0.74);
            var exact = ranked.FirstOrDefault(v => string.Equals(v.VehicleNumber, needle, StringComparison.OrdinalIgnoreCase));
            if (exact != null)
            {
                req.VehicleId = exact.VehicleId;
                req.VehicleNumber = exact.VehicleNumber;
            }
            else if (ranked.Count == 1)
            {
                notes.Add($"Matched vehicle '{needle}' → '{ranked[0].VehicleNumber}'");
                req.VehicleId = ranked[0].VehicleId;
                req.VehicleNumber = ranked[0].VehicleNumber;
            }
            else if (ranked.Count > 1)
            {
                return ((
                    $"Multiple vehicles matched '{needle}'. Please select which one you mean:",
                    ranked.Select(v => new AiClarificationOptionDto
                    {
                        Label = string.IsNullOrWhiteSpace(v.ModelName) ? v.VehicleNumber : $"{v.VehicleNumber} — {v.ModelName}",
                        Value = $"Show report for vehicleId {v.VehicleId} ({v.VehicleNumber})"
                    }).ToList()
                ), notes);
            }
        }

        // 3. Disambiguate fuzzy ImplementName when ImplementAssetId is not yet pinned
        if (access.CanViewImplements && !req.ImplementAssetId.HasValue && !string.IsNullOrWhiteSpace(req.ImplementName))
        {
            var needle = req.ImplementName.Trim();
            var imps = await _context.ImplementAssets.AsNoTracking()
                .Where(a => tids.Contains(a.TenantId))
                .Select(a => new { a.ImplementAssetId, a.ImplementCode, a.Name })
                .ToListAsync(ct);
            var ranked = AiFuzzyEntityMatcher.FilterAndRank(
                imps, needle, a => new[] { a.ImplementCode, a.Name }, maxResults: 8, threshold: 0.72);
            var exact = ranked.FirstOrDefault(a =>
                string.Equals(a.ImplementCode, needle, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(a.Name, needle, StringComparison.OrdinalIgnoreCase));
            if (exact != null)
            {
                req.ImplementAssetId = exact.ImplementAssetId;
                req.ImplementName = exact.ImplementCode;
            }
            else if (ranked.Count == 1)
            {
                notes.Add($"Matched implement '{needle}' → '{ranked[0].ImplementCode} — {ranked[0].Name}'");
                req.ImplementAssetId = ranked[0].ImplementAssetId;
                req.ImplementName = ranked[0].ImplementCode;
            }
            else if (ranked.Count > 1)
            {
                return ((
                    $"Multiple implements matched '{needle}'. Please select which one you mean:",
                    ranked.Select(a => new AiClarificationOptionDto
                    {
                        Label = string.IsNullOrWhiteSpace(a.Name) ? a.ImplementCode : $"{a.ImplementCode} — {a.Name}",
                        Value = $"Show report for implementAssetId {a.ImplementAssetId} ({a.ImplementCode})"
                    }).ToList()
                ), notes);
            }
        }

        return (null, notes);
    }

    private async Task<(List<UnifiedAssetGapRow> Rows, string Note)> QueryGapAuditRowsAsync(
        List<long> tids,
        Dictionary<long, string> tenantMap,
        Dictionary<long, string> masterMap,
        AiUnifiedReportRequest req,
        AiUnifiedReportAccess access,
        string gapType,
        CancellationToken ct)
    {
        string? TenantLabel(long tid) => access.IncludeTenantName && tenantMap.TryGetValue(tid, out var tn) ? tn : null;
        var rows = new List<UnifiedAssetGapRow>();

        switch (gapType)
        {
            case "implements_without_rate":
            {
                if (!access.CanViewImplements || !access.CanViewRateCards)
                    return (rows, "Permission required: viewing implements and rate cards.");

                var assets = await _context.ImplementAssets.AsNoTracking()
                    .Where(a => tids.Contains(a.TenantId))
                    .OrderBy(a => a.ImplementCode)
                    .ToListAsync(ct);

                var rateCards = await _context.RateCards.AsNoTracking()
                    .Where(r => tids.Contains(r.TenantId) && r.IsActive)
                    .Select(r => new { r.TenantId, r.ImplementAssetId, r.ImplementMasterId })
                    .ToListAsync(ct);

                foreach (var a in assets)
                {
                    bool hasRate = rateCards.Any(r =>
                        r.TenantId == a.TenantId &&
                        (r.ImplementAssetId == a.ImplementAssetId ||
                         (a.ImplementMasterId.HasValue && r.ImplementMasterId == a.ImplementMasterId.Value)));
                    if (hasRate) continue;

                    var cat = a.ImplementMasterId.HasValue && masterMap.TryGetValue(a.ImplementMasterId.Value, out var mn) ? mn : "Uncategorized";
                    if (!MatchesStringFilter(req.ImplementCategory, cat)) continue;
                    if (!MatchesStringFilter(req.ImplementName, a.ImplementCode, a.Name)) continue;

                    rows.Add(new UnifiedAssetGapRow
                    {
                        Category = $"Implement ({cat})",
                        CodeOrPlate = a.ImplementCode,
                        NameOrLabel = a.Name ?? a.ImplementCode,
                        StatusLabel = "No Rate Card Mapped",
                        Detail = $"{a.OwnershipType} | {a.Status}",
                        TenantName = TenantLabel(a.TenantId)
                    });
                }
                return (rows, rows.Count == 0
                    ? "All implements have an active rate card mapped (directly or via category)."
                    : $"Found {rows.Count} implement(s) with no active rate card mapped.");
            }

            case "vehicles_without_rate":
            {
                if (!access.CanViewVehicles || !access.CanViewRateCards)
                    return (rows, "Permission required: viewing vehicles and rate cards.");

                var vehicles = await _context.Vehicles.AsNoTracking()
                    .Include(v => v.VehicleType)
                    .Include(v => v.Brand)
                    .Where(v => tids.Contains(v.TenantId))
                    .OrderBy(v => v.VehicleNumber)
                    .ToListAsync(ct);

                var rateCards = await _context.RateCards.AsNoTracking()
                    .Where(r => tids.Contains(r.TenantId) && r.IsActive)
                    .Select(r => new { r.TenantId, r.VehicleId, r.VehicleTypeId })
                    .ToListAsync(ct);

                foreach (var v in vehicles)
                {
                    bool hasRate = rateCards.Any(r =>
                        r.TenantId == v.TenantId &&
                        (r.VehicleId == v.VehicleId || r.VehicleTypeId == v.VehicleTypeId));
                    if (hasRate) continue;

                    if (!MatchesStringFilter(req.VehicleTypeName, v.VehicleType?.TypeName)) continue;
                    if (!MatchesStringFilter(req.BrandName, v.Brand?.BrandName)) continue;
                    if (!MatchesStringFilter(req.VehicleNumber, v.VehicleNumber, v.ModelName)) continue;

                    rows.Add(new UnifiedAssetGapRow
                    {
                        Category = v.VehicleType?.TypeName ?? "Vehicle",
                        CodeOrPlate = v.VehicleNumber,
                        NameOrLabel = string.Join(" ", new[] { v.Brand?.BrandName, v.ModelName }.Where(s => !string.IsNullOrWhiteSpace(s))),
                        StatusLabel = "No Rate Card Mapped",
                        Detail = $"{v.OwnershipType} | {v.VehicleStatus}",
                        TenantName = TenantLabel(v.TenantId)
                    });
                }
                return (rows, rows.Count == 0
                    ? "All vehicles have an active rate card mapped (directly or via vehicle type)."
                    : $"Found {rows.Count} vehicle(s) with no active rate card mapped.");
            }

            case "assets_by_rate_unit":
            {
                if (!access.CanViewRateCards)
                    return (rows, "Permission required: viewing rate cards.");

                UnitsType? targetUnit = null;
                if (!string.IsNullOrWhiteSpace(req.UnitType) && Enum.TryParse<UnitsType>(req.UnitType.Trim(), true, out var parsedUnit))
                    targetUnit = parsedUnit;

                var cards = await _context.RateCards.AsNoTracking()
                    .Include(r => r.Vehicle)
                    .Include(r => r.VehicleType)
                    .Include(r => r.ImplementAsset)
                    .Include(r => r.ImplementMaster)
                    .Include(r => r.Items)
                    .Where(r => tids.Contains(r.TenantId) && r.IsActive)
                    .ToListAsync(ct);

                var wantVeh = string.IsNullOrWhiteSpace(req.Query) || !req.Query.Equals("implement_only", StringComparison.OrdinalIgnoreCase);
                var wantImp = string.IsNullOrWhiteSpace(req.Query) || !req.Query.Equals("vehicle_only", StringComparison.OrdinalIgnoreCase);

                foreach (var rc in cards)
                {
                    var matchingItems = rc.Items
                        .Where(it => !it.IsDelete && (!targetUnit.HasValue || it.UnitType == targetUnit.Value))
                        .ToList();
                    if (matchingItems.Count == 0) continue;

                    bool hasVeh = rc.VehicleId.HasValue || rc.VehicleTypeId.HasValue;
                    bool hasImp = rc.ImplementAssetId.HasValue || rc.ImplementMasterId.HasValue;
                    if (!wantImp && !hasVeh) continue;
                    if (!wantVeh && !hasImp) continue;
                    if (!MatchesStringFilter(req.VehicleTypeName, rc.VehicleType?.TypeName)) continue;
                    if (!MatchesStringFilter(req.VehicleNumber, rc.Vehicle?.VehicleNumber)) continue;
                    if (!MatchesStringFilter(req.ImplementCategory, rc.ImplementMaster?.ImplementationName)) continue;
                    if (!MatchesStringFilter(req.ImplementName, rc.ImplementAsset?.ImplementCode, rc.ImplementAsset?.Name)) continue;

                    var rateText = string.Join(", ", matchingItems.Select(it => $"₹{it.UnitRate:N0} / {it.UnitType}"));
                    var scope = hasVeh && hasImp ? "Vehicle + Implement" : hasImp ? "Implement" : "Vehicle";
                    var code = rc.Vehicle?.VehicleNumber ?? rc.ImplementAsset?.ImplementCode ?? rc.VehicleType?.TypeName ?? rc.ImplementMaster?.ImplementationName ?? "-";

                    rows.Add(new UnifiedAssetGapRow
                    {
                        Category = $"{scope} Rate Card",
                        CodeOrPlate = code,
                        NameOrLabel = rc.RateCardName,
                        StatusLabel = targetUnit.HasValue ? $"{targetUnit.Value} Charge" : "Active Rate Card",
                        Detail = rateText + (rc.WaitingChargePerHour is > 0 ? $" | Waiting ₹{rc.WaitingChargePerHour:N0}/hr" : string.Empty),
                        TenantName = TenantLabel(rc.TenantId)
                    });
                }
                var uLabel = targetUnit?.ToString() ?? "all units";
                return (rows, rows.Count == 0
                    ? $"No active rate cards found for {uLabel}."
                    : $"Found {rows.Count} active rate card(s) charged by {uLabel}.");
            }

            case "idle_vehicles":
            {
                if (!access.CanViewVehicles || !access.CanViewJobs)
                    return (rows, "Permission required: viewing vehicles and jobs.");

                var logQuery = _context.JobVehicleLogs.AsNoTracking()
                    .Where(l => tids.Contains(l.Job!.TenantId) && l.Job.JobStatus != JobStatusType.Cancelled);
                if (req.FromDate.HasValue) logQuery = logQuery.Where(l => l.WorkDate >= req.FromDate.Value);
                if (req.ToDate.HasValue) logQuery = logQuery.Where(l => l.WorkDate <= req.ToDate.Value);
                var usedIds = await logQuery.Select(l => l.VehicleId).Distinct().ToListAsync(ct);

                var vehicles = await _context.Vehicles.AsNoTracking()
                    .Include(v => v.VehicleType)
                    .Include(v => v.Brand)
                    .Where(v => tids.Contains(v.TenantId) && !usedIds.Contains(v.VehicleId))
                    .OrderBy(v => v.VehicleNumber)
                    .ToListAsync(ct);

                foreach (var v in vehicles)
                {
                    if (!MatchesStringFilter(req.VehicleTypeName, v.VehicleType?.TypeName)) continue;
                    rows.Add(new UnifiedAssetGapRow
                    {
                        Category = v.VehicleType?.TypeName ?? "Vehicle",
                        CodeOrPlate = v.VehicleNumber,
                        NameOrLabel = string.Join(" ", new[] { v.Brand?.BrandName, v.ModelName }.Where(s => !string.IsNullOrWhiteSpace(s))),
                        StatusLabel = "No Jobs Assigned",
                        Detail = $"Status: {v.VehicleStatus} | Meter: {v.CurrentKilometers?.ToString("0.##") ?? "-"}",
                        TenantName = TenantLabel(v.TenantId)
                    });
                }
                return (rows, rows.Count == 0
                    ? "Every vehicle has been used on at least one active job in this period."
                    : $"Found {rows.Count} idle vehicle(s) with no jobs in this period.");
            }

            case "idle_implements":
            {
                if (!access.CanViewImplements || !access.CanViewJobs)
                    return (rows, "Permission required: viewing implements and jobs.");

                var logQuery = _context.JobVehicleLogs.AsNoTracking()
                    .Where(l => tids.Contains(l.Job!.TenantId) && l.ImplementAssetId.HasValue && l.Job.JobStatus != JobStatusType.Cancelled);
                if (req.FromDate.HasValue) logQuery = logQuery.Where(l => l.WorkDate >= req.FromDate.Value);
                if (req.ToDate.HasValue) logQuery = logQuery.Where(l => l.WorkDate <= req.ToDate.Value);
                var usedIds = await logQuery.Select(l => l.ImplementAssetId!.Value).Distinct().ToListAsync(ct);

                var assets = await _context.ImplementAssets.AsNoTracking()
                    .Where(a => tids.Contains(a.TenantId) && !usedIds.Contains(a.ImplementAssetId))
                    .OrderBy(a => a.ImplementCode)
                    .ToListAsync(ct);

                foreach (var a in assets)
                {
                    var cat = a.ImplementMasterId.HasValue && masterMap.TryGetValue(a.ImplementMasterId.Value, out var mn) ? mn : "Implement";
                    rows.Add(new UnifiedAssetGapRow
                    {
                        Category = cat,
                        CodeOrPlate = a.ImplementCode,
                        NameOrLabel = a.Name ?? a.ImplementCode,
                        StatusLabel = "No Jobs Assigned",
                        Detail = $"{a.OwnershipType} | {a.Status}",
                        TenantName = TenantLabel(a.TenantId)
                    });
                }
                return (rows, rows.Count == 0
                    ? "Every implement has been used on at least one active job in this period."
                    : $"Found {rows.Count} unused implement(s) with no jobs in this period.");
            }

            case "vehicles_without_maintenance":
            {
                if (!access.CanViewVehicles || !access.CanViewMaintenance)
                    return (rows, "Permission required: viewing vehicles and maintenance.");

                var servicedIds = await _context.VehicleMaintenanceRecords.AsNoTracking()
                    .Where(m => tids.Contains(m.TenantId) && m.VehicleId.HasValue)
                    .Select(m => m.VehicleId!.Value)
                    .Distinct()
                    .ToListAsync(ct);

                var vehicles = await _context.Vehicles.AsNoTracking()
                    .Include(v => v.VehicleType)
                    .Include(v => v.Brand)
                    .Where(v => tids.Contains(v.TenantId) && !servicedIds.Contains(v.VehicleId))
                    .OrderBy(v => v.VehicleNumber)
                    .ToListAsync(ct);

                foreach (var v in vehicles)
                {
                    rows.Add(new UnifiedAssetGapRow
                    {
                        Category = v.VehicleType?.TypeName ?? "Vehicle",
                        CodeOrPlate = v.VehicleNumber,
                        NameOrLabel = string.Join(" ", new[] { v.Brand?.BrandName, v.ModelName }.Where(s => !string.IsNullOrWhiteSpace(s))),
                        StatusLabel = "No Service Record",
                        Detail = $"Meter: {v.CurrentKilometers?.ToString("0.##") ?? "-"} | {v.VehicleStatus}",
                        TenantName = TenantLabel(v.TenantId)
                    });
                }
                return (rows, rows.Count == 0
                    ? "All vehicles have at least one maintenance record logged."
                    : $"Found {rows.Count} vehicle(s) with no maintenance records logged yet.");
            }

            case "drivers_without_salary_config":
            {
                if (!access.CanViewDrivers || !access.CanViewSalaryConfigs)
                    return (rows, "Permission required: viewing drivers and salary configs.");

                var staffMappings = await _context.UserRoleMappings.AsNoTracking()
                    .Include(m => m.User)
                    .Include(m => m.Role)
                    .Where(m => tids.Contains(m.User!.TenantId) && m.IsActive && m.User.IsActive &&
                                (m.Role!.RoleName.Contains("Driver") || m.Role.RoleName.Contains("Operator") ||
                                 m.Role.RoleName.Contains("Loader") || m.Role.RoleName.Contains("Helper") ||
                                 m.Role.RoleName.Contains("Conductor")))
                    .ToListAsync(ct);

                var configs = await _context.SalaryConfigs.AsNoTracking()
                    .Where(s => tids.Contains(s.TenantId) && s.IsActive)
                    .Select(s => new { s.TenantId, s.UserId, s.RoleId })
                    .ToListAsync(ct);

                var seenUsers = new HashSet<long>();
                foreach (var sm in staffMappings)
                {
                    if (!seenUsers.Add(sm.UserId)) continue;
                    bool hasCfg = configs.Any(c =>
                        c.TenantId == sm.User!.TenantId &&
                        (c.UserId == sm.UserId || (!c.UserId.HasValue && c.RoleId == sm.RoleId)));
                    if (hasCfg) continue;

                    rows.Add(new UnifiedAssetGapRow
                    {
                        Category = sm.Role?.RoleName ?? "Staff",
                        CodeOrPlate = sm.User!.PhoneNo,
                        NameOrLabel = sm.User.Name,
                        StatusLabel = "No Salary Config",
                        Detail = "Missing both staff-specific and role-default rule",
                        TenantName = TenantLabel(sm.User.TenantId)
                    });
                }
                return (rows, rows.Count == 0
                    ? "All active drivers/crew have a salary config mapped."
                    : $"Found {rows.Count} staff member(s) without an active salary config.");
            }

            case "drivers_expiring_license":
            {
                if (!access.CanViewDrivers)
                    return (rows, "Permission required: viewing drivers.");

                var soon = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5.5)).AddDays(30);
                var drivers = await _context.DriverOperatorDetails.AsNoTracking()
                    .Include(d => d.User)
                    .Where(d => tids.Contains(d.TenantId) && d.IsActive &&
                                (string.IsNullOrEmpty(d.LicenseNo) || !d.LicenseExpiryDate.HasValue || d.LicenseExpiryDate.Value <= soon))
                    .ToListAsync(ct);

                foreach (var d in drivers)
                {
                    var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5.5));
                    var status = string.IsNullOrWhiteSpace(d.LicenseNo) ? "License Missing"
                        : !d.LicenseExpiryDate.HasValue ? "Expiry Date Missing"
                        : d.LicenseExpiryDate.Value < today ? "EXPIRED"
                        : "Expiring <= 30 Days";

                    rows.Add(new UnifiedAssetGapRow
                    {
                        Category = "Driver License",
                        CodeOrPlate = d.LicenseNo ?? "MISSING",
                        NameOrLabel = d.User?.Name ?? $"User #{d.UserId}",
                        StatusLabel = status,
                        Detail = d.LicenseExpiryDate.HasValue ? $"Expires: {d.LicenseExpiryDate.Value:yyyy-MM-dd}" : "No expiry date saved",
                        TenantName = TenantLabel(d.TenantId)
                    });
                }
                return (rows, rows.Count == 0
                    ? "All active drivers have valid licenses beyond 30 days."
                    : $"Found {rows.Count} driver(s) with missing or expiring/expired licenses.");
            }

            case "jobs_without_crew":
            {
                if (!access.CanViewJobs)
                    return (rows, "Permission required: viewing jobs.");

                var jobs = await _context.Jobs.AsNoTracking()
                    .Include(j => j.VehicleLogs)
                    .ThenInclude(l => l.CrewAssignments)
                    .Where(j => tids.Contains(j.TenantId) && j.JobStatus != JobStatusType.Cancelled &&
                                !j.VehicleLogs.Any(l => !l.IsDelete && l.CrewAssignments.Any(c => !c.IsDelete)))
                    .OrderByDescending(j => j.JobStartDate)
                    .ToListAsync(ct);

                foreach (var j in jobs)
                {
                    rows.Add(new UnifiedAssetGapRow
                    {
                        Category = "Job",
                        CodeOrPlate = j.JobKey,
                        NameOrLabel = j.WorkLocation ?? j.JobStartDate.ToString("yyyy-MM-dd"),
                        StatusLabel = "No Driver / Crew",
                        Detail = $"{j.JobStatus} | ₹{j.TotalAmount:N0}",
                        TenantName = TenantLabel(j.TenantId)
                    });
                }
                return (rows, rows.Count == 0
                    ? "Every active job has at least one crew member assigned."
                    : $"Found {rows.Count} job(s) without a driver or crew assigned.");
            }

            case "expenses_without_asset":
            {
                if (!access.CanViewExpenses)
                    return (rows, "Permission required: viewing expenses.");

                var exps = await _context.Expenses.AsNoTracking()
                    .Include(e => e.ExpenseCategory)
                    .Where(e => tids.Contains(e.TenantId) && !e.VehicleId.HasValue && !e.ImplementAssetId.HasValue)
                    .OrderByDescending(e => e.ExpenseDate)
                    .ToListAsync(ct);

                foreach (var e in exps)
                {
                    rows.Add(new UnifiedAssetGapRow
                    {
                        Category = e.ExpenseCategory?.CategoryName ?? "Expense",
                        CodeOrPlate = e.ExpenseDate.ToString("yyyy-MM-dd"),
                        NameOrLabel = e.Title,
                        StatusLabel = "Unassigned / General",
                        Detail = $"₹{e.Amount:N0} | {e.PaymentMode}",
                        TenantName = TenantLabel(e.TenantId)
                    });
                }
                return (rows, rows.Count == 0
                    ? "All expenses are linked to a vehicle or implement."
                    : $"Found {rows.Count} general expense(s) not linked to any vehicle or implement.");
            }

            case "inactive_assets":
            {
                if (access.CanViewVehicles)
                {
                    var vehs = await _context.Vehicles.AsNoTracking()
                        .Include(v => v.VehicleType)
                        .Where(v => tids.Contains(v.TenantId) && (v.VehicleStatus == Status.Inactive || v.VehicleStatus == Status.Maintenance))
                        .ToListAsync(ct);
                    foreach (var v in vehs)
                    {
                        rows.Add(new UnifiedAssetGapRow
                        {
                            Category = v.VehicleType?.TypeName ?? "Vehicle",
                            CodeOrPlate = v.VehicleNumber,
                            NameOrLabel = v.ModelName ?? v.VehicleNumber,
                            StatusLabel = v.VehicleStatus.ToString(),
                            Detail = $"{v.OwnershipType}",
                            TenantName = TenantLabel(v.TenantId)
                        });
                    }
                }
                if (access.CanViewImplements)
                {
                    var imps = await _context.ImplementAssets.AsNoTracking()
                        .Where(a => tids.Contains(a.TenantId) && (a.Status == Status.Inactive || a.Status == Status.Maintenance))
                        .ToListAsync(ct);
                    foreach (var a in imps)
                    {
                        rows.Add(new UnifiedAssetGapRow
                        {
                            Category = "Implement",
                            CodeOrPlate = a.ImplementCode,
                            NameOrLabel = a.Name ?? a.ImplementCode,
                            StatusLabel = a.Status.ToString(),
                            Detail = $"{a.OwnershipType}",
                            TenantName = TenantLabel(a.TenantId)
                        });
                    }
                }
                return (rows, rows.Count == 0
                    ? "All vehicles and implements are currently Active/Available."
                    : $"Found {rows.Count} asset(s) currently in Maintenance or Inactive status.");
            }

            default:
                return (rows, $"Unsupported gap audit type '{gapType}'.");
        }
    }
}
