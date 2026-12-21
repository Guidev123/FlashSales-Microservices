using Azure.Storage.Blobs;
using FlashSales.Application.Behaviors;
using FlashSales.Application.Bus;
using FlashSales.Application.Cache;
using FlashSales.Application.Extensions;
using FlashSales.Application.Messaging;
using FlashSales.Application.Storage;
using FlashSales.Endpoints.Configurations;
using FlashSales.Endpoints.Endpoints;
using FlashSales.Infrastructure.Authentication;
using FlashSales.Infrastructure.Authorization;
using FlashSales.Infrastructure.Cache;
using FlashSales.Infrastructure.Interceptors;
using FlashSales.Infrastructure.MessageBus;
using FlashSales.Infrastructure.Middlewares;
using FlashSales.Infrastructure.Observability;
using FlashSales.Infrastructure.Storage;
using FluentValidation;
using HealthChecks.UI.Client;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using MidR.DependencyInjection;
using RabbitSharp.DependencyInjection;
using Serilog;
using StackExchange.Redis;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace FlashSales.Infrastructure
{
    public static class InfrastructureModule
    {
        public static IServiceCollection AddCoreInfrastructure(this IServiceCollection services, IConfiguration configuration, IEnumerable<Assembly> assemblies)
        {
            services
                .AddApplication([.. assemblies])
                .AddAuthenticationExtensions()
                .AddAuthorizationExtensions()
                .AddExceptionHandler()
                .AddCoreHealthChecks(configuration);

            services.AddOpenApiConfig(configuration);

            services.AddTransient<CallerLoggingMiddleware>();
            services.AddTransient<AccountActivationMiddleware>();

            return services;
        }

        private static IServiceCollection AddApplication(this IServiceCollection services, params Assembly[] assemblies)
        {
            services.AddValidatorsFromAssemblies(assemblies, includeInternalTypes: true);

            var assembliesArray = assemblies.ToArray();

            services
                .AddMidR(assembliesArray)
                .WithBehaviors(cfg =>
                    {
                        cfg.AddBehavior(typeof(RequestLoggingBehavior<,>)).WithPriority(1);
                        cfg.AddBehavior(typeof(RequestValidationBehavior<,>)).WithPriority(2);
                        cfg.AddBehavior(typeof(RequestTransactionBehavior<,>)).WithPriority(3);
                        cfg.AddBehavior(typeof(NotificationLoggingBehavior<>)).WithPriority(1);
                        cfg.AddBehavior(typeof(OutboxIdempotencyBehavior<>)).WithPriority(2);
                        cfg.AddBehavior(typeof(InboxIdempotencyBehavior<>)).WithPriority(3);
                    });

            services.AddSingleton(TimeProvider.System);
            services.AddScoped<IDomainEventCollector, DomainEventCollector>();
            services.AddScoped<DomainEventsInterceptor>();

            return services;
        }

        public static IServiceCollection AddMessageBroker(
            this IServiceCollection services,
            IConfiguration configuration)
        {
            services.AddRabbitSharp(
                configuration,
                configureMessaging: messaging =>
                    messaging.SerializerOptions = new JsonSerializerOptions(JsonSerializerOptionsExtensions.GetDefault())
                    {
                        TypeInfoResolver = new DefaultJsonTypeInfoResolver
                        {
                            Modifiers = { AllowNonPublicParameterlessConstructor }
                        }
                    });

            services.AddSingleton<IEventBus, RabbitMQEventBus>();

            return services;
        }

        // Integration events expose a private parameterless constructor (so only the Create factories are
        // used in code), which System.Text.Json does not call on its own. The ConstructorInfo is resolved once
        // per event type; Activator.CreateInstance(type, nonPublic: true) would redo the lookup on every
        // message and deserialize ~2.5x slower.
        private static void AllowNonPublicParameterlessConstructor(JsonTypeInfo typeInfo)
        {
            if (typeInfo.Kind != JsonTypeInfoKind.Object
                || typeInfo.CreateObject is not null
                || typeInfo.Type.IsAbstract
                || !typeof(IntegrationEvent).IsAssignableFrom(typeInfo.Type))
                return;

            var constructor = typeInfo.Type.GetConstructor(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                Type.EmptyTypes);

            if (constructor is not null)
                typeInfo.CreateObject = () => constructor.Invoke(null);
        }

        public static IServiceCollection AddCache(this IServiceCollection services, IConfiguration configuration)
        {
            try
            {
                IConnectionMultiplexer connectionMultiplexer = ConnectionMultiplexer.Connect(configuration.GetConnectionString("Redis")!);
                services.TryAddSingleton(connectionMultiplexer);

                services.AddStackExchangeRedisCache(options =>
                {
                    options.ConnectionMultiplexerFactory = () => Task.FromResult(connectionMultiplexer);
                });

                services.TryAddSingleton<ICacheService, CacheService>();
            }
            catch
            {
                services.TryAddSingleton<ICacheService, CacheService>();
                services.AddDistributedMemoryCache();
            }

            return services;
        }

        public static IServiceCollection AddBlobStorage(this IServiceCollection services, IConfiguration configuration)
        {
            services.Configure<BlobStorageOptions>(configuration.GetSection(BlobStorageOptions.SectionName));

            services.AddSingleton<IBlobStorageService, BlobStorageService>();
            services.AddSingleton((sp) =>
            {
                var connectionString = configuration.GetConnectionString("BlobStorage")
                    ?? throw new InvalidOperationException("Connection string 'BlobStorage' is not configured.");

                return new BlobServiceClient(connectionString);
            });

            return services;
        }

        private static IServiceCollection AddAuthenticationExtensions(this IServiceCollection services)
        {
            return services.AddAuthenticationInternal();
        }

        private static IServiceCollection AddAuthorizationExtensions(this IServiceCollection services)
        {
            return services.AddAuthorizationInternal();
        }

        private static IServiceCollection AddExceptionHandler(this IServiceCollection services)
        {
            services.AddExceptionHandler<GlobalExceptionMiddleware>();
            services.AddProblemDetails();

            return services;
        }

        public static WebApplication UseInfrastructureModule(this WebApplication app)
        {
            app.UseExceptionHandler();

            app.MapEndpoints();

            if (!app.Environment.IsEnvironment("Testing"))
            {
                if (app.Environment.IsDevelopment())
                {
                    app.MapOpenApi().AllowAnonymous();
                    app.UseOpenApiConfig(app.Configuration);
                }

                app.MapHealthChecks("/health/live", new HealthCheckOptions
                {
                    Predicate = check => check.Tags.Contains(HealthChecksExtensions.LiveTag),
                    ResponseWriter = UIResponseWriter.WriteHealthCheckUIResponse
                }).AllowAnonymous();

                app.MapHealthChecks("/health/ready", new HealthCheckOptions
                {
                    Predicate = check => check.Tags.Contains(HealthChecksExtensions.ReadyTag),
                    ResponseWriter = UIResponseWriter.WriteHealthCheckUIResponse
                }).AllowAnonymous();

                app.UseSerilogRequestLogging();
            }

            app.UseAuthentication();
            app.UseAuthorization();
            app.UseMiddleware<CallerLoggingMiddleware>();
            app.UseMiddleware<AccountActivationMiddleware>();

            return app;
        }
    }
}