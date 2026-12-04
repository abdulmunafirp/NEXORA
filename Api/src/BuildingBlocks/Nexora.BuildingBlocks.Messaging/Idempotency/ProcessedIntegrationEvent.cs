using Microsoft.EntityFrameworkCore;
using Nexora.BuildingBlocks.Application.Abstractions;

namespace Nexora.BuildingBlocks.Messaging.Idempotency;

/// <summary>
/// Record of an integration event that a consumer has already handled.
/// The composite key (event, consumer) makes duplicate processing fail at the database level.
/// </summary>
public sealed class ProcessedIntegrationEvent
{
    public Guid EventId { get; set; }

    public string Consumer { get; set; } = string.Empty;

    public DateTimeOffset ProcessedAt { get; set; }
}

/// <summary>EF Core mapping for <see cref="ProcessedIntegrationEvent"/>.</summary>
public static class ProcessedIntegrationEventModel
{
    public const int ConsumerMaxLength = 200;

    /// <summary>Adds the processed-events table to a service DbContext. Call from <c>OnModelCreating</c>.</summary>
    public static ModelBuilder AddProcessedIntegrationEvents(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ProcessedIntegrationEvent>(entity =>
        {
            entity.ToTable("processed_integration_events");
            entity.HasKey(e => new { e.EventId, e.Consumer });
            entity.Property(e => e.Consumer).HasMaxLength(ConsumerMaxLength).IsRequired();
            entity.Property(e => e.ProcessedAt).IsRequired();
        });
        return modelBuilder;
    }
}

/// <summary>EF Core implementation of <see cref="IProcessedEventStore"/> on the service DbContext.</summary>
/// <typeparam name="TContext">Service DbContext that maps <see cref="ProcessedIntegrationEvent"/>.</typeparam>
public sealed class EfProcessedEventStore<TContext>(TContext context, TimeProvider timeProvider) : IProcessedEventStore
    where TContext : DbContext
{
    public Task<bool> HasBeenProcessedAsync(Guid eventId, string consumer, CancellationToken cancellationToken) =>
        context.Set<ProcessedIntegrationEvent>()
            .AsNoTracking()
            .AnyAsync(e => e.EventId == eventId && e.Consumer == consumer, cancellationToken);

    public void MarkProcessed(Guid eventId, string consumer)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(consumer);
        context.Set<ProcessedIntegrationEvent>().Add(new ProcessedIntegrationEvent
        {
            EventId = eventId,
            Consumer = consumer,
            ProcessedAt = timeProvider.GetUtcNow(),
        });
    }
}
