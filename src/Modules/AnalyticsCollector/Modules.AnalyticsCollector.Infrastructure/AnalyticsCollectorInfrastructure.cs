using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Modules.AnalyticsCollector.Infrastructure
{
    public static class AnalyticsCollectorInfrastructure
    {
        public static IServiceCollection AddAnalyticsInfrastructure(this IServiceCollection services, IConfiguration configuration)
        {
            return services;
        }
    }
}