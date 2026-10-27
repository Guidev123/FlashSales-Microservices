using FlashSales.Application.Messaging;
using Modules.AnalyticsCollector.Core.Enums;

namespace Modules.AnalyticsCollector.Contracts.IntegrationEvents
{
    public sealed record TrackIntegrationEvent : IntegrationEvent
    {
        public static TrackIntegrationEvent Create(
            Guid correlationId,
            string sourceService,
            string eventName,
            AnalyticsEventType type,
            DateTimeOffset occurredOn,
            Dictionary<string, object?> properties,
            Guid? userId = null,
            string? anonymousId = null,
            string? sessionId = null
            )
        {
            return new TrackIntegrationEvent(
                correlationId,
                sourceService,
                eventName,
                type,
                occurredOn,
                properties,
                userId,
                anonymousId,
                sessionId
                );
        }

        private TrackIntegrationEvent(
            Guid correlationId,
            string sourceService,
            string eventName,
            AnalyticsEventType type,
            DateTimeOffset occurredOn,
            Dictionary<string, object?> properties,
            Guid? userId = null,
            string? anonymousId = null,
            string? sessionId = null
            ) : base(correlationId, nameof(TrackIntegrationEvent))
        {
            SourceService = sourceService;
            EventName = eventName;
            Type = type;
            OccurredOn = occurredOn;
            UserId = userId;
            AnonymousId = anonymousId;
            SessionId = sessionId;
            Properties = properties;
        }

        public string SourceService { get; set; }
        public string EventName { get; set; }
        public AnalyticsEventType Type { get; set; }
        public Guid? UserId { get; set; }
        public string? AnonymousId { get; set; }
        public string? SessionId { get; set; }
        public Dictionary<string, object?> Properties { get; set; } = [];
    }
}