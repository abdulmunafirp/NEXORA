using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.Contracts.IntegrationEvents.Accounting;
using Nexora.Contracts.IntegrationEvents.Organizations;

namespace Nexora.UserAdmin.Application.Organizations;

/// <summary>
/// Locks a company's base currency at its first posting (PostingEngine.md §1.2, P2A-Q12): <c>currency_locked</c> becomes
/// true, audited as <c>admin.organization.currency-locked</c>, and <c>OrganizationUpdatedV1</c> (<c>currencyLocked</c>) is
/// published. Idempotent: later postings and redelivered events change nothing.
/// </summary>
public sealed class JournalPostedCurrencyLockHandler(
    IOrganizationRepository repository,
    IProcessedEventStore processedEvents,
    IIntegrationEventPublisher publisher,
    IAuditPublisher audit,
    IUnitOfWork unitOfWork)
{
    public const string ConsumerName = "useradmin.currency-lock";

    public async Task Handle(JournalPostedV1 posted, CancellationToken cancellationToken)
    {
        if (posted.OrganizationId is not { } companyId || await processedEvents.HasBeenProcessedAsync(posted.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        var unit = await repository.GetUnitAsync(companyId, cancellationToken);
        if (unit is not null && unit.LockCurrency())
        {
            repository.MarkChanged(unit);
            await publisher.PublishAsync(new OrganizationUpdatedV1(unit.Id, unit.Code, unit.Name, unit.BaseCurrencyCode, ["currencyLocked"]) { OrganizationId = unit.Id, UserId = posted.UserId });
            await audit.RecordAsync(new AuditEntry
            {
                Category = AuditCategories.Organization,
                Action = "admin.organization.currency-locked",
                Summary = $"Base currency {unit.BaseCurrencyCode} of {unit.Code} locked by the first posting ({posted.Number}).",
                EntityType = "OrganizationUnit",
                EntityId = unit.Id.ToString(),
                PreviousValues = new Dictionary<string, object?> { ["currencyLocked"] = false },
                NewValues = new Dictionary<string, object?> { ["currencyLocked"] = true, ["journalId"] = posted.JournalId, ["number"] = posted.Number },
                UserId = posted.UserId,
                OrganizationId = unit.Id,
            }, cancellationToken);
        }

        processedEvents.MarkProcessed(posted.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}
