using FluentValidation;
using FluentValidation.Results;
using Microsoft.Extensions.Options;
using Nexora.AccountingEngine.Application.Banking;
using Nexora.AccountingEngine.Application.Journals;
using Nexora.AccountingEngine.Application.Ledger;
using Nexora.AccountingEngine.Application.Parties;
using Nexora.AccountingEngine.Domain.Journals;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;

namespace Nexora.AccountingEngine.Application.Opening;

/// <summary>Error codes of opening balances (OpeningBalances.md §1.2).</summary>
public static class OpeningErrors
{
    public const string Exists = "opening.exists";
    public const string NotEditable = "opening.not_editable";
    public const string PlAccountNotAllowed = "opening.pl_account_not_allowed";
    public const string DifferenceAccountMissing = "opening.difference_account_missing";
    public const string NoYear = "opening.no_year";
}

/// <summary><c>Opening:MaxLines</c> – cut-overs list every open invoice.</summary>
public sealed class OpeningOptions
{
    public const string SectionName = "Opening";

    public int MaxLines { get; set; } = 2000;
}

/// <summary>The opening journal in a save request; the date is set by the Engine (first day of the first financial year).</summary>
public sealed record OpeningInput(Guid? OrganizationUnitId, string Narration, IReadOnlyList<JournalLineRequest> Lines, uint? RowVersion);

public sealed record SaveOpeningBalances(OpeningInput Opening);

public sealed record FinaliseOpeningBalances(uint RowVersion);

public sealed record GetOpeningBalances;

/// <summary>The flagged Opening balance difference account and its balance (highlighted while not zero).</summary>
public sealed record OpeningDifferenceAccountDto(Guid Id, string Code, string Name, decimal Balance);

/// <summary>The company's opening journal (or none yet), its fixed date and the difference account.</summary>
public sealed record OpeningBalancesDto(DateOnly? Date, string? YearCode, string? PeriodStatus, JournalDto? Journal, OpeningDifferenceAccountDto? DifferenceAccount);

public sealed class SaveOpeningBalancesValidator : AbstractValidator<SaveOpeningBalances>
{
    public SaveOpeningBalancesValidator()
    {
        RuleFor(c => c.Opening).NotNull();
        RuleFor(c => c.Opening.Narration).NotEmpty().MaximumLength(Journal.NarrationMaxLength).When(c => c.Opening is not null);
        RuleForEach(c => c.Opening.Lines).SetValidator(new JournalLineRequestValidator()).When(c => c.Opening is not null);
    }
}

