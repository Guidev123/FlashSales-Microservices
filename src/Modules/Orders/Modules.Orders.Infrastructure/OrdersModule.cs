using FlashSales.Application.Abstractions;
using FlashSales.Application.Authorization;
using FlashSales.Endpoints.Endpoints;
using FlashSales.Infrastructure;
using FlashSales.Infrastructure.Extensions;
using FlashSales.Infrastructure.Inbox;
using FlashSales.Infrastructure.Http;
using FlashSales.Infrastructure.Interceptors;
using FlashSales.Infrastructure.Mongo;
using FlashSales.Infrastructure.Observability;
using JasperFx.Events.Daemon;
using JasperFx.Events.Projections;
using Marten;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Modules.Coupons.Contracts;
using Modules.Coupons.Contracts.Grpc;
using Modules.Launches.Contracts;
using Modules.Orders.Application.Orders.Sagas;
using Modules.Orders.Application.Orders.Services;
using Modules.Orders.Domain.Launches.Repositories;
using Modules.Orders.Domain.Orders.DomainEvents;
using Modules.Orders.Domain.Orders.Entities;
using Modules.Orders.Domain.Orders.Repositories;
using Modules.Orders.Endpoints;
using Modules.Orders.Infrastructure.Database;
using Modules.Orders.Infrastructure.Database.EventSourcing;
using Modules.Orders.Infrastructure.Database.Repositories;
using Modules.Orders.Infrastructure.Jobs;
using Modules.Orders.Infrastructure.Options;
using Modules.Orders.Infrastructure.Services;
using Modules.Payments.Contracts;
using MongoDB.Driver;
using System.Reflection;
using Weasel.Core;

namespace Modules.Orders.Infrastructure
{
    public static class OrdersModule
    {
        public static readonly Assembly[] Assemblies =
        [
            typeof(OrdersModule).Assembly,
            typeof(Application.AssemblyReference).Assembly,
        ];

        public static IServiceCollection AddOrdersModule(this IServiceCollection services, IConfiguration configuration)
        {
            services
                .AddData(configuration)
                .AddCache(configuration)
                .AddCacheHealthCheck()
                .AddMessageBroker(configuration)
                .AddMessageBrokerHealthCheck()
                .AddOutbox(configuration)
                .AddInbox(configuration)
                .AddEndpoints()
                .AddJobs(configuration)
                .AddApiServices(configuration)
                .AddSagasOrchestrators()
                .AddModulePermissions(Schemas.Orders)
                .AddEventSourcing(configuration);

            return services;
        }

        private static IServiceCollection AddData(this IServiceCollection services, IConfiguration configuration)
        {
            var connectionString = configuration.GetConnectionString("Postgres")
                ?? throw new InvalidOperationException("Connection string 'Postgres' is not configured.");

            services.AddDbContext<OrdersDbContext>((sp, cfg) =>
            {
                cfg.UseNpgsql(connectionString, npgSqlCfg =>
                {
                    npgSqlCfg.MigrationsHistoryTable("__EFMigrationsHistory", Schemas.Orders);
                });
                cfg.AddInterceptors(sp.GetRequiredService<DomainEventsInterceptor>());
                cfg.UseNoTrackingByDefault();
            });

            services.AddPostgresHealthCheck(connectionString);

            services.AddModuleUnitOfWork<UnitOfWork>();
            services.AddScoped<IOrderRepository, OrderRepository>();
            services.AddScoped<ILaunchRepository, LaunchRepository>();
            services.AddScoped<IOrderCreationSagaRepository, OrderCreationSagaRepository>();
            services.AddScoped<IOrderQueryService, OrderQueryService>();

            return services;
        }

        private static IServiceCollection AddOutbox(this IServiceCollection services, IConfiguration configuration)
        {
            services.AddModuleOutbox<IUnitOfWork>(configuration, "Orders", Schemas.Orders);
            return services;
        }

