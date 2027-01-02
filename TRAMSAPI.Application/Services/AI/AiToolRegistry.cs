using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.Interfaces;

namespace TRAMSAPI.Application.Services;

public partial class AiToolRegistry : IAiToolRegistry
{
    private static Dictionary<string, object> Schema(Dictionary<string, object> properties, params string[] required)
    {
        var s = new Dictionary<string, object>
        {
            ["type"] = "object",
            ["properties"] = properties
        };
        if (required.Length > 0)
            s["required"] = required;
        return s;
    }

    private static Dictionary<string, object> Prop(string type, string description) =>
        new() { ["type"] = type, ["description"] = description };

    private static readonly IReadOnlyList<AiToolDescriptor> Registry = new List<AiToolDescriptor>
    {
        new("search_expenses",
            "Search expenses in the current organization filtered by query text (e.g. diesel, vehicle number), date range, vehicleId, or categoryId.",
            false, false, "expenses", "View",
            Schema(new()
            {
                ["query"] = Prop("string", "Optional keyword like 'diesel', title, vendor, or vehicle number"),
                ["fromDate"] = Prop("string", "Optional YYYY-MM-DD start date"),
                ["toDate"] = Prop("string", "Optional YYYY-MM-DD end date"),
                ["vehicleId"] = Prop("integer", "Optional vehicle ID filter"),
                ["paymentMode"] = Prop("string", "Optional payment mode filter")
            })),

        new("get_expense_summary",
            "Get total expense amount, count, and category breakdown for a date range or vehicle.",
            false, false, "expenses", "View",
            Schema(new()
            {
                ["fromDate"] = Prop("string", "Optional YYYY-MM-DD start date"),
                ["toDate"] = Prop("string", "Optional YYYY-MM-DD end date"),
                ["vehicleId"] = Prop("integer", "Optional vehicle ID filter"),
                ["query"] = Prop("string", "Optional keyword filter")
            })),

        new("search_expense_categories",
            "List available expense categories in the organization.",
            false, false, "expenses", "View",
            Schema(new() { ["query"] = Prop("string", "Optional category search") })),

        new("search_vehicles",
            "Search fleet vehicles by registration number, model, or brand.",
            false, false, "vehicles", "View",
            Schema(new() { ["query"] = Prop("string", "Optional vehicle registration number or model") })),

        new("get_vehicle_details",
            "Get full details and current meter reading of one vehicle by ID.",
            false, false, "vehicles", "View",
            Schema(new() { ["vehicleId"] = Prop("integer", "Vehicle ID") }, "vehicleId")),

        new("search_implements",
            "Search implement assets (or pass kind='masters' for implementation masters).",
            false, false, "implements", "View",
            Schema(new()
            {
                ["query"] = Prop("string", "Optional implement search"),
                ["kind"] = Prop("string", "Optional: 'assets' (default) or 'masters'")
            })),

        new("search_drivers",
            "Search driver profiles, licenses, and expiry dates.",
            false, false, "drivers", "View",
            Schema(new() { ["query"] = Prop("string", "Optional driver name or license") })),

        new("search_customers",
            "Search active customers / clients in the organization to resolve customerId before creating a job or checking jobs.",
            false, false, "jobs", "View",
            Schema(new() { ["query"] = Prop("string", "Optional customer name or phone number") })),

        new("search_maintenance_types",
            "List active vehicle maintenance service types (e.g. Oil Change, Full Service) to resolve maintenanceTypeId.",
            false, false, "maintenance", "View",
            Schema(new() { ["query"] = Prop("string", "Optional service type name filter") })),

        new("search_jobs",
            "Search rental job orders by key, date range, location, customer, or unpaid/not-paid status.",
            false, false, "jobs", "View",
            Schema(new()
            {
                ["query"] = Prop("string", "Optional job key, client, or vehicle number"),
                ["customerId"] = Prop("integer", "Optional specific client/customer ID"),
                ["customerName"] = Prop("string", "Optional client/customer name to filter jobs for one customer"),
                ["unpaidOnly"] = Prop("boolean", "Set true to return only active jobs with remaining balance due (not paid / partially paid)"),
                ["fromDate"] = Prop("string", "Optional YYYY-MM-DD"),
                ["toDate"] = Prop("string", "Optional YYYY-MM-DD"),
                ["vehicleId"] = Prop("integer", "Optional vehicle ID")
            })),

        new("get_job_details",
            "Get full job breakdown including vehicle logs, billing items, and crew assignments.",
            false, false, "jobs", "View",
            Schema(new() { ["jobId"] = Prop("integer", "Job ID") }, "jobId")),

        new("search_job_payments",
            "Search job payment collections and settlement statuses.",
            false, false, "job_payments", "View",
            Schema(new()
            {
                ["query"] = Prop("string", "Optional job key or client search"),
                ["jobId"] = Prop("integer", "Optional job ID")
            })),

        new("get_unsettled_crew",
            "List crew wage assignments awaiting salary payout settlement.",
            false, false, "financials", "View",
            Schema(new() { ["userId"] = Prop("integer", "Optional driver/crew user ID") })),

        new("get_maintenance_records",
            "Search maintenance service records by vehicle, implement, or date range.",
            false, false, "maintenance", "View",
            Schema(new()
            {
                ["vehicleId"] = Prop("integer", "Optional vehicle ID"),
                ["fromDate"] = Prop("string", "Optional YYYY-MM-DD"),
                ["toDate"] = Prop("string", "Optional YYYY-MM-DD"),
                ["query"] = Prop("string", "Optional search")
            })),

        new("get_reports_summary",
            "Get organization dashboard metrics or vehicle/driver/financial/customer-outstanding/expense utilization reports.",
            false, false, "reports", "View",
            Schema(new()
            {
                ["reportType"] = Prop("string", "One of: dashboard, financial, vehicle_utilization, driver_payroll, customer_outstanding, expenses"),
                ["query"] = Prop("string", "Optional client, vehicle, or search filter"),
                ["fromDate"] = Prop("string", "Optional YYYY-MM-DD"),
                ["toDate"] = Prop("string", "Optional YYYY-MM-DD"),
                ["tenantId"] = Prop("integer", "Optional target tenant ID (Developer only)")
            })),

        // ── Write Tools (Always produce Preview + Confirmation Token; never save silently) ──
        new("create_expense",
            "Propose creating a new expense entry record (requires user confirmation before saving).",
            true, false, "expenses", "Create",
            Schema(new()
            {
                ["title"] = Prop("string", "Short expense title e.g. 'Diesel - IndianOil'"),
                ["amount"] = Prop("number", "Expense amount in INR (> 0)"),
                ["expenseDate"] = Prop("string", "Expense date YYYY-MM-DD (defaults to today IST if omitted)"),
                ["paymentMode"] = Prop("string", "Cash, UPI, Bank Transfer, Card, or Credit"),
                ["expenseCategoryId"] = Prop("integer", "Category ID from search_expense_categories"),
                ["categoryName"] = Prop("string", "Optional category name e.g. Fuel, Toll, Repair to auto-resolve category"),
                ["vehicleId"] = Prop("integer", "Optional vehicle ID"),
                ["vehicleNumber"] = Prop("string", "Optional vehicle number to resolve if vehicleId omitted"),
                ["implementAssetId"] = Prop("integer", "Optional implement asset ID (mutually exclusive with vehicle)"),
                ["implementName"] = Prop("string", "Optional implement code or name (mutually exclusive with vehicle)"),
                ["vendorName"] = Prop("string", "Optional vendor name (max 150 chars)"),
                ["billNumber"] = Prop("string", "Optional bill number (max 100 chars)"),
                ["description"] = Prop("string", "Optional notes (max 500 chars)")
            }, "title", "amount")),

        new("update_expense",
            "Propose updating an existing expense record (shows old vs new values and requires confirmation).",
            true, false, "expenses", "Edit",
            Schema(new()
            {
                ["expenseId"] = Prop("integer", "Exact expense ID (recommended if known from search_expenses)"),
                ["searchQuery"] = Prop("string", "Keyword (e.g. 'diesel') if expenseId is not known yet"),
                ["targetDate"] = Prop("string", "Date YYYY-MM-DD (e.g. yesterday's date) when resolving without expenseId"),
                ["amount"] = Prop("number", "New amount if changing"),
                ["title"] = Prop("string", "New title if changing"),
                ["paymentMode"] = Prop("string", "New payment mode if changing"),
                ["vendorName"] = Prop("string", "New vendor name if changing"),
                ["expenseDate"] = Prop("string", "New expense date YYYY-MM-DD if changing"),
                ["description"] = Prop("string", "New notes if changing")
            })),

        new("delete_expense",
            "Propose soft-deleting an expense record (shows exact record and requires explicit destructive confirmation).",
            true, true, "expenses", "Delete",
            Schema(new()
            {
                ["expenseId"] = Prop("integer", "Exact expense ID to delete"),
                ["searchQuery"] = Prop("string", "Optional keyword if resolving from date + query"),
                ["targetDate"] = Prop("string", "Optional YYYY-MM-DD date if resolving")
            })),

        new("update_vehicle_meter_reading",
            "Propose updating a vehicle's current odometer / hour meter reading (requires confirmation).",
            true, false, "vehicles", "Edit",
            Schema(new()
            {
                ["vehicleId"] = Prop("integer", "Exact vehicle ID"),
                ["vehicleNumber"] = Prop("string", "Vehicle registration number if vehicleId not yet known"),
                ["readingValue"] = Prop("number", "Extracted or entered meter reading value")
            }, "readingValue")),

        new("create_maintenance_reading",
            "Propose creating a new vehicle maintenance service record with reading (requires confirmation).",
            true, false, "maintenance", "Create",
            Schema(new()
            {
                ["vehicleId"] = Prop("integer", "Vehicle ID (mutually exclusive with implement)"),
                ["vehicleNumber"] = Prop("string", "Optional vehicle registration number"),
                ["implementAssetId"] = Prop("integer", "Optional implement asset ID when logging implement maintenance"),
                ["implementName"] = Prop("string", "Optional implement code/name if logging implement maintenance"),
                ["maintenanceTypeId"] = Prop("integer", "Maintenance type ID"),
                ["maintenanceTypeName"] = Prop("string", "Optional service type name e.g. Oil Change, Service"),
                ["serviceDate"] = Prop("string", "YYYY-MM-DD service date (defaults to today IST)"),
                ["serviceReading"] = Prop("number", "Current odometer/hour reading (>= 0)"),
                ["nextServiceReading"] = Prop("number", "Optional next due reading (must be >= serviceReading)"),
                ["servicePerformedBy"] = Prop("string", "Optional technician/mechanic name (max 150 chars)"),
                ["serviceProviderName"] = Prop("string", "Optional workshop/provider name (max 150 chars)"),
                ["description"] = Prop("string", "Optional notes (max 500 chars)")
            }, "serviceDate")),

        new("create_job",
            "Propose creating a new single-day or multi-day rental job order entry with billing & optional crew/implement (requires confirmation).",
            true, false, "jobs", "Create",
            Schema(new()
            {
                ["customerId"] = Prop("integer", "Customer ID from search_customers"),
                ["customerName"] = Prop("string", "Customer name if customerId not known"),
                ["vehicleId"] = Prop("integer", "Vehicle ID from search_vehicles"),
                ["vehicleNumber"] = Prop("string", "Vehicle registration number if vehicleId not known"),
                ["jobStartDate"] = Prop("string", "YYYY-MM-DD start date (defaults to today IST)"),
                ["jobEndDate"] = Prop("string", "Optional YYYY-MM-DD end date for multi-day jobs (>= jobStartDate; generates daily logs up to 31 days)"),
                ["numberOfDays"] = Prop("integer", "Optional number of consecutive days (1-31) if jobEndDate omitted"),
                ["workLocation"] = Prop("string", "Optional farm/site location"),
                ["unitType"] = Prop("string", "Hours, Days, Kilometers, Trip, Load, Acre, Ton, Bag, Feet, or Fixed"),
                ["quantity"] = Prop("number", "Worked units/quantity per day (> 0)"),
                ["ratePerUnit"] = Prop("number", "Rate in INR per unit (auto-resolved from rate card if omitted and available)"),
                ["implementAssetId"] = Prop("integer", "Optional implement asset ID"),
                ["implementName"] = Prop("string", "Optional implement name/code if vehicle requires implement"),
                ["crewUserId"] = Prop("integer", "Optional driver/crew user ID"),
                ["crewName"] = Prop("string", "Optional driver/crew name"),
                ["startReading"] = Prop("number", "Optional start meter reading"),
                ["endReading"] = Prop("number", "Optional end meter reading"),
                ["jobStatus"] = Prop("string", "Scheduled, In_Progress, or Completed (default Scheduled)"),
                ["notes"] = Prop("string", "Optional notes")
            })),

        new("record_job_payment",
            "Propose recording a customer payment against a rental job (requires confirmation).",
            true, false, "job_payments", "Create",
            Schema(new()
            {
                ["jobId"] = Prop("integer", "Job ID"),
                ["jobKey"] = Prop("string", "Job key e.g. JOB-0005"),
                ["customerName"] = Prop("string", "Optional customer name to find matching job if jobKey omitted"),
                ["collectedAmount"] = Prop("number", "Collected INR amount"),
                ["discount"] = Prop("number", "Optional discount"),
                ["paymentType"] = Prop("string", "Cash, UPI, Bank Transfer, etc."),
                ["settlementStatus"] = Prop("string", "Partially_Paid or Fully_Paid")
            }, "collectedAmount")),

        new("settle_crew_payout",
            "Propose recording a crew wage/bata payout entry (requires confirmation).",
            true, false, "financials", "Create",
            Schema(new()
            {
                ["userId"] = Prop("integer", "Crew/driver user ID (or pass crewName)"),
                ["crewName"] = Prop("string", "Driver or crew member name if userId not yet known"),
                ["jobCrewId"] = Prop("integer", "Optional unsettled crew assignment ID"),
                ["amount"] = Prop("number", "Amount in INR"),
                ["incentive"] = Prop("number", "Optional incentive/bata"),
                ["transactionType"] = Prop("string", "Salary, Bonus, Withdrawal, or Fine")
            }, "amount")),

        new("update_job_status",
            "Propose changing a rental job order's status (requires confirmation).",
            true, false, "jobs", "Edit",
            Schema(new()
            {
                ["jobId"] = Prop("integer", "Job ID"),
                ["jobKey"] = Prop("string", "Job key if jobId omitted"),
                ["jobStatus"] = Prop("string", "Scheduled, In_Progress, Completed, or Cancelled")
            }, "jobStatus"))
    };

