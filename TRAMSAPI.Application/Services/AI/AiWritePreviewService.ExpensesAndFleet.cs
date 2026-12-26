using System.Globalization;
using TRAMSAPI.Application.DTOs;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Expenses;
using TRAMSAPI.Application.Interfaces;

namespace TRAMSAPI.Application.Services;

public partial class AiWritePreviewService
{
    private async Task<AiWritePreviewOutcome> PrepareCreateExpenseAsync(
        AiPermissionSnapshot permissions, long convId, AiToolDescriptor tool, Dictionary<string, object?> args, CancellationToken ct)
    {
        var title = AiSecurityHelper.TryGetString(args, "title");
        var amount = AiSecurityHelper.TryGetDecimal(args, "amount");
        var expenseDate = AiSecurityHelper.TryGetDateOnly(args, "expenseDate") ?? IstToday();
        var paymentMode = AiSecurityHelper.TryGetString(args, "paymentMode") ?? "Cash";
        var categoryId = AiSecurityHelper.TryGetLong(args, "expenseCategoryId");
        var categoryNameArg = AiSecurityHelper.TryGetString(args, "categoryName");
        var vehicleIdArg = AiSecurityHelper.TryGetLong(args, "vehicleId");
        var vehicleNumberArg = AiSecurityHelper.TryGetString(args, "vehicleNumber");
        var vendorName = AiSecurityHelper.TryGetString(args, "vendorName");
        var billNumber = AiSecurityHelper.TryGetString(args, "billNumber");
        var description = AiSecurityHelper.TryGetString(args, "description");

        if (string.IsNullOrWhiteSpace(title) || amount == null || amount <= 0)
            return new AiWritePreviewOutcome(
                false,
                false,
                true,
                "To add an expense in TRAMS, please share:\n\n" +
                "1. **Title** (e.g., Diesel Fill, Toll Fee, Tyre Repair)\n" +
                "2. **Category** *(Fuel, Maintenance, Toll, Food, Office, Other)*\n" +
                "3. **Amount (INR)** *(e.g., 2500)*\n" +
                "4. **Vehicle Number** *(optional — or leave as General)*\n" +
                "5. **Payment Mode & Date** *(Cash, UPI, Bank Transfer, Card; defaults to today)*",
                null,
                new());

        var cats = await _expenseCategoryService.GetAllAsync(new ExpenseCategoryFilterDto { TenantId = permissions.TenantId, IsActive = true, PageSize = 50 });
        var catItems = cats.Data?.Items ?? Array.Empty<ExpenseCategoryDto>();
        ExpenseCategoryDto? resolvedCat = categoryId.HasValue
            ? catItems.FirstOrDefault(c => c.ExpenseCategoryId == categoryId.Value)
            : null;

        if (resolvedCat == null && !string.IsNullOrWhiteSpace(categoryNameArg))
        {
            var catMatches = catItems.Where(c => c.CategoryName.Contains(categoryNameArg, StringComparison.OrdinalIgnoreCase)).ToList();
            if (catMatches.Count > 1)
            {
                return new AiWritePreviewOutcome(false, false, true, "Multiple expense categories matched. Pick one:", null,
                    catMatches.Select(c => new AiClarificationOptionDto { Label = c.CategoryName, Value = $"Use expenseCategoryId {c.ExpenseCategoryId} ({c.CategoryName})" }).ToList());
            }
            resolvedCat = catMatches.FirstOrDefault();
        }

        if (resolvedCat == null)
        {
            var isFuelKeyword = title.Contains("diesel", StringComparison.OrdinalIgnoreCase)
                                || title.Contains("petrol", StringComparison.OrdinalIgnoreCase)
                                || title.Contains("fuel", StringComparison.OrdinalIgnoreCase);
            resolvedCat = catItems.FirstOrDefault(c => title.Contains(c.CategoryName, StringComparison.OrdinalIgnoreCase))
                          ?? (isFuelKeyword ? catItems.FirstOrDefault(c => c.CategoryName.Contains("fuel", StringComparison.OrdinalIgnoreCase) || c.CategoryName.Contains("diesel", StringComparison.OrdinalIgnoreCase)) : null)
                          ?? catItems.FirstOrDefault();
        }

        if (resolvedCat == null)
            return new AiWritePreviewOutcome(false, false, false, "No active expense category found in your organization.", null, new());

        var (vehicleId, resolvedVehicleNumber, vehIssue) = await ResolveVehicleAsync(
            permissions.TenantId, vehicleIdArg, vehicleNumberArg, $"Create expense '{title}' ₹{amount.Value:0.##}", ct);
        if (vehIssue != null)
            return vehIssue;

        var isForVehicle = vehicleId.HasValue;
        var payload = new
        {
            ExpenseCategoryId = resolvedCat.ExpenseCategoryId,
            IsForVehicle = isForVehicle,
            VehicleId = vehicleId,
            ExpenseDate = expenseDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Title = title,
            Amount = amount.Value,
            PaymentMode = paymentMode,
            VendorName = vendorName,
            BillNumber = billNumber,
            Description = description
        };

        var changes = new List<AiFieldDiffDto>
        {
            new() { Field = "Title", Before = "-", After = title },
            new() { Field = "Category", Before = "-", After = resolvedCat.CategoryName },
            new() { Field = "Amount", Before = "-", After = $"₹{amount.Value:N2}" },
            new() { Field = "Date", Before = "-", After = expenseDate.ToString("yyyy-MM-dd") },
            new() { Field = "Payment Mode", Before = "-", After = paymentMode }
        };
        if (!string.IsNullOrWhiteSpace(resolvedVehicleNumber))
            changes.Add(new() { Field = "Vehicle", Before = "-", After = resolvedVehicleNumber });
        if (!string.IsNullOrWhiteSpace(vendorName))
            changes.Add(new() { Field = "Vendor", Before = "-", After = vendorName });

        var summarySuffix = string.IsNullOrWhiteSpace(resolvedVehicleNumber) ? string.Empty : $" for {resolvedVehicleNumber}";
        return await PersistProposalAsync(
            permissions, convId, tool, "Expense", null, title,
            $"Create new expense '{title}' ({resolvedCat.CategoryName}) for ₹{amount.Value:N2}{summarySuffix} on {expenseDate:yyyy-MM-dd}", payload, changes, ct);
    }

