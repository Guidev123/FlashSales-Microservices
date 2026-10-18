using Bogus;
using FlashSales.Domain.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MidR.Interfaces;
using Modules.Orders.Application.Orders.Features.Create;
using Modules.Orders.Application.Orders.Features.StartSaga;
using Modules.Orders.Domain.Orders.Entities;
using Modules.Orders.Domain.Orders.Models;
using Modules.Orders.Domain.Orders.Repositories;
using Modules.Orders.Infrastructure.Database;

namespace Modules.Orders.IntegrationTests.Abstractions.Helpers
{
    internal static class OrderHelper
    {
        internal static async Task<(RealLaunch Launch, Guid CustomerId, Result<CreateOrderResponse> Result)> CreateAsync(
            IntegrationWebApplicationFactory factory,
            Faker faker,
            Guid? customerId = null,
            int launchTotalQuantity = 10,
            int quantity = 1)
        {
            var launch = await LaunchHelper.CreateActiveAsync(factory, faker, launchTotalQuantity);
            var custId = customerId ?? Guid.NewGuid();

            await using var scope = factory.Services.CreateAsyncScope();
            var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

            var result = await mediator.SendAsync(new CreateOrderCommand(
                custId,
                faker.Internet.Email(),
                launch.LaunchId,
                quantity));

            // CreateOrder only records the order and a pending saga; the saga is started by the
            // OrderCreationSagaStarterJob, which is not hosted in tests, so run that step explicitly.
            if (result.IsSuccess)
            {
                await mediator.SendAsync(new StartOrderCreationSagaCommand(result.Value.OrderId));
            }

            return (launch, custId, result);
        }

        internal static async Task<(RealLaunch Launch, Guid CustomerId, Guid OrderId, string OrderCode)> CreateAwaitingPaymentAsync(
            IntegrationWebApplicationFactory factory,
            Faker faker,
            Guid? customerId = null,
            int launchTotalQuantity = 10,
            int quantity = 1)
        {
            var (launch, custId, result) = await CreateAsync(factory, faker, customerId, launchTotalQuantity, quantity);
            return (launch, custId, result.Value.OrderId, result.Value.OrderCode);
        }

        internal static async Task<(RealLaunch Launch, Guid CustomerId, Guid OrderId)> CreateStuckAtInitiatingCheckoutAsync(
            IntegrationWebApplicationFactory factory,
            Faker faker,
            int launchTotalQuantity = 10,
            int quantity = 1)
        {
            var launch = await LaunchHelper.CreateActiveAsync(factory, faker, launchTotalQuantity);
            var customerId = Guid.NewGuid();

            await using var scope = factory.Services.CreateAsyncScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();
            var orderRepository = scope.ServiceProvider.GetRequiredService<IOrderRepository>();

            var order = Order.Create(customerId, launch.LaunchId, launch.SellerId, launch.ProductId, quantity, launch.DiscountedPrice, faker.Internet.Email());
            var saga = OrderCreationSaga.Create(order.Id);

            await orderRepository.StartStreamAsync(order);

            dbContext.OrderCreationSagas.Add(saga);
            await dbContext.SaveChangesAsync();

            await ForceSagaStepAsync(dbContext, saga.Id, OrderCreationSagaStep.InitiatingCheckout);

            return (launch, customerId, order.Id);
        }

        // New sagas always start in PendentToStart and only advance through the orchestrator, so tests that need
        // a saga frozen mid-flight put it there directly.
        internal static Task<int> ForceSagaStepAsync(OrdersDbContext dbContext, Guid sagaId, OrderCreationSagaStep step) =>
            dbContext.OrderCreationSagas
                .Where(s => s.Id == sagaId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(s => s.Step, step));
    }
}
