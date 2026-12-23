using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Expenses;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Infrastructure.Persistence;

namespace TRAMSAPI.Infrastructure.Services;

/// <summary>
/// In-process bounded channel event bus for non-blocking DataAudit, LoginHistory, ErrorLog persistence,
/// asynchronous Cloudinary asset cleanup, and post-mutation dashboard/summary cache warming.
/// </summary>
public sealed class BackgroundWriteService : IBackgroundWriteQueue
{
    private const int MaxBatchItems = 64;

    private sealed record MediaCleanupEvent(IReadOnlyList<string> Urls);
    private sealed record TenantCacheWarmupEvent(long TenantId);

    private readonly Channel<object> _channel = Channel.CreateBounded<object>(new BoundedChannelOptions(4096)
    {
        FullMode = BoundedChannelFullMode.DropOldest,
        SingleReader = true,
        SingleWriter = false
    });

    private readonly ConcurrentDictionary<long, byte> _pendingTenantWarmups = new();
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IMemoryCache _memoryCache;
    private readonly ILogger<BackgroundWriteService> _logger;

    public BackgroundWriteService(
        IServiceScopeFactory scopeFactory,
        IMemoryCache memoryCache,
        ILogger<BackgroundWriteService> logger)
    {
        _scopeFactory = scopeFactory;
        _memoryCache = memoryCache;
        _logger = logger;

        TramsEventBusHooks.RegisterTenantWarmupDispatcher(PublishTenantCacheWarmup);
        TramsEventBusHooks.RegisterMediaCleanupDispatcher(PublishMediaCleanup);
    }

    public void EnqueueDataAudits(IReadOnlyList<DataAudit> audits) =>
        PublishDataAudits(audits);

    public void EnqueueLoginHistory(UserLoginHistory history) =>
        PublishLoginHistory(history);

    public void PublishDataAudits(IReadOnlyList<DataAudit> audits)
    {
        if (audits.Count == 0) return;
        if (!_channel.Writer.TryWrite(audits))
        {
            _logger.LogWarning("Dropped {Count} background data audit entries because the queue was full.", audits.Count);
        }
    }

    public void PublishLoginHistory(UserLoginHistory history)
    {
        if (!_channel.Writer.TryWrite(history))
        {
            _logger.LogWarning("Dropped background login history entry because the queue was full.");
        }
    }

    public void PublishErrorLog(ErrorLog errorLog)
    {
        if (!_channel.Writer.TryWrite(errorLog))
        {
            _logger.LogWarning("Dropped background error log entry because the queue was full.");
        }
    }

    public void PublishMediaCleanup(IReadOnlyList<string> cloudinaryUrls)
    {
        if (cloudinaryUrls.Count == 0) return;
        var distinct = cloudinaryUrls
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (distinct.Length == 0) return;
        if (!_channel.Writer.TryWrite(new MediaCleanupEvent(distinct)))
        {
            _logger.LogWarning("Dropped {Count} background media cleanup URL(s) because the queue was full.", distinct.Length);
        }
    }

    public void PublishTenantCacheWarmup(long tenantId)
    {
        if (tenantId <= 0) return;
        if (!_pendingTenantWarmups.TryAdd(tenantId, 0))
            return;

        if (!_channel.Writer.TryWrite(new TenantCacheWarmupEvent(tenantId)))
        {
            _pendingTenantWarmups.TryRemove(tenantId, out _);
        }
    }

    public async Task RunAsync(CancellationToken stoppingToken)
    {
        var reader = _channel.Reader;
        while (await reader.WaitToReadAsync(stoppingToken))
        {
            await DrainAvailableAsync(isShuttingDown: false, stoppingToken);
        }
    }