    private async Task<AiWritePreviewOutcome> PrepareUpdateOrDeleteExpenseAsync(
        AiPermissionSnapshot permissions, long convId, AiToolDescriptor tool, Dictionary<string, object?> args, bool isDelete, CancellationToken ct)
    {
        var expenseId = AiSecurityHelper.TryGetLong(args, "expenseId");
        ExpenseDto? existing = null;

        if (expenseId.HasValue && expenseId.Value > 0)
        {
            var byId = await _expenseService.GetByIdAsync(expenseId.Value);
            if (!byId.Success || byId.Data == null)
                return new AiWritePreviewOutcome(false, false, false, $"Expense #{expenseId.Value} was not found.", null, new());
            existing = byId.Data;
        }
        else
        {
            var query = AiSecurityHelper.TryGetString(args, "searchQuery");
            var targetDate = AiSecurityHelper.TryGetDateOnly(args, "targetDate");
            var list = await _expenseService.GetAllAsync(new ExpenseFilterDto
            {
                TenantId = permissions.TenantId,
                Search = query,
                FromDate = targetDate,
                ToDate = targetDate,
                PageNumber = 1,
                PageSize = 10
            });

            var matches = list.Data?.Items ?? Array.Empty<ExpenseDto>();
            if (matches.Count == 0)
                return new AiWritePreviewOutcome(false, false, false, "No matching expense was found in your organization for that date/query.", null, new());

            if (matches.Count > 1)
            {
                var options = matches.Select(e => new AiClarificationOptionDto
                {
                    Label = $"Expense #{e.ExpenseId}: {e.Title} ({e.VehicleNumber ?? "General"}) on {e.ExpenseDate:dd-MM-yyyy} — ₹{e.Amount:N2}",
                    Value = isDelete
                        ? $"Delete expense #{e.ExpenseId}"
                        : $"Update expense #{e.ExpenseId} amount to {AiSecurityHelper.TryGetDecimal(args, "amount") ?? e.Amount}"
                }).ToList();

                return new AiWritePreviewOutcome(false, false, true, "Multiple matching expenses found. Please clarify which expense you want:", null, options);
            }

            existing = matches[0];
        }

        if (isDelete)
        {
            var deletePayload = new { ExpenseId = existing.ExpenseId };
            var delChanges = new List<AiFieldDiffDto>
            {
                new() { Field = "Expense", Before = $"#{existing.ExpenseId} - {existing.Title}", After = "[SOFT DELETE]" },
                new() { Field = "Amount", Before = $"₹{existing.Amount:N2}", After = "Soft-deleted (archived)" },
                new() { Field = "Date", Before = existing.ExpenseDate.ToString("yyyy-MM-dd"), After = "Removed from active totals" }
            };
            return await PersistProposalAsync(
                permissions, convId, tool, "Expense", existing.ExpenseId, $"{existing.Title} (#{existing.ExpenseId})",
                $"SOFT-DELETE Expense #{existing.ExpenseId} ('{existing.Title}', ₹{existing.Amount:N2} on {existing.ExpenseDate:yyyy-MM-dd})",
                deletePayload, delChanges, ct);
        }

        var newAmount = AiSecurityHelper.TryGetDecimal(args, "amount") ?? existing.Amount;
        var newTitle = AiSecurityHelper.TryGetString(args, "title") ?? existing.Title;
        var newMode = AiSecurityHelper.TryGetString(args, "paymentMode") ?? existing.PaymentMode;
        var newVendor = AiSecurityHelper.TryGetString(args, "vendorName") ?? existing.VendorName;
        var newDate = AiSecurityHelper.TryGetDateOnly(args, "expenseDate") ?? existing.ExpenseDate;
        var newDesc = AiSecurityHelper.TryGetString(args, "description") ?? existing.Description;

        if (newAmount <= 0)
            return new AiWritePreviewOutcome(false, false, false, "Expense amount must be greater than zero.", null, new());

        var updatePayload = new
        {
            ExpenseId = existing.ExpenseId,
            ExpenseCategoryId = existing.ExpenseCategoryId,
            IsForVehicle = existing.IsForVehicle,
            VehicleId = existing.VehicleId,
            ImplementAssetId = existing.ImplementAssetId,
            VehicleMaintenanceRecordId = existing.VehicleMaintenanceRecordId,
            ExpenseDate = newDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Title = newTitle,
            Amount = newAmount,
            PaymentMode = newMode,
            VendorName = newVendor,
            BillNumber = existing.BillNumber,
            BillImageUrl = existing.BillImageUrl,
            Description = newDesc
        };

        var changes = new List<AiFieldDiffDto>();
        if (newAmount != existing.Amount) changes.Add(new() { Field = "Amount", Before = $"₹{existing.Amount:N2}", After = $"₹{newAmount:N2}" });
        if (!string.Equals(newTitle, existing.Title, StringComparison.Ordinal)) changes.Add(new() { Field = "Title", Before = existing.Title, After = newTitle });
        if (!string.Equals(newMode, existing.PaymentMode, StringComparison.Ordinal)) changes.Add(new() { Field = "Payment Mode", Before = existing.PaymentMode, After = newMode });
        if (newDate != existing.ExpenseDate) changes.Add(new() { Field = "Date", Before = existing.ExpenseDate.ToString("yyyy-MM-dd"), After = newDate.ToString("yyyy-MM-dd") });
        if (changes.Count == 0) changes.Add(new() { Field = "Record", Before = $"₹{existing.Amount:N2}", After = $"₹{newAmount:N2}" });

        return await PersistProposalAsync(
            permissions, convId, tool, "Expense", existing.ExpenseId, $"{existing.Title} (#{existing.ExpenseId})",
            $"Update Expense #{existing.ExpenseId} ('{existing.Title}'): ₹{existing.Amount:N2} → ₹{newAmount:N2}",
            updatePayload, changes, ct);
    }

