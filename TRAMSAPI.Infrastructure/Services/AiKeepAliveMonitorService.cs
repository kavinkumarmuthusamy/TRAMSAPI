using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.Interfaces;

namespace TRAMSAPI.Infrastructure.Services;

/// <summary>
/// Coordinates scheduled and on-demand wake-up / readiness checks against the hosted Python TRAMSAI service
/// so free-tier instances (e.g. Render 15-minute idle sleep) stay warm and ready.
/// </summary>
public sealed class AiKeepAliveMonitorService : IAiKeepAliveMonitor
{
    private readonly IAiEngineClient _engineClient;
    private readonly ILogger<AiKeepAliveMonitorService> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private AiKeepAliveStatusDto? _latestStatus;

    public bool IsEnabled { get; }
    public int IntervalMinutes { get; }
    public bool ProbeProviderOnSchedule { get; }

    public AiKeepAliveMonitorService(
        IAiEngineClient engineClient,
        IConfiguration configuration,
        ILogger<AiKeepAliveMonitorService> logger)
    {
        _engineClient = engineClient;
        _logger = logger;
        IsEnabled = !bool.TryParse(configuration["AiSettings:KeepAlive:Enabled"], out var enabled) || enabled;
        var configuredInterval = int.TryParse(configuration["AiSettings:KeepAlive:IntervalMinutes"], out var interval) ? interval : 14;
        IntervalMinutes = Math.Clamp(configuredInterval, 1, 60);
        ProbeProviderOnSchedule = bool.TryParse(configuration["AiSettings:KeepAlive:ProbeProviderOnSchedule"], out var probe) && probe;
    }

    public AiKeepAliveStatusDto GetSnapshot()
    {
        if (_latestStatus != null)
            return _latestStatus;

        return new AiKeepAliveStatusDto
        {
            Status = "Pending",
            IsReachable = false,
            KeepAliveEnabled = IsEnabled,
            IntervalMinutes = IntervalMinutes,
            TriggerSource = "NotRunYet",
            CheckedAtUtc = DateTime.UtcNow,
            NextScheduledCheckUtc = IsEnabled ? DateTime.UtcNow.AddMinutes(IntervalMinutes) : null,
            Message = "Scheduled keep-alive check has not executed yet. Click Wake & Ping AI to run immediately."
        };
    }

    public async Task<AiKeepAliveStatusDto> CheckNowAsync(
        bool probeProvider = false,
        string triggerSource = "Manual",
        CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var status = await _engineClient.CheckHealthAndWakeAsync(probeProvider, ct);
            status.KeepAliveEnabled = IsEnabled;
            status.IntervalMinutes = IntervalMinutes;
            status.TriggerSource = triggerSource;
            status.NextScheduledCheckUtc = IsEnabled
                ? status.CheckedAtUtc.AddMinutes(IntervalMinutes)
                : null;

            _latestStatus = status;

            if (!status.IsReachable)
            {
                _logger.LogWarning(
                    "TRAMSAI wake-up check ({Trigger}) failed in {LatencyMs}ms: {Message}",
                    triggerSource, status.LatencyMs, status.Message);
            }
            else if (triggerSource != "ScheduledKeepAlive")
            {
                _logger.LogInformation(
                    "TRAMSAI wake-up check ({Trigger}) succeeded in {LatencyMs}ms ({Status}, RAG={Chunks}).",
                    triggerSource, status.LatencyMs, status.Status, status.RagChunksLoaded);
            }

            return status;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<AiKeepAliveStatusDto> TriggerPublicWakeIfStaleAsync(CancellationToken ct = default)
    {
        var current = _latestStatus;
        if (current != null && DateTime.UtcNow - current.CheckedAtUtc < TimeSpan.FromSeconds(60))
        {
            return current;
        }

        return await CheckNowAsync(probeProvider: false, triggerSource: "PublicHealthWake", ct: ct);
    }
}