    public async Task FlushOnShutdownAsync(CancellationToken cancellationToken)
    {
        TramsEventBusHooks.RegisterTenantWarmupDispatcher(null);
        TramsEventBusHooks.RegisterMediaCleanupDispatcher(null);
        _channel.Writer.TryComplete();
        try
        {
            await DrainAvailableAsync(isShuttingDown: true, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to drain remaining background event bus items during shutdown.");
        }
    }

    private async Task DrainAvailableAsync(bool isShuttingDown, CancellationToken ct)
    {
        var audits = new List<DataAudit>();
        var histories = new List<UserLoginHistory>();
        var errorLogs = new List<ErrorLog>();
        var mediaCleanupUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var warmupTenantIds = new HashSet<long>();
        var count = 0;

        while (count < MaxBatchItems && _channel.Reader.TryRead(out var item))
        {
            count++;
            switch (item)
            {
                case IReadOnlyList<DataAudit> auditBatch:
                    audits.AddRange(auditBatch);
                    break;
                case UserLoginHistory history:
                    histories.Add(history);
                    break;
                case ErrorLog errorLog:
                    errorLogs.Add(errorLog);
                    break;
                case MediaCleanupEvent mediaCleanup:
                    foreach (var url in mediaCleanup.Urls)
                        mediaCleanupUrls.Add(url);
                    break;
                case TenantCacheWarmupEvent warmup:
                    warmupTenantIds.Add(warmup.TenantId);
                    break;
            }
        }

        if (audits.Count > 0 || histories.Count > 0 || errorLogs.Count > 0)
        {
            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

                if (audits.Count > 0)
                    await db.DataAudits.AddRangeAsync(audits, ct);

                if (histories.Count > 0)
                    await db.UserLoginHistories.AddRangeAsync(histories, ct);

                if (errorLogs.Count > 0)
                    await db.ErrorLogs.AddRangeAsync(errorLogs, ct);

                await db.SaveChangesAsAuditDirectAsync(ct);

                if (errorLogs.Count > 0)
                {
                    foreach (var err in errorLogs)
                        TramsCacheInvalidator.OnSystemLogChanged(_memoryCache, err.TenantId ?? 0);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Host shutting down
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Failed persisting background batch ({AuditCount} audits, {HistoryCount} histories, {ErrorCount} errors).",
                    audits.Count, histories.Count, errorLogs.Count);
            }
        }

        if (mediaCleanupUrls.Count > 0)
        {
            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                var cloudinary = scope.ServiceProvider.GetRequiredService<ICloudinaryService>();
                await Task.WhenAll(mediaCleanupUrls.Select(url => cloudinary.DeleteByUrlSafeAsync(url, ct)));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Host shutting down
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Background Cloudinary cleanup failed for {Count} URL(s).", mediaCleanupUrls.Count);
            }
        }

        if (!isShuttingDown && warmupTenantIds.Count > 0)
        {
            foreach (var tenantId in warmupTenantIds)
            {
                await WarmTenantCachesAsync(tenantId, ct);
            }
        }
    }

    private async Task WarmTenantCachesAsync(long tenantId, CancellationToken ct)
    {
        _pendingTenantWarmups.TryRemove(tenantId, out _);

        try
        {
            await Task.WhenAll(
                WarmDashboardSummaryAsync(tenantId, ct),
                WarmExpenseSummaryAsync(tenantId, ct),
                WarmUnsettledCrewAsync(tenantId, ct));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Host shutting down
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Background tenant cache warmup skipped for tenant {TenantId}.", tenantId);
        }
    }

    private async Task WarmDashboardSummaryAsync(long tenantId, CancellationToken ct)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var reports = scope.ServiceProvider.GetRequiredService<IReportService>();
        await reports.GetDashboardSummaryAsync(tenantId, ct);
    }

    private async Task WarmExpenseSummaryAsync(long tenantId, CancellationToken ct)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var expenseRepo = scope.ServiceProvider.GetRequiredService<IExpenseRepository>();
        await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
            _memoryCache,
            CacheScopes.Expenses,
            tenantId,
            () => expenseRepo.GetSummaryAsync(tenantId, new ExpenseFilterDto()),
            VersionedCacheHelper.DefaultReadTtl,
            "sum:c:v:i:m:fv:pm:f:t:q");
    }

    private async Task WarmUnsettledCrewAsync(long tenantId, CancellationToken ct)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var tallyService = scope.ServiceProvider.GetRequiredService<IAmountTallyService>();
        await tallyService.GetUnsettledCrewAsync(tenantId, null, ct);
    }
}
