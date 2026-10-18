using FlashSales.Application.Messaging;
using FlashSales.Domain.Results;
using Modules.Orders.Application.Orders.Services;
using Modules.Orders.Domain.Launches.Entities;
using Modules.Orders.Domain.Launches.Enums;
using Modules.Orders.Domain.Launches.Repositories;
using Modules.Orders.Domain.Orders.Entities;
using Modules.Orders.Domain.Orders.Errors;
using Modules.Orders.Domain.Orders.Models;
using Modules.Orders.Domain.Orders.Repositories;

namespace Modules.Orders.Application.Orders.Features.Create
{
    internal sealed class CreateOrderCommandHandler(
        ILaunchRepository launchRepository,
        IOrderRepository orderRepository,
        IOrderCreationSagaRepository sagaRepository,
        IOrderQueryService orderQueryService
        ) : ICommandHandler<CreateOrderCommand, CreateOrderResponse>
    {
        private const int GlobalUnitLimit = 5;

        public async Task<Result<CreateOrderResponse>> ExecuteAsync(CreateOrderCommand request, CancellationToken cancellationToken = default)
        {
            var launch = await launchRepository.GetByIdAsync(request.LaunchId, cancellationToken);
            if (launch is null)
            {
                return Result.Failure<CreateOrderResponse>(OrderErrors.LaunchNotFound(request.LaunchId));
            }

            if (launch.Status != LaunchStatus.Active)
            {
                return Result.Failure<CreateOrderResponse>(OrderErrors.LaunchNotActive(request.LaunchId));
            }

            var hasActiveOrder = await orderQueryService.HasActiveOrderAsync(request.CustomerId, request.LaunchId, cancellationToken);
            if (hasActiveOrder)
            {
                return Result.Failure<CreateOrderResponse>(OrderErrors.ActiveOrderAlreadyExists(request.LaunchId));
            }

            var unitLimit = launch.SaleType == LaunchSaleType.SingleUnit ? 1 : GlobalUnitLimit;

            var confirmedQuantity = await orderQueryService.GetConfirmedQuantityAsync(request.CustomerId, request.LaunchId, cancellationToken);
            if (confirmedQuantity + request.Quantity > unitLimit)
            {
                return Result.Failure<CreateOrderResponse>(OrderErrors.UnitLimitExceeded(unitLimit));
            }

            var result = await CreateOrderAsync(request, launch, cancellationToken);

            if (result.IsFailure)
            {
                return Result.Failure<CreateOrderResponse>(result.Error!);
            }

            var order = result.Value;

            return new CreateOrderResponse(order.Id, order.OrderCode);
        }

        private async Task<Result<Order>> CreateOrderAsync(
            CreateOrderCommand request,
            Launch launch,
            CancellationToken cancellationToken
            )
        {
            var order = Order.Create(
                request.CustomerId,
                request.LaunchId,
                launch.SellerId,
                launch.ProductId,
                request.Quantity,
                launch.DiscountedPrice,
                request.CustomerEmail,
                request.CouponId
                );

            var saga = OrderCreationSaga.Create(order.Id);

            try
            {
                await orderRepository.StartStreamAsync(order, cancellationToken);
            }
            catch (ActiveOrderAlreadyExistsException ex)
            {
                return Result.Failure<Order>(OrderErrors.ActiveOrderAlreadyExists(ex.LaunchId));
            }

            sagaRepository.Add(saga);

            return order;
        }
    }
}