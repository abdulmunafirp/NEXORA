using FluentValidation;
using FluentValidation.Results;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.IntegrationEvents.Organizations;
using Nexora.Party.Domain.Migration;
using Nexora.Party.Domain.Organizations;

namespace Nexora.Party.Application.Organizations;

/// <summary>
/// Finds an organisation in the projection; a unit the projection does not know yet is read once from User Administration
/// (service token) and stored (the back-fill on first use, Phase4_Database_Design.md §3.2).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class PartyOrganizationResolver(IPartyOrganizationRepository repository, IOrganizationDirectory directory, IUnitOfWork unitOfWork, TimeProvider timeProvider)
{
    public async Task<PartyOrganization?> FindAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        if (await repository.GetAsync(organizationId, cancellationToken) is { } known)
        {
            // A unit created while its parent was not yet known here has no path: read it once from User Administration.
            if (known.Path is null && await directory.FindAsync(organizationId, cancellationToken) is { } current && known.RepairPath(current.Path))
            {
                await unitOfWork.SaveChangesAsync(cancellationToken);
            }

            return known;
        }

        if (await directory.FindAsync(organizationId, cancellationToken) is not { } snapshot)
        {
            return null;
        }

        await repository.InsertIfMissingAsync(PartyOrganization.From(snapshot, timeProvider.GetUtcNow()), cancellationToken);
        return await repository.GetAsync(organizationId, cancellationToken);
    }
}

/// <summary>
/// The company of the request (Phase4_Overview.md §4): the session's active organisation, which must be an active financial
/// entity for changes. Parties are company-level.
/// </summary>
public sealed class CompanyGuard(PartyOrganizationResolver resolver, ICurrentUser currentUser)
{
    public const string NotFinancialEntity = "organization_not_financial_entity";
    public const string Inactive = "organization_inactive";
    public const string NoActiveOrganization = "organization_required";

    public async Task<PartyOrganization> RequireCompanyAsync(CancellationToken cancellationToken)
    {
        if (currentUser.OrganizationId is not { } organizationId)
        {
            throw Invalid(NoActiveOrganization, "The session has no active organisation.");
        }

        var organization = await resolver.FindAsync(organizationId, cancellationToken) ?? throw new NotFoundException("Organisation", organizationId);
        return organization.IsFinancialEntity
            ? organization
            : throw Invalid(NotFinancialEntity, "Customers and suppliers belong to a company (financial entity). Switch to a company to continue.");
    }

    public async Task<PartyOrganization> RequireActiveCompanyAsync(CancellationToken cancellationToken)
    {
        var organization = await RequireCompanyAsync(cancellationToken);
        return organization.Active ? organization : throw Invalid(Inactive, "The company is inactive; its parties can be viewed but not changed.");
    }

    private static ValidationException Invalid(string code, string message) =>
        new([new ValidationFailure("organizationId", message) { ErrorCode = code }]);
}

/// <summary>
/// Keeps the organisation projection current (idempotent; an older event is ignored). A new financial entity gets a
/// <c>Migrated</c> migration row: nothing to import, the Party service owns its parties from the start (§2.3).
/// </summary>
public sealed class OrganizationCreatedHandler(
    IPartyOrganizationRepository repository, IOrganizationDirectory directory, IPartyMigrationRepository migrations, IProcessedEventStore processedEvents,
    IUnitOfWork unitOfWork)
{
    public const string ConsumerName = "party.organization-created";

    public async Task Handle(OrganizationCreatedV1 created, CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(created.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        var path = created.ParentId is { } parentId ? (await repository.GetAsync(parentId, cancellationToken))?.ChildPath(created.UnitId) : $"/{created.UnitId}/";
        if (path is null)
        {
            // The parent is not known here (for example the enterprise root of an existing installation): the path comes
            // from User Administration. When it cannot answer now, the path stays empty and the resolver fills it on first use.
            try
            {
                path = (await directory.FindAsync(created.UnitId, cancellationToken))?.Path;
            }
            catch (DependencyUnavailableException)
            {
                path = null;
            }
        }

        var snapshot = new OrganizationSnapshot(created.UnitId, created.ParentId, created.Code, created.Name, created.IsFinancialEntity, created.BaseCurrencyCode, path, Active: true);
        if (await repository.GetAsync(created.UnitId, cancellationToken) is { } existing)
        {
            existing.Apply(snapshot, created.OccurredAt);
        }
        else
        {
            repository.Add(PartyOrganization.From(snapshot, created.OccurredAt));
        }

        if (created.IsFinancialEntity && await migrations.GetAsync(created.UnitId, cancellationToken) is null)
        {
            migrations.Add(PartyMigrationRun.Born(created.UnitId, created.OccurredAt));
        }

        processedEvents.MarkProcessed(created.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

public sealed class OrganizationUpdatedHandler(IPartyOrganizationRepository repository, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork)
{
    public const string ConsumerName = "party.organization-updated";

    public async Task Handle(OrganizationUpdatedV1 updated, CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(updated.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        (await repository.GetAsync(updated.UnitId, cancellationToken))?.ApplyDetails(updated.Code, updated.Name, updated.BaseCurrencyCode, updated.OccurredAt);
        processedEvents.MarkProcessed(updated.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

public sealed class OrganizationStatusChangedHandler(IPartyOrganizationRepository repository, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork)
{
    public const string ConsumerName = "party.organization-status";

    public async Task Handle(OrganizationStatusChangedV1 changed, CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(changed.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        (await repository.GetAsync(changed.UnitId, cancellationToken))?.ApplyStatus(changed.Status == OrganizationStatusValues.Active, changed.OccurredAt);
        processedEvents.MarkProcessed(changed.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}
