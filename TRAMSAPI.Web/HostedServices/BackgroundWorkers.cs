using Microsoft.Extensions.Configuration;
using TRAMSAPI.Infrastructure.Services;

namespace TRAMSAPI.Web.HostedServices;

public sealed class BackgroundAuditHostedService : BackgroundService
{
    private readonly BackgroundWriteService _writeService;

    public BackgroundAuditHostedService(BackgroundWriteService writeService)
    {
        _writeService = writeService;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        _writeService.RunAsync(stoppingToken);

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await _writeService.FlushOnShutdownAsync(cancellationToken);
        await base.StopAsync(cancellationToken);
    }
}

public sealed class DatabaseWarmupHostedService : BackgroundService
{
    private readonly DatabaseWarmupService _warmupService;
    private readonly bool _keepAliveEnabled;
    private readonly TimeSpan _keepAliveInterval;

    public DatabaseWarmupHostedService(DatabaseWarmupService warmupService, IConfiguration configuration)
    {
        _warmupService = warmupService;
        _keepAliveEnabled = configuration.GetValue("DatabaseKeepAlive:Enabled", true);
        var intervalSec = Math.Max(60, configuration.GetValue("DatabaseKeepAlive:IntervalSeconds", 180));
        _keepAliveInterval = TimeSpan.FromSeconds(intervalSec);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await _warmupService.WarmUpAsync(stoppingToken);

        if (!_keepAliveEnabled)
            return;

        using var timer = new PeriodicTimer(_keepAliveInterval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await _warmupService.PingKeepAliveAsync(stoppingToken);
        }
    }
}
