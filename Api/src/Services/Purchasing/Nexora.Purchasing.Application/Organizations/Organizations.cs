using FluentValidation;
using FluentValidation.Results;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.IntegrationEvents.Organizations;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.Organizations;

namespace Nexora.Purchasing.Application.Organizations;

/// <summary>
/// Finds an organisation in the projection; a unit the projection does not know yet is read once from User Administration
/// (service token) and stored (back-fill on first use, Phase4_Database_Design.md §12.2).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class PurchasingOrganizationResolver(IPurchasingOrganizationRepository repository, IOrganizationDirectory directory, IUnitOfWork unitOfWork, TimeProvider timeProvider)
{
    public async Task<PurchasingOrganization?> FindAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        if (await repository.GetAsync(organizationId, cancellationToken) is { } known)
        {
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

        await repository.InsertIfMissingAsync(PurchasingOrganization.From(snapshot, timeProvider.GetUtcNow()), cancellationToken);
        return await repository.GetAsync(organizationId, cancellationToken);
    }

    /// <summary>A unit of the company (the company itself or a unit below it) → 400 <c>purchasing.unit_invalid</c> otherwise.</summary>
    public async Task<PurchasingOrganization> RequireUnitAsync(PurchasingOrganization company, Guid unitId, string property, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        var unit = unitId == company.Id ? company : await FindAsync(unitId, cancellationToken);
        if (unit is null || !(unit.Id == company.Id || company.Contains(unit.Path)))
        {
            throw PurchasingValidation.Invalid(BillErrors.UnitInvalid, property, "The unit must be the company or a unit below it.");
        }

        return unit.Active ? unit : throw PurchasingValidation.Invalid(BillErrors.UnitInvalid, property, "The unit is inactive.");
    }

    /// <summary>The ids from the company down to the unit (Workflow rule selection).</summary>
    public static IReadOnlyList<Guid> PathIds(PurchasingOrganization unit)
    {
        ArgumentNullException.ThrowIfNull(unit);
        return unit.Path is null
            ? [unit.Id]
            : unit.Path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Guid.Parse).ToList();
    }

}

/// <summary>
/// The company of the request (Phase4_Overview.md §4): the session's active organisation, which must be an active financial
/// entity for changes. Supplier bills belong to a branch of the company.
/// </summary>
public sealed class CompanyGuard(PurchasingOrganizationResolver resolver, ICurrentUser currentUser)
{
    public const string NotFinancialEntity = "organization_not_financial_entity";
    public const string Inactive = "organization_inactive";
    public const string NoActiveOrganization = "organization_required";

    public async Task<PurchasingOrganization> RequireCompanyAsync(CancellationToken cancellationToken)
    {
        if (currentUser.OrganizationId is not { } organizationId)
        {
            throw Invalid(NoActiveOrganization, "The session has no active organisation.");
        }

        return await CompanyAsync(organizationId, cancellationToken);
    }

    /// <summary>A company named by a service call (the caller's organisation for user tokens is checked by the gRPC frame).</summary>
    public async Task<PurchasingOrganization> CompanyAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var organization = await resolver.FindAsync(organizationId, cancellationToken) ?? throw new NotFoundException("Organisation", organizationId);
        return organization.IsFinancialEntity
            ? organization
            : throw Invalid(NotFinancialEntity, "Supplier bills belong to a company (financial entity). Switch to a company to continue.");
    }

    public async Task<PurchasingOrganization> RequireActiveCompanyAsync(CancellationToken cancellationToken)
    {
        var organization = await RequireCompanyAsync(cancellationToken);
        return organization.Active ? organization : throw Invalid(Inactive, "The company is inactive; its supplier bills can be viewed but not changed.");
    }

    private static ValidationException Invalid(string code, string message) =>
        new([new ValidationFailure("organizationId", message) { ErrorCode = code }]);
}

/// <summary>Keeps the organisation projection current (idempotent; an older event is ignored).</summary>
public sealed class OrganizationCreatedHandler(IPurchasingOrganizationRepository repository, IOrganizationDirectory directory, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork)
{
    public const string ConsumerName = "purchasing.organization-created";

    public async Task Handle(OrganizationCreatedV1 created, CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(created.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        var path = created.ParentId is { } parentId ? (await repository.GetAsync(parentId, cancellationToken))?.ChildPath(created.UnitId) : $"/{created.UnitId}/";
        if (path is null)
        {
            try
            {
                path = (await directory.FindAsync(created.UnitId, cancellationToken))?.Path;
            }
            catch (DependencyUnavailableException)
            {
                // The resolver fills the path on first use.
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
            repository.Add(PurchasingOrganization.From(snapshot, created.OccurredAt));
        }

        processedEvents.MarkProcessed(created.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

public sealed class OrganizationUpdatedHandler(IPurchasingOrganizationRepository repository, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork)
{
    public const string ConsumerName = "purchasing.organization-updated";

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

public sealed class OrganizationStatusChangedHandler(IPurchasingOrganizationRepository repository, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork)
{
    public const string ConsumerName = "purchasing.organization-status";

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