/// <summary>The first financial year, the balance-sheet rule, the difference line and the screen answer.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class OpeningRules(IPeriodReader periods, IChartLookup chart, IBankAccountRepository balances, JournalReader reader)
{
    private static readonly DateOnly Earliest = new(1900, 1, 1);
    private static readonly DateOnly Latest = new(2999, 12, 31);

    public IChartLookup Chart => chart;

    /// <summary>The first period of the earliest financial year, or null when the company has none.</summary>
    public async Task<LedgerPeriod?> FirstPeriodAsync(Guid organizationId, CancellationToken cancellationToken) =>
        (await periods.ListAsync(organizationId, Earliest, Latest, cancellationToken)).OrderBy(p => p.StartDate).FirstOrDefault();

    public async Task<LedgerPeriod> RequireFirstPeriodAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await FirstPeriodAsync(organizationId, cancellationToken)
        ?? throw new ValidationException([new ValidationFailure("journalDate", "Create the company's first financial year before entering opening balances.") { ErrorCode = OpeningErrors.NoYear }]);

    /// <summary>Only balance-sheet accounts (Asset, Liability, Equity) may carry opening balances.</summary>
    public async Task EnsureBalanceSheetAsync(Guid organizationId, IReadOnlyList<JournalLineRequest> lines, CancellationToken cancellationToken)
    {
        var facts = await chart.GetAccountsAsync(organizationId, lines.Select(l => l.LedgerAccountId).Distinct().ToList(), cancellationToken);
        var failures = lines.Select((l, i) => (l, i))
            .Where(x => facts.GetValueOrDefault(x.l.LedgerAccountId) is { Found: true, AccountTypeCode: "INCOME" or "EXPENSE" })
            .Select(x => new ValidationFailure($"lines[{x.i}].ledgerAccountId", $"Line {x.i + 1}: income and expense accounts have no opening balance; use balance-sheet accounts.") { ErrorCode = OpeningErrors.PlAccountNotAllowed })
            .ToList();
        if (failures.Count > 0)
        {
            throw new ValidationException(failures);
        }
    }

    /// <summary>The user lines plus, when they do not balance, one generated line on the flagged account (409 when none is flagged).</summary>
    public async Task<IReadOnlyList<JournalLineInput>> WithDifferenceAsync(Journal journal, CancellationToken cancellationToken)
    {
        var user = journal.Lines.Where(l => !l.IsGenerated).Select(l => l.ToInput()).ToList();
        var difference = user.Sum(l => l.Debit) - user.Sum(l => l.Credit);
        if (difference == 0)
        {
            return user;
        }

        var flagged = (await chart.GetFlaggedAccountsAsync(journal.OrganizationId, cancellationToken)).OpeningDifferenceAccountId
            ?? throw new ConflictException(OpeningErrors.DifferenceAccountMissing, $"The opening lines differ by {difference}; flag an Equity account as Opening balance difference in the Chart of accounts first.");
        user.Add(new JournalLineInput(flagged, journal.OrganizationUnitId, difference < 0 ? -difference : 0, difference > 0 ? difference : 0, "Opening balance difference", IsGenerated: true));
        return user;
    }

    public async Task<OpeningBalancesDto> ToDtoAsync(Guid organizationId, Journal? journal, CancellationToken cancellationToken)
    {
        var first = await FirstPeriodAsync(organizationId, cancellationToken);
        var dto = journal is null ? null : await reader.ReadAsync(journal, cancellationToken);
        return new OpeningBalancesDto(first?.StartDate, first?.YearCode, first?.Status, dto, await DifferenceAccountAsync(organizationId, cancellationToken));
    }

    private async Task<OpeningDifferenceAccountDto?> DifferenceAccountAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        if ((await chart.GetFlaggedAccountsAsync(organizationId, cancellationToken)).OpeningDifferenceAccountId is not { } id)
        {
            return null;
        }

        var facts = (await chart.GetAccountsAsync(organizationId, [id], cancellationToken)).GetValueOrDefault(id);
        var balance = (await balances.BookBalancesAsync(organizationId, [id], cancellationToken)).GetValueOrDefault(id);
        return new OpeningDifferenceAccountDto(id, facts?.Code ?? string.Empty, facts?.Name ?? string.Empty, balance);
    }

    public static AuditEntry Audit(string action, Journal journal, string summary, IReadOnlyDictionary<string, object?> values) => new()
    {
        Category = AuditCategories.Transaction,
        Action = action,
        Summary = summary,
        EntityType = "Journal",
        EntityId = journal.Id.ToString(),
        NewValues = values,
    };
}

public static class GetOpeningBalancesHandler
{
    public static async Task<OpeningBalancesDto> Handle(GetOpeningBalances query, JournalWorkspace ws, OpeningRules rules, CancellationToken cancellationToken)
    {
        var company = await ws.Guard.RequireCompanyAsync(cancellationToken);
        return await rules.ToDtoAsync(company.Id, await ws.Repository.FindOpeningAsync(company.Id, cancellationToken), cancellationToken);
    }
}

