using Microsoft.Extensions.Caching.Memory;

namespace TRAMSAPI.Application.Common.Caching;

/// <summary>
/// Centralized cache scope identifiers used with <see cref="VersionedCacheHelper"/>.
/// </summary>
public static class CacheScopes
{
    public const string Tenants = "tenants";
    public const string Users = "users";
    public const string Roles = "roles";
    public const string UserRoles = "user-roles";
    public const string Drivers = "drivers";
    public const string Customers = "customers";
    public const string CrewCandidates = "crew-candidates";
    public const string Actions = "actions";
    public const string MenuActions = "menu-actions";
    public const string AccessPermissions = "access-permissions";
    public const string VehicleCategories = "vehicle-categories";
    public const string VehicleTypes = "vehicle-types";
    public const string VehicleBrands = "vehicle-brands";
    public const string FuelTypes = "fuel-types";
    public const string Vehicles = "vehicles";
    public const string ImplementationMasters = "impl-masters";
    public const string ImplementAssets = "implement-assets";
    public const string MaintenanceTypes = "maintenance-types";
    public const string MaintenanceRecords = "maintenance-records";
    public const string ExpenseCategories = "expense-categories";
    public const string Expenses = "expenses";
    public const string RateCards = "rate-cards";
    public const string Jobs = "jobs";
    public const string JobSetup = "job-setup";
    public const string WaitingCharges = "waiting-charges";
    public const string JobPayments = "job-payments";
    public const string Accounts = "accounts";
    public const string AmountTallies = "amount-tallies";
    public const string UnsettledCrew = "unsettled-crew";
    public const string SalaryConfigs = "salary-configs";
    public const string Reports = "reports";
    public const string SystemLogs = "system-logs";
}

/// <summary>
/// Shared versioned IMemoryCache helper supporting O(1) global + per-tenant invalidation.
/// </summary>
public static class VersionedCacheHelper
{
    public static readonly TimeSpan DefaultReadTtl = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan SignedReadTtl = TimeSpan.FromMinutes(4);
    public static readonly TimeSpan SearchReadTtl = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan SystemLogReadTtl = TimeSpan.FromSeconds(20);

    public static long GetMenuCatalogVersion(IMemoryCache cache) =>
        cache.GetOrCreate(CacheKeys.MenuCatalogVersion(), _ => 1L);

    public static void InvalidateMenuCatalog(IMemoryCache cache)
    {
        cache.Set(CacheKeys.MenuCatalogVersion(), DateTime.UtcNow.Ticks);
        InvalidateLookup(cache, 0, CacheScopes.Actions);
        InvalidateLookup(cache, 0, CacheScopes.MenuActions);
        InvalidateLookup(cache, 0, CacheScopes.AccessPermissions);
    }

    public static long GetLookupVersion(IMemoryCache cache, long tenantId, string scope) =>
        cache.GetOrCreate(CacheKeys.TenantLookupVersion(tenantId, scope), _ => 1L);

    public static void InvalidateLookup(IMemoryCache cache, long tenantId, string scope) =>
        cache.Set(CacheKeys.TenantLookupVersion(tenantId, scope), DateTime.UtcNow.Ticks);

    public static void InvalidateScopes(IMemoryCache cache, long tenantId, params string[] scopes)
    {
        foreach (var scope in scopes)
        {
            InvalidateLookup(cache, tenantId, scope);
        }
    }

    public static TimeSpan ResolveQueryTtl(string? normalizedSearch, TimeSpan? defaultTtl = null) =>
        string.IsNullOrEmpty(normalizedSearch) ? (defaultTtl ?? DefaultReadTtl) : SearchReadTtl;

    public static async Task<T> GetOrCreateTenantLookupAsync<T>(
        IMemoryCache cache,
        string scope,
        long tenantId,
        Func<Task<T>> factory,
        TimeSpan? ttl = null,
        string suffix = "all")
    {
        var globalVersion = GetLookupVersion(cache, 0, scope);
        var tenantVersion = tenantId == 0 ? globalVersion : GetLookupVersion(cache, tenantId, scope);
        var key = CacheKeys.TenantLookupData(scope, tenantId, globalVersion, tenantVersion, suffix);

        if (cache.TryGetValue(key, out T? cached) && cached is not null)
        {
            return cached;
        }

        var loaded = await factory();
        cache.Set(key, loaded, ttl ?? TimeSpan.FromMinutes(10));
        return loaded;
    }

