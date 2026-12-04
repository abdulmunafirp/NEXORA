using System.Reflection;
using FluentValidation;
using JasperFx;
using JasperFx.CodeGeneration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Domain;
using Nexora.BuildingBlocks.Infrastructure;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.BuildingBlocks.Messaging.Auditing;
using Nexora.BuildingBlocks.Messaging.Authorization;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Messaging.DeadLetters;
using Nexora.BuildingBlocks.Messaging.Health;
using Nexora.BuildingBlocks.Messaging.Idempotency;
using Nexora.BuildingBlocks.Messaging.Outbox;
using Nexora.Contracts.IntegrationEvents;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using Wolverine.ErrorHandling;
using Wolverine.FluentValidation;
using Wolverine.Postgresql;
using Wolverine.RabbitMQ;
using ConnectionStringNames = Nexora.BuildingBlocks.Infrastructure.InfrastructureServiceCollectionExtensions.ConnectionStringNames;

namespace Nexora.BuildingBlocks.Messaging;

/// <summary>Registration helpers for the service database and Wolverine messaging.</summary>
public static class MessagingServiceCollectionExtensions
{
    /// <summary>
    /// Registers the service DbContext with the NEXORA PostgreSQL conventions and Wolverine outbox integration,
    /// startup migrations and seeding, <see cref="IUnitOfWork"/>, <see cref="IIntegrationEventPublisher"/>
    /// and <see cref="IProcessedEventStore"/>.
    /// </summary>
    /// <remarks>Call before <c>AddNexoraMessaging</c> so migrations run before message processing starts.</remarks>
    public static IHostApplicationBuilder AddNexoraDbContext<TContext>(this IHostApplicationBuilder builder)
        where TContext : DbContext
    {
        var connectionString = builder.Configuration.GetRequiredConnectionString(ConnectionStringNames.Database);
        var migrationsAssembly = typeof(TContext).Assembly.GetName().Name!;
        var durabilitySchema = GetMessagingOptions(builder.Configuration).DurabilitySchema;

        builder.Services.AddDbContextWithWolverineIntegration<TContext>(
            (provider, options) => options
                .UseNexoraPostgres(connectionString, migrationsAssembly)
                .AddInterceptors(provider.GetRequiredService<AuditableEntityInterceptor>(), provider.GetRequiredService<DataScopeSaveChangesInterceptor>()),
            durabilitySchema);

        builder.AddNexoraDatabaseStartup<TContext>(connectionString);
        builder.Services.AddScoped<IUnitOfWork, EfOutboxUnitOfWork<TContext>>();
        builder.Services.AddScoped<IIntegrationEventPublisher, EfOutboxEventPublisher<TContext>>();
        builder.Services.AddScoped<IProcessedEventStore, EfProcessedEventStore<TContext>>();
        return builder;
    }

    /// <summary>
    /// Configures Wolverine for a service:
    /// <list type="bullet">
    /// <item>PostgreSQL message storage: durable outbox (sending) and inbox (receiving, de-duplicates by message id).</item>
    /// <item>RabbitMQ conventional routing for <see cref="IIntegrationEvent"/> types: one fan-out exchange per event type,
    /// one queue per consuming service (<c>{service}.{event}</c>).</item>
    /// <item>Retry with cooldown, then scheduled retries, then the dead-letter queue.</item>
    /// <item>FluentValidation middleware for commands and queries.</item>
    /// </list>
    /// </summary>
    /// <param name="builder">Host builder.</param>
    /// <param name="serviceName">Logical service name, used for queue names and telemetry.</param>
    /// <param name="handlerAssemblies">Assemblies that contain message handlers and validators (the Application layer).</param>
    public static IHostApplicationBuilder AddNexoraMessaging(
        this IHostApplicationBuilder builder,
        string serviceName,
        params Assembly[] handlerAssemblies) =>
        builder.AddNexoraMessaging(serviceName, new NexoraMessagingSetup(), handlerAssemblies);