/// <summary>Creates or replaces the Draft opening journal (one per company; the generated difference line is recomputed at finalise).</summary>
public static class SaveOpeningBalancesHandler
{
    public static async Task<OpeningBalancesDto> Handle(
        SaveOpeningBalances command, JournalWorkspace ws, OpeningRules rules, IOptions<OpeningOptions> options, IPartyRepository parties, CancellationToken cancellationToken)
    {
        var company = await ws.Guard.RequireActiveCompanyAsync(cancellationToken);
        var input = command.Opening;
        var unitId = input.OrganizationUnitId ?? company.Id;
        var first = await rules.RequireFirstPeriodAsync(company.Id, cancellationToken);
        JournalRules.EnsureLineCount(input.Lines.Count, options.Value.MaxLines);
        JournalRules.EnsureUnitsInScope(ws.DataScope, company.Id, input.Lines.Select(l => l.OrganizationUnitId ?? unitId).Append(unitId));
        await ControlAccountRules.EnsurePartiesExistAsync(company.Id, input.Lines.Select(l => l.PartyId), parties, cancellationToken);
        await rules.EnsureBalanceSheetAsync(company.Id, input.Lines, cancellationToken);
        var draft = new JournalDraft(first.StartDate, unitId, input.Narration, input.Lines.Select(l => l.ToInput()).ToList());
        var journal = await UpsertAsync(ws, company, input.RowVersion, draft, cancellationToken);
        await ws.Audit.RecordAsync(OpeningRules.Audit("accounts.opening.saved", journal, $"Opening journal {journal.DraftNumber} saved ({input.Lines.Count} lines).",
            new Dictionary<string, object?> { ["lines"] = input.Lines.Count, ["debit"] = journal.TotalDebit, ["credit"] = journal.TotalCredit, ["date"] = first.StartDate.ToString("yyyy-MM-dd") }), cancellationToken);
        await ws.UnitOfWork.SaveChangesAsync(cancellationToken);
        return await rules.ToDtoAsync(company.Id, journal, cancellationToken);
    }

    private static async Task<Journal> UpsertAsync(JournalWorkspace ws, Domain.Organizations.AccountingOrganization company, uint? rowVersion, JournalDraft draft, CancellationToken cancellationToken)
    {
        if (await ws.Repository.FindOpeningAsync(company.Id, cancellationToken) is not { } existing)
        {
            var journal = Journal.CreateOpening(company.Id, await ws.Repository.NextDraftNumberAsync(cancellationToken), JournalRules.BaseCurrency(company), draft);
            ws.Repository.Add(journal);
            ws.Repository.Add(journal.Created(ws.Actor, ws.Now));
            return journal;
        }

        if (!existing.IsDraft || rowVersion is null)
        {
            throw new ConflictException(OpeningErrors.Exists, existing.IsDraft
                ? "The company already has a draft opening journal; reload it and save again."
                : $"The company already has an opening journal ({existing.Number ?? existing.DraftNumber}, {existing.Status}); reverse it to enter a new one.");
        }

        JournalRules.ExpectVersion(ws.Repository, existing, rowVersion.Value);
        existing.ReplaceDraft(draft);
        return existing;
    }
}

/// <summary>Adds the difference line on the flagged account (replacing an earlier one) and saves; the controller then submits the journal.</summary>
public static class FinaliseOpeningBalancesHandler
{
    public static async Task<JournalDto> Handle(FinaliseOpeningBalances command, JournalWorkspace ws, OpeningRules rules, JournalReader reader, CancellationToken cancellationToken)
    {
        var company = await ws.Guard.RequireActiveCompanyAsync(cancellationToken);
        var journal = await ws.Repository.FindOpeningAsync(company.Id, cancellationToken) ?? throw new NotFoundException("Opening journal", company.Id);
        if (!journal.IsDraft)
        {
            throw new ConflictException(OpeningErrors.NotEditable, $"The opening journal is {journal.Status}; only a draft can be finalised.");
        }

        JournalRules.ExpectVersion(ws.Repository, journal, command.RowVersion);
        var lines = await rules.WithDifferenceAsync(journal, cancellationToken);
        var generated = lines.FirstOrDefault(l => l.IsGenerated);
        journal.ReplaceDraft(new JournalDraft(journal.JournalDate, journal.OrganizationUnitId, journal.Narration, lines));
        await ws.Audit.RecordAsync(OpeningRules.Audit("accounts.opening.finalised", journal, $"Opening journal {journal.DraftNumber} finalised" + (generated is null ? "." : $" with a difference of {generated.Debit + generated.Credit} on the flagged account."),
            new Dictionary<string, object?> { ["difference"] = generated is null ? 0 : generated.Debit - generated.Credit, ["differenceAccountId"] = generated?.LedgerAccountId }), cancellationToken);
        await ws.UnitOfWork.SaveChangesAsync(cancellationToken);
        return await reader.ReadAsync(journal, cancellationToken);
    }
}
