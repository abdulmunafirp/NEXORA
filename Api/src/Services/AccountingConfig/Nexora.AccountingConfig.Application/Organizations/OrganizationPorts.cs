using Nexora.AccountingConfig.Domain.Organizations;

namespace Nexora.AccountingConfig.Application.Organizations;

/// <summary>Persistence of the organisation projection.</summary>
public interface IAccountingOrganizationRepository
{
    Task<AccountingOrganization?> GetAsync(Guid id, CancellationToken cancellationToken);

    void Add(AccountingOrganization organization);

    /// <summary>
    /// Inserts the row unless another request or event inserted it first (no unique violation; the existing row wins).
    /// Committed immediately, outside the unit of work.
    /// </summary>
    Task InsertIfMissingAsync(AccountingOrganization organization, CancellationToken cancellationToken);
}

/// <summary>Reads an organisation unit from User Administration (gRPC <c>OrganizationService</c>, caller's token).</summary>
public interface IOrganizationDirectory
{
    /// <returns>Null when the unit does not exist.</returns>
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">User Administration could not answer.</exception>
    Task<OrganizationSnapshot?> FindAsync(Guid organizationId, CancellationToken cancellationToken);
}
