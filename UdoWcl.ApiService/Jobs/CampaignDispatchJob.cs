using UdoWcl.ApiService.Services;
using Hangfire;

namespace UdoWcl.ApiService.Jobs;

/// <summary>
/// Picks up campaigns in Status=Scheduled whose ScheduledAt has elapsed and dispatches them.
/// Cancelled campaigns are ignored because they no longer match Scheduled.
/// Also recovers campaigns stuck in Status=Queued whose background job was never enqueued
/// (crash between persisting Queued and enqueueing the job).
/// </summary>
[DisableConcurrentExecution(timeoutInSeconds: 5 * 60)]
public class CampaignDispatchJob(ICampaignService campaignService, ILogger<CampaignDispatchJob> logger)
{
    public async Task RunAsync()
    {
        var dispatched = await campaignService.DispatchDueScheduledAsync();
        if (dispatched > 0)
            logger.LogInformation("CampaignDispatchJob: dispatched {Count} due campaign(s)", dispatched);

        var recovered = await campaignService.RecoverOrphanedQueuedAsync();
        if (recovered > 0)
            logger.LogWarning("CampaignDispatchJob: recovered {Count} orphaned queued campaign(s)", recovered);
    }
}
