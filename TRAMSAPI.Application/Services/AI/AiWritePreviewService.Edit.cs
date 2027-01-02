using System.Text.Json;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public partial class AiWritePreviewService
{
    private sealed record FieldSpec(string Key, string Label, string InputType, List<string>? Options = null);

    private static readonly Dictionary<string, List<FieldSpec>> EditableSchemas = new(StringComparer.OrdinalIgnoreCase)
    {
        ["create_expense"] = new()
        {
            new("title", "Title", "text"),
            new("categoryName", "Category", "text"),
            new("amount", "Amount (INR)", "number"),
            new("paymentMode", "Payment Mode", "select", new() { "Cash", "UPI", "Bank Transfer", "Card", "Cheque" }),
            new("expenseDate", "Expense Date", "date"),
            new("vehicleNumber", "Vehicle No.", "text"),
            new("implementName", "Implement", "text"),
            new("vendorName", "Vendor", "text"),
            new("description", "Notes", "text")
        },
        ["update_expense"] = new()
        {
            new("title", "Title", "text"),
            new("amount", "Amount (INR)", "number"),
            new("paymentMode", "Payment Mode", "select", new() { "Cash", "UPI", "Bank Transfer", "Card", "Cheque" }),
            new("expenseDate", "Expense Date", "date"),
            new("vendorName", "Vendor", "text"),
            new("description", "Notes", "text")
        },
        ["update_vehicle_meter_reading"] = new()
        {
            new("vehicleNumber", "Vehicle No.", "text"),
            new("readingValue", "New Meter Reading", "number")
        },
        ["create_maintenance_reading"] = new()
        {
            new("vehicleNumber", "Vehicle No.", "text"),
            new("implementName", "Implement", "text"),
            new("maintenanceTypeName", "Service Type", "text"),
            new("serviceDate", "Service Date", "date"),
            new("serviceReading", "Service Reading", "number"),
            new("nextServiceReading", "Next Service Reading", "number"),
            new("serviceProviderName", "Service Center", "text"),
            new("description", "Notes", "text")
        },
        ["create_job"] = new()
        {
            new("customerName", "Client / Customer", "text"),
            new("vehicleNumber", "Vehicle No.", "text"),
            new("implementName", "Implement", "text"),
            new("crewName", "Driver / Crew", "text"),
            new("jobStartDate", "Start Date", "date"),
            new("jobEndDate", "End Date", "date"),
            new("unitType", "Unit Type", "select", new() { "Hours", "Days", "Kilometers", "Trip", "Load", "Acre", "Ton", "Bag", "Feet", "Fixed" }),
            new("quantity", "Quantity", "number"),
            new("ratePerUnit", "Rate / Unit (INR)", "number"),
            new("workLocation", "Location", "text"),
            new("startReading", "Start Reading", "number"),
            new("endReading", "End Reading", "number"),
            new("notes", "Notes", "text")
        },
        ["update_job"] = new()
        {
            new("jobStartDate", "Start Date", "date"),
            new("jobEndDate", "End Date", "date"),
            new("addDays", "Add Extra Days", "number"),
            new("unitType", "Unit Type", "select", new() { "Hours", "Days", "Kilometers", "Trip", "Load", "Acre", "Ton", "Bag", "Feet", "Fixed" }),
            new("quantity", "Quantity", "number"),
            new("ratePerUnit", "Rate / Unit (INR)", "number"),
            new("workLocation", "Location", "text"),
            new("startReading", "Start Reading", "number"),
            new("endReading", "End Reading", "number"),
            new("jobStatus", "Status", "select", new() { "Scheduled", "In_Progress", "Completed", "Cancelled" }),
            new("notes", "Notes", "text")
        },
        ["record_job_payment"] = new()
        {
            new("collectedAmount", "Collected Amount (INR)", "number"),
            new("discount", "Discount (INR)", "number"),
            new("paymentType", "Payment Method", "select", new() { "Cash", "UPI", "Bank Transfer", "Card", "Cheque" }),
            new("settlementStatus", "Settlement Status", "select", new() { "Partially_Paid", "Fully_Paid" })
        },
        ["settle_crew_payout"] = new()
        {
            new("crewName", "Staff Name", "text"),
            new("transactionType", "Type", "select", new() { "Salary", "Bonus", "Withdrawal", "Fine" }),
            new("amount", "Amount (INR)", "number"),
            new("incentive", "Bata / Incentive (INR)", "number")
        },
        ["update_job_status"] = new()
        {
            new("jobStatus", "Job Status", "select", new() { "Scheduled", "In_Progress", "Completed", "Cancelled" })
        },
        ["create_rate_card"] = new()
        {
            new("rateCardName", "Rate Card Name", "text"),
            new("vehicleTypeName", "Vehicle Type", "text"),
            new("vehicleNumber", "Vehicle No.", "text"),
            new("implementCategory", "Implement Category", "text"),
            new("implementName", "Implement Asset", "text"),
            new("customerName", "Customer (blank = General)", "text"),
            new("unitType", "Unit Type", "select", new() { "Hours", "Days", "Kilometers", "Trip", "Load", "Acre", "Ton", "Bag", "Feet", "Fixed" }),
            new("ratePerUnit", "Rate / Unit (INR)", "number"),
            new("waitingChargePerHour", "Waiting Charge / Hr (INR)", "number")
        },
        ["create_user"] = new()
        {
            new("name", "Full Name", "text"),
            new("roleName", "Role", "select", new() { "Client/Customer", "Driver", "Loader/Unloader", "Operator", "Helper", "Conductor", "Owner" }),
            new("phoneNo", "Mobile Number", "text"),
            new("email", "Email", "text"),
            new("address", "Address", "text"),
            new("licenseNo", "License No.", "text")
        },
        ["create_salary_config"] = new()
        {
            new("crewName", "Staff Name (blank = role default)", "text"),
            new("roleName", "Role", "select", new() { "Driver", "Loader/Unloader", "Operator", "Helper", "Conductor" }),
            new("salaryBasis", "Salary Basis", "select", new() { "Daily_Wage", "Monthly_Fixed", "Per_Hour", "Per_Trip", "Per_Km", "Per_Ton", "Per_Bag", "Per_Acre", "Percentage_Of_Job_Amount", "Fixed_Per_Job" }),
            new("salaryAmount", "Rate / Salary Amount", "number"),
            new("defaultBata", "Default Bata (INR)", "number"),
            new("effectiveFrom", "Effective From", "date"),
            new("effectiveTo", "Effective To", "date"),
            new("notes", "Notes", "text")
        },
        ["create_vehicle"] = new()
        {
            new("vehicleNumber", "Vehicle Number", "text"),
            new("categoryName", "Category", "text"),
            new("typeName", "Vehicle Type", "text"),
            new("brandName", "Brand", "text"),
            new("modelName", "Model", "text"),
            new("fuelName", "Fuel Type", "text"),
            new("currentKilometers", "Current KM / Hours", "number"),
            new("manufacturingYear", "Manufacturing Year", "number"),
            new("ownershipType", "Ownership", "select", new() { "Own", "Rental", "Lease" }),
            new("vehicleStatus", "Status", "select", new() { "Active", "Available", "Maintenance", "Inactive" }),
            new("description", "Notes", "text")
        },
        ["create_implement"] = new()
        {
            new("implementName", "Implement Name", "text"),
            new("implementCategory", "Category", "text"),
            new("count", "Quantity / Count", "number"),
            new("compatibleVehicleType", "Compatible Vehicle", "text"),
            new("ownershipType", "Ownership", "select", new() { "Own", "Rental", "Lease" }),
            new("status", "Status", "select", new() { "Active", "Available", "Maintenance", "Inactive" }),
            new("description", "Notes", "text")
        },
        ["update_vehicle"] = new()
        {
            new("vehicleNumber", "Vehicle Number", "text"),
            new("typeName", "Vehicle Type", "text"),
            new("brandName", "Brand", "text"),
            new("modelName", "Model", "text"),
            new("fuelName", "Fuel Type", "text"),
            new("currentKilometers", "Current KM / Hours", "number"),
            new("topSpeed", "Top Speed", "number"),
            new("manufacturingYear", "Manufacturing Year", "number"),
            new("supportsImplements", "Supports Implements", "select", new() { "Yes", "No" }),
            new("ownershipType", "Ownership", "select", new() { "Own", "Rental", "Lease" }),
            new("vehicleStatus", "Status", "select", new() { "Active", "Available", "Maintenance", "Inactive" }),
            new("description", "Notes", "text")
        },
        ["update_implement"] = new()
        {
            new("implementName", "Implement Name", "text"),
            new("implementCategory", "Category", "text"),
            new("ownershipType", "Ownership", "select", new() { "Own", "Rental", "Lease" }),
            new("status", "Status", "select", new() { "Active", "Available", "Maintenance", "Inactive" }),
            new("description", "Notes", "text")
        },
        ["update_rate_card"] = new()
        {
            new("rateCardName", "Rate Card Name", "text"),
            new("vehicleTypeName", "Vehicle Type", "text"),
            new("vehicleNumber", "Vehicle No.", "text"),
            new("implementCategory", "Implement Category", "text"),
            new("implementName", "Implement Asset", "text"),
            new("customerName", "Customer (blank = General)", "text"),
            new("unitType", "Unit Type", "select", new() { "Hours", "Days", "Kilometers", "Trip", "Load", "Acre", "Ton", "Bag", "Feet", "Fixed" }),
            new("ratePerUnit", "Rate / Unit (INR)", "number"),
            new("waitingChargePerHour", "Waiting Charge / Hr (INR)", "number"),
            new("isActive", "Status", "select", new() { "Active", "Inactive" }),
            new("description", "Notes", "text")
        },
        ["update_user"] = new()
        {
            new("name", "Full Name", "text"),
            new("roleName", "Role", "select", new() { "Client/Customer", "Driver", "Loader/Unloader", "Operator", "Helper", "Conductor", "Owner" }),
            new("phoneNo", "Mobile Number", "text"),
            new("alternatePhoneNo", "Alternate Phone", "text"),
            new("email", "Email", "text"),
            new("address", "Address", "text"),
            new("isActive", "Status", "select", new() { "Active", "Inactive" }),
            new("licenseNo", "License No.", "text"),
            new("licenseExpiryDate", "License Expiry", "date"),
            new("experienceYears", "Experience Years", "number"),
            new("specialization", "Specialization", "text")
        }
    };

    private async Task AttachEditableMetadataAsync(
        AiActionProposalDto dto,
        Dictionary<string, object?> rawArguments,
        CancellationToken ct)
    {
        if (dto.IsDestructive || !EditableSchemas.TryGetValue(dto.ToolName, out var specs))
            return;

        dto.EditableFields = specs.Select(spec =>
        {
            var resolvedFromPreview = InferResolvedValueFromChanges(dto, spec.Key);
            var val = !string.IsNullOrEmpty(resolvedFromPreview)
                ? resolvedFromPreview
                : AiSecurityHelper.TryGetString(rawArguments, spec.Key);
            if (string.IsNullOrEmpty(val))
                val = InferDefaultValueFromChanges(dto, spec.Key);
            return new AiEditableFieldDto
            {
                Key = spec.Key,
                Label = spec.Label,
                InputType = spec.InputType,
                Value = val ?? string.Empty,
                Options = spec.Options
            };
        }).ToList();

        var previewMeta = JsonSerializer.Serialize(new
        {
            recordLabel = dto.RecordLabel,
            summary = dto.Summary,
            changes = dto.Changes,
            rawArgs = rawArguments
        });
        await _aiRepo.UpdateProposalPreviewMetadataAsync(dto.ProposalId, previewMeta, ct);
    }

    private static string? StripNewSuffix(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return System.Text.RegularExpressions.Regex.Replace(value.Trim(), @"\s*\(new(?:\s+master)?\)\s*$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
    }

    private static string? CleanPreviewVal(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var v = raw.Trim();
        if (v == "-" ||
            v.StartsWith("Auto-generated", StringComparison.OrdinalIgnoreCase) ||
            v.StartsWith("Assigned automatically", StringComparison.OrdinalIgnoreCase) ||
            v.StartsWith("Set from request", StringComparison.OrdinalIgnoreCase) ||
            v.StartsWith("Linked in Drivers", StringComparison.OrdinalIgnoreCase))
            return null;
        return StripNewSuffix(v);
    }

    private static string? ExtractNumberToken(string? raw)
    {
        var v = CleanPreviewVal(raw);
        if (v == null) return null;
        var m = System.Text.RegularExpressions.Regex.Match(v, @"₹?\s*([\d,]+(?:\.\d+)?)");
        if (!m.Success) return null;
        var numStr = m.Groups[1].Value.Replace(",", "");
        return decimal.TryParse(numStr, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            ? parsed.ToString("0.############################", System.Globalization.CultureInfo.InvariantCulture)
            : numStr;
    }

    private static string? InferResolvedValueFromChanges(AiActionProposalDto dto, string key)
    {
        string? Find(params string[] fields) =>
            dto.Changes.FirstOrDefault(c => fields.Any(f => string.Equals(c.Field, f, StringComparison.OrdinalIgnoreCase)))?.After;

        var ownStatus = Find("Ownership / Status");
        var parts = ownStatus?.Split('/', StringSplitOptions.TrimEntries);
        var rateRaw = Find("Unit Rate", "Rate Line #1");
        var unitMatch = rateRaw != null ? System.Text.RegularExpressions.Regex.Match(rateRaw, @"/\s*([A-Za-z]+)\s*$") : null;
        var vehRaw = CleanPreviewVal(Find("Vehicle", "Vehicle No.", "Vehicle Number"));
        var plateMatch = vehRaw != null ? System.Text.RegularExpressions.Regex.Match(vehRaw, @"\b([A-Z]{2}\d{1,2}[A-Z]{0,3}\d{3,4}|\d{2}BH\d{4}[A-Z]{1,2})\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase) : null;
        var impRaw = CleanPreviewVal(Find("Implement Asset", "Implement"));
        var impCode = impRaw?.Split(new[] { " — ", " – ", " - " }, StringSplitOptions.None)[0]?.Trim();
        var custRaw = CleanPreviewVal(Find("Client / Scope", "Customer", "Client"));
        var drvProf = CleanPreviewVal(Find("Driver Profile"));

        return key switch
        {
            "rateCardName" => CleanPreviewVal(Find("Rate Card Name")),
            "implementCategory" => CleanPreviewVal(Find("Implement Category", "Category")),
            "categoryName" => CleanPreviewVal(Find("Category")),
            "implementName" => string.Equals(dto.ToolName, "create_rate_card", StringComparison.OrdinalIgnoreCase) || string.Equals(dto.ToolName, "update_rate_card", StringComparison.OrdinalIgnoreCase)
                ? impCode
                : CleanPreviewVal(Find("Implement Name")) ?? impCode,
            "typeName" or "vehicleTypeName" => CleanPreviewVal(Find("Vehicle Type")),
            "vehicleNumber" => plateMatch?.Success == true ? plateMatch.Groups[1].Value.ToUpperInvariant() : vehRaw,
            "customerName" => custRaw != null && System.Text.RegularExpressions.Regex.IsMatch(custRaw, @"general\s*\(all customers\)", System.Text.RegularExpressions.RegexOptions.IgnoreCase) ? string.Empty : custRaw,
            "unitType" => unitMatch?.Success == true ? unitMatch.Groups[1].Value : CleanPreviewVal(Find("Unit Type")),
            "ratePerUnit" => ExtractNumberToken(rateRaw ?? Find("Rate / Unit")),
            "waitingChargePerHour" => ExtractNumberToken(Find("Waiting Charge / Hr")),
            "brandName" => CleanPreviewVal(Find("Brand")),
            "modelName" => CleanPreviewVal(Find("Model")),
            "fuelName" => CleanPreviewVal(Find("Fuel Type")),
            "currentKilometers" or "readingValue" => ExtractNumberToken(Find("Current KM / Hours", "Current Meter Reading", "Meter Reading")),
            "topSpeed" => ExtractNumberToken(Find("Top Speed")),
            "manufacturingYear" => ExtractNumberToken(Find("Manufacturing Year")),
            "supportsImplements" => CleanPreviewVal(Find("Supports Implements")),
            "count" => CleanPreviewVal(Find("Quantity / Count")),
            "ownershipType" => CleanPreviewVal(Find("Ownership")) ?? (parts is { Length: >= 1 } ? parts[0] : null),
            "status" or "vehicleStatus" => CleanPreviewVal(Find("Status")) ?? (parts is { Length: >= 2 } ? parts[1] : null),
            "isActive" => CleanPreviewVal(Find("Status")),
            "description" or "notes" => CleanPreviewVal(Find("Notes", "Description")),
            "title" => CleanPreviewVal(Find("Title", "Expense Title")),
            "amount" => ExtractNumberToken(Find("Amount", "Amount (INR)")),
            "vendorName" => CleanPreviewVal(Find("Vendor")),
            "name" => CleanPreviewVal(Find("Full Name", "Name")),
            "roleName" => CleanPreviewVal(Find("Assigned Role", "Role")),
            "phoneNo" => CleanPreviewVal(Find("Mobile Number", "Phone")),
            "alternatePhoneNo" => CleanPreviewVal(Find("Alternate Phone")),
            "email" => CleanPreviewVal(Find("Login Email", "Email")),
            "address" => CleanPreviewVal(Find("Address")),
            "licenseNo" => CleanPreviewVal(Find("License No.")) ?? (drvProf != null ? System.Text.RegularExpressions.Regex.Replace(drvProf, @"^License\s+", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim() : null),
            "licenseExpiryDate" => CleanPreviewVal(Find("License Expiry")),
            "experienceYears" => ExtractNumberToken(Find("Experience Years")),
            "specialization" => CleanPreviewVal(Find("Specialization")),
            "workLocation" => CleanPreviewVal(Find("Location", "Work Location")),
            "serviceProviderName" => CleanPreviewVal(Find("Service Center")),
            "serviceReading" => ExtractNumberToken(Find("Service Reading")),
            "nextServiceReading" => ExtractNumberToken(Find("Next Service Reading")),
            "maintenanceTypeName" => CleanPreviewVal(Find("Service Type", "Maintenance Type")),
            _ => null
        };
    }

    private static string? InferDefaultValueFromChanges(AiActionProposalDto dto, string key)
    {
        return key switch
        {
            "paymentMode" or "paymentType" => dto.Changes.FirstOrDefault(c => c.Field.Contains("Payment", StringComparison.OrdinalIgnoreCase))?.After,
            "expenseDate" => dto.Changes.FirstOrDefault(c => c.Field == "Date")?.After,
            "jobStartDate" => dto.Changes.FirstOrDefault(c => c.Field == "Dates" || c.Field == "Start Date")?.After?.Split(" to ")[0],
            "serviceDate" => dto.Changes.FirstOrDefault(c => c.Field == "Service Date")?.After,
            "effectiveFrom" => IstToday().ToString("yyyy-MM-dd"),
            _ => null
        };
    }

    public async Task<ServiceResult<AiActionProposalDto>> ReviseProposalAsync(
        AiPermissionSnapshot permissions,
        long proposalId,
        Dictionary<string, object?> updatedArguments,
        CancellationToken ct = default)
    {
        var existing = await _aiRepo.GetProposalAsync(permissions.TenantId, permissions.UserId, proposalId, ct);
        if (existing == null)
            return ServiceResult<AiActionProposalDto>.NotFound("Pending action proposal was not found.");

        if (existing.Status != AiProposalStatus.Pending)
            return ServiceResult<AiActionProposalDto>.BadRequest($"Only pending proposals can be edited (current status: {existing.Status}).");

        if (existing.ExpiresAt < DateTime.UtcNow)
            return ServiceResult<AiActionProposalDto>.BadRequest("This confirmation card expired. Please submit the entry again.");

        if (existing.IsDestructive)
            return ServiceResult<AiActionProposalDto>.BadRequest("Delete confirmation cards cannot be edited.");

        if (!permissions.HasPermission(existing.MenuKey, existing.RequiredAction))
            return ServiceResult<AiActionProposalDto>.Forbidden($"Permission denied: your role lacks '{existing.RequiredAction}' access on '{existing.MenuKey}'.");

        var merged = ExtractSavedRawArgs(existing);
        if (existing.TargetEntityId.HasValue && existing.TargetEntityId.Value > 0)
        {
            switch (existing.TargetEntityType.Trim().ToLowerInvariant())
            {
                case "expense": merged["expenseId"] = existing.TargetEntityId.Value; break;
                case "job": merged["jobId"] = existing.TargetEntityId.Value; break;
                case "vehicle": merged["vehicleId"] = existing.TargetEntityId.Value; break;
                case "implementasset": merged["implementAssetId"] = existing.TargetEntityId.Value; break;
                case "ratecard": merged["rateCardId"] = existing.TargetEntityId.Value; break;
                case "user": merged["userId"] = existing.TargetEntityId.Value; break;
            }
        }

        foreach (var (key, val) in updatedArguments)
        {
            if (string.IsNullOrWhiteSpace(key)) continue;
            var strVal = val is JsonElement je
                ? (je.ValueKind == JsonValueKind.String ? je.GetString() : je.ValueKind == JsonValueKind.Null ? null : je.GetRawText())
                : val?.ToString();

            var prevVal = AiSecurityHelper.TryGetString(merged, key);
            if (!string.Equals(prevVal ?? string.Empty, strVal?.Trim() ?? string.Empty, StringComparison.OrdinalIgnoreCase))
            {
                ClearResolvedIdOnNameChange(merged, key);
            }

            if (string.IsNullOrWhiteSpace(strVal))
                merged.Remove(key);
            else
                merged[key] = strVal.Trim();
        }

        var nextOutcome = await PrepareWriteProposalAsync(permissions, existing.ConversationId, existing.ToolName, merged, ct);
        if (!nextOutcome.Succeeded || nextOutcome.Proposal == null)
            return ServiceResult<AiActionProposalDto>.BadRequest(nextOutcome.ErrorMessage ?? "Invalid updated field value.");

        await _aiRepo.UpdateProposalOutcomeAsync(
            existing.ProposalId,
            AiProposalStatus.Cancelled,
            DateTime.UtcNow,
            $"Superseded by edited proposal #{nextOutcome.Proposal.ProposalId}.",
            ct);

        return ServiceResult<AiActionProposalDto>.Ok(nextOutcome.Proposal, "Confirmation preview updated. Review and confirm to save.");
    }

    private static Dictionary<string, object?> ExtractSavedRawArgs(Domain.Entities.AiActionProposal proposal)
    {
        var merged = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(proposal.PreviewJson) ? "{}" : proposal.PreviewJson);
            if (doc.RootElement.TryGetProperty("rawArgs", out var rawArgsEl) && rawArgsEl.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in rawArgsEl.EnumerateObject())
                    merged[prop.Name] = prop.Value.Clone();
            }
        }
        catch
        {
            // Fallback gracefully to empty dictionary if legacy preview JSON lacks rawArgs
        }
        return merged;
    }

    private static void ClearResolvedIdOnNameChange(Dictionary<string, object?> args, string changedKey)
    {
        switch (changedKey.ToLowerInvariant())
        {
            case "vehiclenumber": args.Remove("vehicleId"); break;
            case "vehicletypename": args.Remove("vehicleTypeId"); break;
            case "customername": args.Remove("customerId"); break;
            case "crewname": args.Remove("userId"); args.Remove("jobCrewId"); break;
            case "implementname": args.Remove("implementAssetId"); break;
            case "implementcategory": args.Remove("implementMasterId"); break;
            case "categoryname": args.Remove("expenseCategoryId"); break;
            case "maintenancetypename": args.Remove("maintenanceTypeId"); break;
        }
    }
}
