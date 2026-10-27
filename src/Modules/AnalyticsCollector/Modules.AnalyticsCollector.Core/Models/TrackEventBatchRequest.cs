namespace Modules.AnalyticsCollector.Core.Models
{
    public sealed record TrackEventBatchRequest(
        List<TrackEventRequest> TrackEvents
        );
}