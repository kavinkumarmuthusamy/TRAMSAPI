using Microsoft.Extensions.DependencyInjection;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Application.Services;

namespace TRAMSAPI.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        // Core Auth, Registration, Access Control & System Logs
        services.AddScoped<ITenantRegistrationService, TenantRegistrationService>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IMenuService, MenuService>();
        services.AddScoped<IActionService, ActionService>();
        services.AddScoped<IMenuActionService, MenuActionService>();
        services.AddScoped<IAccessPermissionService, AccessPermissionService>();
        services.AddScoped<ISystemLogService, SystemLogService>();

        // Identity, Tenants, Users, Roles & Drivers
        services.AddScoped<ITenantService, TenantService>();
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<IRoleService, RoleService>();
        services.AddScoped<IUserRoleService, UserRoleService>();
        services.AddScoped<IDriverService, DriverService>();

        // Vehicle Master & Implements
        services.AddScoped<IVehicleCategoryService, VehicleCategoryService>();
        services.AddScoped<IVehicleTypeService, VehicleTypeService>();
        services.AddScoped<IVehicleBrandService, VehicleBrandService>();
        services.AddScoped<IFuelTypeService, FuelTypeService>();
        services.AddScoped<IVehicleService, VehicleService>();
        services.AddScoped<IImplementationMasterService, ImplementationMasterService>();
        services.AddScoped<IImplementAssetService, ImplementAssetService>();

        // Maintenance & Expenses
        services.AddScoped<IMaintenanceTypeService, MaintenanceTypeService>();
        services.AddScoped<IVehicleMaintenanceRecordService, VehicleMaintenanceRecordService>();
        services.AddScoped<IExpenseCategoryService, ExpenseCategoryService>();
        services.AddScoped<IExpenseService, ExpenseService>();

        // Operations, Financials & Reports
        services.AddScoped<IRateCardService, RateCardService>();
        services.AddScoped<IJobService, JobService>();
        services.AddScoped<IAdditionalJobService, AdditionalJobService>();
        services.AddScoped<IJobPaymentService, JobPaymentService>();
        services.AddScoped<IAccountNumberService, AccountNumberService>();
        services.AddScoped<IAmountTallyService, AmountTallyService>();
        services.AddScoped<ISalaryConfigService, SalaryConfigService>();
        services.AddScoped<IReportService, ReportService>();

        // AI Assistant & Governance
        services.AddScoped<IAiPermissionChecker, AiPermissionChecker>();
        services.AddSingleton<IAiToolRegistry, AiToolRegistry>();
        services.AddScoped<IAiReadToolExecutor, AiReadToolExecutor>();
        services.AddScoped<IAiWritePreviewService, AiWritePreviewService>();
        services.AddScoped<IAiWriteConfirmationService, AiWriteConfirmationService>();
        services.AddScoped<IAiChatService, AiChatService>();
        services.AddScoped<IAiMeterService, AiMeterService>();
        services.AddScoped<IAiFeedbackUsageService, AiFeedbackUsageService>();
        services.AddScoped<IAiAssetEnrichService, AiAssetEnrichService>();
        services.AddScoped<IAiExcelImportService, AiExcelImportService>();

        return services;
    }
}
