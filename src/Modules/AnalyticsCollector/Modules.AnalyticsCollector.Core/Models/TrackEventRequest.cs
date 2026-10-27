using Modules.AnalyticsCollector.Core.Enums;

namespace Modules.AnalyticsCollector.Core.Models
{
    public sealed record TrackEventRequest(
        string EventName,
        AnalyticsEventSource Source,
        AnalyticsEventType Type,
        DateTimeOffset OccurredOn,
        string? AnonymousId = null,
        string? SessionId = null,
        string? PageUrl = null,
        string? Referrer = null,
        string? AppVersion = null,
        string? Locale = null,
        string? DeviceType = null,
        Dictionary<string, object>? Properties = null
        );
}