    private static readonly IReadOnlyList<AiToolDescriptor> AllToolDescriptors =
        Registry
            .Concat(BuildExtendedReadTools())
            .Concat(BuildUnifiedReportTool())
            .Concat(BuildAssetOnboardingTools())
            .Concat(BuildEntityUpdateTools())
            .ToList();

    private static readonly Dictionary<string, AiToolDescriptor> ByName =
        AllToolDescriptors.ToDictionary(t => t.Name, StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<AiToolDescriptor> AllTools => AllToolDescriptors;

    public AiToolDescriptor? FindTool(string toolName) =>
        string.IsNullOrWhiteSpace(toolName) ? null : ByName.GetValueOrDefault(toolName.Trim());

    public List<AiEngineToolDefinitionDto> GetPermittedEngineTools(
        AiPermissionSnapshot permissions,
        out List<string> deniedCapabilities)
    {
        var allowed = new List<AiEngineToolDefinitionDto>();
        deniedCapabilities = new List<string>();

        foreach (var tool in AllToolDescriptors)
        {
            if (permissions.HasPermission(tool.MenuKey, tool.RequiredAction))
            {
                allowed.Add(new AiEngineToolDefinitionDto
                {
                    Name = tool.Name,
                    Description = tool.Description,
                    IsWrite = tool.IsWrite,
                    IsDestructive = tool.IsDestructive,
                    MenuKey = tool.MenuKey,
                    RequiredAction = tool.RequiredAction,
                    ParametersSchema = tool.ParametersSchema
                });
            }
            else
            {
                deniedCapabilities.Add($"{tool.Name} ({tool.MenuKey}:{tool.RequiredAction})");
            }
        }

        return allowed;
    }
}
