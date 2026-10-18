using FlashSales.Application.Abstractions;
using FlashSales.Application.Messaging;
using FlashSales.Domain.Results;
using Microsoft.Extensions.Logging;
using Modules.Orders.Application.Orders.Sagas;
using Modules.Orders.Domain.Launches.Repositories;
using Modules.Orders.Domain.Orders.Entities;
using Modules.Orders.Domain.Orders.Errors;
using Modules.Orders.Domain.Orders.Repositories;
using Modules.Payments.Contracts;

namespace Modules.Orders.Application.Orders.Features.StartSaga
{
    internal sealed class StartOrderCreationSagaCommandHandler(
        ILogger<StartOrderCreationSagaCommandHandler> logger,
        IOrderRepository orderRepository,
        ILaunchRepository launchRepository,
        IOrderCreationSagaRepository sagaRepository,
        IUnitOfWork unitOfWork,
        OrderCreationSagaOrchestrator orchestrator
        ) : ICommandHandler<StartOrderCreationSagaCommand>
    {
        public async Task<Result> ExecuteAsync(StartOrderCreationSagaCommand request, CancellationToken cancellationToken = default)
        {
            var order = await orderRepository.GetByIdAsync(request.OrderId, cancellationToken);
            if (order is null)
            {
                if (logger.IsEnabled(LogLevel.Warning))
                {
                    logger.LogWarning(
                        "Order with ID {OrderId} was not found, it was not possible to start the saga",
                        request.OrderId
                        );
                }

                return Result.Success();
            }

            var launch = await launchRepository.GetByIdAsync(order.LaunchId, cancellationToken);

            var claimed = await sagaRepository.TryClaimAsync(order.Id, cancellationToken);
            if (!claimed)
            {
                return Result.Success();
            }

            if (launch is null)
            {
                if (logger.IsEnabled(LogLevel.Warning))
                {
                    logger.LogWarning(
                        "Launch with ID {LaunchId} was not found, it was not possible to start the saga",
                        order.LaunchId
                        );
                }

                return await MarkAsFailedAsync(order, cancellationToken);
            }

            var result = await orchestrator.StartAsync(
                order,
                order.CustomerEmail,
                [new CheckoutLineItem(launch.Title, order.Quantity, launch.DiscountedPrice)],
                order.CouponId,
                cancellationToken
                );

            if (result.IsFailure && logger.IsEnabled(LogLevel.Warning))
            {
                logger.LogWarning("Saga for order {OrderId} did not complete: {@Error}", order.Id, result.Error!);
            }

            return Result.Success();
        }

        private async Task<Result> MarkAsFailedAsync(Order order, CancellationToken cancellationToken)
        {
            const string reason = "Failed to retrieve initial data to begin the saga";

            var saga = await sagaRepository.GetByIdAsync(order.Id, cancellationToken);
            if (saga is null)
            {
                return Result.Failure(OrderErrors.SagaNotClaimed(order.Id));
            }

            var failSagaResult = saga.Fail(reason);
            if (failSagaResult.IsFailure)
            {
                return Result.Failure(failSagaResult.Error!);
            }

            var cancelOrderResult = order.Cancel(reason);
            if (cancelOrderResult.IsFailure)
            {
                return Result.Failure(cancelOrderResult.Error!);
            }

            sagaRepository.Update(saga);
            await orderRepository.AppendAsync(order, cancellationToken);

            var saveResult = await unitOfWork.SaveChangesAsync(cancellationToken);
            if (saveResult.IsFailure)
            {
                logger.LogError(
                    "Failed to mark saga {@Saga} as failed because the initial data required to start the saga could not be retrieved",
                    saga
                    );

                return Result.Failure(saveResult.Error!);
            }

            return Result.Success();
        }
    }
}