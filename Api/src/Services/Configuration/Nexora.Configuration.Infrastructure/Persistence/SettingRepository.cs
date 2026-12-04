using Microsoft.EntityFrameworkCore;
using Nexora.Configuration.Application.Settings;
using Nexora.Configuration.Domain.Settings;

namespace Nexora.Configuration.Infrastructure.Persistence;

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class SettingRepository(ConfigurationDbContext context) : ISettingRepository
{
    public async Task<IReadOnlyList<SettingDefinition>> ListDefinitionsAsync(CancellationToken cancellationToken) =>
        await context.SettingDefinitions.ToListAsync(cancellationToken);

    public Task<SettingDefinition?> GetDefinitionAsync(string key, CancellationToken cancellationToken) =>
        context.SettingDefinitions.FirstOrDefaultAsync(d => d.Key == key, cancellationToken);

    public void Add(SettingDefinition definition) => context.SettingDefinitions.Add(definition);

    public Task<SettingCatalogRegistration?> GetRegistrationAsync(string serviceName, CancellationToken cancellationToken) =>
        context.SettingCatalogRegistrations.FirstOrDefaultAsync(r => r.ServiceName == serviceName, cancellationToken);

    public void Add(SettingCatalogRegistration registration) => context.SettingCatalogRegistrations.Add(registration);

    public async Task<IReadOnlyList<SettingValue>> ListValuesAsync(Guid? organizationId, CancellationToken cancellationToken) =>
        organizationId is null
            ? await context.SettingValues.Where(v => v.Scope == SettingScopes.Global).ToListAsync(cancellationToken)
            : await context.SettingValues.Where(v => v.Scope == SettingScopes.Organization && v.OrganizationId == organizationId).ToListAsync(cancellationToken);

    public Task<SettingValue?> GetValueAsync(Guid definitionId, string scope, Guid? organizationId, CancellationToken cancellationToken) =>
        context.SettingValues.FirstOrDefaultAsync(v => v.DefinitionId == definitionId && v.Scope == scope && v.OrganizationId == organizationId, cancellationToken);

    public void Add(SettingValue value) => context.SettingValues.Add(value);

    public void Remove(SettingValue value) => context.SettingValues.Remove(value);

    public Task<KnownOrganization?> GetOrganizationAsync(Guid organizationId, CancellationToken cancellationToken) =>
        context.KnownOrganizations.FirstOrDefaultAsync(o => o.OrganizationId == organizationId, cancellationToken);

    public void Add(KnownOrganization organization) => context.KnownOrganizations.Add(organization);

    public void ExpectVersion(SettingValue value, uint rowVersion) =>
        context.Entry(value).Property(nameof(SettingValue.RowVersion)).OriginalValue = rowVersion;
}
