using FlashSales.Application.Messaging;

namespace FlashSales.Application.Bus
{
    public sealed class IntegrationEventEnvelop<TE>
        where TE : IntegrationEvent
    {
        public TE Event { get; set; } = null!;
        public string ExchangeType { get; set; } = null!;
        public string RoutingKey { get; set; } = null!;
        public string ExchangeName { get; set; } = null!;
        public Dictionary<string, string> Properties { get; set; } = [];
    }

    public static class IntegrationEventEnvelop
    {
        public static IntegrationEventEnvelop<TE> Create<TE>(string exchangeName, TE @event)
            where TE : IntegrationEvent
            => new()
            {
                Event = @event,
                ExchangeName = exchangeName,
                RoutingKey = exchangeName,
                ExchangeType = "Topic"
            };
    }
}