    /// <summary>
    /// Same as <see cref="AddNexoraMessaging(IHostApplicationBuilder, string, Assembly[])"/>, with service-specific
    /// listener settings (for example sequential processing for a message type).
    /// </summary>
    public static IHostApplicationBuilder AddNexoraMessaging(
        this IHostApplicationBuilder builder,
        string serviceName,
        NexoraMessagingSetup setup,
        params Assembly[] handlerAssemblies)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);
        ArgumentNullException.ThrowIfNull(setup);

        var configuration = builder.Configuration;
        var databaseConnection = configuration.GetRequiredConnectionString(ConnectionStringNames.Database);
        var brokerUri = new Uri(configuration.GetRequiredConnectionString(ConnectionStringNames.RabbitMq));
        var settings = GetMessagingOptions(configuration);

        foreach (var assembly in handlerAssemblies)
        {
            builder.Services.AddValidatorsFromAssembly(assembly, ServiceLifetime.Singleton, includeInternalTypes: true);
        }

        builder.Services.AddWolverine(options =>
        {
            options.ServiceName = serviceName;

            // Wolverine would otherwise infer this building block as the application assembly (it calls AddWolverine),
            // but 'codegen write' compiles the pre-generated handlers into the service's own *.Api entry assembly.
            if (Assembly.GetEntryAssembly() is { } entryAssembly)
            {
                options.ApplicationAssembly = entryAssembly;
            }

            options.CodeGeneration.TypeLoadMode = settings.CodeGeneration == MessagingCodeGeneration.Dynamic
                ? TypeLoadMode.Dynamic
                : TypeLoadMode.Static;
            foreach (var assembly in handlerAssemblies)
            {
                options.Discovery.IncludeAssembly(assembly);
            }

            ConfigurePersistence(options, databaseConnection, settings);
            ConfigureRabbitMq(options, brokerUri, serviceName, setup);
            ConfigureErrorHandling(options, settings);
            options.UseFluentValidation(RegistrationBehavior.ExplicitRegistration);
        });

        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.TryAddSingleton(new DeadLetterStore(databaseConnection, settings.DurabilitySchema));

        // Audit records travel through the same outbox transaction as the change they describe (AuditTrail.md §1.1).
        builder.Services.AddHttpContextAccessor();
        builder.Services.TryAddSingleton(new AuditSource(serviceName));
        builder.Services.TryAddScoped<IAuditPublisher, OutboxAuditPublisher>();

        // Denied permission checks are audited through the same outbox (RolePermissionManagement.md §1.6).
        builder.Services.TryAddScoped<IPermissionDenialRecorder, OutboxPermissionDenialRecorder>();
        builder.Services.TryAddScoped<IDataScopeDenialRecorder, OutboxDataScopeDenialRecorder>();
        builder.Services.AddHealthChecks()
            .Add(new Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckRegistration(
                "rabbitmq",
                _ => new RabbitMqHealthCheck(brokerUri),
                failureStatus: null,
                tags: [InfrastructureServiceCollectionExtensions.ReadinessTag]));
        return builder;
    }

    private static MessagingOptions GetMessagingOptions(IConfiguration configuration) =>
        configuration.GetSection(MessagingOptions.SectionName).Get<MessagingOptions>() ?? new MessagingOptions();

    private static void ConfigurePersistence(WolverineOptions options, string connectionString, MessagingOptions settings)
    {
        options.PersistMessagesWithPostgresql(connectionString, settings.DurabilitySchema);
        options.UseEntityFrameworkCoreTransactions();
        options.AutoBuildMessageStorageOnStartup = AutoCreate.CreateOrUpdate;
        options.Policies.UseDurableLocalQueues();
        options.Policies.UseDurableInboxOnAllListeners();
        options.Policies.UseDurableOutboxOnAllSendingEndpoints();
    }

    private static void ConfigureRabbitMq(WolverineOptions options, Uri brokerUri, string serviceName, NexoraMessagingSetup setup)
    {
        // Without this, Wolverine routes a published message to an in-process local queue whenever the publishing
        // service also handles it, and the event never reaches RabbitMQ (other services would never see it).
        // Integration events must always travel outbox -> RabbitMQ -> inbox. Commands use InvokeAsync and are unaffected.
        options.Policies.DisableConventionalLocalRouting();

        // Dead letters go to Wolverine's database storage (wolverine_dead_letters), not RabbitMQ's native DLQ.
        // Native dead-lettering marks the inbox row 'Handled', so a replay with the original message id was
        // discarded as a duplicate (finding F7). Database storage removes the inbox row in the same batch and
        // supports replay with the original id (see DeadLetters/DeadLetterStore).
        options.UseRabbitMq(brokerUri)
            .AutoProvision()
            .DisableDeadLetterQueueing()
            .UseConventionalRouting(routing =>
            {
                routing.IncludeTypes(type => typeof(IIntegrationEvent).IsAssignableFrom(type));
                routing.ExchangeNameForSending(MessageTypeName);
                routing.QueueNameForListener(type => $"{serviceName}.{MessageTypeName(type)}");
                routing.ConfigureListeners((listener, context) =>
                {
                    if (setup.SequentialListeners.Contains(context.MessageType))
                    {
                        // One message at a time on this node (e.g. the audit hash chain); the handler still takes a
                        // database lock so several replicas stay correct.
                        listener.Sequential();
                    }
                });
            });
    }

    private static void ConfigureErrorHandling(WolverineOptions options, MessagingOptions settings)
    {
        // Business and validation failures will not succeed on retry: dead-letter them immediately.
        // (For inline InvokeAsync calls there is no error queue: the exception goes straight back to the caller.)
        options.OnException(BusinessFailures.IsBusinessFailure).MoveToErrorQueue();

        // Everything else is treated as potentially transient. The filter matters for inline InvokeAsync calls:
        // without it, a validation/not-found/conflict error would be retried (adding ~1.6 s) before the API answers.
        options.OnException(exception => !BusinessFailures.IsBusinessFailure(exception))
            .RetryWithCooldown(settings.CooldownDelays)
            .Then.ScheduleRetry(settings.ScheduledDelays)
            .Then.MoveToErrorQueue();
    }

    private static string MessageTypeName(Type type) => type.FullName ?? type.Name;
}