    public static async Task<T?> GetOrCreateNullableAsync<T>(
        IMemoryCache cache,
        string scope,
        long tenantId,
        Func<Task<T?>> factory,
        TimeSpan? ttl = null,
        string suffix = "all") where T : class
    {
        var globalVersion = GetLookupVersion(cache, 0, scope);
        var tenantVersion = tenantId == 0 ? globalVersion : GetLookupVersion(cache, tenantId, scope);
        var key = CacheKeys.TenantLookupData(scope, tenantId, globalVersion, tenantVersion, suffix);

        if (cache.TryGetValue(key, out T? cached) && cached is not null)
        {
            return cached;
        }

        var loaded = await factory();
        if (loaded is not null)
        {
            cache.Set(key, loaded, ttl ?? DefaultReadTtl);
        }
        return loaded;
    }
}

/// <summary>
/// Cross-module event hooks populated by the active background event bus at host startup.
/// </summary>
public static class TramsEventBusHooks
{
    private static Action<long>? _tenantWarmupDispatcher;
    private static Action<IReadOnlyList<string>>? _mediaCleanupDispatcher;

    public static void RegisterTenantWarmupDispatcher(Action<long>? dispatcher) =>
        _tenantWarmupDispatcher = dispatcher;

    public static void RegisterMediaCleanupDispatcher(Action<IReadOnlyList<string>>? dispatcher) =>
        _mediaCleanupDispatcher = dispatcher;

    internal static void DispatchTenantWarmup(long tenantId)
    {
        if (tenantId > 0)
            _tenantWarmupDispatcher?.Invoke(tenantId);
    }

    internal static bool TryDispatchMediaCleanup(IReadOnlyList<string> urls)
    {
        if (_mediaCleanupDispatcher == null || urls.Count == 0)
            return false;

        _mediaCleanupDispatcher(urls);
        return true;
    }
}

/// <summary>
/// Cross-module cache invalidation helpers so dependent summaries, reports, and lookups never serve stale reads.
/// </summary>
public static class TramsCacheInvalidator
{
    private static void InvalidateTenantAndNotify(IMemoryCache cache, long tenantId, params string[] scopes)
    {
        VersionedCacheHelper.InvalidateScopes(cache, tenantId, scopes);
        TramsEventBusHooks.DispatchTenantWarmup(tenantId);
    }

    public static void OnTenantChanged(IMemoryCache cache, long tenantId)
    {
        VersionedCacheHelper.InvalidateLookup(cache, 0, CacheScopes.Tenants);
        if (tenantId > 0)
        {
            VersionedCacheHelper.InvalidateScopes(cache, tenantId, CacheScopes.Tenants, CacheScopes.Users);
        }
    }

    public static void OnUserChanged(IMemoryCache cache, long tenantId, long userId)
    {
        cache.Remove(CacheKeys.ActiveUserStatus(userId));
        cache.Remove(CacheKeys.UserAllowedMenus(tenantId, userId));
        cache.Remove(CacheKeys.UserHasSystemRole(userId));
        InvalidateTenantAndNotify(cache, tenantId,
            CacheScopes.Users, CacheScopes.UserRoles, CacheScopes.Drivers,
            CacheScopes.Customers, CacheScopes.CrewCandidates, CacheScopes.Jobs,
            CacheScopes.RateCards, CacheScopes.JobPayments, CacheScopes.SalaryConfigs,
            CacheScopes.AmountTallies, CacheScopes.UnsettledCrew, CacheScopes.Accounts,
            CacheScopes.AccessPermissions, CacheScopes.JobSetup, CacheScopes.Reports);
    }

    public static void OnRoleChanged(IMemoryCache cache, long tenantId)
    {
        InvalidateTenantAndNotify(cache, tenantId,
            CacheScopes.Roles, CacheScopes.Users, CacheScopes.UserRoles,
            CacheScopes.Customers, CacheScopes.CrewCandidates, CacheScopes.Jobs,
            CacheScopes.SalaryConfigs, CacheScopes.AmountTallies,
            CacheScopes.AccessPermissions, CacheScopes.Reports);
    }

    public static void OnDriverChanged(IMemoryCache cache, long tenantId)
    {
        InvalidateTenantAndNotify(cache, tenantId,
            CacheScopes.Drivers, CacheScopes.CrewCandidates, CacheScopes.Reports);
    }