        private static IServiceCollection AddInbox(this IServiceCollection services, IConfiguration configuration)
        {
            services.AddModuleInbox<IUnitOfWork>(
                configuration, "Orders", Schemas.Orders,
                InboxQueue.For<Launches.Contracts.IntegrationEvents.LaunchActivatedIntegrationEvent>(Launches.Contracts.IntegrationEvents.Exchanges.LaunchActivated),
                InboxQueue.For<Launches.Contracts.IntegrationEvents.LaunchEndedIntegrationEvent>(Launches.Contracts.IntegrationEvents.Exchanges.LaunchEnded),
                InboxQueue.For<Launches.Contracts.IntegrationEvents.LaunchSoldOutIntegrationEvent>(Launches.Contracts.IntegrationEvents.Exchanges.LaunchSoldOut),
                InboxQueue.For<Launches.Contracts.IntegrationEvents.LaunchCancelledIntegrationEvent>(Launches.Contracts.IntegrationEvents.Exchanges.LaunchCancelled),
                InboxQueue.For<Payments.Contracts.IntegrationEvents.PaymentCompletedIntegrationEvent>(Payments.Contracts.IntegrationEvents.Exchanges.PaymentCompleted),
                InboxQueue.For<Payments.Contracts.IntegrationEvents.PaymentFailedIntegrationEvent>(Payments.Contracts.IntegrationEvents.Exchanges.PaymentFailed),
                InboxQueue.For<Payments.Contracts.IntegrationEvents.PaymentRefundedIntegrationEvent>(Payments.Contracts.IntegrationEvents.Exchanges.PaymentRefunded),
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

        private static IServiceCollection AddJobs(this IServiceCollection services, IConfiguration configuration)
        {
            services.Configure<OrdersJobsOptions>(configuration.GetSection(OrdersJobsOptions.SectionName));
            services.AddHostedService<OrderExpirySweepJob>();
            services.AddHostedService<OrderSagaSweepJob>();
            services.AddHostedService<OrderCreationSagaStarterJob>();
            return services;
        }

        private static IServiceCollection AddSagasOrchestrators(this IServiceCollection services)
        {
            services.AddScoped<OrderCreationSagaOrchestrator>();

            return services;
        }

        private static IServiceCollection AddApiServices(this IServiceCollection services, IConfiguration configuration)
        {
            var options = configuration.GetSection(ApiOptions.SectionName).Get<ApiOptions>()
                ?? throw new InvalidOperationException($"Configuration section '{ApiOptions.SectionName}' is missing.");

            services.AddCustomHttpClientWithClientCredentialsAuth<ILaunchesPublicApi, LaunchesApiService>(configuration, options.LaunchesApi);
            services.AddCustomHttpClientWithOnBehalfOfAuth<IPaymentsPublicApi, PaymentsApiService>(configuration, options.PaymentsApi);
            services.AddCustomGrpcClientWithClientCredentialsAuth<CouponsService.CouponsServiceClient>(configuration, options.CouponsApi);
            services.AddScoped<ICouponsPublicApi, CouponsApiService>();

            return services;
        }

        private static IServiceCollection AddEventSourcing(this IServiceCollection services, IConfiguration configuration)
        {
            var connectionString = configuration.GetConnectionString("Postgres")
                ?? throw new InvalidOperationException("Connection string 'Postgres' is not configured.");

            services.AddScoped<OutboxDomainEventListener>();

            services
                .AddMongo(configuration)
                .AddMongoHealthCheck();

            var mongoConnectionString = configuration.GetConnectionString("Mongo")
                ?? throw new InvalidOperationException("Connection string 'Mongo' is not configured.");
            var mongoOptions = configuration.GetSection(MongoOptions.SectionName).Get<MongoOptions>()
                ?? throw new InvalidOperationException($"Configuration section '{MongoOptions.SectionName}' is missing.");
            var mongoDatabase = new MongoClient(mongoConnectionString).GetDatabase(mongoOptions.DatabaseName);

            services.AddMarten(cfg =>
            {
                cfg.DatabaseSchemaName = Schemas.OrdersEventSourcing;
                cfg.Connection(connectionString);
                cfg.ApplyDomainConfiguration();

                cfg.Events.Subscribe(new MongoOrderProjectionSubscription(mongoDatabase), o =>
                {
                    o.Name = "MongoOrderProjection";
                    o.FilterIncomingEventsOnStreamType(typeof(Order));
                    o.IncludeType<OrderCreatedDomainEvent>();
                    o.IncludeType<OrderPaymentProcessingStartedDomainEvent>();
                    o.IncludeType<OrderConfirmedDomainEvent>();
                    o.IncludeType<OrderCancelledDomainEvent>();
                    o.IncludeType<OrderRefundedDomainEvent>();
                });
            })
            .AddAsyncDaemon(DaemonMode.HotCold)
            .ApplyAllDatabaseChangesOnStartup();

            return services;
        }

        private static void ApplyDomainConfiguration(this StoreOptions options)
        {
            options.UseSystemTextJsonForSerialization(
                enumStorage: EnumStorage.AsString,
                configure: settings => settings.Converters.Add(new OrderJsonConverter()));

            options.Events.AddEventType<OrderCreatedDomainEvent>();
            options.Events.AddEventType<OrderConfirmedDomainEvent>();
            options.Events.AddEventType<OrderPaymentProcessingStartedDomainEvent>();
            options.Events.AddEventType<OrderRefundedDomainEvent>();
            options.Events.AddEventType<OrderCancelledDomainEvent>();

            options.Projections.Snapshot<Order>(SnapshotLifecycle.Inline);

            options.Schema.For<Order>().Index(x => new { x.CustomerId, x.LaunchId }, x =>
            {
                x.IsUnique = true;
                x.Predicate = "(data ->> 'Status') IN ('AwaitingPayment', 'PaymentProcessing')";
            });

            options.Schema.For<Order>().Index(x => new { x.Status, x.ExpiresAt });
        }
    }
}