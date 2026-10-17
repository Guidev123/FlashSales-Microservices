using FlashSales.Infrastructure.Database;
using Microsoft.EntityFrameworkCore;
using Modules.Launches.Domain.Launches.Entities;
using Modules.Launches.Domain.Launches.Enums;
using Modules.Launches.Domain.Launches.Repositories;

namespace Modules.Launches.Infrastructure.Database.Repositories
{
    internal sealed class LaunchRepository(LaunchesDbContext context) : ILaunchRepository
    {
        private readonly ChildrenSnapshot<StockReservation> _reservations = new();

        public void Add(Launch launch)
        {
            context.Launches.Add(launch);
            _reservations.Capture(launch.Id, launch.StockReservations);
        }

        public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken)
        {
            return context
                .Launches
                .AnyAsync(l => l.Id == id, cancellationToken);
        }

        public async Task<Launch?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
        {
            var launch = await context.Launches
                .Include(l => l.StockReservations)
                .FirstOrDefaultAsync(l => l.Id == id, cancellationToken);

            if (launch is not null)
                _reservations.Capture(launch.Id, launch.StockReservations);

            return launch;
        }

        public void Update(Launch launch)
        {
            if (context.Entry(launch).State != EntityState.Added)
                context.Launches.Update(launch);

            _reservations.Apply(context, launch.Id, launch.StockReservations);
        }

        public async Task<IReadOnlyCollection<Guid>> GetScheduledReadyToActivateAsync(CancellationToken cancellationToken)
        {
            var now = DateTimeOffset.UtcNow;
            return await context.Launches
                .Where(l => l.Status == LaunchStatus.Scheduled && l.Schedule!.StartAt <= now)
                .Select(l => l.Id)
                .ToListAsync(cancellationToken);
        }

        public async Task<IReadOnlyCollection<Guid>> GetActiveReadyToEndAsync(CancellationToken cancellationToken)
        {
            var now = DateTimeOffset.UtcNow;
            return await context.Launches
                .Where(l => l.Status == LaunchStatus.Active && l.Schedule!.EndAt <= now)
                .Select(l => l.Id)
                .ToListAsync(cancellationToken);
        }
    }
}
