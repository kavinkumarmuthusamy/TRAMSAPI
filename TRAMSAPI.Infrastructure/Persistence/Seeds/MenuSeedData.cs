using Microsoft.EntityFrameworkCore;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Infrastructure.Persistence.Seeds;

public static class MenuSeedData
{
    public const long ViewActionId = 1L;
    public const long CreateActionId = 2L;
    public const long EditActionId = 3L;
    public const long DeleteActionId = 4L;

    private static readonly DateTime SeedDate = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private sealed record MenuSeedSpec(
        long MenuId,
        string MenuName,
        string MenuKey,
        long? ParentMenuId,
        int DisplayOrder,
        bool IsSystemMenu,
        long[] ActionIds,
        long[]? DefaultOwnerActionIds = null);

    private static readonly MenuSeedSpec[] Specs =
    [
        // Overview
        new(1,  "Dashboard",               "dashboard",                  null, 1,  false, [ViewActionId]),
        new(7,  "Organizations",           "organizations",              null, 2,  false, [ViewActionId, CreateActionId, EditActionId, DeleteActionId], [ViewActionId, EditActionId]),

        // Fleet
        new(3,  "Vehicles",                "vehicles",                   null, 3,  false, [ViewActionId, CreateActionId, EditActionId, DeleteActionId]),
        new(13, "Vehicle Categories",      "vehicle_categories",         3,    1,  false, [ViewActionId, CreateActionId, EditActionId, DeleteActionId]),
        new(14, "Vehicle Types",           "vehicle_types",              3,    2,  false, [ViewActionId, CreateActionId, EditActionId, DeleteActionId]),
        new(15, "Vehicle Brands",          "vehicle_brands",             3,    3,  false, [ViewActionId, CreateActionId, EditActionId, DeleteActionId]),
        new(16, "Fuel Types",              "fuel_types",                 3,    4,  false, [ViewActionId, CreateActionId, EditActionId, DeleteActionId]),

        new(8,  "Implements",              "implements",                 null, 4,  false, [ViewActionId, CreateActionId, EditActionId, DeleteActionId]),
        new(17, "Implementation Masters",  "implementation_masters",     8,    1,  false, [ViewActionId, CreateActionId, EditActionId, DeleteActionId]),

        new(9,  "Drivers",                 "drivers",                    null, 5,  false, [ViewActionId, CreateActionId, EditActionId, DeleteActionId]),

        // Operations
        new(4,  "Jobs & Billing",          "jobs",                       null, 6,  false, [ViewActionId, CreateActionId, EditActionId, DeleteActionId]),
        new(18, "Waiting Charges",         "waiting_charges",            4,    1,  false, [ViewActionId, CreateActionId, EditActionId, DeleteActionId]),
        new(19, "Rate Cards",              "rate_cards",                 4,    2,  false, [ViewActionId, CreateActionId, EditActionId, DeleteActionId]),
        new(20, "Job Payments",            "job_payments",               4,    3,  false, [ViewActionId, CreateActionId, EditActionId, DeleteActionId]),

        new(5,  "Maintenance",             "maintenance",                null, 7,  false, [ViewActionId, CreateActionId, EditActionId, DeleteActionId]),
        new(21, "Maintenance Types",       "maintenance_types",          5,    1,  false, [ViewActionId, CreateActionId, EditActionId, DeleteActionId]),

        new(6,  "Expenses",                "expenses",                   null, 8,  false, [ViewActionId, CreateActionId, EditActionId, DeleteActionId]),
        new(22, "Expense Categories",      "expense_categories",         6,    1,  false, [ViewActionId, CreateActionId, EditActionId, DeleteActionId]),

        // Finance
        new(10, "Payroll & Accounts",      "financials",                 null, 9,  false, [ViewActionId, CreateActionId, EditActionId, DeleteActionId]),
        new(23, "Salary Configs",          "salary_configs",             10,   1,  false, [ViewActionId, CreateActionId, EditActionId, DeleteActionId]),
        new(24, "Bank Accounts",           "bank_accounts",              10,   2,  false, [ViewActionId, CreateActionId, EditActionId, DeleteActionId]),

        new(11, "Reports",                 "reports",                    null, 10, false, [ViewActionId]),
        new(25, "Vehicle Utilization",     "vehicle_utilization_report", 11,   1,  false, [ViewActionId]),
        new(26, "Driver Payroll",          "driver_payroll_report",      11,   2,  false, [ViewActionId]),

        // Administration
        new(12, "System Logs",             "audit_logs",                 null, 11, false, [ViewActionId]),
        new(27, "Data Audits",             "data_audits",                12,   1,  true,  [ViewActionId]),
        new(28, "UI Error Cache",          "client_error_cache",         12,   2,  true,  [ViewActionId, DeleteActionId]),
        new(29, "Login History",           "login_history",              12,   3,  false, [ViewActionId]),
        new(30, "Table Catalog",           "table_catalog",              12,   4,  true,  [ViewActionId]),

        new(2,  "Users & Access",          "settings",                   null, 12, false, [ViewActionId, CreateActionId, EditActionId, DeleteActionId]),
        new(31, "Roles",                   "roles",                      2,    1,  false, [ViewActionId, CreateActionId, EditActionId, DeleteActionId]),
        new(32, "User Roles",              "user_roles",                 2,    2,  false, [ViewActionId, CreateActionId, EditActionId, DeleteActionId]),
        new(33, "Role Permissions",        "role_permissions",           2,    3,  false, [ViewActionId, CreateActionId, EditActionId, DeleteActionId]),
        new(34, "Menus",                   "menus",                      2,    4,  true,  [ViewActionId, CreateActionId, EditActionId, DeleteActionId]),
        new(35, "Actions",                 "actions",                    2,    5,  true,  [ViewActionId, CreateActionId, EditActionId, DeleteActionId]),
        new(36, "Menu Actions",            "menu_actions",               2,    6,  true,  [ViewActionId, CreateActionId, EditActionId, DeleteActionId]),

        // AI Assistant & Governance
        new(37, "TRAMS AI",                "ai_assistant",               null, 13, false, [ViewActionId, CreateActionId, EditActionId, DeleteActionId]),
        new(38, "AI Usage & Governance",   "ai_usage",                   37,   1,  false, [ViewActionId, EditActionId])
    ];

