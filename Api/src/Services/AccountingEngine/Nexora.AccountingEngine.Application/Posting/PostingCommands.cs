using System.Text.Json;
using Microsoft.Extensions.Options;
using Nexora.AccountingEngine.Application.Banking;
using Nexora.AccountingEngine.Application.Journals;
using Nexora.AccountingEngine.Application.Parties;
using Nexora.AccountingEngine.Application.Vouchers;
using Nexora.AccountingEngine.Domain.Journals;
using Nexora.AccountingEngine.Domain.Ledger;
using Nexora.AccountingEngine.Domain.Parties;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.IntegrationEvents.Accounting;

namespace Nexora.AccountingEngine.Application.Posting;

/// <summary>Post an approved journal (PostingEngine.md §1.2).</summary>
public sealed record PostJournal(Guid Id, string? IdempotencyKey);

/// <summary>Reverse a posted journal (PostingEngine.md §1.4).</summary>
public sealed record ReverseJournal(Guid Id, DateOnly? ReversalDate, string? Narration, uint RowVersion, string? IdempotencyKey);

/// <summary>GL rows of one journal.</summary>
public sealed record GetJournalGlEntries(Guid Id);

/// <summary>
/// Steps 5–9 of a posting inside the open transaction: structure and balance, fresh account and period checks (D3: this
/// is the check that wins a race against a soft-close), number from the locked sequence row, GL rows and balances,
/// status Posted, <c>JournalPostedV1</c> and audit. Shared by post and reverse.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class PostingRoutine(
    IChartLookup chart, IPeriodLookup periods, IUnitDirectory units, IPartyRepository parties, IBankAccountRepository bankAccounts, OpenItemWriter openItems,
    VoucherAllocations voucherAllocations, IIntegrationEventPublisher publisher, IAuditPublisher audit, IOptions<LedgerFeedOptions> ledgerFeed)
{
    /// <summary>Posts an approved journal inside <paramref name="transaction"/> and returns its number.</summary>
    /// <param name="journal">The approved journal (locked by the caller where needed).</param>
    /// <param name="transaction">The open posting transaction.</param>
    /// <param name="settings">Company posting settings.</param>
    /// <param name="ws">The journal workspace (actor, repository, audit).</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <param name="yearEnd">Year-end saga only: the Closing journal or its reversal may post into the SoftClosed last period.</param>
    /// <param name="afterOpenItems">Auto journals of accounting events (C6): applies the event's allocations to the open items just created.</param>
    /// <param name="partyItemKind">Auto journals of accounting events (C6b): kind of the party open items (e.g. <c>CreditNote</c>), or null for the rule.</param>
    public async Task<string> PostAsync(Journal journal, IPostingTransaction transaction, PostingSettings settings, JournalWorkspace ws, CancellationToken cancellationToken, bool yearEnd = false,
        Func<IReadOnlyList<OpenItem>, Task>? afterOpenItems = null, string? partyItemKind = null)
    {
        SubmissionChecks.EnsureStructure(journal);
        var facts = await SubmissionChecks.EnsureAccountsAsync(journal, chart, cancellationToken);
        await VoucherChecks.EnsureAsync(journal, facts, bankAccounts, cancellationToken);
        await ControlAccountRules.CheckAsync(journal, facts, parties, settings.BlockLinesWithoutParty, cancellationToken);
        var period = await SubmissionChecks.EnsureOpenPeriodAsync(journal, periods, cancellationToken, yearEnd);
        if (journal.PeriodId != period.PeriodId)
        {
            throw JournalErrors.Invalid(JournalErrors.PeriodNotOpen, "journalDate", $"The journal date now falls into {period.Name}, not the period it was approved for; submit it again.");
        }

        var format = NumberFormats.For(journal.JournalType, settings);
        var (value, snapshot) = await transaction.ReserveNumberAsync(journal.OrganizationId, journal.JournalType, period.YearId, format, cancellationToken);
        var branch = (await units.NamesAsync([journal.OrganizationUnitId], cancellationToken)).TryGetValue(journal.OrganizationUnitId, out var unit) ? unit.Code : string.Empty;
        var number = AccountingNumber.Format(snapshot, journal.JournalType, period.YearCode, journal.JournalDate, branch, value);
        await transaction.ConsumeAsync(journal.OrganizationId, journal.JournalType, period.YearId, number, cancellationToken);
        ws.Repository.Add(journal.Post(number, ws.Actor, ws.ActorId, ws.Now));
        var entries = GlEntry.For(journal, ws.Actor, ws.Now);
        await transaction.AddEntriesAsync(entries, period.StartDate, period.EndDate, ws.Now, cancellationToken);
        var created = await openItems.WriteAsync(journal, facts, ws.Actor, ws.Now, cancellationToken, partyItemKind);
        await voucherAllocations.ApplyAtPostingAsync(journal, created, cancellationToken);
        if (afterOpenItems is not null)
        {
            await afterOpenItems(created);
        }

        await publisher.PublishAsync(new JournalPostedV1(journal.Id, number, journal.JournalType, journal.JournalDate, period.PeriodId, period.YearId, journal.OrganizationUnitId,
            journal.CurrencyCode, journal.BaseTotalDebit, entries.Select(e => e.LedgerAccountId).Distinct().ToList(), journal.ReversalOfJournalId, journal.SourceModule,
            journal.SourceDocumentType, journal.SourceDocumentId) { OrganizationId = journal.OrganizationId, UserId = ws.Actor });

        // Ledger feed for the Reporting service (Phase 3): the GL rows themselves, in the same transaction. A reversal carries
        // the reversed journal's type, so the reversal of a Closing or Opening journal keeps that journal class.
        var reversalOfType = journal.ReversalOfJournalId is { } reversedId ? (await ws.Repository.FindAsync(reversedId, cancellationToken))?.JournalType : null;
        // Phase 3 C5 (E-C5-2): a voucher's bank / cash account travels as its ledger account (Reporting names ledger accounts).
        var bankIds = new[] { journal.BankAccountId, journal.CounterBankAccountId }.OfType<Guid>().Distinct().ToList();
        var banks = bankIds.Count == 0 ? null : await bankAccounts.GetManyAsync(journal.OrganizationId, bankIds, cancellationToken);
        Guid? BankLedger(Guid? id) => id is { } b && banks is not null && banks.TryGetValue(b, out var bank) ? bank.LedgerAccountId : null;
        foreach (var chunk in LedgerFeedEvents.For(journal, entries, reversalOfType, ledgerFeed.Value.ChunkSize, ws.Actor, BankLedger(journal.BankAccountId), BankLedger(journal.CounterBankAccountId)))
        {
            await publisher.PublishAsync(chunk);
        }

        await audit.RecordAsync(JournalRules.Audit("accounts.journal.posted", journal, $"Journal {journal.DraftNumber} posted as {number} ({journal.BaseTotalDebit} {journal.CurrencyCode}).",
            new Dictionary<string, object?> { ["status"] = JournalStatuses.Approved },
            new Dictionary<string, object?> { ["status"] = JournalStatuses.Posted, ["number"] = number, ["periodId"] = period.PeriodId, ["glEntries"] = entries.Count }), cancellationToken);
        return number;
    }

    /// <summary>Before marking a journal Reversed: its open items stop being open (refused while allocations are active).</summary>
    public Task MarkOpenItemsReversedAsync(Guid journalId, CancellationToken cancellationToken) => openItems.MarkReversedAsync(journalId, cancellationToken);
}

