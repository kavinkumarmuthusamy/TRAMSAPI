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
            "Search multi-unit rental rate cards and billing schedules.",
            false, false, "rate_cards", "View",
            Schema(new()
            {
                ["query"] = Prop("string", "Optional rate card, vehicle, or customer name"),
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

        new("create_rate_card",
            "Propose creating a rate card for a vehicle, vehicle type, implement category/master, implement asset, or vehicle + implement combination (shows confirmation card before saving).",
            true, false, "rate_cards", "Create",
            Schema(new()
            {
                ["rateCardName"] = Prop("string", "Optional descriptive name; auto-generated if omitted"),
                ["vehicleId"] = Prop("integer", "Optional specific vehicle ID"),
                ["vehicleNumber"] = Prop("string", "Vehicle registration number or model (e.g. TN36AB8461 or Swaraj Nova)"),
                ["vehicleTypeId"] = Prop("integer", "Optional vehicle type ID"),
                ["vehicleTypeName"] = Prop("string", "Vehicle type name (e.g. Tractor, Lorry) when targeting a vehicle category"),
                ["implementMasterId"] = Prop("integer", "Optional implement category/master ID"),
                ["implementCategory"] = Prop("string", "Optional implement category/master name (e.g. kalappai, Rotator)"),
                ["implementAssetId"] = Prop("integer", "Optional specific implement asset ID"),
                ["implementName"] = Prop("string", "Optional implement asset code/name (e.g. IMP-0001, Spring kalappai)"),
                ["customerId"] = Prop("integer", "Optional customer ID; omit for General (All Customers)"),
                ["customerName"] = Prop("string", "Optional customer name; omit or pass General for standard rate"),
                ["unitType"] = Prop("string", "Hours, Days, Kilometers, Trip, Load, Acre, Ton, Bag, Feet, or Fixed"),
                ["ratePerUnit"] = Prop("number", "Rate in INR per unit (> 0)"),
                ["minUnits"] = Prop("number", "Optional minimum billable units (default 0)"),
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
                ["salaryAmount"] = Prop("number", "Wage amount in INR (or percentage if Percentage_Of_Job_Amount)"),
                ["defaultBata"] = Prop("number", "Optional default daily/trip bata allowance in INR"),
                ["vehicleNumber"] = Prop("string", "Optional specific vehicle registration number"),
                ["effectiveFrom"] = Prop("string", "Optional effective start date YYYY-MM-DD (defaults to today IST)"),
                ["notes"] = Prop("string", "Optional notes")
            }))
    };
}
