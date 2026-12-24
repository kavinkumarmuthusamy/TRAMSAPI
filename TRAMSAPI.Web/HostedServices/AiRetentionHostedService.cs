using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Interfaces;

namespace TRAMSAPI.Web.HostedServices;

public sealed class AiRetentionHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<AiRetentionHostedService> _logger;
    private readonly int _retentionDays;

    public AiRetentionHostedService(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        ILogger<AiRetentionHostedService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _retentionDays = configuration.GetValue("AiSettings:RetentionDays", 90);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(6));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await using var scope = _scopeFactory.CreateAsyncScope();
                    var aiRepo = scope.ServiceProvider.GetRequiredService<IAiRepository>();
                    var cleaned = await aiRepo.PurgeExpiredAiDataAsync(DateTime.UtcNow, _retentionDays, stoppingToken);
                    if (cleaned > 0)
                        _logger.LogInformation("AI retention sweep purged {Count} expired items.", cleaned);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Non-fatal error in AI retention cleanup sweep.");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown
        }
    }
}