    public static void OnVehicleChanged(IMemoryCache cache, long tenantId)
    {
        InvalidateTenantAndNotify(cache, tenantId,
            CacheScopes.Vehicles, CacheScopes.MaintenanceRecords, CacheScopes.Expenses,
            CacheScopes.Jobs, CacheScopes.WaitingCharges, CacheScopes.RateCards,
            CacheScopes.SalaryConfigs, CacheScopes.AmountTallies, CacheScopes.JobSetup,
            CacheScopes.Reports);
    }

    public static void OnVehicleMasterChanged(IMemoryCache cache, long tenantId, string scope)
    {
        InvalidateTenantAndNotify(cache, tenantId,
            scope, CacheScopes.Vehicles, CacheScopes.ImplementationMasters,
            CacheScopes.RateCards, CacheScopes.SalaryConfigs, CacheScopes.JobSetup,
            CacheScopes.Reports);
    }

    public static void OnImplementMasterChanged(IMemoryCache cache, long tenantId)
    {
        InvalidateTenantAndNotify(cache, tenantId,
            CacheScopes.ImplementationMasters, CacheScopes.ImplementAssets,
            CacheScopes.RateCards, CacheScopes.JobSetup);
    }

    public static void OnImplementAssetChanged(IMemoryCache cache, long tenantId)
    {
        InvalidateTenantAndNotify(cache, tenantId,
            CacheScopes.ImplementAssets, CacheScopes.MaintenanceRecords, CacheScopes.Expenses,
            CacheScopes.Jobs, CacheScopes.RateCards, CacheScopes.SalaryConfigs,
            CacheScopes.JobSetup, CacheScopes.Reports);
    }

    public static void OnMaintenanceTypeChanged(IMemoryCache cache, long tenantId)
    {
        VersionedCacheHelper.InvalidateScopes(cache, tenantId,
            CacheScopes.MaintenanceTypes, CacheScopes.MaintenanceRecords);
    }

    public static void OnMaintenanceRecordChanged(IMemoryCache cache, long tenantId)
    {
        InvalidateTenantAndNotify(cache, tenantId,
            CacheScopes.MaintenanceRecords, CacheScopes.Expenses, CacheScopes.Reports);
    }

    public static void OnExpenseCategoryChanged(IMemoryCache cache, long tenantId)
    {
        InvalidateTenantAndNotify(cache, tenantId,
            CacheScopes.ExpenseCategories, CacheScopes.Expenses, CacheScopes.Reports);
    }

    public static void OnExpenseChanged(IMemoryCache cache, long tenantId)
    {
        InvalidateTenantAndNotify(cache, tenantId,
            CacheScopes.Expenses, CacheScopes.Reports);
    }

    public static void OnRateCardChanged(IMemoryCache cache, long tenantId)
    {
        InvalidateTenantAndNotify(cache, tenantId,
            CacheScopes.RateCards, CacheScopes.Jobs, CacheScopes.JobSetup);
    }

    public static void OnJobMutation(IMemoryCache cache, long tenantId)
    {
        InvalidateTenantAndNotify(cache, tenantId,
            CacheScopes.Jobs, CacheScopes.WaitingCharges, CacheScopes.JobPayments,
            CacheScopes.Vehicles, CacheScopes.ImplementAssets, CacheScopes.UnsettledCrew,
            CacheScopes.AmountTallies, CacheScopes.SalaryConfigs, CacheScopes.JobSetup,
            CacheScopes.Reports);
    }

    public static void OnAccountChanged(IMemoryCache cache, long tenantId)
    {
        VersionedCacheHelper.InvalidateScopes(cache, tenantId, CacheScopes.Accounts);
    }

    public static void OnSalaryOrTallyChanged(IMemoryCache cache, long tenantId)
    {
        InvalidateTenantAndNotify(cache, tenantId,
            CacheScopes.SalaryConfigs, CacheScopes.AmountTallies, CacheScopes.UnsettledCrew,
            CacheScopes.Jobs, CacheScopes.Reports);
    }

    public static void OnSystemLogChanged(IMemoryCache cache, long tenantId)
    {
        VersionedCacheHelper.InvalidateLookup(cache, 0, CacheScopes.SystemLogs);
        if (tenantId > 0)
            VersionedCacheHelper.InvalidateLookup(cache, tenantId, CacheScopes.SystemLogs);
    }
}
