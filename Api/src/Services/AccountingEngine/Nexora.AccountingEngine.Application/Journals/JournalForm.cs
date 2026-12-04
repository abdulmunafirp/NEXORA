using Nexora.AccountingEngine.Application.Organizations;
using Nexora.AccountingEngine.Domain.Organizations;
using Nexora.BuildingBlocks.Application.Abstractions;

namespace Nexora.AccountingEngine.Application.Journals;

/// <summary>Accounts the journal form offers (active, posting allowed).</summary>
public sealed record GetJournalFormAccounts;

/// <summary>Branches the caller may use on a journal (active units of the company inside the data scope).</summary>
public sealed record GetJournalFormBranches;

/// <summary>The period of a date for the journal form (name and status shown next to the date).</summary>
public sealed record GetJournalFormPeriod(DateOnly Date);

/// <summary>A branch of the form; <c>IsCompany</c> marks the company itself (company-level journal).</summary>
public sealed record JournalBranchDto(Guid Id, string Code, string Name, bool IsCompany);

/// <summary>The period of a date; <c>Found</c> is false when no financial year covers it.</summary>
public sealed record JournalPeriodDto(bool Found, Guid? PeriodId, string? Name, string? YearCode, string? Status);

public static class GetJournalFormAccountsHandler
{
    public static async Task<IReadOnlyList<PostableAccountDto>> Handle(GetJournalFormAccounts query, FinancialEntityGuard guard, IChartLookup chart, CancellationToken cancellationToken) =>
        await chart.GetPostableAccountsAsync((await guard.RequireCompanyAsync(cancellationToken)).Id, cancellationToken);
}

public static class GetJournalFormPeriodHandler
{
    public static async Task<JournalPeriodDto> Handle(GetJournalFormPeriod query, FinancialEntityGuard guard, IPeriodLookup periods, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var period = await periods.GetPeriodForDateAsync(company.Id, query.Date, cancellationToken);
        return period is null
            ? new JournalPeriodDto(false, null, null, null, null)
            : new JournalPeriodDto(true, period.PeriodId, period.Name, period.YearCode, period.Status);
    }
}

/// <summary>
/// Branches of the form: the units of the caller's data scope (the company and every unit below it for whole-company
/// users). Units the projection does not know yet (created before the Engine existed) are read once from User
/// Administration (<c>GetDescendants</c>) and stored.
/// </summary>
public static class GetJournalFormBranchesHandler
{
    public static async Task<IReadOnlyList<JournalBranchDto>> Handle(
        GetJournalFormBranches query, FinancialEntityGuard guard, IDataScope dataScope, IAccountingOrganizationRepository organizations,
        IOrganizationDirectory directory, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var allowed = dataScope.Current is { Granted: true } scope && scope.OrganizationId == company.Id ? scope.UnitIds : [];
        var known = await organizations.ListAsync(allowed, cancellationToken);
        if (known.Count < allowed.Count)
        {
            foreach (var unit in await directory.DescendantsAsync(company.Id, cancellationToken))
            {
                await organizations.InsertIfMissingAsync(AccountingOrganization.From(unit, timeProvider.GetUtcNow()), cancellationToken);
            }

            known = await organizations.ListAsync(allowed, cancellationToken);
        }

        // The company first (its path may be unknown in the projection), then the branches by path and code.
        return known.Where(u => u.Active).OrderByDescending(u => u.Id == company.Id).ThenBy(u => u.Path ?? string.Empty, StringComparer.Ordinal).ThenBy(u => u.Code, StringComparer.OrdinalIgnoreCase)
            .Select(u => new JournalBranchDto(u.Id, u.Code, u.Name, u.Id == company.Id)).ToList();
    }
}
