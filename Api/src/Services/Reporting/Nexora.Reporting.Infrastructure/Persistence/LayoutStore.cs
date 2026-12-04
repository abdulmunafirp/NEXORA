using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.Reporting.Application;
using Nexora.Reporting.Application.Layouts;
using Nexora.Reporting.Domain.Layouts;

namespace Nexora.Reporting.Infrastructure.Persistence;

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class LayoutStore(ReportingDbContext context) : ILayoutStore
{
    public Task<StatementLayout?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        context.StatementLayouts.Include(l => l.Lines).FirstOrDefaultAsync(l => l.Id == id, cancellationToken);

    public Task<StatementLayout?> CompanyCopyAsync(Guid companyId, string kind, CancellationToken cancellationToken) =>
        context.StatementLayouts.Include(l => l.Lines).FirstOrDefaultAsync(l => l.OrganizationId == companyId && l.StatementKind == kind && l.Active, cancellationToken);

    public Task<StatementLayout?> StandardAsync(string standardCode, string kind, CancellationToken cancellationToken) =>
        context.StatementLayouts.Include(l => l.Lines)
            .Where(l => l.OrganizationId == null && l.StandardCode == standardCode && l.StatementKind == kind && l.Active)
            .OrderByDescending(l => l.Version)
            .FirstOrDefaultAsync(cancellationToken);

    public void Add(StatementLayout layout) => context.StatementLayouts.Add(layout);

    public void Remove(StatementLayout layout) => context.StatementLayouts.Remove(layout);

    /// <summary>The update is written even when only lines changed, and only if the row version is still the caller's.</summary>
    public void MarkChanged(StatementLayout layout, uint rowVersion)
    {
        var entry = context.Entry(layout);
        entry.Property(l => l.RowVersion).OriginalValue = rowVersion;
        if (entry.State == EntityState.Unchanged)
        {
            entry.State = EntityState.Modified;
        }
    }
}

/// <summary>Setting <c>reports.statement.standard</c> of the company (cached settings provider); IFRS when unset or unreadable.</summary>
public sealed class StatementStandardSettings(IHttpContextAccessor httpContextAccessor) : IStatementStandardSettings
{
    public async Task<string> StandardAsync(Guid companyId, CancellationToken cancellationToken)
    {
        if (httpContextAccessor.HttpContext?.RequestServices.GetService<ISettingsProvider>() is not { } provider)
        {
            return LayoutStandards.Ifrs;
        }

        IReadOnlyDictionary<string, EffectiveSettingValue> values;
        try
        {
            values = await provider.GetAsync(companyId, [ReportingSettingCatalog.StatementStandardKey], cancellationToken);
        }
        catch (InvalidOperationException)
        {
            // C5 follow-up (approved): neither the cache nor the Configuration service can answer – IFRS, never a failed report.
            return LayoutStandards.Ifrs;
        }

        if (values.TryGetValue(ReportingSettingCatalog.StatementStandardKey, out var value))
        {
            try
            {
                var code = JsonSerializer.Deserialize<string>(value.ValueJson);
                if (code is not null && LayoutStandards.All.Contains(code))
                {
                    return code;
                }
            }
            catch (JsonException)
            {
                // fall through to the default
            }
        }

        return LayoutStandards.Ifrs;
    }
}
