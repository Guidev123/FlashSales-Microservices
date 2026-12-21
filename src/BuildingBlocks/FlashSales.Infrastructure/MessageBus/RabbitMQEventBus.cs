using FlashSales.Application.Bus;
using FlashSales.Application.Messaging;
using FlashSales.Infrastructure.Extensions;
using RabbitSharp.Abstractions;
using RabbitSharp.Builders;

namespace FlashSales.Infrastructure.MessageBus
{
    internal sealed class RabbitMQEventBus(IBus bus) : IEventBus
    {
        public async Task PublishAsync<TE>(IntegrationEventEnvelop<TE> eventEnvelop, CancellationToken cancellationToken = default) where TE : IntegrationEvent
        {
            var publisherBuilder = new PublisherOptionsBuilder()
                .WithExchange(c =>
                {
                    c.WithName(eventEnvelop.ExchangeName);
                    c.WithType(eventEnvelop.ExchangeType.GetExchangeType());
                }).WithRoutingKey(eventEnvelop.RoutingKey);

            foreach (var property in eventEnvelop.Properties)
            {
                publisherBuilder.WithHeader(property.Key, property.Value);
            }

            await bus.PublishAsync(publisherBuilder.Build(), eventEnvelop.Event, cancellationToken);
        }
    }
}