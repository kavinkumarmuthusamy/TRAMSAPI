using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Interfaces;

namespace TRAMSAPI.Web.HostedServices;

public sealed class AiKeepAliveHostedService : BackgroundService
{
    private readonly IAiKeepAliveMonitor _monitor;
    private readonly ILogger<AiKeepAliveHostedService> _logger;

    public AiKeepAliveHostedService(
        IAiKeepAliveMonitor monitor,
        ILogger<AiKeepAliveHostedService> logger)
    {
        _monitor = monitor;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_monitor.IsEnabled)
        {
            _logger.LogInformation("TRAMSAI scheduled keep-alive is disabled via AiSettings:KeepAlive:Enabled.");
            return;
        }

        try
        {
            // Give Kestrel/IIS a brief settle window, then warm up TRAMSAI right away.
            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            await SafeCheckAsync("StartupWarmup", stoppingToken);

            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(_monitor.IntervalMinutes));
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await SafeCheckAsync("ScheduledKeepAlive", stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Graceful host shutdown
        }
    }

    private async Task SafeCheckAsync(string triggerSource, CancellationToken stoppingToken)
    {
        try
        {
            await _monitor.CheckNowAsync(_monitor.ProbeProviderOnSchedule, triggerSource, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Non-fatal error during TRAMSAI keep-alive trigger ({Trigger}).", triggerSource);
        }
    }
}
