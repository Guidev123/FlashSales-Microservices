using FlashSales.Application.Messaging;

namespace FlashSales.Application.Bus
{
    public interface IEventBus
    {
        Task PublishAsync<TE>(
            IntegrationEventEnvelop<TE> eventEnvelop,
            CancellationToken cancellationToken = default
            ) where TE : IntegrationEvent;
    }
}