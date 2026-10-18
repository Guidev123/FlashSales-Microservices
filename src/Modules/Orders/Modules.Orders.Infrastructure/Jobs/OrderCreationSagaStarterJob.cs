using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MidR.Interfaces;
using Modules.Orders.Application.Orders.Features.StartSaga;
using Modules.Orders.Domain.Orders.Repositories;

namespace Modules.Orders.Infrastructure.Jobs
{
    internal sealed class OrderCreationSagaStarterJob(
        IServiceScopeFactory scopeFactory,
        IOptionsMonitor<OrdersJobsOptions> options,
        ILogger<OrderCreationSagaStarterJob> logger
        ) : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var pulled = await ProcessAsync(stoppingToken);

                if (pulled >= options.CurrentValue.SagaStartMaxConcurrency)
                {
                    continue;
                }

                await Task.Delay(TimeSpan.FromSeconds(options.CurrentValue.SagaStartIntervalInSeconds), stoppingToken);
            }
        }

        private async Task<int> ProcessAsync(CancellationToken cancellationToken)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();

                var sagaRepository = scope.ServiceProvider.GetRequiredService<IOrderCreationSagaRepository>();

                var sagaIds = await sagaRepository.GetPendentToStartIdsAsync(
                    options.CurrentValue.SagaStartMaxConcurrency,
                    cancellationToken);

                await Parallel.ForEachAsync(
                    sagaIds,
                    new ParallelOptions
                    {
                        MaxDegreeOfParallelism = options.CurrentValue.SagaStartMaxConcurrency,
                        CancellationToken = cancellationToken
                    },
                    (sagaId, ct) => new ValueTask(StartAsync(sagaId, ct)));

                return sagaIds.Count;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return 0;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error in OrderCreationSagaStarterJob");

                return 0;
            }
        }

        private async Task StartAsync(Guid sagaId, CancellationToken cancellationToken)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();

                var sender = scope.ServiceProvider.GetRequiredService<ISender>();

                var result = await sender.SendAsync(new StartOrderCreationSagaCommand(sagaId), cancellationToken);

                if (result.IsFailure)
                    logger.LogWarning("Failed to start order creation saga {SagaId}: {Error}", sagaId, result.Error?.Description);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unexpected error starting order creation saga {SagaId}", sagaId);
            }
        }
    }
}