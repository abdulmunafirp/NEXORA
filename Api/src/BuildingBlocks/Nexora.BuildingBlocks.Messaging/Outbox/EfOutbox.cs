using Microsoft.EntityFrameworkCore;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.Contracts.IntegrationEvents;
using Wolverine.EntityFrameworkCore;
using Wolverine.Runtime;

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
            // AllowMultiples: every commit releases its own events. Wolverine's default (OnlyOnce) ignores the flush of a second
            // SaveChangesAsync in the same scope, so those events stayed in the outbox until the node was recovered.
            await outbox.SaveChangesAndFlushMessagesAsync(MultiFlushMode.AllowMultiples, cancellationToken);
        }
        catch (Exception ex)
        {
            await DiscardUncommittedEventsAsync();
            if (ex is DbUpdateConcurrencyException)
            {
                throw new ConflictException(
                    ConcurrencyConflictCode,
                    "The record was changed by someone else. Reload it and try again.",
                    ex);
            }

            if (ex is DbUpdateException update && UniqueViolations.Translate(update) is { } duplicate)
            {
                // A concurrent request created the same unique value after this request's own duplicate check.
                throw duplicate;
            }

            throw;
        }
    }

    /// <summary>
    /// The commit failed, so the events queued for it must never be sent. Wolverine keeps them as outstanding envelopes of the
    /// scope; without this a later commit in the same scope (e.g. a run recorded as Failed after its result could not be saved)
    /// would release them as if the failed change had happened. The scope stays enlisted in the outbox for that later commit.
    /// </summary>
    private async Task DiscardUncommittedEventsAsync()
    {
        if (outbox is not MessageContext context)
        {
            return;
        }

        var transaction = context.Transaction;
        await context.ClearAllAsync();
        if (transaction is not null)
        {
            context.EnlistInOutbox(transaction);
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
