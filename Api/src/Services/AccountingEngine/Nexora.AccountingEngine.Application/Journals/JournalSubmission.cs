using Nexora.AccountingEngine.Application.Banking;
using Nexora.AccountingEngine.Application.Parties;
using Nexora.AccountingEngine.Application.Posting;
using Nexora.AccountingEngine.Application.Vouchers;
using Nexora.AccountingEngine.Domain.Journals;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.IntegrationEvents.Accounting;

namespace Nexora.AccountingEngine.Application.Journals;

/// <summary>
/// Submit (JournalManagement.md §1.2–§1.3): structure, balance, accounts (<c>AccountLookup</c>, one call) and the period
/// of the date (<c>PeriodService</c>, must be Open), then the approval hand-off: <c>ApprovalRequestedV1</c> to the
/// Workflow in the same transaction; the journal stays Submitted until the Workflow answers. Accounting Configuration unavailable →
/// 503 and the journal stays Draft. Control accounts are allowed with a warning (P2A-Q9).
/// </summary>
public static class SubmitJournalHandler
{
    public static async Task<SubmitJournalResultDto> Handle(
        SubmitJournal command, JournalWorkspace ws, IChartLookup chart, IPeriodLookup periods, IPartyRepository parties, IBankAccountRepository bankAccounts,
        IPostingSettings settings, JournalApprovalRequests approvals, IIntegrationEventPublisher publisher, JournalReader reader, CancellationToken cancellationToken)
    {
        var company = await ws.Guard.RequireActiveCompanyAsync(cancellationToken);
        var journal = await JournalRules.RequireAsync(ws.Repository, company.Id, command.Id, cancellationToken);
        if (!journal.IsDraft)
        {
            throw new ConflictException(JournalErrors.NotSubmittable, $"Only drafts can be submitted; this journal is {journal.Status}.");
        }

        JournalRules.ExpectVersion(ws.Repository, journal, command.RowVersion);
        SubmissionChecks.EnsureStructure(journal);
        var facts = await SubmissionChecks.EnsureAccountsAsync(journal, chart, cancellationToken);
        await VoucherChecks.EnsureAsync(journal, facts, bankAccounts, cancellationToken);
        var config = await settings.GetAsync(company.Id, cancellationToken);
        var missingParty = await ControlAccountRules.CheckAsync(journal, facts, parties, config.BlockLinesWithoutParty, cancellationToken);
        var controlLines = SubmissionChecks.MoneyControlLines(journal, facts);
        var period = await SubmissionChecks.EnsureOpenPeriodAsync(journal, periods, cancellationToken);
        var initiator = ws.ActorId ?? throw new ForbiddenAccessException("Submitting needs a signed-in user.");
        ws.Repository.Add(journal.Submit(period.PeriodId, period.YearId, controlLines.Count > 0, ws.Actor, ws.ActorId, ws.Now));
        await publisher.PublishAsync(new JournalSubmittedV1(journal.Id, journal.SubmissionId!.Value, journal.DraftNumber, journal.JournalDate, journal.OrganizationUnitId, journal.BaseTotalDebit) { OrganizationId = company.Id });
        await ws.Audit.RecordAsync(JournalRules.Audit("accounts.journal.submitted", journal, $"Journal {journal.DraftNumber} submitted ({journal.BaseTotalDebit} {journal.CurrencyCode}).",
            new Dictionary<string, object?> { ["status"] = JournalStatuses.Draft }, new Dictionary<string, object?> { ["status"] = JournalStatuses.Submitted, ["periodId"] = period.PeriodId }), cancellationToken);
        await publisher.PublishAsync(await approvals.BuildAsync(journal, initiator, cancellationToken));
        await ws.UnitOfWork.SaveChangesAsync(cancellationToken);
        var warnings = SubmissionChecks.Warnings(controlLines).ToList();
        if (missingParty.Count > 0)
        {
            warnings.Add(ControlAccountRules.MissingPartyWarning(missingParty));
        }

        return new SubmitJournalResultDto(await reader.ReadAsync(journal, cancellationToken), warnings);
    }
}

