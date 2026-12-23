using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.System;
using TRAMSAPI.Infrastructure.Persistence;

namespace TRAMSAPI.Infrastructure.Services;

/// <summary>
/// Warms up EF Core model compilation, pooled PostgreSQL connections, and global catalog caches after host start,
/// and keeps pooled cloud connections / compute warm during idle periods.
/// </summary>
public sealed class DatabaseWarmupService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IMemoryCache _memoryCache;
    private readonly NpgsqlDataSource _dataSource;
    private readonly ILogger<DatabaseWarmupService> _logger;

    public DatabaseWarmupService(
        IServiceScopeFactory scopeFactory,
        IMemoryCache memoryCache,
        NpgsqlDataSource dataSource,
        ILogger<DatabaseWarmupService> logger)
    {
        _scopeFactory = scopeFactory;
        _memoryCache = memoryCache;
        _dataSource = dataSource;
        _logger = logger;
    }

    public async Task WarmUpAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();

        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            IReadOnlyList<TableListDto> tables = await db.TablesList
                .AsNoTracking()
                .OrderBy(t => t.TableListId)
                .Select(t => new TableListDto
                {
                    TableListId = t.TableListId,
                    TableName = t.TableName,
                    CreatedAt = t.CreatedAt
                })
                .ToListAsync(stoppingToken);
            _memoryCache.Set(CacheKeys.TableListAll(), tables, TimeSpan.FromMinutes(30));

            var catalogVersion = VersionedCacheHelper.GetMenuCatalogVersion(_memoryCache);

            var allActiveMenusWithActions = await db.MenuMasters
                .AsNoTracking()
                .Where(m => m.IsActive)
                .Include(m => m.ParentMenu)
                .Include(m => m.MenuActionMappings)
                    .ThenInclude(mam => mam.Action)
                .OrderBy(m => m.ParentMenuId == null ? 0 : 1)
                .ThenBy(m => m.DisplayOrder)
                .ThenBy(m => m.MenuName)
                .ToListAsync(stoppingToken);

            _memoryCache.Set(CacheKeys.MenusAll(catalogVersion), allActiveMenusWithActions, TimeSpan.FromMinutes(10));
            _memoryCache.Set(CacheKeys.TenantLookupData("menus-list", 0, catalogVersion, catalogVersion), allActiveMenusWithActions, TimeSpan.FromMinutes(10));

            var activeMenuActions = allActiveMenusWithActions
                .SelectMany(m => m.MenuActionMappings)
                .Where(mam => mam.IsActive && mam.Action != null && mam.Action.IsActive)
                .OrderBy(mam => mam.Menu!.ParentMenuId == null ? 0 : 1)
                .ThenBy(mam => mam.Menu!.DisplayOrder)
                .ThenBy(mam => mam.MenuId)
                .ThenBy(mam => mam.ActionId)
                .ToList();
            _memoryCache.Set(CacheKeys.ActiveMenuActions(catalogVersion), activeMenuActions, TimeSpan.FromMinutes(10));

            // Pre-compile core EF Core query plans so initial auth/list/dashboard calls skip JIT compilation.
            _ = await db.Users.AsNoTracking().OrderBy(u => u.UserId).Select(u => u.UserId).Take(1).ToListAsync(stoppingToken);
            _ = await db.Vehicles.AsNoTracking().OrderBy(v => v.VehicleId).Select(v => v.VehicleId).Take(1).ToListAsync(stoppingToken);
            _ = await db.Jobs.AsNoTracking().OrderBy(j => j.JobId).Select(j => j.JobId).Take(1).ToListAsync(stoppingToken);
            _ = await db.Expenses.AsNoTracking().OrderBy(e => e.ExpenseId).Select(e => e.ExpenseId).Take(1).ToListAsync(stoppingToken);
            _ = await db.VehicleMaintenanceRecords.AsNoTracking().OrderBy(m => m.VehicleMaintenanceRecordId).Select(m => m.VehicleMaintenanceRecordId).Take(1).ToListAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Ignore shutdown cancellations
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Non-fatal database warmup error on startup.");
        }
    }

    public async Task PingKeepAliveAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var conn = await _dataSource.OpenConnectionAsync(stoppingToken);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT 1;";
            await cmd.ExecuteScalarAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Ignore shutdown cancellations
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Database keep-alive ping skipped or failed.");
        }
    }
}
