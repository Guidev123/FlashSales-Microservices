using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Modules.Coupons.Application.Coupons.Features.Redeem;
using Modules.Coupons.Application.Coupons.Features.Release;
using Npgsql;
using Modules.Coupons.Domain.Coupons.Entities;
using Modules.Coupons.Domain.Coupons.Enums;
using Modules.Coupons.Domain.Coupons.Errors;
using Modules.Coupons.IntegrationTests.Abstractions;
using Modules.Coupons.IntegrationTests.Abstractions.Helpers;

namespace Modules.Coupons.IntegrationTests.Features.Coupons
{
    public sealed class RedeemAndReleaseCouponTests(IntegrationWebApplicationFactory factory)
        : BaseIntegrationTest(factory), IAsyncLifetime
    {
        public Task InitializeAsync() => Task.CompletedTask;

        public async Task DisposeAsync() => await _factory.ResetDatabaseAsync();

        [Fact]
        public async Task Redeem_WhenCouponIsActive_ShouldPersistRedemptionAndIncrementUsage()
        {
            var couponId = await CreateActiveCouponAsync();
            var orderId = Guid.NewGuid();
            var customerId = Guid.NewGuid();

            var result = await SendInNewScopeAsync(new RedeemCouponCommand(orderId, customerId, couponId, 100m));

            result.IsSuccess.Should().BeTrue();

            var coupon = await LoadAsync(couponId);
            coupon.Usage.RedeemedCount.Should().Be(1);
            coupon.Redemptions.Should().ContainSingle(r => r.OrderId == orderId && r.CustomerId == customerId);
        }

        [Fact]
        public async Task Redeem_WhenSameOrderRedeemsTwice_ShouldBeIdempotent()
        {
            var couponId = await CreateActiveCouponAsync();
            var orderId = Guid.NewGuid();
            var customerId = Guid.NewGuid();

            var first = await SendInNewScopeAsync(new RedeemCouponCommand(orderId, customerId, couponId, 100m));
            var second = await SendInNewScopeAsync(new RedeemCouponCommand(orderId, customerId, couponId, 100m));

            first.IsSuccess.Should().BeTrue();
            second.IsSuccess.Should().BeTrue();

            var coupon = await LoadAsync(couponId);
            coupon.Usage.RedeemedCount.Should().Be(1);
            coupon.Redemptions.Should().HaveCount(1);
        }

        [Fact]
        public async Task Redeem_WhenSeveralOrdersRedeem_ShouldKeepAllRedemptions()
        {
            var couponId = await CreateActiveCouponAsync();

            for (var i = 0; i < 3; i++)
            {
                var result = await SendInNewScopeAsync(new RedeemCouponCommand(Guid.NewGuid(), Guid.NewGuid(), couponId, 100m));
                result.IsSuccess.Should().BeTrue();
            }

            var coupon = await LoadAsync(couponId);
            coupon.Usage.RedeemedCount.Should().Be(3);
            coupon.Redemptions.Should().HaveCount(3);
        }

        [Fact]
        public async Task Redeem_WhenLastRedemptionIsUsed_ShouldExhaustCoupon()
        {
            var couponId = await CreateActiveCouponAsync(maxRedemptions: 1);

            var result = await SendInNewScopeAsync(new RedeemCouponCommand(Guid.NewGuid(), Guid.NewGuid(), couponId, 100m));

            result.IsSuccess.Should().BeTrue();

            var coupon = await LoadAsync(couponId);
            coupon.Status.Should().Be(CouponStatus.Exhausted);
        }

        [Fact]
        public async Task Redeem_WhenCouponIsExhausted_ShouldReturnFailureAndNotAddRedemption()
        {
            var couponId = await CreateActiveCouponAsync(maxRedemptions: 1);
            await SendInNewScopeAsync(new RedeemCouponCommand(Guid.NewGuid(), Guid.NewGuid(), couponId, 100m));

            var result = await SendInNewScopeAsync(new RedeemCouponCommand(Guid.NewGuid(), Guid.NewGuid(), couponId, 100m));

            result.IsFailure.Should().BeTrue();

            var coupon = await LoadAsync(couponId);
            coupon.Redemptions.Should().HaveCount(1);
        }

        [Fact]
        public async Task Redeem_WhenCustomerReachesPerCustomerLimit_ShouldReturnFailure()
        {
            var couponId = await CreateActiveCouponAsync(maxRedemptionsPerCustomer: 1);
            var customerId = Guid.NewGuid();
            await SendInNewScopeAsync(new RedeemCouponCommand(Guid.NewGuid(), customerId, couponId, 100m));

            var result = await SendInNewScopeAsync(new RedeemCouponCommand(Guid.NewGuid(), customerId, couponId, 100m));

            result.IsFailure.Should().BeTrue();
            result.Error!.Code.Should().Be(CouponErrors.CustomerRedemptionLimitReached.Code);
        }

        [Fact]
        public async Task Redeem_WhenCouponDoesNotExist_ShouldReturnNotFound()
        {
            var couponId = Guid.NewGuid();

            var result = await SendInNewScopeAsync(new RedeemCouponCommand(Guid.NewGuid(), Guid.NewGuid(), couponId, 100m));

            result.IsFailure.Should().BeTrue();
            result.Error!.Code.Should().Be(CouponErrors.NotFound(couponId).Code);
        }

        [Fact]
        public async Task Redeem_WhenTwoConcurrentOrdersCompeteForLastRedemption_OnlyOneShouldSucceed()
        {
            var couponId = await CreateActiveCouponAsync(maxRedemptions: 1);

            var results = await Task.WhenAll(
                SendInNewScopeAsync(new RedeemCouponCommand(Guid.NewGuid(), Guid.NewGuid(), couponId, 100m)),
                SendInNewScopeAsync(new RedeemCouponCommand(Guid.NewGuid(), Guid.NewGuid(), couponId, 100m)));

            results.Count(r => r.IsSuccess).Should().Be(1);

            var coupon = await LoadAsync(couponId);
            coupon.Usage.RedeemedCount.Should().Be(1);
            coupon.Redemptions.Should().HaveCount(1);
        }

        [Fact]
        public async Task Release_WhenRedemptionExists_ShouldRemoveRedemptionAndRestoreUsage()
        {
            var couponId = await CreateActiveCouponAsync(maxRedemptions: 1);
            var orderId = Guid.NewGuid();
            await SendInNewScopeAsync(new RedeemCouponCommand(orderId, Guid.NewGuid(), couponId, 100m));

            var result = await SendInNewScopeAsync(new ReleaseCouponCommand(couponId, orderId));

            result.IsSuccess.Should().BeTrue();

            var coupon = await LoadAsync(couponId);
            coupon.Usage.RedeemedCount.Should().Be(0);
            coupon.Status.Should().Be(CouponStatus.Active);
            coupon.Redemptions.Should().BeEmpty();
        }

        [Fact]
        public async Task Release_WhenRedemptionDoesNotExist_ShouldBeIdempotent()
        {
            var couponId = await CreateActiveCouponAsync();
            await SendInNewScopeAsync(new RedeemCouponCommand(Guid.NewGuid(), Guid.NewGuid(), couponId, 100m));

            var result = await SendInNewScopeAsync(new ReleaseCouponCommand(couponId, Guid.NewGuid()));

            result.IsSuccess.Should().BeTrue();

            var coupon = await LoadAsync(couponId);
            coupon.Usage.RedeemedCount.Should().Be(1);
            coupon.Redemptions.Should().HaveCount(1);
        }

        [Fact]
        public async Task Release_WhenCalledTwiceForSameOrder_ShouldBeIdempotent()
        {
            var couponId = await CreateActiveCouponAsync();
            var orderId = Guid.NewGuid();
            await SendInNewScopeAsync(new RedeemCouponCommand(orderId, Guid.NewGuid(), couponId, 100m));
            await SendInNewScopeAsync(new RedeemCouponCommand(Guid.NewGuid(), Guid.NewGuid(), couponId, 100m));

            var first = await SendInNewScopeAsync(new ReleaseCouponCommand(couponId, orderId));
            var second = await SendInNewScopeAsync(new ReleaseCouponCommand(couponId, orderId));

            first.IsSuccess.Should().BeTrue();
            second.IsSuccess.Should().BeTrue();

            var coupon = await LoadAsync(couponId);
            coupon.Usage.RedeemedCount.Should().Be(1);
            coupon.Redemptions.Should().HaveCount(1);
        }

        private async Task<Guid> CreateActiveCouponAsync(int maxRedemptions = 100, int? maxRedemptionsPerCustomer = null)
        {
            var code = $"CODE-{_faker.Random.AlphaNumeric(10).ToUpperInvariant()}";

            var created = await CouponHelper.CreateAsync(
                _factory,
                _faker,
                code: code,
                maxRedemptions: maxRedemptions,
                maxRedemptionsPerCustomer: maxRedemptionsPerCustomer);
            created.IsSuccess.Should().BeTrue();

            var couponId = (await _dbContext.Coupons.FirstAsync(c => c.Code == code)).Id;

            await ActivateAsync(couponId);

            return couponId;
        }

        private async Task ActivateAsync(Guid couponId)
        {
            await using var connection = new NpgsqlConnection(_factory.GetConnectionString());
            await connection.OpenAsync();

            await using var command = new NpgsqlCommand("UPDATE coupons.\"Coupons\" SET \"Status\" = @status WHERE \"Id\" = @id", connection);
            command.Parameters.AddWithValue("status", CouponStatus.Active.ToString());
            command.Parameters.AddWithValue("id", couponId);

            await command.ExecuteNonQueryAsync();
        }

        private Task<Coupon> LoadAsync(Guid couponId)
            => _dbContext.Coupons.Include(c => c.Redemptions).FirstAsync(c => c.Id == couponId);
    }
}