/// <summary>Number format per journal type (Phase2B_Overview.md §4.1).</summary>
public static class NumberFormats
{
    public static string For(string journalType, PostingSettings settings) => journalType switch
    {
        JournalTypes.General => settings.JournalFormat,
        JournalTypes.Reversal => settings.ReversalFormat,
        _ => settings.VoucherFormat,
    };

    /// <summary>The <c>{TYPE}</c> token of each journal type.</summary>
    public static string TypeToken(string journalType) => journalType switch
    {
        JournalTypes.Reversal => "RV",
        JournalTypes.Receipt => "RCV",
        JournalTypes.Payment => "PAY",
        JournalTypes.Contra => "CON",
        JournalTypes.Opening => "OB",
        JournalTypes.Closing => "CL",
        JournalTypes.Auto => "AJ",
        _ => "JV",
    };
}

/// <summary>Stored results and the segregation-of-duties check shared by post and reverse.</summary>
public static class PostingRules
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task<PostingResultDto?> StoredAsync(IPostingStore store, Guid journalId, string action, CancellationToken cancellationToken) =>
        await store.FindRequestAsync(journalId, action, cancellationToken) is { } done ? JsonSerializer.Deserialize<PostingResultDto>(done.Result, Json) : null;

    public static PostingRequest Record(PostingResultDto result, string action, string? key, JournalWorkspace ws) =>
        PostingRequest.Completed(result.JournalId, action, key, JsonSerializer.Serialize(result, Json), ws.Actor, ws.Now);

    /// <summary>
    /// Second line of defence (plan §6.4): with independent approval required, the initiator may not post (403) and an
    /// approval by the initiator is a violation (409). Both are audited as security events before the request fails.
    /// </summary>
    public static async Task EnsureSegregationAsync(Journal journal, JournalWorkspace ws, CancellationToken cancellationToken)
    {
        if (!journal.IndependentApprovalRequired)
        {
            return;
        }

        if (journal.SubmittedByUserId is { } initiator && ws.ActorId == initiator)
        {
            await DenyAsync(journal, ws, "The submitter tried to post a journal that needed independent approval.", cancellationToken);
            throw new ForbiddenAccessException("You submitted this journal; another user must post it.", PostingErrors.InitiatorCannotPost);
        }

        if (journal.SubmittedByUserId is { } submitter && journal.ApprovedByUserIds.Contains(submitter))
        {
            await DenyAsync(journal, ws, "The journal was approved by its submitter although independent approval was required.", cancellationToken);
            throw new ConflictException(PostingErrors.SodViolation, "The journal was approved by its submitter although independent approval was required; it cannot be posted.");
        }
    }

    private static async Task DenyAsync(Journal journal, JournalWorkspace ws, string summary, CancellationToken cancellationToken)
    {
        await ws.Audit.RecordAsync(new AuditEntry
        {
            Category = AuditCategories.Security,
            Action = "accounts.journal.post-denied",
            Outcome = AuditOutcomes.Denied,
            Summary = $"Journal {journal.DraftNumber}: {summary}",
            EntityType = "Journal",
            EntityId = journal.Id.ToString(),
            NewValues = new Dictionary<string, object?> { ["submittedBy"] = journal.SubmittedByUserId, ["approvedBy"] = journal.ApprovedByUserIds },
        }, cancellationToken);
        await ws.UnitOfWork.SaveChangesAsync(cancellationToken);
    }
}

