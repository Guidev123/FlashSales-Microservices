using FlashSales.Application.Abstractions;
using FlashSales.Application.Authorization;
using FlashSales.Endpoints.Endpoints;
using FlashSales.Infrastructure;
using FlashSales.Infrastructure.Extensions;
using FlashSales.Infrastructure.Inbox;
using FlashSales.Infrastructure.Http;
using FlashSales.Infrastructure.Interceptors;
using FlashSales.Infrastructure.Observability;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Modules.Catalog.Application;
using Modules.Catalog.Application.Products.Services;
using Modules.Catalog.Contracts;
using Modules.Catalog.Domain.Products.Repositories;
using Modules.Catalog.Domain.Sellers.Repositories;
using Modules.Catalog.Endpoints;
using Modules.Catalog.Infrastructure.Database;
using Modules.Catalog.Infrastructure.Database.Repositories;
using System.Reflection;

namespace Modules.Catalog.Infrastructure
{
    public static class CatalogModule
    {
        public static readonly Assembly[] Assemblies = [
            Application.AssemblyReference.Assembly,
            Domain.AssemblyReference.Assembly,
            Contracts.AssemblyReference.Assembly,
            Assembly.GetExecutingAssembly(),
            Users.Contracts.AssemblyReference.Assembly,
        ];

        public static IServiceCollection AddCatalogModule(this IServiceCollection services, IConfiguration configuration)
        {
            services
                .AddData(configuration)
                .AddCache(configuration)
                .AddCacheHealthCheck()
                .AddBlobStorage(configuration)
                .AddBlobStorageHealthCheck()
                .AddMessageBroker(configuration)
                .AddMessageBrokerHealthCheck()
                .AddOutbox(configuration)
                .AddInbox(configuration)
                .AddEndpoints()
                .AddModulePermissions(Schemas.Catalog);

            return services;
        }

        private static IServiceCollection AddData(this IServiceCollection services, IConfiguration configuration)
        {
            var connectionString = configuration.GetConnectionString("Postgres")
                ?? throw new InvalidOperationException("Connection string 'Postgres' is not configured.");

            services.AddDbContext<CatalogDbContext>((sp, cfg) =>
            {
                cfg.UseNpgsql(connectionString, npgSqlCfg =>
                {
                    npgSqlCfg.MigrationsHistoryTable("__EFMigrationsHistory", Schemas.Catalog);
                });
                cfg.AddInterceptors(sp.GetRequiredService<DomainEventsInterceptor>());
                cfg.UseNoTrackingByDefault();
            });

            services.AddPostgresHealthCheck(connectionString);

            services.AddModuleUnitOfWork<UnitOfWork>();
            services.AddScoped<IProductRepository, ProductRepository>();
            services.AddScoped<ISellerRepository, SellerRepository>();
            services.AddScoped<IProductQueryService, ProductQueryService>();

            return services;
        }

        private static IServiceCollection AddOutbox(this IServiceCollection services, IConfiguration configuration)
        {
            services.AddModuleOutbox<IUnitOfWork>(configuration, "Catalog", Schemas.Catalog);
            return services;
        }

        private static IServiceCollection AddInbox(this IServiceCollection services, IConfiguration configuration)
        {
            services.AddModuleInbox<IUnitOfWork>(
                configuration, "Catalog", Schemas.Catalog,
                InboxQueue.For<Users.Contracts.IntegrationEvents.SellerActivatedIntegrationEvent>(Users.Contracts.IntegrationEvents.Exchanges.SellerActivated),
                InboxQueue.For<Users.Contracts.IntegrationEvents.SellerProfilePictureUpdatedIntegrationEvent>(Users.Contracts.IntegrationEvents.Exchanges.SellerProfilePictureUpdated),
                InboxQueue.For<Users.Contracts.IntegrationEvents.UserProfileUpdatedIntegrationEvent>(Users.Contracts.IntegrationEvents.Exchanges.UserProfileUpdated),
                InboxQueue.For<Users.Contracts.IntegrationEvents.RoleAssignedIntegrationEvent>(Users.Contracts.IntegrationEvents.Exchanges.RoleAssigned),
                InboxQueue.For<Users.Contracts.IntegrationEvents.RoleUnassignedIntegrationEvent>(Users.Contracts.IntegrationEvents.Exchanges.RoleUnassigned),
                InboxQueue.For<Users.Contracts.IntegrationEvents.RolePermissionGrantedIntegrationEvent>(Users.Contracts.IntegrationEvents.Exchanges.RolePermissionGranted),
                InboxQueue.For<Users.Contracts.IntegrationEvents.RolePermissionRevokedIntegrationEvent>(Users.Contracts.IntegrationEvents.Exchanges.RolePermissionRevoked));
            return services;
        }

        private static IServiceCollection AddEndpoints(this IServiceCollection services)
        {
            services.AddEndpoints(typeof(EndpointsModule).Assembly);
            return services;
        }
    }
}