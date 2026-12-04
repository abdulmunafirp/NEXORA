using FluentValidation;
using FluentValidation.Results;
using Nexora.Workflow.Domain.Organizations;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;

namespace Nexora.Workflow.Application.Organizations;

/// <summary>
/// Finds an organisation in the projection; a unit the projection does not know yet (created before this service existed,
/// or its event still on the way) is read once from User Administration with the caller's token and stored
/// (Phase2A_Sprint6_Plan.md C1 deviation: no start-up back-fill, because NEXORA has no service-to-service identity).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class WorkflowOrganizationResolver(IWorkflowOrganizationRepository repository, IOrganizationDirectory directory, TimeProvider timeProvider)
{
    /// <returns>Null when User Administration does not know the unit either.</returns>
    public async Task<WorkflowOrganization?> FindAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        if (await repository.GetAsync(organizationId, cancellationToken) is { } known)
        {
            return known;
        }

        if (await directory.FindAsync(organizationId, cancellationToken) is not { } snapshot)
        {
            return null;
        }

        await repository.InsertIfMissingAsync(WorkflowOrganization.From(snapshot, timeProvider.GetUtcNow()), cancellationToken);
        return await repository.GetAsync(organizationId, cancellationToken);
    }

    /// <summary>
    /// Like <see cref="FindAsync"/>, but a projection row without a path (created by an event before its parent was known)
    /// is refreshed once from User Administration; the change is saved with the caller's unit of work.
    /// </summary>
    public async Task<WorkflowOrganization?> FindWithPathAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var unit = await FindAsync(organizationId, cancellationToken);
        if (unit is { Path: null } && await directory.FindAsync(organizationId, cancellationToken) is { } snapshot)
        {
            unit.Apply(snapshot, timeProvider.GetUtcNow());
        }

        return unit;
    }
}

/// <summary>
/// The company of the request (Phase2A_Overview.md §4.3): the session's active organisation, which must be an
/// active financial entity for every approval change.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class FinancialEntityGuard(WorkflowOrganizationResolver resolver, ICurrentUser currentUser)
{
    public const string NotFinancialEntity = "organization_not_financial_entity";
    public const string Inactive = "organization_inactive";
    public const string NoActiveOrganization = "organization_required";

    /// <summary>The active organisation (any type); 400 when the session has none, 404 when it does not exist.</summary>
    public async Task<WorkflowOrganization> ActiveOrganizationAsync(CancellationToken cancellationToken)
    {
        if (currentUser.OrganizationId is not { } organizationId)
        {
            throw Invalid(NoActiveOrganization, "The session has no active organisation.");
        }

        return await resolver.FindAsync(organizationId, cancellationToken)
            ?? throw new NotFoundException("Organisation", organizationId);
    }

    /// <summary>The active organisation when it is a financial entity (company), active or not: for reads; otherwise 400.</summary>
    public async Task<WorkflowOrganization> RequireCompanyAsync(CancellationToken cancellationToken)
    {
        var organization = await ActiveOrganizationAsync(cancellationToken);
        return organization.IsFinancialEntity
            ? organization
            : throw Invalid(NotFinancialEntity, "Approval rules and approvals belong to a company (financial entity). Switch to a company to continue.");
    }

    /// <summary>The active organisation when it is an active financial entity (company): for changes; otherwise 400.</summary>
    public async Task<WorkflowOrganization> RequireActiveCompanyAsync(CancellationToken cancellationToken)
    {
        var organization = await RequireCompanyAsync(cancellationToken);
        return organization.Active ? organization : throw Invalid(Inactive, "The company is inactive; its approval data can be viewed but not changed.");
    }

    private static ValidationException Invalid(string code, string message) =>
        new([new ValidationFailure("organizationId", message) { ErrorCode = code }]);
}