public static class PostJournalHandler
{
    public static async Task<PostingResultDto> Handle(PostJournal command, JournalWorkspace ws, IPostingStore store, IPostingSettings settings, PostingRoutine routine, CancellationToken cancellationToken)
    {
        var company = await ws.Guard.RequireActiveCompanyAsync(cancellationToken);
        if (await PostingRules.StoredAsync(store, command.Id, PostingActions.Post, cancellationToken) is { } stored)
        {
            return stored;
        }

        var journal = await JournalRules.RequireAsync(ws.Repository, company.Id, command.Id, cancellationToken);
        if (journal.Status != JournalStatuses.Approved
            && await PostingRules.StoredAsync(store, command.Id, PostingActions.Post, cancellationToken) is { } justPosted)
        {
            // A concurrent post committed between the first check and this read: return its stored result, not 409.
            return justPosted;
        }

        EnsureApproved(journal);
        await PostingRules.EnsureSegregationAsync(journal, ws, cancellationToken);
        var config = await settings.GetAsync(company.Id, cancellationToken);
        await using var transaction = await store.BeginAsync(cancellationToken);
        if (!await transaction.LockJournalAsync(company.Id, journal.Id, cancellationToken))
        {
            throw new NotFoundException("Journal", command.Id);
        }

        // A concurrent post of the same journal waited on the row lock: return its stored result.
        if (await PostingRules.StoredAsync(store, command.Id, PostingActions.Post, cancellationToken) is { } concurrent)
        {
            return concurrent;
        }

        await ws.Repository.ReloadAsync(journal, cancellationToken);
        EnsureApproved(journal);
        var number = await routine.PostAsync(journal, transaction, config, ws, cancellationToken);
        var result = new PostingResultDto(journal.Id, number, journal.Status, null, null);
        transaction.Add(PostingRules.Record(result, PostingActions.Post, command.IdempotencyKey, ws));
        await ws.UnitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    private static void EnsureApproved(Journal journal)
    {
        if (journal.Status != JournalStatuses.Approved)
        {
            throw new ConflictException(PostingErrors.NotApproved, $"Only approved journals can be posted; this journal is {journal.Status}.");
        }
    }
}

public static class ReverseJournalHandler
{
    public static async Task<PostingResultDto> Handle(
        ReverseJournal command, JournalWorkspace ws, IPostingStore store, IPostingSettings settings, IPeriodLookup periods, PostingRoutine routine,
        IIntegrationEventPublisher publisher, CancellationToken cancellationToken)
    {
        var company = await ws.Guard.RequireActiveCompanyAsync(cancellationToken);
        if (await PostingRules.StoredAsync(store, command.Id, PostingActions.Reverse, cancellationToken) is { } stored)
        {
            return stored;
        }

        var original = await JournalRules.RequireAsync(ws.Repository, company.Id, command.Id, cancellationToken);
        if ((!original.IsReversible || original.RowVersion != command.RowVersion)
            && await PostingRules.StoredAsync(store, command.Id, PostingActions.Reverse, cancellationToken) is { } justReversed)
        {
            // A concurrent reversal committed between the first check and this read: return its stored result, not 409.
            return justReversed;
        }

        EnsureReversible(original);
        if (original.RowVersion != command.RowVersion)
        {
            throw new ConflictException("concurrency_conflict", "The journal was changed by someone else. Reload it and try again.");
        }

        var config = await settings.GetAsync(company.Id, cancellationToken);
        var date = command.ReversalDate ?? (config.ReversalDefaultDate == "today" ? DateOnly.FromDateTime(ws.Now.UtcDateTime) : original.JournalDate);
        var period = await periods.GetPeriodForDateAsync(company.Id, date, cancellationToken)
            ?? throw JournalErrors.Invalid(JournalErrors.PeriodNotFound, "reversalDate", $"No financial year covers {date:yyyy-MM-dd}.");
        if (period.Status != "Open")
        {
            throw JournalErrors.Invalid(JournalErrors.PeriodNotOpen, "reversalDate", $"The period {period.Name} is {period.Status}; choose a reversal date in an Open period.");
        }

        await using var transaction = await store.BeginAsync(cancellationToken);
        if (!await transaction.LockJournalAsync(company.Id, original.Id, cancellationToken))
        {
            throw new NotFoundException("Journal", command.Id);
        }

        if (await PostingRules.StoredAsync(store, command.Id, PostingActions.Reverse, cancellationToken) is { } concurrent)
        {
            return concurrent;
        }

        await ws.Repository.ReloadAsync(original, cancellationToken);
        EnsureReversible(original);
        var result = await ReverseAsync(original, date, period, command, transaction, config, routine, publisher, ws, cancellationToken);
        await ws.UnitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    private static async Task<PostingResultDto> ReverseAsync(
        Journal original, DateOnly date, PeriodFacts period, ReverseJournal command, IPostingTransaction transaction, PostingSettings config, PostingRoutine routine,
        IIntegrationEventPublisher publisher, JournalWorkspace ws, CancellationToken cancellationToken)
    {
        var narration = string.IsNullOrWhiteSpace(command.Narration) ? $"Reversal of {original.Number}" : command.Narration.Trim();
        var reversal = Journal.CreateReversal(original, await ws.Repository.NextDraftNumberAsync(cancellationToken), date, narration);
        ws.Repository.Add(reversal);
        ws.Repository.Add(reversal.Created(ws.Actor, ws.Now));
        await transaction.FlushAsync(cancellationToken); // lines are accepted only while the reversal is a draft
        ws.Repository.Add(reversal.ApproveReversal(period.PeriodId, period.YearId, ws.Actor, ws.ActorId, ws.Now));
        var number = await routine.PostAsync(reversal, transaction, config, ws, cancellationToken);
        await routine.MarkOpenItemsReversedAsync(original.Id, cancellationToken);
        ws.Repository.Add(original.MarkReversed(reversal.Id, number, ws.Actor, ws.Now));
        await publisher.PublishAsync(new JournalReversedV1(original.Id, original.Number!, reversal.Id, number, date) { OrganizationId = original.OrganizationId, UserId = ws.Actor });
        await ws.Audit.RecordAsync(JournalRules.Audit("accounts.journal.reversed", original, $"Journal {original.Number} reversed by {number}.",
            new Dictionary<string, object?> { ["status"] = JournalStatuses.Posted },
            new Dictionary<string, object?> { ["status"] = JournalStatuses.Reversed, ["reversalJournalId"] = reversal.Id, ["reversalNumber"] = number, ["reversalDate"] = date.ToString("yyyy-MM-dd") }), cancellationToken);
        var result = new PostingResultDto(original.Id, original.Number!, original.Status, reversal.Id, number);
        transaction.Add(PostingRules.Record(result, PostingActions.Reverse, command.IdempotencyKey, ws));
        return result;
    }

    private static void EnsureReversible(Journal journal)
    {
        if (journal.JournalType == JournalTypes.Closing)
        {
            throw new ConflictException(PostingErrors.ClosingNotReversible, "A closing journal is reversed only by re-opening its financial year.");
        }

        if (!journal.IsReversible)
        {
            throw new ConflictException(PostingErrors.NotReversible, journal.JournalType == JournalTypes.Reversal
                ? "A reversal cannot be reversed; correct it with a new journal."
                : $"Only posted journals that are not reversed yet can be reversed; this journal is {journal.Status}.");
        }
    }
}

public static class GetJournalGlEntriesHandler
{
    public static async Task<IReadOnlyList<GlEntryDto>> Handle(GetJournalGlEntries query, JournalWorkspace ws, IPostingStore store, IUserNameResolver users, CancellationToken cancellationToken)
    {
        var company = await ws.Guard.RequireCompanyAsync(cancellationToken);
        await JournalRules.RequireAsync(ws.Repository, company.Id, query.Id, cancellationToken);
        var entries = await store.ListEntriesAsync(company.Id, query.Id, cancellationToken);
        var people = await users.ResolveAsync(company.Id, entries.Select(e => e.CreatedBy), cancellationToken);
        return entries
            .Select(e => new GlEntryDto(e.LineNo, e.JournalNumber, e.LedgerAccountId, e.OrganizationUnitId, e.PeriodId, e.PostingDate, e.Debit, e.Credit, e.BaseDebit, e.BaseCredit,
                e.Description, e.CreatedAt, e.CreatedBy, people.NameOf(e.CreatedBy)))
            .ToList();
    }
}

/// <summary>Defaults of the reverse dialog: date from <c>accounts.reversal.default-date</c>, its period and the narration.</summary>
public sealed record GetReversalDefaults(Guid Id);

/// <param name="ReversalDate">Proposed date (original journal date or today, per the company setting).</param>
/// <param name="DateRule"><c>original</c> or <c>today</c>.</param>
/// <param name="Narration">Default narration "Reversal of {number}".</param>
/// <param name="PeriodFound">Whether a financial year covers the date.</param>
/// <param name="PeriodName">Period of the date.</param>
/// <param name="PeriodStatus">Its status; the reversal needs Open.</param>
public sealed record ReversalDefaultsDto(DateOnly ReversalDate, string DateRule, string Narration, bool PeriodFound, string? PeriodName, string? PeriodStatus);

public static class GetReversalDefaultsHandler
{
    public static async Task<ReversalDefaultsDto> Handle(GetReversalDefaults query, JournalWorkspace ws, IPostingSettings settings, IPeriodLookup periods, CancellationToken cancellationToken)
    {
        var company = await ws.Guard.RequireCompanyAsync(cancellationToken);
        var journal = await JournalRules.RequireAsync(ws.Repository, company.Id, query.Id, cancellationToken);
        var config = await settings.GetAsync(company.Id, cancellationToken);
        var rule = config.ReversalDefaultDate == "today" ? "today" : "original";
        var date = rule == "today" ? DateOnly.FromDateTime(ws.Now.UtcDateTime) : journal.JournalDate;
        var period = await periods.GetPeriodForDateAsync(company.Id, date, cancellationToken);
        return new ReversalDefaultsDto(date, rule, $"Reversal of {journal.Number ?? journal.DraftNumber}", period is not null, period?.Name, period?.Status);
    }
}
