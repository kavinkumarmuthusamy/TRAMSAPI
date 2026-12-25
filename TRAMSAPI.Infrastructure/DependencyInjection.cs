using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Infrastructure.Persistence;
using TRAMSAPI.Infrastructure.Repositories;
using TRAMSAPI.Infrastructure.Repositories.VehicleMaster;
using TRAMSAPI.Infrastructure.Services;

namespace TRAMSAPI.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructureServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var rawConnectionString = configuration.GetConnectionString("DefaultConnection");
        var csBuilder = new NpgsqlConnectionStringBuilder(rawConnectionString)
        {
            Pooling = true,
            MinPoolSize = 5,
            MaxPoolSize = 60,
            ConnectionIdleLifetime = 300,
            ConnectionPruningInterval = 30,
            KeepAlive = 30,
            NoResetOnClose = true,
            Timeout = 30,
            CommandTimeout = 30
        };

        var dataSource = new NpgsqlDataSourceBuilder(csBuilder.ConnectionString).Build();
        services.AddSingleton(dataSource);

        services.AddMemoryCache();

        services.AddSingleton<BackgroundWriteService>();
        services.AddSingleton<IBackgroundWriteQueue>(sp => sp.GetRequiredService<BackgroundWriteService>());
        services.AddSingleton<DatabaseWarmupService>();

        services.AddDbContext<ApplicationDbContext>(options =>
        {
            options.UseNpgsql(
                dataSource,
                b =>
                {
                    b.MigrationsAssembly(typeof(ApplicationDbContext).Assembly.FullName);
                    b.MigrationsHistoryTable("tb_trams_ef_migrations_history", "trams");
                    b.EnableRetryOnFailure(
                        maxRetryCount: 3,
                        maxRetryDelay: TimeSpan.FromSeconds(5),
                        errorCodesToAdd: null);
                });
        });

        // Core & System Repositories
        services.AddScoped<ITenantRegistrationRepository, TenantRegistrationRepository>();
        services.AddScoped<IAuthRepository, AuthRepository>();
        services.AddScoped<ISystemLogRepository, SystemLogRepository>();
        services.AddScoped<IMenuRepository, MenuRepository>();
        services.AddScoped<IIdentityRepository, IdentityRepository>();
        services.AddScoped<IAccessControlRepository, AccessControlRepository>();
        services.AddScoped<IImplementRepository, ImplementRepository>();
        services.AddScoped<IOperationsRepository, OperationsRepository>();
        services.AddScoped<IFinancialRepository, FinancialRepository>();
        services.AddScoped<IMaintenanceTypeRepository, MaintenanceTypeRepository>();
        services.AddScoped<IVehicleMaintenanceRecordRepository, VehicleMaintenanceRecordRepository>();
        services.AddScoped<IExpenseCategoryRepository, ExpenseCategoryRepository>();
        services.AddScoped<IExpenseRepository, ExpenseRepository>();
        services.AddScoped<IAiRepository, AiRepository>();

        // Infrastructure Services
        services.AddSingleton<IAccountNumberProtector, AccountNumberProtector>();
        services.AddScoped<IIfscLookupService, IfscLookupService>();
        services.AddScoped<IJwtTokenGenerator, JwtTokenGenerator>();
        services.AddScoped<IOtpNotificationService, EmailNotificationService>();
        services.AddScoped<ITranslationService, TranslationService>();
        services.AddSingleton<ICloudinaryService, CloudinaryService>();
        services.AddSingleton<IAiEngineClient, AiEngineClient>();
        services.AddSingleton<IAiKeepAliveMonitor, AiKeepAliveMonitorService>();

        // Vehicle Master Repositories
        services.AddScoped<IVehicleCategoryRepository, VehicleCategoryRepository>();
        services.AddScoped<IVehicleTypeRepository, VehicleTypeRepository>();
        services.AddScoped<IVehicleBrandRepository, VehicleBrandRepository>();
        services.AddScoped<IFuelTypeRepository, FuelTypeRepository>();
        services.AddScoped<IVehicleRepository, VehicleRepository>();

        return services;
    }
}
