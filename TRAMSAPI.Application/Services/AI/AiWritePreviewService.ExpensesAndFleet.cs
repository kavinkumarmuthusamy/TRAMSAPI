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
        var implementAssetIdArg = AiSecurityHelper.TryGetLong(args, "implementAssetId");
        var implementNameArg = AiSecurityHelper.TryGetString(args, "implementName");
        var vendorName = AiSecurityHelper.TryGetString(args, "vendorName");
        var billNumber = AiSecurityHelper.TryGetString(args, "billNumber");
        var description = AiSecurityHelper.TryGetString(args, "description");

        if (string.IsNullOrWhiteSpace(title) || amount == null || amount < 0.01m)
            return new AiWritePreviewOutcome(
                false,
                false,
                true,
                "To add an expense in TRAMS, please share:\n\n" +
                "1. **Title** (e.g., Diesel Fill, Toll Fee, Tyre Repair)\n" +
                "2. **Category** *(Fuel, Maintenance, Toll, Food, Office, Other)*\n" +
                "3. **Amount (INR)** *(at least ₹0.01, e.g., 2500)*\n" +
                "4. **Vehicle / Implement** *(optional — or leave as General)*\n" +
                "5. **Payment Mode & Date** *(Cash, UPI, Bank Transfer, Card; defaults to today)*",
                null,
                new());

        var lenErr = ValidateLength(title, 150, "Expense title")
                     ?? ValidateLength(paymentMode, 50, "Payment mode")
                     ?? ValidateLength(vendorName, 150, "Vendor name")
                     ?? ValidateLength(billNumber, 100, "Bill number")
                     ?? ValidateLength(description, 500, "Description");
        if (lenErr != null)
            return ValidationError(lenErr);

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
            var isMaintKeyword = title.Contains("oil", StringComparison.OrdinalIgnoreCase)
                                 || title.Contains("repair", StringComparison.OrdinalIgnoreCase)
                                 || title.Contains("tyre", StringComparison.OrdinalIgnoreCase)
                                 || title.Contains("tire", StringComparison.OrdinalIgnoreCase)
                                 || title.Contains("puncture", StringComparison.OrdinalIgnoreCase)
                                 || title.Contains("spare", StringComparison.OrdinalIgnoreCase)
                                 || title.Contains("service", StringComparison.OrdinalIgnoreCase);
            var isTollKeyword = title.Contains("toll", StringComparison.OrdinalIgnoreCase)
                                || title.Contains("fastag", StringComparison.OrdinalIgnoreCase);

            resolvedCat = catItems.FirstOrDefault(c => title.Contains(c.CategoryName, StringComparison.OrdinalIgnoreCase))
                          ?? (isFuelKeyword ? catItems.FirstOrDefault(c => c.CategoryName.Contains("fuel", StringComparison.OrdinalIgnoreCase) || c.CategoryName.Contains("diesel", StringComparison.OrdinalIgnoreCase)) : null)
                          ?? (isMaintKeyword ? catItems.FirstOrDefault(c => c.CategoryName.Contains("maint", StringComparison.OrdinalIgnoreCase) || c.CategoryName.Contains("repair", StringComparison.OrdinalIgnoreCase) || c.CategoryName.Contains("service", StringComparison.OrdinalIgnoreCase)) : null)
                          ?? (isTollKeyword ? catItems.FirstOrDefault(c => c.CategoryName.Contains("toll", StringComparison.OrdinalIgnoreCase)) : null)
                          ?? catItems.FirstOrDefault();
        }

        if (resolvedCat == null)
            return new AiWritePreviewOutcome(false, false, false, "No active expense category found in your organization.", null, new());

        var (vehicleId, resolvedVehicleNumber, vehIssue) = await ResolveVehicleAsync(
            permissions.TenantId, vehicleIdArg, vehicleNumberArg, $"Create expense '{title}' ₹{amount.Value:0.##}", ct);
        if (vehIssue != null)
            return vehIssue;

        var (implementAssetId, resolvedImplementLabel, impIssue) = await ResolveImplementAssetAsync(
            permissions.TenantId, implementAssetIdArg, implementNameArg, $"Create expense '{title}' ₹{amount.Value:0.##}", ct);
        if (impIssue != null)
            return impIssue;

        if (vehicleId.HasValue && implementAssetId.HasValue)
            return ValidationError("Link an expense to either a Vehicle OR an Implement Asset, not both.");

        var isForVehicle = vehicleId.HasValue;
        var payload = new
        {
            ExpenseCategoryId = resolvedCat.ExpenseCategoryId,
            IsForVehicle = isForVehicle,
            VehicleId = vehicleId,
            ImplementAssetId = isForVehicle ? null : implementAssetId,
            ExpenseDate = expenseDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Title = title.Trim(),
            Amount = amount.Value,
            PaymentMode = paymentMode.Trim(),
            VendorName = vendorName,
            BillNumber = billNumber,
            Description = description
        };

        var changes = new List<AiFieldDiffDto>
        {
            new() { Field = "Title", Before = "-", After = title.Trim() },
            new() { Field = "Category", Before = "-", After = resolvedCat.CategoryName },
            new() { Field = "Amount", Before = "-", After = $"₹{amount.Value:N2}" },
            new() { Field = "Date", Before = "-", After = expenseDate.ToString("yyyy-MM-dd") },
            new() { Field = "Payment Mode", Before = "-", After = paymentMode.Trim() }
        };
        if (!string.IsNullOrWhiteSpace(resolvedVehicleNumber))
            changes.Add(new() { Field = "Vehicle", Before = "-", After = resolvedVehicleNumber });
        if (!string.IsNullOrWhiteSpace(resolvedImplementLabel))
            changes.Add(new() { Field = "Implement Asset", Before = "-", After = resolvedImplementLabel });
        if (!string.IsNullOrWhiteSpace(vendorName))
            changes.Add(new() { Field = "Vendor", Before = "-", After = vendorName });

        var targetSuffix = !string.IsNullOrWhiteSpace(resolvedVehicleNumber)
            ? $" for {resolvedVehicleNumber}"
            : (!string.IsNullOrWhiteSpace(resolvedImplementLabel) ? $" for {resolvedImplementLabel}" : string.Empty);
        return await PersistProposalAsync(
            permissions, convId, tool, "Expense", null, title.Trim(),
            $"Create new expense '{title.Trim()}' ({resolvedCat.CategoryName}) for ₹{amount.Value:N2}{targetSuffix} on {expenseDate:yyyy-MM-dd}", payload, changes, ct);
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

        if (newAmount < 0.01m)
            return ValidationError("Expense amount must be at least ₹0.01.");
        if (string.IsNullOrWhiteSpace(newTitle))
            return ValidationError("Expense title is required.");
        var updLenErr = ValidateLength(newTitle, 150, "Expense title")
                        ?? ValidateLength(newMode, 50, "Payment mode")
                        ?? ValidateLength(newVendor, 150, "Vendor name")
                        ?? ValidateLength(newDesc, 500, "Description");
        if (updLenErr != null)
            return ValidationError(updLenErr);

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
}
