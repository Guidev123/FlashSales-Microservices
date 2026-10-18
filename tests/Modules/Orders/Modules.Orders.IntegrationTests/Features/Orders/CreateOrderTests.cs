using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MidR.Interfaces;
using Modules.Orders.Application.Launches.Features.End;
using Modules.Orders.Application.Orders.Features.Confirm;
using Modules.Orders.Application.Orders.Features.Create;
using Modules.Orders.Application.Orders.Features.StartSaga;
using Modules.Orders.Domain.Orders.Enums;
using Modules.Orders.Domain.Orders.Errors;
using Modules.Orders.Domain.Orders.Models;
using Modules.Orders.Domain.Orders.Repositories;
using Modules.Orders.IntegrationTests.Abstractions;
using Modules.Orders.IntegrationTests.Abstractions.Helpers;
using System.Net;

namespace Modules.Orders.IntegrationTests.Features.Orders
{
    public sealed class CreateOrderTests(IntegrationWebApplicationFactory factory)
        : BaseIntegrationTest(factory), IAsyncLifetime
    {
        public Task InitializeAsync() => Task.CompletedTask;

        public async Task DisposeAsync() => await _factory.ResetDatabaseAsync();

        [Fact]
        public async Task CreateOrder_WhenLaunchIsActiveAndValid_ShouldRecordPendingSagaWithoutCallingDownstreamServices()
        {
            // Arrange
            var launch = await LaunchHelper.CreateActiveAsync(_factory, _faker, totalQuantity: 10);
            var customerId = Guid.NewGuid();
            var email = _faker.Internet.Email();
            var couponId = Guid.NewGuid();

            // Act
            var result = await _mediator.SendAsync(new CreateOrderCommand(customerId, email, launch.LaunchId, Quantity: 2, couponId));

            // Assert
            result.IsSuccess.Should().BeTrue();
            result.Value.OrderId.Should().NotBeEmpty();

            var order = (await GetOrderAsync(result.Value.OrderId))!;
            order.Status.Should().Be(OrderStatus.AwaitingPayment);
            order.Quantity.Should().Be(2);
            order.CustomerEmail.Should().Be(email);
            order.CouponId.Should().Be(couponId);

            var saga = await _dbContext.OrderCreationSagas.FirstAsync(s => s.Id == order.Id);
            saga.Step.Should().Be(OrderCreationSagaStep.PendentToStart);

            _factory.CountStockReserveCalls().Should().Be(0);
            _factory.CountCheckoutCalls().Should().Be(0);
        }

        [Fact]
        public async Task StartSaga_WhenSagaIsPending_ShouldReserveStockInitiateCheckoutAndMoveOrderToPaymentProcessing()
        {
            // Arrange
            var launch = await LaunchHelper.CreateActiveAsync(_factory, _faker, totalQuantity: 10);
            var created = await _mediator.SendAsync(new CreateOrderCommand(Guid.NewGuid(), _faker.Internet.Email(), launch.LaunchId, Quantity: 2));
            created.IsSuccess.Should().BeTrue();

            // Act
            var result = await SendInNewScopeAsync(new StartOrderCreationSagaCommand(created.Value.OrderId));

            // Assert
            result.IsSuccess.Should().BeTrue();

            var order = (await GetOrderAsync(created.Value.OrderId))!;
            order.Status.Should().Be(OrderStatus.PaymentProcessing);

            var saga = await _dbContext.OrderCreationSagas.FirstAsync(s => s.Id == order.Id);
            saga.Step.Should().Be(OrderCreationSagaStep.Completed);

            _factory.CountStockReserveCalls().Should().Be(1);
            _factory.CountCheckoutCalls().Should().Be(1);
        }

        [Fact]
        public async Task StartSaga_WhenStartedTwiceConcurrently_ShouldRunTheSagaOnlyOnce()
        {
            // Arrange
            var launch = await LaunchHelper.CreateActiveAsync(_factory, _faker, totalQuantity: 10);
            var created = await _mediator.SendAsync(new CreateOrderCommand(Guid.NewGuid(), _faker.Internet.Email(), launch.LaunchId, Quantity: 1));
            created.IsSuccess.Should().BeTrue();

            // Act
            var results = await Task.WhenAll(
                SendInNewScopeAsync(new StartOrderCreationSagaCommand(created.Value.OrderId)),
                SendInNewScopeAsync(new StartOrderCreationSagaCommand(created.Value.OrderId)));

            // Assert
            results.Should().OnlyContain(r => r.IsSuccess);

            _factory.CountStockReserveCalls().Should().Be(1);
            _factory.CountCheckoutCalls().Should().Be(1);

            var saga = await _dbContext.OrderCreationSagas.FirstAsync(s => s.Id == created.Value.OrderId);
            saga.Step.Should().Be(OrderCreationSagaStep.Completed);
        }

        [Fact]
        public async Task StartSaga_WhenSagaAlreadyAdvanced_ShouldBeANoOp()
        {
            // Arrange
            var (_, _, orderId, _) = await OrderHelper.CreateAwaitingPaymentAsync(_factory, _faker);
            var reserveCallsBefore = _factory.CountStockReserveCalls();

            // Act
            var result = await SendInNewScopeAsync(new StartOrderCreationSagaCommand(orderId));

            // Assert
            result.IsSuccess.Should().BeTrue();
            _factory.CountStockReserveCalls().Should().Be(reserveCallsBefore);
        }

        [Fact]
        public async Task TryClaim_WhenCalledTwice_ShouldOnlyClaimOnce()
        {
            // Arrange
            var launch = await LaunchHelper.CreateActiveAsync(_factory, _faker, totalQuantity: 10);
            var created = await _mediator.SendAsync(new CreateOrderCommand(Guid.NewGuid(), _faker.Internet.Email(), launch.LaunchId, 1));
            created.IsSuccess.Should().BeTrue();

            await using var scope = _factory.Services.CreateAsyncScope();
            var repository = scope.ServiceProvider.GetRequiredService<IOrderCreationSagaRepository>();

            var pending = await repository.GetPendentToStartIdsAsync(limit: 10);
            pending.Should().Contain(created.Value.OrderId);

            // Act
            var first = await repository.TryClaimAsync(created.Value.OrderId);
            var second = await repository.TryClaimAsync(created.Value.OrderId);

            // Assert
            first.Should().BeTrue();
            second.Should().BeFalse();

            var pendingAfter = await repository.GetPendentToStartIdsAsync(limit: 10);
            pendingAfter.Should().NotContain(created.Value.OrderId);
        }

        [Fact]
        public async Task CreateOrder_WhenLaunchDoesNotExist_ShouldReturnNotFound()
        {
            // Arrange
            var launchId = Guid.NewGuid();

            // Act
            var result = await _mediator.SendAsync(new CreateOrderCommand(Guid.NewGuid(), _faker.Internet.Email(), launchId, 1));

            // Assert
            result.IsFailure.Should().BeTrue();
            result.Error!.Code.Should().Be(OrderErrors.LaunchNotFound(launchId).Code);
        }

        [Fact]
        public async Task CreateOrder_WhenLaunchIsNotActive_ShouldReturnFailure()
        {
            // Arrange
            var launchId = Guid.NewGuid();
            await LaunchHelper.ReplicateAsync(
                _factory, launchId, Guid.NewGuid(), Guid.NewGuid(), _faker.Commerce.ProductName(),
                50m, 100m, 10, DateTimeOffset.UtcNow.AddMinutes(5), DateTimeOffset.UtcNow.AddHours(2));
            await _mediator.SendAsync(new EndLaunchCommand(launchId));

            // Act
            var result = await _mediator.SendAsync(new CreateOrderCommand(Guid.NewGuid(), _faker.Internet.Email(), launchId, 1));

            // Assert
            result.IsFailure.Should().BeTrue();
            result.Error!.Code.Should().Be(OrderErrors.LaunchNotActive(launchId).Code);
        }

        [Fact]
        public async Task CreateOrder_WhenCustomerAlreadyHasActiveOrderForLaunch_ShouldReturnConflict()
        {
            // Arrange
            var (launch, customerId, firstResult) = await OrderHelper.CreateAsync(_factory, _faker, launchTotalQuantity: 10, quantity: 1);
            firstResult.IsSuccess.Should().BeTrue();

            // Act
            var result = await _mediator.SendAsync(new CreateOrderCommand(customerId, _faker.Internet.Email(), launch.LaunchId, 1));

            // Assert
            result.IsFailure.Should().BeTrue();
            result.Error!.Code.Should().Be(OrderErrors.ActiveOrderAlreadyExists(launch.LaunchId).Code);
        }

        [Fact]
        public async Task StartSaga_WhenStockReservationFails_ShouldCancelOrderAndFailSaga()
        {
            // Arrange
            var launch = await LaunchHelper.CreateActiveAsync(_factory, _faker, totalQuantity: 1);
            _factory.StubLaunchesReserveFailure(HttpStatusCode.Conflict, "Insufficient stock");

            var customerId = Guid.NewGuid();

            var created = await _mediator.SendAsync(new CreateOrderCommand(customerId, _faker.Internet.Email(), launch.LaunchId, 1));
            created.IsSuccess.Should().BeTrue();

            // Act
            var result = await SendInNewScopeAsync(new StartOrderCreationSagaCommand(created.Value.OrderId));

            // Assert
            result.IsSuccess.Should().BeTrue();

            var order = (await GetOrderByCustomerAndLaunchAsync(customerId, launch.LaunchId))!;
            order.Status.Should().Be(OrderStatus.Cancelled);

            var saga = await _dbContext.OrderCreationSagas.FirstAsync(s => s.Id == order.Id);
            saga.Step.Should().Be(OrderCreationSagaStep.Failed);
        }

        [Fact]
        public async Task StartSaga_WhenCheckoutInitiationFails_ShouldReleaseStockAndCancelOrder()
        {
            // Arrange
            var launch = await LaunchHelper.CreateActiveAsync(_factory, _faker, totalQuantity: 5);
            _factory.StubPaymentsCheckoutFailure(HttpStatusCode.BadRequest, "Simulated gateway outage");

            var customerId = Guid.NewGuid();

            var created = await _mediator.SendAsync(new CreateOrderCommand(customerId, _faker.Internet.Email(), launch.LaunchId, 2));
            created.IsSuccess.Should().BeTrue();

            // Act
            var result = await SendInNewScopeAsync(new StartOrderCreationSagaCommand(created.Value.OrderId));

            // Assert
            result.IsSuccess.Should().BeTrue();

            var order = (await GetOrderByCustomerAndLaunchAsync(customerId, launch.LaunchId))!;
            order.Status.Should().Be(OrderStatus.Cancelled);

            var saga = await _dbContext.OrderCreationSagas.FirstAsync(s => s.Id == order.Id);
            saga.Step.Should().Be(OrderCreationSagaStep.Compensated);
        }

        [Fact]
        public async Task CreateOrder_WhenTwoConcurrentRequestsForSameCustomerAndLaunch_OnlyOneShouldSucceed()
        {
            // Arrange
            var launch = await LaunchHelper.CreateActiveAsync(_factory, _faker, totalQuantity: 10);
            var customerId = Guid.NewGuid();
            var email = _faker.Internet.Email();

            await using var scope1 = _factory.Services.CreateAsyncScope();
            await using var scope2 = _factory.Services.CreateAsyncScope();

            var mediator1 = scope1.ServiceProvider.GetRequiredService<IMediator>();
            var mediator2 = scope2.ServiceProvider.GetRequiredService<IMediator>();

            // Act
            var task1 = mediator1.SendAsync(new CreateOrderCommand(customerId, email, launch.LaunchId, 1));
            var task2 = mediator2.SendAsync(new CreateOrderCommand(customerId, email, launch.LaunchId, 1));

            var results = await Task.WhenAll(task1, task2);

            // Assert
            results.Count(r => r.IsSuccess).Should().Be(1);
            results.Count(r => r.IsFailure).Should().Be(1);
            results.Single(r => r.IsFailure).Error!.Code.Should().Be(OrderErrors.ActiveOrderAlreadyExists(launch.LaunchId).Code);

            var orderCount = await CountOrdersByCustomerAndLaunchAsync(customerId, launch.LaunchId);
            orderCount.Should().Be(1);
        }
    }
}
