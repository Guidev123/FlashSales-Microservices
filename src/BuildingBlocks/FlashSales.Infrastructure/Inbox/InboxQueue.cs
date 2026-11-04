using FlashSales.Application.Messaging;
using RabbitSharp.Abstractions;
using RabbitSharp.Builders;
using RabbitSharp.Enums;
using RabbitSharp.Options;

namespace FlashSales.Infrastructure.Inbox
{
    /// <summary>
    /// A queue owned by a module, bound to the exchange that publishes <typeparamref name="TEvent"/>.
    /// Every module gets its own queue per exchange, so each one receives its own copy of the event.
    /// </summary>
    public sealed class InboxQueue
    {
        private readonly Func<IBus, BusInfrastructureOptions, Func<IntegrationEvent, Task>, Task> _consume;

        private InboxQueue(
            string exchangeName,
            Func<IBus, BusInfrastructureOptions, Func<IntegrationEvent, Task>, Task> consume)
        {
            ExchangeName = exchangeName;
            _consume = consume;
        }

        public string ExchangeName { get; }

        public static InboxQueue For<TEvent>(string exchangeName)
            where TEvent : IntegrationEvent
            => new(exchangeName, (bus, options, handler) => bus.SubscribeAsync<TEvent>(options, @event => handler(@event)));

        public string GetQueueName(string moduleName) => $"{moduleName.ToLowerInvariant()}.{ExchangeName}";

        public Task ConsumeAsync(IBus bus, string moduleName, Func<IntegrationEvent, Task> handler)
        {
            var options = new BusInfrastructureBuilder(GetQueueName(moduleName))
                .WithExchange(exchange =>
                {
                    exchange.WithName(ExchangeName);
                    exchange.WithType(ExchangeTypeEnum.Topic);
                    exchange.AsDurable();
                })
                .WithRoutingKey(ExchangeName)
                .Build();

            return _consume(bus, options, handler);
        }
    }
}