    private async Task<AiWritePreviewOutcome> PrepareVehicleMeterAsync(
        AiPermissionSnapshot permissions, long convId, AiToolDescriptor tool, Dictionary<string, object?> args, CancellationToken ct)
    {
        var vehicleIdArg = AiSecurityHelper.TryGetLong(args, "vehicleId");
        var vehicleNum = AiSecurityHelper.TryGetString(args, "vehicleNumber");
        var readingVal = AiSecurityHelper.TryGetDecimal(args, "readingValue");

        if (readingVal == null || readingVal < 0)
            return new AiWritePreviewOutcome(false, false, false, "A non-negative meter reading value is required.", null, new());

        var (vehicleId, _, vehIssue) = await ResolveVehicleAsync(
            permissions.TenantId, vehicleIdArg, vehicleNum, $"Update meter reading to {readingVal.Value:0.##}", ct);
        if (vehIssue != null)
            return vehIssue;
        if (!vehicleId.HasValue)
            return new AiWritePreviewOutcome(false, false, true, "Which vehicle should this meter reading be applied to?", null, new());

        var vehRes = await _vehicleService.GetByIdAsync(vehicleId.Value, permissions.TenantId);
        if (!vehRes.Success || vehRes.Data == null)
            return new AiWritePreviewOutcome(false, false, false, $"Vehicle #{vehicleId} not found.", null, new());

        var v = vehRes.Data;
        var payload = new { VehicleId = v.VehicleId, CurrentKilometers = readingVal.Value };
        var changes = new List<AiFieldDiffDto>
        {
            new() { Field = "Current KM / Hours", Before = v.CurrentKilometers?.ToString("0.##") ?? "-", After = readingVal.Value.ToString("0.##") }
        };

        return await PersistProposalAsync(
            permissions, convId, tool, "Vehicle", v.VehicleId, v.VehicleNumber,
            $"Update {v.VehicleNumber} meter reading: {v.CurrentKilometers?.ToString("0.##") ?? "unset"} → {readingVal.Value:0.##}",
            payload, changes, ct);
    }

