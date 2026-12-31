using Nexora.AccountingEngine.Application.Parties;
using Nexora.AccountingEngine.Domain.Organizations;
using Nexora.AccountingEngine.Domain.Parties;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.Contracts.IntegrationEvents.Organizations;

namespace Nexora.AccountingEngine.Application.Organizations;

/// <summary>
/// Keeps the organisation projection current from User Administration's events (ChartOfAccounts.md §1.1 step 3).
/// Idempotent (processed events); an event older than the row's last change is ignored. Updates and status changes of a
/// unit the projection does not know are skipped: the unit is read on demand at its first request.
/// </summary>
public sealed class OrganizationCreatedHandler(
    IAccountingOrganizationRepository repository, IPartyMasterStore partyMaster, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork, TimeProvider time)
{
    public const string ConsumerName = "engine.organization-created";

    public async Task Handle(OrganizationCreatedV1 created, CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(created.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        var snapshot = new OrganizationSnapshot(created.UnitId, created.ParentId, created.Code, created.Name, created.IsFinancialEntity,
            created.BaseCurrencyCode, await PathOfAsync(created, cancellationToken), Active: true);
        if (await repository.GetAsync(created.UnitId, cancellationToken) is { } existing)
        {
            existing.Apply(snapshot, created.OccurredAt);
        }
        else
        {
            repository.Add(AccountingOrganization.From(snapshot, created.OccurredAt));

            // Phase 4 C1 (E-C1-1): a company created after the Party service went live never had Phase 2B parties, so the
            // Party service owns its party master from the start.
            if (created.IsFinancialEntity && await partyMaster.GetAsync(created.UnitId, cancellationToken) is null)
            {
                partyMaster.Add(PartyMasterMode.Switched(created.UnitId, time.GetUtcNow()));
            }
        }

        processedEvents.MarkProcessed(created.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private async Task<string?> PathOfAsync(OrganizationCreatedV1 created, CancellationToken cancellationToken)
    {
        if (created.ParentId is not { } parentId)
        {
            return $"/{created.UnitId}/";
        }

        return (await repository.GetAsync(parentId, cancellationToken))?.ChildPath(created.UnitId);
    }
}

public sealed class OrganizationUpdatedHandler(IAccountingOrganizationRepository repository, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork)
{
    public const string ConsumerName = "engine.organization-updated";

    public async Task Handle(OrganizationUpdatedV1 updated, CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(updated.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        var existing = await repository.GetAsync(updated.UnitId, cancellationToken);
        existing?.ApplyDetails(updated.Code, updated.Name, updated.BaseCurrencyCode, updated.OccurredAt);
        processedEvents.MarkProcessed(updated.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

public sealed class OrganizationStatusChangedHandler(IAccountingOrganizationRepository repository, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork)
{
    public const string ConsumerName = "engine.organization-status";

    public async Task Handle(OrganizationStatusChangedV1 changed, CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(changed.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        var existing = await repository.GetAsync(changed.UnitId, cancellationToken);
        existing?.ApplyStatus(changed.Status == OrganizationStatusValues.Active, changed.OccurredAt);
        processedEvents.MarkProcessed(changed.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}
