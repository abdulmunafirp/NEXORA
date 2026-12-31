using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Reporting.Application;
using Nexora.Reporting.Application.Runs;
using Nexora.Reporting.Domain.Runs;

namespace Nexora.Reporting.Infrastructure.Persistence;

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class ProjectionRunStore(ReportingDbContext context) : IProjectionRunStore
{
    public void Add(RebuildRun run) => context.RebuildRuns.Add(run);

    public void Add(ReconciliationRun run) => context.ReconciliationRuns.Add(run);

    // C12a: the ledger status shows ledger runs only; the operational card its own latest run.
    public Task<RebuildRun?> LatestRebuildAsync(Guid organizationId, CancellationToken cancellationToken) =>
        context.RebuildRuns.AsNoTracking().Where(r => r.OrganizationId == organizationId && RebuildKinds.Ledger.Contains(r.Kind))
            .OrderByDescending(r => r.RequestedAt).FirstOrDefaultAsync(cancellationToken);

    public Task<RebuildRun?> LatestOperationalRunAsync(Guid organizationId, CancellationToken cancellationToken) =>
        context.RebuildRuns.AsNoTracking().Where(r => r.OrganizationId == organizationId && RebuildKinds.Operational.Contains(r.Kind))
            .OrderByDescending(r => r.RequestedAt).FirstOrDefaultAsync(cancellationToken);

    public Task<ReconciliationRun?> LatestReconciliationAsync(Guid organizationId, CancellationToken cancellationToken) =>
        context.ReconciliationRuns.AsNoTracking().Where(r => r.OrganizationId == organizationId).OrderByDescending(r => r.StartedAt).FirstOrDefaultAsync(cancellationToken);

    public async Task<PagedResult<RebuildRun>> RebuildsAsync(Guid organizationId, int pageNumber, int pageSize, CancellationToken cancellationToken)
    {
        var query = context.RebuildRuns.AsNoTracking().Where(r => r.OrganizationId == organizationId);
        var items = await query.OrderByDescending(r => r.RequestedAt).Skip(PagingLimits.Skip(pageNumber, pageSize)).Take(pageSize).ToListAsync(cancellationToken);
        return new PagedResult<RebuildRun>(items, pageNumber, pageSize, await query.CountAsync(cancellationToken));
    }

    public async Task<PagedResult<ReconciliationRun>> ReconciliationsAsync(Guid organizationId, int pageNumber, int pageSize, CancellationToken cancellationToken)
    {
        var query = context.ReconciliationRuns.AsNoTracking().Where(r => r.OrganizationId == organizationId);
        var items = await query.OrderByDescending(r => r.StartedAt).Skip(PagingLimits.Skip(pageNumber, pageSize)).Take(pageSize).ToListAsync(cancellationToken);
        return new PagedResult<ReconciliationRun>(items, pageNumber, pageSize, await query.CountAsync(cancellationToken));
    }

    public Task<ReconciliationRun?> GetReconciliationAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.ReconciliationRuns.AsNoTracking().FirstOrDefaultAsync(r => r.OrganizationId == organizationId && r.Id == id, cancellationToken);

    public async Task<PagedResult<ReconciliationDifference>> DifferencesAsync(Guid runId, int pageNumber, int pageSize, CancellationToken cancellationToken)
    {
        var query = context.ReconciliationDifferences.AsNoTracking().Where(d => d.RunId == runId);
        var items = await query.OrderBy(d => d.Seq).Skip(PagingLimits.Skip(pageNumber, pageSize)).Take(pageSize).ToListAsync(cancellationToken);
        return new PagedResult<ReconciliationDifference>(items, pageNumber, pageSize, await query.CountAsync(cancellationToken));
    }

    public async Task<ReferenceNames> NamesAsync(Guid organizationId, IReadOnlyCollection<Guid> accountIds, IReadOnlyCollection<Guid> unitIds, IReadOnlyCollection<Guid> periodIds,
        IReadOnlyCollection<Guid> partyIds, CancellationToken cancellationToken) => new(
        await context.Accounts.AsNoTracking().Where(a => a.OrganizationId == organizationId && accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => $"{a.Code} – {a.Name}", cancellationToken),
        await context.Organizations.AsNoTracking().Where(o => unitIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.Name, cancellationToken),
        await context.FinancialPeriods.AsNoTracking().Where(p => p.OrganizationId == organizationId && periodIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken),
        await context.Parties.AsNoTracking().Where(p => p.OrganizationId == organizationId && partyIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => $"{p.Code} – {p.Name}", cancellationToken));
}

/// <summary>
/// <c>reports.freshness.warn-seconds</c> through the settings provider of the request (the provider's gRPC client is
/// factory-registered, which Wolverine's generated handler code cannot construct). Falls back to the default (120).
/// </summary>
public sealed class RequestFreshnessSettings(IHttpContextAccessor httpContextAccessor) : IFreshnessSettings
{
    public const int DefaultWarnSeconds = 120;

    public async Task<int> WarnSecondsAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        if (httpContextAccessor.HttpContext?.RequestServices.GetService<ISettingsProvider>() is not { } provider)
        {
            return DefaultWarnSeconds;
        }

        IReadOnlyDictionary<string, EffectiveSettingValue> values;
        try
        {
            values = await provider.GetAsync(organizationId, [ReportingSettingCatalog.FreshnessWarnSecondsKey], cancellationToken);
        }
        catch (InvalidOperationException)
        {
            // C5 follow-up (approved): neither the cache nor the Configuration service can answer – the default, never a failed report.
            return DefaultWarnSeconds;
        }

        return values.TryGetValue(ReportingSettingCatalog.FreshnessWarnSecondsKey, out var value) && int.TryParse(value.ValueJson, out var seconds) && seconds > 0
            ? seconds
            : DefaultWarnSeconds;
    }
}
