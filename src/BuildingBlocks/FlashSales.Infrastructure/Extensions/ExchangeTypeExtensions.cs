using RabbitSharp.Enums;

namespace FlashSales.Infrastructure.Extensions
{
    internal static class ExchangeTypeExtensions
    {
        public static ExchangeTypeEnum GetExchangeType(this string exchangeType)
        {
            var result = Enum.TryParse<ExchangeTypeEnum>(exchangeType, true, out var exchangeResult);
            if (!result)
            {
                throw new InvalidCastException($"The exhange type {exchangeType} is invalid");
            }

            return exchangeResult;
        }
    }
}