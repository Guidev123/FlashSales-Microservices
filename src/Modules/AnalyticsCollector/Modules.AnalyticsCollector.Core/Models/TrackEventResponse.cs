namespace Modules.AnalyticsCollector.Core.Models
{
    public sealed record TrackEventResponse(
        Guid BatchId,
        int Accepted
        );
}