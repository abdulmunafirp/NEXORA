using Microsoft.Extensions.Logging;
using Nexora.AccountingConfig.Application.Organizations;
using Nexora.AccountingConfig.Domain.Tax;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.Contracts.IntegrationEvents.Inventory;

namespace Nexora.AccountingConfig.Application.Tax;

/// <summary>
/// Keeps <c>tax_code_usages</c> current from Inventory's <c>ItemCategoryChangedV1</c> (InventoryMasters.md §1.6): idempotent
/// (processed events), and the last event per category wins by its time. A category of a company this service does not know
/// cannot use its tax codes: an event without tax references is skipped; one with references waits (retried) for the company.
/// </summary>
public sealed partial class ItemCategoryChangedHandler(
    ITaxRepository repository, IAccountingOrganizationRepository organizations, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork,
    ILogger<ItemCategoryChangedHandler> logger)
{
    public const string ConsumerName = "acctcfg.item-category-changed";

    public async Task Handle(ItemCategoryChangedV1 changed, CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(changed.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        if (changed.OrganizationId is not { } organizationId)
        {
            LogNoOrganization(logger, changed.EventId, changed.CategoryId);
            processedEvents.MarkProcessed(changed.EventId, ConsumerName);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return;
        }

        if (await repository.GetUsageAsync(changed.CategoryId, cancellationToken) is { } usage)
        {
            usage.Apply(changed.HsnCode, changed.TaxCodeId, changed.Active, changed.OccurredAt);
        }
        else if (await organizations.GetAsync(organizationId, cancellationToken) is not null)
        {
            repository.Add(TaxCodeUsage.From(changed.CategoryId, organizationId, changed.HsnCode, changed.TaxCodeId, changed.Active, changed.OccurredAt));
        }
        else if (changed.HsnCode is not null || changed.TaxCodeId is not null)
        {
            throw new InvalidOperationException($"Company {organizationId} of item category {changed.CategoryId} is not in the organisation projection yet.");
        }

        processedEvents.MarkProcessed(changed.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "ItemCategoryChangedV1 {EventId} of category {CategoryId} has no organisation; skipped.")]
    private static partial void LogNoOrganization(ILogger logger, Guid eventId, Guid categoryId);
}
