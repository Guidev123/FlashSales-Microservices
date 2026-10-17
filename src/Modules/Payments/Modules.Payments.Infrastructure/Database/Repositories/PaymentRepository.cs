using FlashSales.Infrastructure.Database;
using Microsoft.EntityFrameworkCore;
using Modules.Payments.Domain.Payments.Entities;
using Modules.Payments.Domain.Payments.Enums;
using Modules.Payments.Domain.Payments.Repositories;

namespace Modules.Payments.Infrastructure.Database.Repositories
{
    internal sealed class PaymentRepository(PaymentsDbContext context) : IPaymentRepository
    {
        private readonly ChildrenSnapshot<PaymentAttempt> _attempts = new();

        public void Add(Payment payment)
        {
            context.Payments.Add(payment);
            _attempts.Capture(payment.Id, payment.Attempts);
        }

        public void Update(Payment payment)
        {
            if (context.Entry(payment).State != EntityState.Added)
                context.Payments.Update(payment);

            _attempts.Apply(context, payment.Id, payment.Attempts, updateExisting: true);
        }

        public async Task<Payment?> GetByOrderIdAsync(Guid orderId, CancellationToken cancellationToken = default)
        {
            var payment = await context.Payments
                .Include(p => p.Attempts)
                .FirstOrDefaultAsync(p => p.OrderId == orderId, cancellationToken);

            Capture(payment);

            return payment;
        }

        public async Task<Payment?> GetByAttemptIdAsync(Guid attemptId, CancellationToken cancellationToken = default)
        {
            var payment = await context.Payments
                .Include(p => p.Attempts)
                .FirstOrDefaultAsync(p => p.Attempts.Any(a => a.Id == attemptId), cancellationToken);

            Capture(payment);

            return payment;
        }

        public async Task<IReadOnlyCollection<Guid>> GetStaleInitiatedAttemptIdsAsync(TimeSpan staleness, CancellationToken cancellationToken = default)
        {
            var cutoff = DateTimeOffset.UtcNow - staleness;

            return await context.Payments
                .SelectMany(p => p.Attempts)
                .Where(a =>
                    (a.Status == PaymentAttemptStatus.Initiated && a.CreatedOn < cutoff) ||
                    a.Status == PaymentAttemptStatus.TimedOut)
                .Select(a => a.Id)
                .ToListAsync(cancellationToken);
        }

        private void Capture(Payment? payment)
        {
            if (payment is not null)
                _attempts.Capture(payment.Id, payment.Attempts);
        }
    }
}
