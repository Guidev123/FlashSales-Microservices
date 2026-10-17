using FlashSales.Infrastructure.Database;
using Microsoft.EntityFrameworkCore;
using Modules.Coupons.Domain.Coupons.Entities;
using Modules.Coupons.Domain.Coupons.Repositories;

namespace Modules.Coupons.Infrastructure.Database.Repositories
{
    internal sealed class CouponRepository(CouponsDbContext context) : ICouponRepository
    {
        private readonly ChildrenSnapshot<CouponRedemption> _redemptions = new();

        public void Add(Coupon coupon)
        {
            context.Coupons.Add(coupon);
            _redemptions.Capture(coupon.Id, coupon.Redemptions);
        }

        public Task<bool> ExistsAsync(string code, CancellationToken cancellationToken = default)
        {
            return context.Coupons.AnyAsync(c => c.Code == code, cancellationToken);
        }

        public async Task<Coupon?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
        {
            var coupon = await context.Coupons
                .Include(c => c.Redemptions)
                .FirstOrDefaultAsync(c => c.Id == id, cancellationToken);

            if (coupon is not null)
                _redemptions.Capture(coupon.Id, coupon.Redemptions);

            return coupon;
        }

        public void Update(Coupon coupon)
        {
            if (context.Entry(coupon).State != EntityState.Added)
                context.Coupons.Update(coupon);

            _redemptions.Apply(context, coupon.Id, coupon.Redemptions);
        }
    }
}
