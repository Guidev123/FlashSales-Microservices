using Modules.Orders.Domain.Orders.Models;

namespace Modules.Orders.Domain.Orders.Repositories
{
    public interface IOrderCreationSagaRepository
    {
        Task<OrderCreationSaga?> GetByIdAsync(Guid sagaId, CancellationToken cancellationToken = default);

        Task<IReadOnlyCollection<Guid>> GetPendentToStartIdsAsync(int limit, CancellationToken cancellationToken = default);

        /// <summary>
        /// Atomically moves the saga from PendentToStart to ReservingStock. Returns false when another
        /// executor already claimed it (or it already advanced), so only one caller ever runs the saga.
        /// </summary>
        Task<bool> TryClaimAsync(Guid sagaId, CancellationToken cancellationToken = default);

        void Add(OrderCreationSaga saga);

        void Update(OrderCreationSaga saga);

        Task<IReadOnlyCollection<Guid>> GetStaleAsync(TimeSpan staleness, CancellationToken cancellationToken = default);
    }
}