/// <summary>The checks of a submit; each failure is a 400 with the line numbers involved.</summary>
public static class SubmissionChecks
{
    public static void EnsureStructure(Journal journal)
    {
        if (journal.Lines.Count < 2)
        {
            throw JournalErrors.Invalid(JournalErrors.TooFewLines, "lines", "A journal needs at least two lines.");
        }

        if (!journal.IsBalanced)
        {
            throw JournalErrors.Invalid(JournalErrors.Unbalanced, "lines",
                $"Debits ({journal.TotalDebit:0.####}) and credits ({journal.TotalCredit:0.####}) must be equal and greater than zero; difference {journal.TotalDebit - journal.TotalCredit:0.####}.");
        }
    }

    /// <summary>
    /// Line numbers on Cash / Bank control accounts entered by the user (allowed, with the Phase 2A warning). Receivable /
    /// Payable lines are governed by the party rule (<see cref="ControlAccountRules"/>) instead.
    /// </summary>
    public static IReadOnlyList<int> MoneyControlLines(Journal journal, IReadOnlyDictionary<Guid, AccountFacts> facts) =>
        journal.Lines.Where(l => !l.IsGenerated && ControlKinds.IsMoneyKind(facts[l.LedgerAccountId].ControlKind)).Select(l => l.LineNo).ToList();

    /// <returns>The facts of every account used (all found, active, posting allowed, in the journal currency).</returns>
    public static async Task<IReadOnlyDictionary<Guid, AccountFacts>> EnsureAccountsAsync(Journal journal, IChartLookup chart, CancellationToken cancellationToken)
    {
        var facts = await chart.GetAccountsAsync(journal.OrganizationId, journal.Lines.Select(l => l.LedgerAccountId).Distinct().ToList(), cancellationToken);
        var problems = journal.Lines
            .Select(l => (l.LineNo, Reason: Problem(facts.GetValueOrDefault(l.LedgerAccountId), journal.CurrencyCode)))
            .Where(p => p.Reason is not null)
            .ToList();
        if (problems.Count > 0)
        {
            throw JournalErrors.Invalid(JournalErrors.AccountInvalid, "lines", string.Join(" ", problems.Select(p => $"Line {p.LineNo}: {p.Reason}.")));
        }

        return facts;
    }

    /// <param name="journal">The journal.</param>
    /// <param name="periods">Period lookup.</param>
    /// <param name="yearEnd">
    /// Year-end close only (YearEndClosing.md §1.2 step 3, §1.4 step 3): the Closing journal and its reversal may post into
    /// the SoftClosed last period; every other posting needs an Open period.
    /// </param>
    /// <param name="cancellationToken">Cancellation.</param>
    public static async Task<PeriodFacts> EnsureOpenPeriodAsync(Journal journal, IPeriodLookup periods, CancellationToken cancellationToken, bool yearEnd = false)
    {
        var period = await periods.GetPeriodForDateAsync(journal.OrganizationId, journal.JournalDate, cancellationToken)
            ?? throw JournalErrors.Invalid(JournalErrors.PeriodNotFound, "journalDate", $"No financial year covers {journal.JournalDate:yyyy-MM-dd}.");
        var allowed = period.Status == "Open" || (yearEnd && period.Status == "SoftClosed" && journal.JournalType is JournalTypes.Closing or JournalTypes.Reversal);
        return allowed
            ? period
            : throw JournalErrors.Invalid(JournalErrors.PeriodNotOpen, "journalDate", $"The period {period.Name} is {period.Status}; journals can be submitted only into Open periods.");
    }

    public static IReadOnlyList<JournalWarningDto> Warnings(IReadOnlyList<int> controlLines) => controlLines.Count == 0
        ? []
        : [new JournalWarningDto(JournalErrors.ControlAccountUsed, "Some lines use a cash or bank control account directly; receipts, payments and transfers are normally entered as vouchers.", controlLines)];

    private static string? Problem(AccountFacts? account, string currency) => account switch
    {
        null or { Found: false } => "the account does not exist in this company",
        { Active: false } => $"account {account.Code} is inactive",
        { IsPostingAllowed: false } => $"account {account.Code} does not allow postings",
        _ when account.CurrencyCode != currency => $"account {account.Code} is in {account.CurrencyCode}, not {currency}",
        _ => null,
    };
}
