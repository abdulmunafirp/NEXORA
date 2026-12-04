using Nexora.Reporting.Application.Companies;
using Nexora.Reporting.Domain.Companies;
using Nexora.Reporting.Domain.Reference;

namespace Nexora.Reporting.Application.Sync;

/// <summary>
/// Loads a company into the reporting store and serves its sync requests (ReportingProjections.md §1.1 steps 6–7). Every
/// snapshot read is stamped with the time the read started: a reference row only takes it when no newer event has been
/// applied, and events applied later win over it – so loading, re-loading and event processing are idempotent and converge
/// on the newest facts in any order. The caller holds the company row lock and commits everything in one transaction.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class CompanySynchronizer(IReportingStore store, IAccountingSource source, IOrganizationSource organizations)
{
    /// <summary>
    /// First part of a load: chart, calendar and parties; the company stays <c>Loading</c>. C2: the ledger follows in the
    /// shared shadow-and-swap run, and only that makes the company <c>Live</c> (D3).
    /// </summary>
    public async Task LoadAsync(ReportingCompany company, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        company.StartLoad(now);
        await ApplyChartAsync(company.OrganizationId, now, cancellationToken);
        await ApplyCalendarAsync(company.OrganizationId, now, cancellationToken);
        await ApplyPartiesAsync(company.OrganizationId, now, cancellationToken);

        // X13 Plan 3: the company's organisation subtree with its paths (a unit created under a parent Reporting did not
        // know yet has no path from its event).
        await ApplyOrganizationsAsync(company.OrganizationId, now, cancellationToken);
    }

    /// <summary>Serves the pending sync requests of a live company.</summary>
    public async Task SyncAsync(ReportingCompany company, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        if (company.ChartSyncRequestedAt is not null)
        {
            await ApplyChartAsync(company.OrganizationId, now, cancellationToken);
            company.CompleteChartSync(now);
        }

        if (company.CalendarSyncRequestedAt is not null)
        {
            await ApplyCalendarAsync(company.OrganizationId, now, cancellationToken);
            company.CompleteCalendarSync(now);
        }

        if (company.PartySyncRequestedAt is not null)
        {
            await ApplyPartiesAsync(company.OrganizationId, now, cancellationToken);
            company.CompletePartySync(now);
        }

        if (company.OrganizationSyncRequestedAt is not null)
        {
            await ApplyOrganizationsAsync(company.OrganizationId, now, cancellationToken);
            company.CompleteOrganizationSync(now);
        }

        company.SyncSucceeded();
    }

    private async Task ApplyChartAsync(Guid organizationId, DateTimeOffset stamp, CancellationToken cancellationToken)
    {
        var chart = await source.GetChartAsync(organizationId, cancellationToken);
        var classifications = (await store.ListClassificationsAsync(cancellationToken)).ToDictionary(c => c.Code, StringComparer.Ordinal);
        foreach (var c in chart.Classifications)
        {
            if (classifications.TryGetValue(c.Code, out var known))
            {
                known.Update(c.Name, c.AccountTypeCode, c.SortOrder);
            }
            else
            {
                store.Add(new StatementClassification(c.Code, c.Name, c.AccountTypeCode, c.SortOrder));
            }
        }

        var groups = (await store.ListGroupsAsync(organizationId, cancellationToken)).ToDictionary(g => g.Id);
        foreach (var facts in chart.Groups)
        {
            if (groups.TryGetValue(facts.Id, out var group))
            {
                group.Apply(facts, stamp);
            }
            else
            {
                store.Add(ReportingAccountGroup.From(facts, stamp));
            }
        }

        var accounts = (await store.ListAccountsAsync(organizationId, cancellationToken)).ToDictionary(a => a.Id);
        foreach (var facts in chart.Accounts)
        {
            if (accounts.TryGetValue(facts.Id, out var account))
            {
                account.Apply(facts, stamp);
            }
            else
            {
                store.Add(ReportingAccount.From(facts, stamp));
            }
        }
    }

    /// <summary>Periods from Accounting Configuration; a year's dates are the span of its periods (its status comes from events).</summary>
    private async Task ApplyCalendarAsync(Guid organizationId, DateTimeOffset stamp, CancellationToken cancellationToken)
    {
        var listings = await source.ListPeriodsAsync(organizationId, cancellationToken);
        var years = (await store.ListYearsAsync(organizationId, cancellationToken)).ToDictionary(y => y.Id);
        foreach (var year in listings.GroupBy(l => l.Period.YearId))
        {
            var facts = new YearFacts(year.Key, organizationId, year.First().YearCode, year.Min(l => l.Period.StartDate), year.Max(l => l.Period.EndDate), Status: null);
            if (years.TryGetValue(year.Key, out var known))
            {
                known.Apply(facts, stamp);
            }
            else
            {
                store.Add(ReportingYear.From(facts, stamp));
            }
        }

        var periods = (await store.ListPeriodsAsync(organizationId, cancellationToken)).ToDictionary(p => p.Id);
        foreach (var listing in listings)
        {
            if (periods.TryGetValue(listing.Period.Id, out var period))
            {
                period.Apply(listing.Period, stamp);
            }
            else
            {
                store.Add(ReportingPeriod.From(listing.Period, stamp));
            }
        }
    }

    /// <summary>X13 Plan 3: the company unit and its subtree from User Administration (service token), newest-wins by the re-read stamp.</summary>
    private async Task ApplyOrganizationsAsync(Guid companyId, DateTimeOffset stamp, CancellationToken cancellationToken)
    {
        foreach (var facts in await organizations.GetSubtreeAsync(companyId, cancellationToken))
        {
            if (await store.GetOrganizationAsync(facts.Id, cancellationToken) is { } known)
            {
                known.Apply(facts, stamp);
            }
            else
            {
                store.Add(ReportingOrganization.From(facts, stamp));
            }
        }
    }

    private async Task ApplyPartiesAsync(Guid organizationId, DateTimeOffset stamp, CancellationToken cancellationToken)
    {
        var facts = await source.GetPartiesAsync(organizationId, cancellationToken);
        var parties = (await store.ListPartiesAsync(organizationId, cancellationToken)).ToDictionary(p => p.Id);
        foreach (var party in facts)
        {
            if (parties.TryGetValue(party.Id, out var known))
            {
                known.Apply(party, stamp);
            }
            else
            {
                store.Add(ReportingParty.From(party, stamp));
            }
        }
    }
}
