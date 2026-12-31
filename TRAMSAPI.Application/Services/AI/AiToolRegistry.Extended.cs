using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.Interfaces;

namespace TRAMSAPI.Application.Services;

public partial class AiToolRegistry
{
    private static IReadOnlyList<AiToolDescriptor> BuildExtendedReadTools() => new List<AiToolDescriptor>
    {
        new("search_organizations",
            "Search organizations/tenants (Developer sees all tenants or specific tenant; Tenant users see their own organization only).",
            false, false, "organizations", "View",
            Schema(new()
            {
                ["query"] = Prop("string", "Optional business name, tenant code, or email filter")
            })),

        new("search_entities",
            "Fuzzy search across permitted fleet entities (brands, vehicles, implements, drivers, clients/customers, and users) when the user gives a bare or misspelled name like 'saraj', 'sawraj', 'kavinkumar', 'kavein kumar', 'kavin', or 'kumar'.",
            false, false, "ai_assistant", "View",
            Schema(new()
            {
                ["query"] = Prop("string", "Name, brand, plate, implement, client, or driver keyword (fuzzy matched)")
            }, "query")),

        new("search_users",
            "Search users filtered by roleName (Owner, Driver, Client/Customer, Loader/Unloader, Operator, Helper, Conductor, Developer) or keyword.",
            false, false, "settings", "View",
            Schema(new()
            {
                ["query"] = Prop("string", "Optional name, email, or phone search"),
                ["roleName"] = Prop("string", "Optional role filter e.g. 'Owner', 'Driver', 'Client', 'Loader', 'Operator', 'Helper', 'Conductor'"),
                ["isActive"] = Prop("boolean", "Optional active status filter"),
                ["tenantId"] = Prop("integer", "Optional target tenant ID (Developer only)"),
                ["tenantName"] = Prop("string", "Optional target organization name (Developer only)")
            })),

        new("search_roles",
            "List configured access roles in the organization (Owner, Driver, Client/Customer, Loader/Unloader, custom roles).",
            false, false, "roles", "View",
            Schema(new()
            {
                ["query"] = Prop("string", "Optional role name filter"),
                ["tenantId"] = Prop("integer", "Optional target tenant ID (Developer only)")
            })),

        new("search_vehicle_masters",
            "Search vehicle master catalogs: masterType = 'categories', 'types', 'brands', or 'fuel_types'.",
            false, false, "vehicles", "View",
            Schema(new()
            {
                ["masterType"] = Prop("string", "One of: categories, types, brands, fuel_types"),
                ["query"] = Prop("string", "Optional search filter")
            }, "masterType")),

        new("search_rate_cards",
            "Search multi-unit rental rate cards and billing schedules, or check which rate cards match a specific vehicle or vehicle type.",
            false, false, "rate_cards", "View",
            Schema(new()
            {
                ["query"] = Prop("string", "Optional rate card name, vehicle number, vehicle type (e.g. Lorry, Tractor), implement, or customer name"),
                ["vehicleNumber"] = Prop("string", "Optional vehicle registration number to find rate cards matching that exact vehicle or its vehicle type"),
                ["vehicleId"] = Prop("integer", "Optional vehicle ID to filter rate cards applicable to that vehicle"),
                ["tenantId"] = Prop("integer", "Optional target tenant ID (Developer only)")
            })),

        new("search_waiting_charges",
            "Search rental job waiting charge entries.",
            false, false, "waiting_charges", "View",
            Schema(new()
            {
                ["jobId"] = Prop("integer", "Optional job ID"),
                ["query"] = Prop("string", "Optional search keyword or job key"),
                ["tenantId"] = Prop("integer", "Optional target tenant ID (Developer only)")
            })),

        new("search_salary_configs",
            "Search crew salary/wage/bata configuration rules.",
            false, false, "salary_configs", "View",
            Schema(new()
            {
                ["query"] = Prop("string", "Optional user, role, or vehicle filter"),
                ["tenantId"] = Prop("integer", "Optional target tenant ID (Developer only)")
            })),

        new("search_payroll_tallies",
            "Search crew wage/bonus/withdrawal/fine payment tallies.",
            false, false, "financials", "View",
            Schema(new()
            {
                ["userId"] = Prop("integer", "Optional crew user ID"),
                ["query"] = Prop("string", "Optional search filter"),
                ["fromDate"] = Prop("string", "Optional YYYY-MM-DD"),
                ["toDate"] = Prop("string", "Optional YYYY-MM-DD"),
                ["tenantId"] = Prop("integer", "Optional target tenant ID (Developer only)")
            })),

        new("search_bank_accounts",
            "Search masked bank account summaries (account numbers remain masked ****1234).",
            false, false, "bank_accounts", "View",
            Schema(new()
            {
                ["userId"] = Prop("integer", "Optional user ID"),
                ["query"] = Prop("string", "Optional bank name, holder, or IFSC"),
                ["tenantId"] = Prop("integer", "Optional target tenant ID (Developer only)")
            })),

        new("search_system_logs",
            "Search system logs: logType = 'login_history', 'data_audits' (Developer), or 'error_logs' (Developer).",
            false, false, "audit_logs", "View",
            Schema(new()
            {
                ["logType"] = Prop("string", "One of: login_history, data_audits, error_logs"),
                ["query"] = Prop("string", "Optional search keyword"),
                ["fromDate"] = Prop("string", "Optional YYYY-MM-DD"),
                ["toDate"] = Prop("string", "Optional YYYY-MM-DD")
            }, "logType")),

        new("get_client_details",
            "Get full Client / Customer profile details (phone, email, address, custom rate cards), billing summary (total billed, paid, pending balance), unpaid/not-paid job list, and recent jobs (or grouped unpaid balances across all clients).",
            false, false, "jobs", "View",
            Schema(new()
            {
                ["customerId"] = Prop("integer", "Optional client/customer ID"),
                ["customerName"] = Prop("string", "Optional client/customer name or phone to look up"),
                ["query"] = Prop("string", "Optional client search text"),
                ["unpaidOnly"] = Prop("boolean", "Set true to highlight unpaid / pending balance jobs and clients"),
                ["tenantId"] = Prop("integer", "Optional target tenant ID (Developer only)"),
                ["tenantName"] = Prop("string", "Optional target organization name (Developer only)")
            })),

        new("get_ai_training_report",
            "Get AI usage metrics (total calls, local zero-token cache reuse, token cost) and approved/pending Local AI training feedback & rules report.",
            false, false, "ai_usage", "View",
            Schema(new()
            {
                ["days"] = Prop("integer", "Lookback window in days (1-365, default 30)"),
                ["tenantId"] = Prop("integer", "Optional target tenant ID (Developer only)")
            })),

        new("get_salary_calculation",
            "Calculate live monthly payroll pro-ration (monthly base adjusted for daily wage overrides), job wages, bata, bonus, withdrawals, fines, unsettled dues, and net balance for a staff/driver/loader or entire crew.",
            false, false, "financials", "View",
            Schema(new()
            {
                ["userId"] = Prop("integer", "Optional staff/driver/loader user ID"),
                ["staffName"] = Prop("string", "Optional staff/driver/loader name (omit for all staff summary)"),
                ["year"] = Prop("integer", "Optional 4-digit year (defaults to current IST year)"),
                ["month"] = Prop("integer", "Optional month 1-12 (defaults to current IST month)"),
                ["tenantId"] = Prop("integer", "Optional target tenant ID (Developer only)")
            })),

        new("get_expense_and_profit_calculation",
            "Calculate live expense breakdown (fuel vs maintenance-linked vs general, by category/payment mode/vehicle) and, when reports permitted, cross-calculate revenue, collections, payroll payouts, and net operating profit.",
            false, false, "expenses", "View",
            Schema(new()
            {
                ["fromDate"] = Prop("string", "Optional YYYY-MM-DD start date"),
                ["toDate"] = Prop("string", "Optional YYYY-MM-DD end date"),
                ["vehicleNumber"] = Prop("string", "Optional vehicle registration number filter"),
                ["query"] = Prop("string", "Optional keyword filter"),
                ["tenantId"] = Prop("integer", "Optional target tenant ID (Developer only)")
            })),

        new("get_maintenance_due_calculation",
            "Calculate live maintenance schedule countdown (NextServiceReading minus vehicle CurrentKilometers -> km/hours remaining or OVERDUE) plus maintenance-linked expense totals.",
            false, false, "maintenance", "View",
            Schema(new()
            {
                ["vehicleNumber"] = Prop("string", "Optional vehicle registration number"),
                ["vehicleId"] = Prop("integer", "Optional vehicle ID"),
                ["query"] = Prop("string", "Optional vehicle/service filter"),
                ["fromDate"] = Prop("string", "Optional YYYY-MM-DD"),
                ["toDate"] = Prop("string", "Optional YYYY-MM-DD"),
                ["tenantId"] = Prop("integer", "Optional target tenant ID (Developer only)")
            })),

        new("create_rate_card",
            "Propose creating a rate card for ANY ONE target scope (Vehicle Type, Vehicle, Implement Category/Master, or Implement Asset) or optional Vehicle + Implement pairing, with 1 or more unit rate lines (shows orange confirmation card before saving).",
            true, false, "rate_cards", "Create",
            Schema(new()
            {
                ["rateCardName"] = Prop("string", "Optional descriptive name; auto-generated if omitted"),
                ["targetQuery"] = Prop("string", "Target name/number when user did not label scope explicitly (e.g. '5 kalappai', 'kalappai', 'Tractor', 'TN36AB8461')"),
                ["vehicleId"] = Prop("integer", "Optional specific vehicle ID"),
                ["vehicleNumber"] = Prop("string", "Optional vehicle registration number or model (e.g. TN36AB8461 or Swaraj Nova)"),
                ["vehicleTypeId"] = Prop("integer", "Optional vehicle type ID"),
                ["vehicleTypeName"] = Prop("string", "Optional vehicle type name (e.g. Tractor, Lorry)"),
                ["implementMasterId"] = Prop("integer", "Optional implement category/master ID"),
                ["implementCategory"] = Prop("string", "Optional implement category/master name (e.g. kalappai, Rotator)"),
                ["implementAssetId"] = Prop("integer", "Optional specific implement asset ID"),
                ["implementName"] = Prop("string", "Optional implement asset code/name (e.g. 5KA001, 5 kalappai, Spring kalappai)"),
                ["customerId"] = Prop("integer", "Optional customer ID; omit for General (All Customers)"),
                ["customerName"] = Prop("string", "Optional customer name; omit or pass General for standard rate"),
                ["unitType"] = Prop("string", "Hours, Days, Kilometers, Trip, Load, Acre, Ton, Bag, Feet, or Fixed"),
                ["ratePerUnit"] = Prop("number", "Rate in INR per unit (> 0)"),
                ["minUnits"] = Prop("number", "Optional minimum billable units (default 0)"),
                ["rateItems"] = new Dictionary<string, object>
                {
                    ["type"] = "array",
                    ["description"] = "Optional list of multiple rate unit lines when setting 2 or more units on one rate card",
                    ["items"] = new Dictionary<string, object>
                    {
                        ["type"] = "object",
                        ["properties"] = new Dictionary<string, object>
                        {
                            ["unitType"] = Prop("string", "Hours, Days, Kilometers, Trip, Load, Acre, Ton, Bag, Feet, or Fixed"),
                            ["ratePerUnit"] = Prop("number", "Rate in INR per unit (> 0)"),
                            ["chargeType"] = Prop("string", "Optional Base_Vehicle_Charge, Implement_Charge, Extra_Unit_Charge"),
                            ["minUnits"] = Prop("number", "Optional minimum units (default 0)")
                        }
                    }
                },
                ["waitingChargePerHour"] = Prop("number", "Optional waiting charge per hour in INR"),
                ["chargeType"] = Prop("string", "Optional Base_Vehicle_Charge, Implement_Charge, Extra_Unit_Charge"),
                ["description"] = Prop("string", "Optional notes")
            })),

        new("create_user",
            "Propose creating a new user such as Client/Customer, Driver, Loader/Unloader, Operator, Helper, Conductor, or Owner (with optional driver license profile; requires confirmation).",
            true, false, "settings", "Create",
            Schema(new()
            {
                ["name"] = Prop("string", "Full name of the client, driver, loader, or staff user"),
                ["roleName"] = Prop("string", "Client/Customer, Driver, Loader/Unloader, Operator, Helper, Conductor, Owner, or custom role"),
                ["phoneNo"] = Prop("string", "10-digit mobile number"),
                ["email"] = Prop("string", "Optional email address; auto-generated if omitted"),
                ["alternatePhoneNo"] = Prop("string", "Optional alternate phone number"),
                ["address"] = Prop("string", "Optional address or village/city"),
                ["password"] = Prop("string", "Optional initial password (min 8 chars; strong temp password auto-generated if omitted)"),
                ["licenseNo"] = Prop("string", "Optional driving license number when adding a Driver/Operator"),
                ["licenseExpiryDate"] = Prop("string", "Optional license expiry YYYY-MM-DD when adding a Driver"),
                ["experienceYears"] = Prop("integer", "Optional driving/operating experience years"),
                ["specialization"] = Prop("string", "Optional specialization e.g. Tractor, JCB, Lorry")
            })),

        new("create_salary_config",
            "Propose creating a crew salary/wage/bata configuration rule for a Driver, Loader/Unloader, Operator, Helper, or Conductor (requires confirmation).",
            true, false, "salary_configs", "Create",
            Schema(new()
            {
                ["crewName"] = Prop("string", "Optional driver/loader/staff name (omit for role-wide default rule)"),
                ["userId"] = Prop("integer", "Optional crew user ID"),
                ["roleName"] = Prop("string", "Role: Driver, Loader/Unloader, Operator, Helper, or Conductor"),
                ["salaryBasis"] = Prop("string", "Monthly_Fixed, Daily_Wage, Per_Hour, Per_Km, Per_Trip, Per_Ton, Per_Bag, Per_Acre, Percentage_Of_Job_Amount, or Fixed_Per_Job"),
                ["salaryAmount"] = Prop("number", "Wage amount in INR (>= 0.01) or percentage (0.01-100 if Percentage_Of_Job_Amount)"),
                ["defaultBata"] = Prop("number", "Optional default daily/trip bata allowance in INR (>= 0)"),
                ["vehicleNumber"] = Prop("string", "Optional specific vehicle registration number"),
                ["vehicleTypeName"] = Prop("string", "Optional vehicle type scope e.g. Tractor, Lorry"),
                ["implementName"] = Prop("string", "Optional implement asset code/name scope"),
                ["isTemporaryOverride"] = Prop("boolean", "True only for temporary override rules (requires both staff user and effectiveTo date)"),
                ["effectiveFrom"] = Prop("string", "Optional effective start date YYYY-MM-DD (defaults to today IST)"),
                ["effectiveTo"] = Prop("string", "Optional end date YYYY-MM-DD (>= effectiveFrom; required for temporary overrides)"),
                ["notes"] = Prop("string", "Optional notes (max 255 chars)")
            })),

        new("update_job",
            "Propose updating an existing rental job: dates, extending across multiple days (addDays / jobEndDate), status, location, readings, quantity, rate, implement, or notes (requires confirmation).",
            true, false, "jobs", "Edit",
            Schema(new()
            {
                ["jobId"] = Prop("integer", "Job ID"),
                ["jobKey"] = Prop("string", "Job key e.g. JOB-0005"),
                ["customerName"] = Prop("string", "Optional customer name to find target job if jobKey omitted"),
                ["jobStartDate"] = Prop("string", "Optional updated YYYY-MM-DD start date"),
                ["jobEndDate"] = Prop("string", "Optional updated YYYY-MM-DD end date (>= startDate; appends daily logs when extending)"),
                ["addDays"] = Prop("integer", "Optional number of extra days to append (1-31)"),
                ["workDates"] = new Dictionary<string, object>
                {
                    ["type"] = "array",
                    ["description"] = "Optional explicit list of extra YYYY-MM-DD work dates to add to this job",
                    ["items"] = new Dictionary<string, object> { ["type"] = "string" }
                },
                ["workLocation"] = Prop("string", "Optional updated site/village location"),
                ["unitType"] = Prop("string", "Optional Hours, Days, Kilometers, Trip, Load, Acre, Ton, Bag, Feet, or Fixed"),
                ["quantity"] = Prop("number", "Optional updated worked quantity per log (> 0)"),
                ["ratePerUnit"] = Prop("number", "Optional updated rate in INR per unit (>= 0)"),
                ["vehicleNumber"] = Prop("string", "Optional vehicle registration number for added days"),
                ["implementName"] = Prop("string", "Optional implement code/name if vehicle requires implement"),
                ["crewName"] = Prop("string", "Optional driver/crew name for added days"),
                ["startReading"] = Prop("number", "Optional start meter reading"),
                ["endReading"] = Prop("number", "Optional end meter reading (>= startReading)"),
                ["jobStatus"] = Prop("string", "Optional status: Scheduled, In_Progress, Completed, or Cancelled"),
                ["notes"] = Prop("string", "Optional updated notes")
            }))
    };
}
