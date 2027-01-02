using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.Interfaces;

namespace TRAMSAPI.Application.Services;

public partial class AiToolRegistry
{
    private static IReadOnlyList<AiToolDescriptor> BuildUnifiedReportTool() => new List<AiToolDescriptor>
    {
        new("query_unified_report",
            "Execute a single unified cross-table joined report across Jobs, Customers, Vehicles, VehicleTypes/Brands/FuelTypes, Implements, ImplementationMasters, RateCards, BillingItems, WaitingCharges, CrewAssignments, Drivers/Loaders, JobPayments, Expenses, ExpenseCategories, MaintenanceRecords, MaintenanceTypes, SalaryConfigs, AmountTallies, and Organizations with arbitrary particular filters and grouping.",
            false, false, "reports", "View",
            Schema(new()
            {
                ["reportType"] = Prop("string", "comprehensive (default - all permitted tables), jobs, vehicle, client, crew, implement, expenses, maintenance, payments, unpaid, profit, or gaps"),
                ["gapType"] = Prop("string", "Optional cross-table anti-join / mapping filter: implements_without_rate, vehicles_without_rate, assets_by_rate_unit, idle_vehicles, idle_implements, vehicles_without_maintenance, drivers_without_salary_config, drivers_expiring_license, jobs_without_crew, expenses_without_asset, inactive_assets"),
                ["unitType"] = Prop("string", "Optional rate card unit filter (Hours, Days, Kilometers, Acre, Trip, Load, Ton, Bag, Feet, Fixed) for assets_by_rate_unit"),
                ["groupBy"] = Prop("string", "Optional cross-table aggregation key: none (default), client, vehicle, driver, implement, category, date"),
                ["fromDate"] = Prop("string", "Optional YYYY-MM-DD start date"),
                ["toDate"] = Prop("string", "Optional YYYY-MM-DD end date"),
                ["customerId"] = Prop("integer", "Optional specific client/customer ID"),
                ["customerName"] = Prop("string", "Optional client/customer name or phone filter"),
                ["vehicleId"] = Prop("integer", "Optional vehicle ID filter"),
                ["vehicleNumber"] = Prop("string", "Optional vehicle registration number or model filter"),
                ["vehicleTypeName"] = Prop("string", "Optional vehicle type filter e.g. Tractor, Lorry, JCB"),
                ["brandName"] = Prop("string", "Optional vehicle brand filter e.g. Mahindra, Swaraj"),
                ["fuelTypeName"] = Prop("string", "Optional fuel type filter e.g. Diesel, Petrol"),
                ["implementAssetId"] = Prop("integer", "Optional implement asset ID"),
                ["implementName"] = Prop("string", "Optional implement asset code or name e.g. 5KA001, 5 kalappai"),
                ["implementCategory"] = Prop("string", "Optional implementation master category e.g. kalappai, Rotator"),
                ["userId"] = Prop("integer", "Optional crew/driver/staff user ID"),
                ["crewName"] = Prop("string", "Optional driver, loader, operator, or staff name filter"),
                ["roleName"] = Prop("string", "Optional crew/staff role filter e.g. Driver, Loader"),
                ["jobKey"] = Prop("string", "Optional job key filter e.g. JOB-0005"),
                ["jobStatus"] = Prop("string", "Optional job status: Scheduled, In_Progress, Completed, Cancelled, Closed"),
                ["paymentStatus"] = Prop("string", "Optional payment filter: unpaid, paid, or partial"),
                ["paymentMode"] = Prop("string", "Optional payment mode/type filter: UPI, Cash, Bank, Card"),
                ["expenseCategory"] = Prop("string", "Optional expense category name filter: Fuel, Maintenance, Toll, etc."),
                ["maintenanceType"] = Prop("string", "Optional maintenance service type filter: Oil Change, etc."),
                ["workLocation"] = Prop("string", "Optional job site or village location filter"),
                ["query"] = Prop("string", "Optional free-text keyword matched across joined fields"),
                ["limit"] = Prop("integer", "Max rows per joined section (default 25, max 100)"),
                ["tenantId"] = Prop("integer", "Optional target tenant ID (Developer only)"),
                ["tenantName"] = Prop("string", "Optional target organization name (Developer only)")
            }))
    };
}
