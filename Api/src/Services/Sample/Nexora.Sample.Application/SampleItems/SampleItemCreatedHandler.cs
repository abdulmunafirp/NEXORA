using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.Contracts.IntegrationEvents.Sample;

namespace Nexora.Sample.Application.SampleItems;

/// <summary>
/// Idempotent consumer of <see cref="SampleItemCreatedV1"/>. Proves the outbox → RabbitMQ → inbox round trip
/// by acknowledging the item. A redelivered event is detected and skipped.
/// </summary>
public sealed partial class SampleItemCreatedHandler(
    ISampleItemRepository repository,
    IProcessedEventStore processedEvents,
    IUnitOfWork unitOfWork,
    IDataScope dataScope,
    TimeProvider timeProvider,
    ILogger<SampleItemCreatedHandler> logger)
{
    public const string ConsumerName = "sample.item-created.acknowledge";

    public async Task Handle(SampleItemCreatedV1 integrationEvent, CancellationToken cancellationToken)
    {
        // System operation (DataAccessScopes.md §1.2): a consumer runs without a user, so no user scope exists. It only
        // acknowledges the item named by its own service's event, which was scope-checked when it was created.
        using var system = dataScope.IgnoreDataScope("consumer acknowledges the item of its own SampleItemCreatedV1");
        if (await processedEvents.HasBeenProcessedAsync(integrationEvent.EventId, ConsumerName, cancellationToken))
        {
            LogDuplicate(logger, integrationEvent.EventId);
            return;
        }

        var item = await repository.GetByIdAsync(integrationEvent.ItemId, cancellationToken);
        if (item is null)
        {
            LogItemMissing(logger, integrationEvent.ItemId, integrationEvent.EventId);
        }
        else
        {
            item.Acknowledge(timeProvider.GetUtcNow());
        }

        processedEvents.MarkProcessed(integrationEvent.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Integration event {IntegrationEventId} was already processed; skipping duplicate.")]
    private static partial void LogDuplicate(ILogger logger, Guid integrationEventId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sample item {ItemId} from event {IntegrationEventId} was not found.")]
    private static partial void LogItemMissing(ILogger logger, Guid itemId, Guid integrationEventId);
}
