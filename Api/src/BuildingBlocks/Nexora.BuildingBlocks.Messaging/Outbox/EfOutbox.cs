using Microsoft.EntityFrameworkCore;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.Contracts.IntegrationEvents;
using Wolverine.EntityFrameworkCore;

namespace Nexora.BuildingBlocks.Messaging.Outbox;

/// <summary>
/// Unit of work over the service DbContext that commits business changes and outgoing integration events
/// in the same database transaction (Wolverine transactional outbox), then releases the events to RabbitMQ.
/// </summary>
/// <typeparam name="TContext">Service DbContext.</typeparam>
/// <remarks>
/// A stale optimistic-concurrency check (PostgreSQL <c>xmin</c> row version) becomes
/// <see cref="ConflictException"/> <c>concurrency_conflict</c> (HTTP 409, Phase1_Overview §4.1); nothing is committed.
/// </remarks>
public sealed class EfOutboxUnitOfWork<TContext>(IDbContextOutbox<TContext> outbox) : IUnitOfWork
    where TContext : DbContext
{
    public const string ConcurrencyConflictCode = "concurrency_conflict";

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConflictException(
                ConcurrencyConflictCode,
                "The record was changed by someone else. Reload it and try again.",
                ex);
        }
        catch (DbUpdateException ex) when (UniqueViolations.Translate(ex) is { } duplicate)
        {
            // A concurrent request created the same unique value after this request's own duplicate check.
            throw duplicate;
        }
    }
}

/// <summary>
/// Queues integration events in the transactional outbox. Nothing is sent until
/// <see cref="IUnitOfWork.SaveChangesAsync"/> commits. Events that do not carry a correlation id get the
/// current request's correlation id, so every published event can be traced back to its originating request.
/// </summary>
/// <typeparam name="TContext">Service DbContext.</typeparam>
public sealed class EfOutboxEventPublisher<TContext>(IDbContextOutbox<TContext> outbox, ICorrelationContext correlation)
    : IIntegrationEventPublisher
    where TContext : DbContext
{
    public ValueTask PublishAsync<TEvent>(TEvent integrationEvent)
        where TEvent : class
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        if (integrationEvent is IntegrationEvent { CorrelationId: null } metadata
            && correlation.CorrelationId is { Length: > 0 } correlationId)
        {
            // 'with' on the base record clones the concrete event type, so routing is unchanged.
            return outbox.PublishAsync<object>(metadata with { CorrelationId = correlationId });
        }

        return outbox.PublishAsync(integrationEvent);
    }
}
