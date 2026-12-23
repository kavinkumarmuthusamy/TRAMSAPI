using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Application.Interfaces;

/// <summary>
/// In-process asynchronous event bus for non-blocking persistence, media cleanup, and cache warming.
/// </summary>
public interface ITramsEventBus
{
    void PublishDataAudits(IReadOnlyList<DataAudit> audits);
    void PublishLoginHistory(UserLoginHistory history);
    void PublishErrorLog(ErrorLog errorLog);
    void PublishMediaCleanup(IReadOnlyList<string> cloudinaryUrls);
    void PublishTenantCacheWarmup(long tenantId);
}

/// <summary>
/// Queues non-blocking background persistence for audit logs and authentication history.
/// </summary>
public interface IBackgroundWriteQueue : ITramsEventBus
{
    void EnqueueDataAudits(IReadOnlyList<DataAudit> audits);
    void EnqueueLoginHistory(UserLoginHistory history);
}
