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
        var expenseDate = AiSecurityHelper.TryGetDateOnly(args, "expenseDate") ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var paymentMode = AiSecurityHelper.TryGetString(args, "paymentMode") ?? "Cash";
        var categoryId = AiSecurityHelper.TryGetLong(args, "expenseCategoryId");
        var vehicleId = AiSecurityHelper.TryGetLong(args, "vehicleId");
        var vehicleNumber = AiSecurityHelper.TryGetString(args, "vehicleNumber");
        var vendorName = AiSecurityHelper.TryGetString(args, "vendorName");
        var billNumber = AiSecurityHelper.TryGetString(args, "billNumber");
        var description = AiSecurityHelper.TryGetString(args, "description");

        if (string.IsNullOrWhiteSpace(title) || amount == null || amount <= 0)
            return new AiWritePreviewOutcome(false, false, false, "Creating an expense requires a valid title and amount > 0.", null, new());

        if (!categoryId.HasValue)
        {
            var cats = await _expenseCategoryService.GetAllAsync(new ExpenseCategoryFilterDto { TenantId = permissions.TenantId, IsActive = true, PageSize = 50 });
            var firstCat = cats.Data?.Items.FirstOrDefault(c => title.Contains(c.CategoryName, StringComparison.OrdinalIgnoreCase))
                           ?? cats.Data?.Items.FirstOrDefault();
            categoryId = firstCat?.ExpenseCategoryId;
        }

        if (!categoryId.HasValue)
            return new AiWritePreviewOutcome(false, false, false, "No active expense category found in your organization.", null, new());

        if (!vehicleId.HasValue && !string.IsNullOrWhiteSpace(vehicleNumber))
        {
            var vehLookup = await _vehicleService.GetAllAsync(permissions.TenantId, new PaginationFilterDto { TenantId = permissions.TenantId, Search = vehicleNumber, PageSize = 5 });
            var matches = vehLookup.Data?.Items ?? Array.Empty<VehicleResponseDto>();
            if (matches.Count > 1)
            {
                return new AiWritePreviewOutcome(false, false, true, "Multiple vehicles matched that number. Pick one:", null,
                    matches.Select(v => new AiClarificationOptionDto { Label = $"{v.VehicleNumber} ({v.ModelName ?? v.TypeName})", Value = $"Use vehicleId {v.VehicleId} ({v.VehicleNumber})" }).ToList());
            }
            vehicleId = matches.FirstOrDefault()?.VehicleId;
        }

        var isForVehicle = vehicleId.HasValue;
        var payload = new
        {
            ExpenseCategoryId = categoryId.Value,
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
            new() { Field = "Amount", Before = "-", After = $"₹{amount.Value:N2}" },
            new() { Field = "Date", Before = "-", After = expenseDate.ToString("yyyy-MM-dd") },
            new() { Field = "Payment Mode", Before = "-", After = paymentMode }
        };

        return await PersistProposalAsync(
            permissions, convId, tool, "Expense", null, title,
            $"Create new expense '{title}' for ₹{amount.Value:N2} on {expenseDate:yyyy-MM-dd}", payload, changes, ct);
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
        var vehicleId = AiSecurityHelper.TryGetLong(args, "vehicleId");
        var vehicleNum = AiSecurityHelper.TryGetString(args, "vehicleNumber");
        var readingVal = AiSecurityHelper.TryGetDecimal(args, "readingValue");

        if (readingVal == null || readingVal < 0)
            return new AiWritePreviewOutcome(false, false, false, "A non-negative meter reading value is required.", null, new());

        if (!vehicleId.HasValue || vehicleId.Value <= 0)
        {
            if (string.IsNullOrWhiteSpace(vehicleNum))
                return new AiWritePreviewOutcome(false, false, true, "Which vehicle should this meter reading be applied to?", null, new());

            var search = await _vehicleService.GetAllAsync(permissions.TenantId, new PaginationFilterDto { TenantId = permissions.TenantId, Search = vehicleNum, PageSize = 5 });
            var matches = search.Data?.Items ?? Array.Empty<VehicleResponseDto>();
            if (matches.Count == 0)
                return new AiWritePreviewOutcome(false, false, false, $"No vehicle found matching '{vehicleNum}'.", null, new());
            if (matches.Count > 1)
            {
                return new AiWritePreviewOutcome(false, false, true, "Multiple vehicles matched. Select the exact vehicle:", null,
                    matches.Select(v => new AiClarificationOptionDto { Label = $"{v.VehicleNumber} ({v.ModelName ?? v.TypeName})", Value = $"Update vehicle #{v.VehicleId} ({v.VehicleNumber}) reading to {readingVal}" }).ToList());
            }
            vehicleId = matches[0].VehicleId;
        }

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
        var vehicleId = AiSecurityHelper.TryGetLong(args, "vehicleId");
        var vehicleNum = AiSecurityHelper.TryGetString(args, "vehicleNumber");
        var maintTypeId = AiSecurityHelper.TryGetLong(args, "maintenanceTypeId");
        var serviceDate = AiSecurityHelper.TryGetDateOnly(args, "serviceDate") ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var serviceReading = AiSecurityHelper.TryGetDecimal(args, "serviceReading");
        var nextReading = AiSecurityHelper.TryGetDecimal(args, "nextServiceReading");
        var providerName = AiSecurityHelper.TryGetString(args, "serviceProviderName");
        var desc = AiSecurityHelper.TryGetString(args, "description");

        if (!vehicleId.HasValue && !string.IsNullOrWhiteSpace(vehicleNum))
        {
            var search = await _vehicleService.GetAllAsync(permissions.TenantId, new PaginationFilterDto { TenantId = permissions.TenantId, Search = vehicleNum, PageSize = 5 });
            vehicleId = search.Data?.Items.FirstOrDefault()?.VehicleId;
        }
        if (!vehicleId.HasValue)
            return new AiWritePreviewOutcome(false, false, true, "Specify which vehicle this maintenance reading belongs to.", null, new());

        if (!maintTypeId.HasValue)
        {
            var types = await _maintenanceTypeService.GetAllAsync(permissions.TenantId, true, new PaginationFilterDto { TenantId = permissions.TenantId, PageSize = 20 }, ct);
            maintTypeId = types.Data?.Items.FirstOrDefault()?.MaintenanceTypeId;
        }
        if (!maintTypeId.HasValue)
            return new AiWritePreviewOutcome(false, false, false, "No active maintenance type found.", null, new());

        var payload = new
        {
            VehicleId = vehicleId.Value,
            MaintenanceTypeId = maintTypeId.Value,
            ServiceDate = serviceDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ServiceReading = serviceReading,
            NextServiceReading = nextReading,
            ServiceProviderName = providerName,
            Description = desc
        };

        var changes = new List<AiFieldDiffDto>
        {
            new() { Field = "Vehicle ID", Before = "-", After = $"#{vehicleId.Value}" },
            new() { Field = "Service Date", Before = "-", After = serviceDate.ToString("yyyy-MM-dd") },
            new() { Field = "Service Reading", Before = "-", After = serviceReading?.ToString("0.##") ?? "-" }
        };

        return await PersistProposalAsync(
            permissions, convId, tool, "VehicleMaintenanceRecord", null, $"Service on Vehicle #{vehicleId.Value}",
            $"Log maintenance record for Vehicle #{vehicleId.Value} on {serviceDate:yyyy-MM-dd} (Reading: {serviceReading?.ToString("0.##") ?? "-"})",
            payload, changes, ct);
    }
}