    public static void Seed(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ActionMaster>().HasData(
            new ActionMaster { ActionId = ViewActionId, ActionName = "View", Description = "View access", IsActive = true, CreatedAt = SeedDate },
            new ActionMaster { ActionId = CreateActionId, ActionName = "Create", Description = "Create new record", IsActive = true, CreatedAt = SeedDate },
            new ActionMaster { ActionId = EditActionId, ActionName = "Edit", Description = "Edit existing record", IsActive = true, CreatedAt = SeedDate },
            new ActionMaster { ActionId = DeleteActionId, ActionName = "Delete", Description = "Delete record", IsActive = true, CreatedAt = SeedDate }
        );

        var menus = Specs.Select(s => new MenuMaster
        {
            MenuId = s.MenuId,
            MenuName = s.MenuName,
            MenuKey = s.MenuKey,
            ParentMenuId = s.ParentMenuId,
            DisplayOrder = s.DisplayOrder,
            IsSystemMenu = s.IsSystemMenu,
            IsActive = true,
            CreatedAt = SeedDate
        }).ToArray();

        modelBuilder.Entity<MenuMaster>().HasData(menus);

        var menuActionMappings = new List<MenuActionMapping>();
        var ownerPermissions = new List<AccessPermissionMapping>();
        var mamId = 1L;
        var permId = 1L;

        foreach (var spec in Specs.OrderBy(s => s.MenuId))
        {
            foreach (var actionId in spec.ActionIds)
            {
                menuActionMappings.Add(new MenuActionMapping
                {
                    MenuActionMappingId = mamId++,
                    MenuId = spec.MenuId,
                    ActionId = actionId,
                    IsActive = true,
                    CreatedAt = SeedDate
                });
            }

            if (spec.IsSystemMenu)
                continue;

            var ownerActions = spec.DefaultOwnerActionIds ?? spec.ActionIds;
            foreach (var actionId in ownerActions)
            {
                ownerPermissions.Add(new AccessPermissionMapping
                {
                    AccessPermissionId = permId++,
                    TenantId = 1L,
                    RoleId = UserSeedData.OwnerRoleId,
                    MenuId = spec.MenuId,
                    ActionId = actionId,
                    IsActive = true,
                    CreatedAt = SeedDate
                });
            }
        }

        modelBuilder.Entity<MenuActionMapping>().HasData(menuActionMappings);
        modelBuilder.Entity<AccessPermissionMapping>().HasData(ownerPermissions);
    }
}