    private async Task<AiWritePreviewOutcome> PrepareCreateMaintenanceAsync(
        AiPermissionSnapshot permissions, long convId, AiToolDescriptor tool, Dictionary<string, object?> args, CancellationToken ct)
    {
        var vehicleIdArg = AiSecurityHelper.TryGetLong(args, "vehicleId");
        var vehicleNum = AiSecurityHelper.TryGetString(args, "vehicleNumber");
        var maintTypeId = AiSecurityHelper.TryGetLong(args, "maintenanceTypeId");
        var maintTypeName = AiSecurityHelper.TryGetString(args, "maintenanceTypeName");
        var serviceDate = AiSecurityHelper.TryGetDateOnly(args, "serviceDate") ?? IstToday();
        var serviceReading = AiSecurityHelper.TryGetDecimal(args, "serviceReading");
        var nextReading = AiSecurityHelper.TryGetDecimal(args, "nextServiceReading");
        var providerName = AiSecurityHelper.TryGetString(args, "serviceProviderName");
        var desc = AiSecurityHelper.TryGetString(args, "description");

        var (vehicleId, resolvedVehicleNum, vehIssue) = await ResolveVehicleAsync(
            permissions.TenantId, vehicleIdArg, vehicleNum, $"Log maintenance on {serviceDate:yyyy-MM-dd}", ct);
        if (vehIssue != null)
            return vehIssue;
        if (!vehicleId.HasValue)
            return new AiWritePreviewOutcome(false, false, true, "Specify which vehicle this maintenance reading belongs to.", null, new());

        var typesRes = await _maintenanceTypeService.GetAllAsync(permissions.TenantId, true, new PaginationFilterDto { TenantId = permissions.TenantId, PageSize = 50 }, ct);
        var typeItems = typesRes.Data?.Items ?? Array.Empty<DTOs.MaintenanceTypes.MaintenanceTypeDto>();
        var matchedType = maintTypeId.HasValue
            ? typeItems.FirstOrDefault(t => t.MaintenanceTypeId == maintTypeId.Value)
            : null;

        if (matchedType == null && !string.IsNullOrWhiteSpace(maintTypeName))
        {
            var typeMatches = typeItems.Where(t => t.MaintenanceName.Contains(maintTypeName, StringComparison.OrdinalIgnoreCase)).ToList();
            if (typeMatches.Count > 1)
            {
                return new AiWritePreviewOutcome(false, false, true, "Multiple maintenance types matched. Pick one:", null,
                    typeMatches.Select(t => new AiClarificationOptionDto { Label = t.MaintenanceName, Value = $"Use maintenanceTypeId {t.MaintenanceTypeId} ({t.MaintenanceName})" }).ToList());
            }
            matchedType = typeMatches.FirstOrDefault();
        }
        matchedType ??= typeItems.FirstOrDefault();
        if (matchedType == null)
            return new AiWritePreviewOutcome(false, false, false, "No active maintenance type found.", null, new());

        var payload = new
        {
            VehicleId = vehicleId.Value,
            MaintenanceTypeId = matchedType.MaintenanceTypeId,
            ServiceDate = serviceDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ServiceReading = serviceReading,
            NextServiceReading = nextReading,
            ServiceProviderName = providerName,
            Description = desc
        };

        var vehLabel = resolvedVehicleNum ?? $"Vehicle #{vehicleId.Value}";
        var changes = new List<AiFieldDiffDto>
        {
            new() { Field = "Vehicle", Before = "-", After = vehLabel },
            new() { Field = "Maintenance Type", Before = "-", After = matchedType.MaintenanceName },
            new() { Field = "Service Date", Before = "-", After = serviceDate.ToString("yyyy-MM-dd") },
            new() { Field = "Service Reading", Before = "-", After = serviceReading?.ToString("0.##") ?? "-" }
        };
        if (nextReading.HasValue)
            changes.Add(new() { Field = "Next Due Reading", Before = "-", After = nextReading.Value.ToString("0.##") });
        if (!string.IsNullOrWhiteSpace(providerName))
            changes.Add(new() { Field = "Service Provider", Before = "-", After = providerName });

        return await PersistProposalAsync(
            permissions, convId, tool, "VehicleMaintenanceRecord", null, $"{vehLabel} - {matchedType.MaintenanceName}",
            $"Log {matchedType.MaintenanceName} for {vehLabel} on {serviceDate:yyyy-MM-dd} (Reading: {serviceReading?.ToString("0.##") ?? "-"})",
            payload, changes, ct);
    }
}
