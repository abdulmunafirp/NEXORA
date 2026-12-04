using FluentValidation;
using FluentValidation.Results;
using Nexora.AccountingEngine.Domain.Organizations;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;

namespace Nexora.AccountingEngine.Application.Organizations;

/// <summary>
/// Finds an organisation in the projection; a unit the projection does not know yet (created before this service existed,
/// or its event still on the way) is read once from User Administration with the caller's token and stored
/// (Phase2A_Sprint6_Plan.md C1 deviation: no start-up back-fill, because NEXORA has no service-to-service identity).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class AccountingOrganizationResolver(IAccountingOrganizationRepository repository, IOrganizationDirectory directory, TimeProvider timeProvider)
{
    /// <returns>Null when User Administration does not know the unit either.</returns>
    public async Task<AccountingOrganization?> FindAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        if (await repository.GetAsync(organizationId, cancellationToken) is { } known)
        {
            return known;
        }

        if (await directory.FindAsync(organizationId, cancellationToken) is not { } snapshot)
        {
            return null;
        }

        await repository.InsertIfMissingAsync(AccountingOrganization.From(snapshot, timeProvider.GetUtcNow()), cancellationToken);
        return await repository.GetAsync(organizationId, cancellationToken);
    }

    /// <summary>
    /// Unit ids from the root down to the unit (approval rules match branches on it, Phase2A_Sprint8_Plan.md D-C7-2). A
    /// projection row without a path (created by an event before its parent was known) is refreshed once from User
    /// Administration; the change is saved with the caller's unit of work.
    /// </summary>
    public async Task<IReadOnlyList<Guid>> PathAsync(Guid unitId, CancellationToken cancellationToken)
    {
        var unit = await FindAsync(unitId, cancellationToken) ?? throw new NotFoundException("Organisation", unitId);
        if (unit.Path is null && await directory.FindAsync(unitId, cancellationToken) is { } snapshot)
        {
            unit.Apply(snapshot, timeProvider.GetUtcNow());
        }

        return ParsePath(unit.Path) is { Count: > 0 } path ? path : [unitId];
    }

    private static List<Guid> ParsePath(string? path) =>
        (path ?? string.Empty).Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => Guid.TryParse(part, out var id) ? id : Guid.Empty)
            .Where(id => id != Guid.Empty)
            .ToList();
}

/// <summary>
/// The accounting company of the request (Phase2A_Overview.md §4.3): the session's active organisation, which must be an
/// active financial entity for every journal change.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class FinancialEntityGuard(AccountingOrganizationResolver resolver, ICurrentUser currentUser)
{
    public const string NotFinancialEntity = "organization_not_financial_entity";
    public const string Inactive = "organization_inactive";
    public const string NoActiveOrganization = "organization_required";

    /// <summary>The active organisation (any type); 400 when the session has none, 404 when it does not exist.</summary>
    public async Task<AccountingOrganization> ActiveOrganizationAsync(CancellationToken cancellationToken)
    {
        if (currentUser.OrganizationId is not { } organizationId)
        {
            throw Invalid(NoActiveOrganization, "The session has no active organisation.");
        }

        return await resolver.FindAsync(organizationId, cancellationToken)
            ?? throw new NotFoundException("Organisation", organizationId);
    }

    /// <summary>The active organisation when it is a financial entity (company), active or not: for reads; otherwise 400.</summary>
    public async Task<AccountingOrganization> RequireCompanyAsync(CancellationToken cancellationToken)
    {
        var organization = await ActiveOrganizationAsync(cancellationToken);
        return organization.IsFinancialEntity
            ? organization
            : throw Invalid(NotFinancialEntity, "Accounting data belongs to a company (financial entity). Switch to a company to continue.");
    }

    /// <summary>The active organisation when it is an active financial entity (company): for changes; otherwise 400.</summary>
    public async Task<AccountingOrganization> RequireActiveCompanyAsync(CancellationToken cancellationToken)
    {
        var organization = await RequireCompanyAsync(cancellationToken);
        return organization.Active ? organization : throw Invalid(Inactive, "The company is inactive; its journals can be viewed but not changed.");
    }

    private static ValidationException Invalid(string code, string message) =>
        new([new ValidationFailure("organizationId", message) { ErrorCode = code }]);
}
