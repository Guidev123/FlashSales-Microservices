using FlashSales.Application.Abstractions;
using FlashSales.Application.Messaging;
using FlashSales.Infrastructure.Database;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitSharp.Abstractions;

namespace FlashSales.Infrastructure.Inbox
{
    public sealed class ModuleInboxConsumer<TUnitOfWork>(
        IBus bus,
        IServiceProvider serviceProvider,
        ILogger<ModuleInboxConsumer<TUnitOfWork>> logger,
        string moduleName,
        InboxQueue[] queues
        ) : BackgroundService
        where TUnitOfWork : IUnitOfWork
    {
        private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);

        private readonly HashSet<string> _consumedQueues = [];
        private readonly SemaphoreSlim _reconsumeSignal = new(0);
        private CancellationToken _stoppingToken;

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _stoppingToken = stoppingToken;
            bus.SubscriptionInterrupted += OnSubscriptionInterruptedAsync;

            try
            {
                while (!stoppingToken.IsCancellationRequested)
                {
                    try
                    {
                        await ConsumePendingAsync();
                        logger.LogInformation("[{Module}] Consuming integration event queues", moduleName);

                        await _reconsumeSignal.WaitAsync(stoppingToken);
                    }
                    catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                    {
                        logger.LogWarning(ex,
                            "[{Module}] Failed to start consuming from the message broker. Retrying in {Delay}s...",
                            moduleName,
                            RetryDelay.TotalSeconds);

                        await Task.Delay(RetryDelay, stoppingToken);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
            }
            finally
            {
                bus.SubscriptionInterrupted -= OnSubscriptionInterruptedAsync;
                logger.LogInformation("[{Module}] Stopped consuming integration event queues", moduleName);
            }
        }

        private async Task ConsumePendingAsync()
        {
            foreach (var queue in queues)
            {
                var queueName = queue.GetQueueName(moduleName);

                lock (_consumedQueues)
                {
                    if (_consumedQueues.Contains(queueName))
                        continue;
                }

                await queue.ConsumeAsync(bus, moduleName, HandleAsync);

                lock (_consumedQueues)
                {
                    _consumedQueues.Add(queueName);
                }
            }
        }

        private Task OnSubscriptionInterruptedAsync(SubscriptionInterruptedEventArgs args)
        {
            bool wasOurs;

            lock (_consumedQueues)
            {
                wasOurs = _consumedQueues.Remove(args.QueueName);
            }

            if (!wasOurs)
                return Task.CompletedTask;

            logger.LogError(
                "[{Module}] Consumer on {Queue} stopped ({Reason}). Restarting it...",
                moduleName,
                args.QueueName,
                args.Reason);

            _reconsumeSignal.Release();

            return Task.CompletedTask;
        }

        private async Task HandleAsync(IntegrationEvent integrationEvent)
        {
            await using var scope = serviceProvider.CreateAsyncScope();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<TUnitOfWork>();
            var inboxRepository = scope.ServiceProvider.GetRequiredService<ModuleInboxRepository<TUnitOfWork>>();

            try
            {
                await unitOfWork.BeginTransactionAsync(_stoppingToken);
                await inboxRepository.InsertAsync(integrationEvent, _stoppingToken);
                await unitOfWork.CommitAsync(_stoppingToken);
            }
            catch (Exception ex)
            {
                logger.LogError(ex,
                    "[{Module}] Failed to persist integration event {MessageType} [{MessageId}] to inbox",
                    moduleName,
                    integrationEvent.MessageType,
                    integrationEvent.CorrelationId);

                throw;
            }
        }
    }
}
