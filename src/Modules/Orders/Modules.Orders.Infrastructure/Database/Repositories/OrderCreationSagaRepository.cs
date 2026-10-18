using Microsoft.EntityFrameworkCore;
using Modules.Orders.Domain.Orders.Models;
using Modules.Orders.Domain.Orders.Repositories;

namespace Modules.Orders.Infrastructure.Database.Repositories
{
    internal sealed class OrderCreationSagaRepository(OrdersDbContext context) : IOrderCreationSagaRepository
    {
        public void Add(OrderCreationSaga saga)
        {
            context.OrderCreationSagas.Add(saga);
        }

        public void Update(OrderCreationSaga saga)
        {
            context.OrderCreationSagas.Update(saga);
        }

        public Task<OrderCreationSaga?> GetByIdAsync(Guid sagaId, CancellationToken cancellationToken = default)
        {
            return context.OrderCreationSagas.FirstOrDefaultAsync(s => s.Id == sagaId, cancellationToken);
        }

        public async Task<IReadOnlyCollection<Guid>> GetStaleAsync(TimeSpan staleness, CancellationToken cancellationToken = default)
        {
            var cutoff = DateTimeOffset.UtcNow - staleness;

            return await context.OrderCreationSagas
                .Where(s =>
                    (s.Step == OrderCreationSagaStep.ReservingStock || s.Step == OrderCreationSagaStep.InitiatingCheckout) &&
                    s.CreatedOn < cutoff)
                .Select(s => s.Id)
                .ToListAsync(cancellationToken);
        }

        public async Task<IReadOnlyCollection<Guid>> GetPendentToStartIdsAsync(int limit, CancellationToken cancellationToken = default)
        {
            return await context.OrderCreationSagas
                .Where(s => s.Step == OrderCreationSagaStep.PendentToStart)
                .OrderBy(s => s.CreatedOn)
                .Select(s => s.Id)
                .Take(limit)
                .ToListAsync(cancellationToken);
        }

        public async Task<bool> TryClaimAsync(Guid sagaId, CancellationToken cancellationToken = default)
        {
            var claimed = await context.OrderCreationSagas
                .Where(s => s.Id == sagaId && s.Step == OrderCreationSagaStep.PendentToStart)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(s => s.Step, OrderCreationSagaStep.ReservingStock),
                    cancellationToken);

            return claimed == 1;
        }
    }
}