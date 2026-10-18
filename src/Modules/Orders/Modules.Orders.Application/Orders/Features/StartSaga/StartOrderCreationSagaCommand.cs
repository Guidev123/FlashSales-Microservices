using FlashSales.Application.Messaging;

namespace Modules.Orders.Application.Orders.Features.StartSaga
{
    // Transactionless on purpose: the orchestrator checkpoints each step with its own SaveChanges and must
    // not hold a database transaction open while it calls Launches, Coupons and Payments.
    public sealed record StartOrderCreationSagaCommand(Guid OrderId) : ICommand, ITransactionalLessCommand;
}
