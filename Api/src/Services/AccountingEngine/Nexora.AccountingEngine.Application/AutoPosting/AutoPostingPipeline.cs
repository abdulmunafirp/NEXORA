using FluentValidation;
using Microsoft.Extensions.Options;
using Nexora.AccountingEngine.Application.Banking;
using Nexora.AccountingEngine.Application.Journals;
using Nexora.AccountingEngine.Application.Organizations;
using Nexora.AccountingEngine.Application.Parties;
using Nexora.AccountingEngine.Application.Posting;
using Nexora.AccountingEngine.Domain.Journals;
using Nexora.AccountingEngine.Domain.Parties;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents.Accounting;

namespace Nexora.AccountingEngine.Application.AutoPosting;

/// <summary>
/// The posting of one accounting event (AccountingEventMapping.md §1.4 steps 3–5): resolve the mapping, substitute the
/// roles (party control account, bank account's ledger account), check party and bank account, then post an Auto journal
/// at once in one transaction with the idempotency row. Business problems surface as <see cref="PostingFailure"/>
/// (nothing is written); a dependency outage stays a <see cref="DependencyUnavailableException"/> (retried).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class AutoPostingPipeline(
    IEventMappingResolver resolver, IPartyRepository parties, IBankAccountRepository banks, AccountingOrganizationResolver organizations, IPeriodLookup periods,
    IPostingStore store, IPostingSettings settings, PostingRoutine routine, JournalWorkspace ws, IAutoPostingRepository repository, IIntegrationEventPublisher publisher,
    EventAllocations allocations)
{
    /// <summary>Posts the event; <paramref name="beforeSave"/> adds changes of the caller to the same transaction (e.g. the reprocessed exception).</summary>
    public async Task<(Guid JournalId, string Number)> PostAsync(AccountingEventPayload payload, Func<Guid, Task> beforeSave, CancellationToken cancellationToken)
    {
        EnsureValid(payload);
        ws.ActAs(AutoPostingOptions.SystemActor);
        var company = await organizations.FindAsync(payload.OrganizationId, cancellationToken);
        if (company is not { IsFinancialEntity: true, Active: true } || company.BaseCurrencyCode is null)
        {
            throw new PostingFailure(PostingReasons.PayloadInvalid, "The event's organisation is not an active company with a base currency.");
        }

        var lines = await LinesAsync(payload, cancellationToken);
        var config = await settings.GetAsync(company.Id, cancellationToken);
        await using var transaction = await store.BeginAsync(cancellationToken);
        try
        {
            var journal = await DraftAsync(payload, company.BaseCurrencyCode, lines, transaction, cancellationToken);
            var requests = (payload.Allocations ?? []).Select(a => new EventAllocationInput(a.DocumentRef, a.Amount)).ToList();
            var number = await routine.PostAsync(journal, transaction, config, ws, cancellationToken, afterOpenItems: requests.Count == 0 && !payload.SettleOwnItems ? null
                : created => SettleAsync(payload, journal, created, requests, cancellationToken), partyItemKind: payload.PartyItemKind);
            await beforeSave(journal.Id);
            await publisher.PublishAsync(new AccountingPostingCompletedV1(payload.EventId, payload.Document.SourceDocumentId, journal.Id, number) { OrganizationId = company.Id, UserId = ws.Actor });
            await ws.UnitOfWork.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return (journal.Id, number);
        }
        catch (Exception ex) when (ex is ValidationException or ConflictException or DomainException)
        {
            throw Failure(ex);
        }
        catch (DataScopeDeniedException)
        {
            // A reprocess runs in the user's data scope: an open item to settle outside it is a posting failure, not a retry (C6, F5).
            throw new PostingFailure(AllocationErrors.OutOfScope, "An open item this event settles lies outside your branches; ask a user with access to reprocess it.");
        }
    }

    /// <summary>
    /// The event's own party items settled against each other first (<see cref="AccountingEventPayload.SettleOwnItems"/>, C9), then the
    /// allocations by document ref against what is still open.
    /// </summary>
    private async Task SettleAsync(AccountingEventPayload payload, Journal journal, IReadOnlyList<OpenItem> created, IReadOnlyList<EventAllocationInput> requests, CancellationToken cancellationToken)
    {
        var open = payload.SettleOwnItems ? await allocations.SettleOwnAsync(journal, created, cancellationToken) : created;
        if (requests.Count > 0)
        {
            await allocations.ApplyAsync(journal, open, requests, payload.AllocationMode != AllocationModes.UpToOpen, cancellationToken);
        }
    }

    /// <summary>
    /// Organisation, document and non-negative amounts are required (first delivery and reprocess alike, so a stored
    /// invalid payload never reaches the database).
    /// </summary>
    private static void EnsureValid(AccountingEventPayload payload)
    {
        var d = payload.Document;
        if (payload.OrganizationId == Guid.Empty || d is null || d.OrganizationUnitId == Guid.Empty || string.IsNullOrWhiteSpace(d.SourceDocumentId) || string.IsNullOrWhiteSpace(d.DocumentNumber)
            || payload.Components.Values.Any(v => v < 0) || payload.Components.Values.All(v => v == 0) || (payload.Lines?.Any(l => l.Amount < 0 || string.IsNullOrWhiteSpace(l.Component)) ?? false))
        {
            throw new PostingFailure(PostingReasons.PayloadInvalid, "The event lacks its organisation, document or amounts (amounts must be zero or positive, at least one positive).");
        }
    }

    /// <summary>The Auto journal as a draft (lines are written while it is a draft), approved for the period of the document date.</summary>
    private async Task<Journal> DraftAsync(AccountingEventPayload payload, string currency, IReadOnlyList<JournalLineInput> lines, IPostingTransaction transaction, CancellationToken cancellationToken)
    {
        var d = payload.Document;
        var narration = string.IsNullOrWhiteSpace(d.Narration) ? $"{payload.EventCode} {d.DocumentNumber}" : d.Narration.Trim();
        var journal = Journal.CreateAuto(payload.OrganizationId, await ws.Repository.NextDraftNumberAsync(cancellationToken), currency, new JournalDraft(d.DocumentDate, d.OrganizationUnitId, narration, lines),
            d.SourceModule, d.SourceDocumentType, d.SourceDocumentId, payload.EventId);
        ws.Repository.Add(journal);
        ws.Repository.Add(journal.Created(ws.Actor, ws.Now));
        await transaction.FlushAsync(cancellationToken);
        var period = await periods.GetPeriodForDateAsync(payload.OrganizationId, d.DocumentDate, cancellationToken)
            ?? throw new PostingFailure(PostingReasons.PeriodNotFound, $"No financial year covers {d.DocumentDate:yyyy-MM-dd}.");
        if (period.Status != "Open")
        {
            throw new PostingFailure(PostingReasons.PeriodNotOpen, $"The period {period.Name} is {period.Status}.");
        }

        ws.Repository.Add(journal.ApproveAuto(period.PeriodId, period.YearId, ws.Actor, ws.Now));
        return journal;
    }

    /// <summary>Resolved lines with roles substituted; party lines carry the party and the document reference / dates.</summary>
    private async Task<IReadOnlyList<JournalLineInput>> LinesAsync(AccountingEventPayload payload, CancellationToken cancellationToken)
    {
        var resolution = await resolver.ResolveAsync(payload, cancellationToken);
        if (!resolution.EventKnown || resolution.Problem is { Length: > 0 })
        {
            throw new PostingFailure(resolution.EventKnown ? resolution.Problem! : PostingReasons.PayloadInvalid, resolution.Message ?? "The event could not be resolved.");
        }

        var party = await PartyAsync(payload, resolution, cancellationToken);
        var banks = await BankLedgersAsync(payload, resolution, cancellationToken);
        return resolution.Lines
            .SelectMany(l => l.AccountRole == "BankAccount"
                ? BankShares(payload, l).Select(s => Line(payload, l with { Amount = s.Amount }, party, s.BankAccountId is { } id ? banks.GetValueOrDefault(id) : null))
                : [Line(payload, l, party, null)])
            .ToList();
    }

    /// <summary>
    /// The bank / cash accounts of a resolved <c>BankAccount</c> line (C9, E-C9-3): the event's lines of that component and category split by
    /// their own <see cref="AccountingComponentLine.BankAccountId"/> (else the document's), so a split payment debits each tender's account.
    /// </summary>
    private static IReadOnlyList<(Guid? BankAccountId, decimal Amount)> BankShares(AccountingEventPayload payload, ResolvedEventLine line)
    {
        var shares = (payload.Lines ?? [])
            .Where(l => l.Amount > 0 && l.Component == line.Component && string.Equals(Category(l.ItemCategory), Category(line.ItemCategory), StringComparison.OrdinalIgnoreCase))
            .GroupBy(l => l.BankAccountId ?? payload.Document.BankAccountId)
            .Select(g => (BankAccountId: g.Key, Amount: g.Sum(l => l.Amount)))
            .ToList();
        return shares.Count > 0 && shares.Sum(s => s.Amount) == line.Amount ? shares : [(payload.Document.BankAccountId, line.Amount)];
    }

    private static string? Category(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static JournalLineInput Line(AccountingEventPayload payload, ResolvedEventLine line, Party? party, Guid? bankLedger)
    {
        if (line.AccountSource == "Fixed" && (!line.AccountActive || !line.AccountPostingAllowed))
        {
            throw new PostingFailure(line.AccountActive ? PostingReasons.AccountNotPostable : PostingReasons.AccountInactive, $"The mapped account of {line.Component} {line.Side} is {(line.AccountActive ? "not open for postings" : "inactive")}.");
        }

        var account = line.AccountRole switch
        {
            "PartyControl" => (payload.IsCustomerEvent ? party?.ReceivableAccountId : party?.PayableAccountId) ?? throw new PostingFailure(PostingReasons.PartyTypeMismatch, "The party has no control account for this event."),
            "BankAccount" => bankLedger ?? throw new PostingFailure(PostingReasons.BankAccountUnknown, "The event names no bank account."),
            _ => line.LedgerAccountId ?? throw new PostingFailure(PostingReasons.MappingMissing, $"The rule of {line.Component} {line.Side} has no account."),
        };
        var partyLine = line.AccountRole == "PartyControl" || line.ControlKind is ControlKinds.Receivable or ControlKinds.Payable;
        var d = payload.Document;
        return new JournalLineInput(account, d.OrganizationUnitId, line.Side == "Dr" ? line.Amount : 0, line.Side == "Cr" ? line.Amount : 0, line.ItemCategory is null ? $"{line.Component} {d.DocumentNumber}" : $"{line.Component} {line.ItemCategory} {d.DocumentNumber}",
            partyLine ? party?.Id : null, partyLine ? d.DocumentNumber : null, partyLine ? d.DocumentDate : null, partyLine ? d.DueDate : null);
    }

    /// <summary>The event's party (exists, active, of the event's side) when a line needs it.</summary>
    private async Task<Party?> PartyAsync(AccountingEventPayload payload, EventResolution resolution, CancellationToken cancellationToken)
    {
        var needed = resolution.Lines.Any(l => l.AccountRole == "PartyControl" || l.ControlKind is ControlKinds.Receivable or ControlKinds.Payable);
        if (!needed)
        {
            return null;
        }

        var party = payload.Document.PartyId is { } id ? (await parties.GetManyAsync(payload.OrganizationId, [id], cancellationToken)).GetValueOrDefault(id) : null;
        if (party is null)
        {
            throw new PostingFailure(PostingReasons.PartyUnknown, "The event's customer / supplier is not known in this company.");
        }

        if (!party.Active)
        {
            throw new PostingFailure(PostingReasons.PartyInactive, $"Party {party.Code} is inactive.");
        }

        var expected = payload.IsCustomerEvent ? PartyTypes.Customer : PartyTypes.Supplier;
        return party.PartyType == expected || party.PartyType == PartyTypes.Both
            ? party
            : throw new PostingFailure(PostingReasons.PartyTypeMismatch, $"Party {party.Code} is a {party.PartyType}; the event needs a {expected}.");
    }

    /// <summary>Ledger account per bank / cash account the <c>BankAccount</c> lines name; each must exist and be active.</summary>
    private async Task<IReadOnlyDictionary<Guid, Guid>> BankLedgersAsync(AccountingEventPayload payload, EventResolution resolution, CancellationToken cancellationToken)
    {
        var ids = resolution.Lines.Where(l => l.AccountRole == "BankAccount").SelectMany(l => BankShares(payload, l)).Select(s => s.BankAccountId).Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, Guid>();
        }

        if (ids.Any(i => i is null))
        {
            throw new PostingFailure(PostingReasons.BankAccountUnknown, "The event names no bank account.");
        }

        var found = await banks.GetManyAsync(payload.OrganizationId, ids.Select(i => i!.Value).ToList(), cancellationToken);
        return ids.Select(i => found.GetValueOrDefault(i!.Value)).All(a => a is { Active: true })
            ? ids.ToDictionary(i => i!.Value, i => found[i!.Value].LedgerAccountId)
            : throw new PostingFailure(PostingReasons.BankAccountUnknown, "A bank account of the event is unknown or inactive.");
    }

    /// <summary>A rule refused inside the posting (accounts, period, party, balance) as a posting failure with the matching reason.</summary>
    private static PostingFailure Failure(Exception ex)
    {
        var code = ex switch
        {
            ValidationException v => v.Errors.FirstOrDefault()?.ErrorCode,
            ConflictException c => c.Code,
            DomainException d => d.Code,
            _ => null,
        };
        var reason = code switch
        {
            PostingReasons.PeriodNotFound or PostingReasons.PeriodNotOpen or PostingReasons.JournalUnbalanced => code,
            AllocationErrors.TargetMissing or AllocationErrors.ExceedsOpen => code,
            JournalErrors.AccountInvalid => PostingReasons.AccountInactive,
            { } c when c.StartsWith("party.", StringComparison.Ordinal) || c.StartsWith("journal.party", StringComparison.Ordinal) => c.StartsWith("journal.", StringComparison.Ordinal) ? PostingReasons.PartyUnknown : c,
            _ => PostingReasons.PayloadInvalid,
        };
        return new PostingFailure(reason, ex.Message);
    }

    /// <summary>The repository of the pipeline's scope (idempotency rows of the same transaction).</summary>
    public IAutoPostingRepository Repository => repository;
}
