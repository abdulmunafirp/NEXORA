using System.Globalization;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Nexora.AccountingEngine.Application;
using Nexora.AccountingEngine.Application.Ledger;
using Nexora.AccountingEngine.Application.Parties;
using Nexora.AccountingEngine.Application.Posting;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Security;
using Nexora.Contracts.Protos.Accounts.V1;

namespace Nexora.AccountingEngine.Api.Grpc;

/// <summary>
/// gRPC <c>LedgerFeed</c> for the Reporting service (ReportingProjections.md §1.2, P3-Q1): backfill, rebuild and
/// reconciliation read the posted ledger here. **Service clients only** – a user token is refused even for a System
/// Administrator – and the client needs <c>accounts.ledger.feed</c> in its token. Reads run without data scope and filter
/// by the requested company; every call is logged with the client id.
/// </summary>
[Authorize(AuthenticationSchemes = ServiceIdentity.Schemes)]
public sealed class LedgerFeedGrpcService(ILedgerFeedReader reader, IOpenItemRepository openItems, IDataScope dataScope, IOptions<LedgerFeedOptions> options) : LedgerFeed.LedgerFeedBase
{
    public override async Task<GetEntriesReply> GetEntries(GetFeedPageRequest request, ServerCallContext context)
    {
        var (organizationId, afterId, limit) = Page(request);
        var rows = await RunAsync(context, () => reader.GetEntriesAsync(organizationId, afterId, limit + 1, context.CancellationToken));
        var page = rows.Take(limit).ToList();
        var reply = new GetEntriesReply { HasMore = rows.Count > limit, LastId = page.Count > 0 ? page[^1].GlEntryId.ToString() : request.AfterId };
        reply.Entries.AddRange(page.Select(ToFeedEntry));
        return reply;
    }

    public override async Task<GetOpenItemsReply> GetOpenItems(GetFeedPageRequest request, ServerCallContext context)
    {
        var (organizationId, afterId, limit) = Page(request);
        var rows = await RunAsync(context, () => reader.GetOpenItemsAsync(organizationId, afterId, limit + 1, context.CancellationToken));
        var page = rows.Take(limit).ToList();
        var reply = new GetOpenItemsReply { HasMore = rows.Count > limit, LastId = page.Count > 0 ? page[^1].Id.ToString() : request.AfterId };
        reply.Items.AddRange(page.Select(i => new FeedOpenItem
        {
            Id = i.Id.ToString(),
            UnitId = i.UnitId.ToString(),
            PartyId = i.PartyId.ToString(),
            LedgerAccountId = i.LedgerAccountId.ToString(),
            JournalId = i.JournalId.ToString(),
            JournalNumber = i.JournalNumber,
            Kind = i.Kind,
            Side = i.Side,
            DocumentRef = i.DocumentRef ?? string.Empty,
            DocumentDate = Date(i.DocumentDate),
            DueDate = Date(i.DueDate),
            OriginalAmount = Amount(i.OriginalAmount),
            OpenAmount = Amount(i.OpenAmount),
            Status = i.Status,
            Version = i.Version,
        }));
        return reply;
    }

    public override async Task<GetPartiesReply> GetParties(GetPartiesRequest request, ServerCallContext context)
    {
        var organizationId = ParseId(request.OrganizationId, "organization_id");
        var rows = await RunAsync(context, () => reader.GetPartiesAsync(organizationId, context.CancellationToken));
        var reply = new GetPartiesReply();
        reply.Parties.AddRange(rows.Select(p => new FeedParty { Id = p.Id.ToString(), PartyType = p.PartyType, Code = p.Code, Name = p.Name, Category = p.Category ?? string.Empty, Active = p.Active }));
        return reply;
    }

    public override async Task<GetBalancesReply> GetBalances(GetBalancesRequest request, ServerCallContext context)
    {
        var organizationId = ParseId(request.OrganizationId, "organization_id");
        var periods = request.PeriodIds.Select(p => ParseId(p, "period_ids")).ToList();
        var rows = await RunAsync(context, () => reader.GetBalancesAsync(organizationId, periods, context.CancellationToken));
        var reply = new GetBalancesReply();
        reply.Balances.AddRange(rows.Select(b => new FeedBalance
        {
            LedgerAccountId = b.LedgerAccountId.ToString(),
            UnitId = b.UnitId.ToString(),
            PeriodId = b.PeriodId.ToString(),
            DebitTotal = Amount(b.DebitTotal),
            CreditTotal = Amount(b.CreditTotal),
        }));
        return reply;
    }

    /// <summary>Row count and newest posting time of the company (Reporting freshness probe and reconciliation, C2 D1).</summary>
    public override async Task<GetHeadReply> GetHead(GetHeadRequest request, ServerCallContext context)
    {
        var organizationId = ParseId(request.OrganizationId, "organization_id");
        var head = await RunAsync(context, () => reader.GetHeadAsync(organizationId, context.CancellationToken));
        return new GetHeadReply { EntryCount = head.EntryCount, LastPostedAt = head.LastPostedAt?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty };
    }

    /// <summary>
    /// Canonical GL rows for the given ids (C2 remediation: verified rebuild merge). More ids than <c>MaxPageSize</c> are
    /// refused, never truncated – a truncated reply would make the caller discard rows that exist.
    /// </summary>
    public override async Task<GetEntriesByIdsReply> GetEntriesByIds(GetEntriesByIdsRequest request, ServerCallContext context)
    {
        var organizationId = ParseId(request.OrganizationId, "organization_id");
        var max = options.Value.MaxPageSize;
        if (request.GlEntryIds.Count > max)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, $"gl_entry_ids accepts at most {max} ids per request."));
        }

        var ids = request.GlEntryIds.Select(id => ParseId(id, "gl_entry_ids")).ToList();
        var rows = await RunAsync(context, () => reader.GetEntriesByIdsAsync(organizationId, ids, context.CancellationToken));
        var reply = new GetEntriesByIdsReply();
        reply.Entries.AddRange(rows.Select(ToFeedEntry));
        return reply;
    }

    private static FeedEntry ToFeedEntry(FeedEntryRow r) => new()
    {
        GlEntryId = r.GlEntryId.ToString(),
        JournalId = r.JournalId.ToString(),
        JournalNumber = r.JournalNumber,
        JournalType = r.JournalType,
        ReversalOfJournalType = r.ReversalOfJournalType ?? string.Empty,
        ReversalOfJournalId = r.ReversalOfJournalId?.ToString() ?? string.Empty,
        PostingDate = Date(r.PostingDate),
        PeriodId = r.PeriodId.ToString(),
        YearId = r.YearId.ToString(),
        HeaderUnitId = r.HeaderUnitId.ToString(),
        UnitId = r.UnitId.ToString(),
        LedgerAccountId = r.LedgerAccountId.ToString(),
        LineNo = r.LineNo,
        PartyId = r.PartyId?.ToString() ?? string.Empty,
        DocumentRef = r.DocumentRef ?? string.Empty,
        Description = r.Description,
        BaseDebit = Amount(r.BaseDebit),
        BaseCredit = Amount(r.BaseCredit),
        SourceModule = r.SourceModule,
        SourceDocumentType = r.SourceDocumentType ?? string.Empty,
        SourceDocumentId = r.SourceDocumentId ?? string.Empty,
        PostedAt = r.PostedAt.ToString("O", CultureInfo.InvariantCulture),
        PostedByUserId = r.PostedByUserId?.ToString() ?? string.Empty,
        Narration = r.Narration ?? string.Empty,
        VoucherMode = r.VoucherMode ?? string.Empty,
        BankAccountId = r.BankAccountId?.ToString() ?? string.Empty,
        CounterBankAccountId = r.CounterBankAccountId?.ToString() ?? string.Empty,
        InstrumentNo = r.InstrumentNo ?? string.Empty,
        InstrumentDate = r.InstrumentDate is { } d ? Date(d) : string.Empty,
        Payee = r.Payee ?? string.Empty,
        HeaderPartyId = r.HeaderPartyId?.ToString() ?? string.Empty,
    };

    /// <summary>Phase 3 C5 (E-C5-1): the allocation history of the company, paged by id (Reporting rebuild and reconciliation).</summary>
    public override async Task<GetAllocationsReply> GetAllocations(GetFeedPageRequest request, ServerCallContext context)
    {
        var (organizationId, afterId, limit) = Page(request);
        var rows = await RunAsync(context, () => reader.GetAllocationsAsync(organizationId, afterId, limit + 1, context.CancellationToken));
        var page = rows.Take(limit).ToList();
        var reply = new GetAllocationsReply { HasMore = rows.Count > limit, LastId = page.Count > 0 ? page[^1].Id.ToString() : request.AfterId };
        reply.Allocations.AddRange(page.Select(a => new FeedAllocation
        {
            Id = a.Id.ToString(),
            PartyId = a.PartyId.ToString(),
            DebitOpenItemId = a.DebitOpenItemId.ToString(),
            CreditOpenItemId = a.CreditOpenItemId.ToString(),
            Amount = Amount(a.Amount),
            Source = a.Source,
            JournalId = a.JournalId?.ToString() ?? string.Empty,
            AllocatedAt = a.AllocatedAt.ToString("O", CultureInfo.InvariantCulture),
            ReversedAt = a.ReversedAt?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty,
            Version = a.Version,
        }));
        return reply;
    }

    /// <summary>
    /// Phase 4 C11b (E-C11-3): processed accounting events of the source modules (operational reconciliation, check D) – by
    /// window and page, or exactly the given ids. The first window page also carries the duplicate automatic journals.
    /// </summary>
    public override async Task<GetSourceEventsReply> GetSourceEvents(GetSourceEventsRequest request, ServerCallContext context)
    {
        var organizationId = ParseId(request.OrganizationId, "organization_id");
        var max = options.Value.MaxPageSize;
        if (request.SourceEventIds.Count > 0)
        {
            if (request.SourceEventIds.Count > max)
            {
                throw new RpcException(new Status(StatusCode.InvalidArgument, $"source_event_ids accepts at most {max} ids per request."));
            }

            var ids = request.SourceEventIds.Select(id => ParseId(id, "source_event_ids")).ToList();
            var byId = await RunAsync(context, () => reader.GetSourceEventsByIdsAsync(organizationId, ids, context.CancellationToken));
            var idReply = new GetSourceEventsReply { HasMore = false, LastId = string.Empty };
            idReply.Events.AddRange(byId.Select(ToSourceEvent));
            return idReply;
        }

        var (from, to, afterId, limit, modules) = (ParseDate(request.From, "from"), ParseDate(request.To, "to"), OptionalId(request.AfterId), request.Limit <= 0 ? max : Math.Min(request.Limit, max),
            request.SourceModules.ToList());
        var rows = await RunAsync(context, () => reader.GetSourceEventsAsync(organizationId, modules, from, to, afterId, limit + 1, context.CancellationToken));
        var page = rows.Take(limit).ToList();
        var reply = new GetSourceEventsReply { HasMore = rows.Count > limit, LastId = page.Count > 0 ? page[^1].SourceEventId.ToString() : request.AfterId };
        reply.Events.AddRange(page.Select(ToSourceEvent));
        if (afterId is null)
        {
            var duplicates = await RunAsync(context, () => reader.GetDuplicateJournalsAsync(organizationId, modules, from, to, context.CancellationToken));
            reply.Duplicates.AddRange(duplicates.GroupBy(d => (d.SourceModule, d.SourceDocumentType, d.SourceDocumentId, d.EventCode)).Select(g =>
            {
                var duplicate = new DuplicateJournal { SourceModule = g.Key.SourceModule, SourceDocumentType = g.Key.SourceDocumentType, SourceDocumentId = g.Key.SourceDocumentId, EventCode = g.Key.EventCode };
                duplicate.JournalIds.AddRange(g.Select(d => d.JournalId.ToString()));
                duplicate.JournalNumbers.AddRange(g.Select(d => d.JournalNumber));
                return duplicate;
            }));
        }

        return reply;
    }

    /// <summary>Phase 4 C11b: current totals of the requested accounts; an account without GL rows answers zero totals.</summary>
    public override async Task<GetAccountBalancesReply> GetAccountBalances(GetAccountBalancesRequest request, ServerCallContext context)
    {
        var organizationId = ParseId(request.OrganizationId, "organization_id");
        var ids = request.LedgerAccountIds.Select(id => ParseId(id, "ledger_account_ids")).Distinct().ToList();
        var rows = (await RunAsync(context, () => reader.GetAccountBalancesAsync(organizationId, ids, context.CancellationToken))).ToDictionary(r => r.LedgerAccountId);
        var reply = new GetAccountBalancesReply();
        reply.Balances.AddRange(ids.Select(id => new AccountBalance
        {
            LedgerAccountId = id.ToString(),
            DebitTotal = Amount(rows.TryGetValue(id, out var row) ? row.DebitTotal : 0m),
            CreditTotal = Amount(row?.CreditTotal ?? 0m),
        }));
        return reply;
    }

    /// <summary>Phase 4 C11b: the open-item verification of exit X5 (<c>GET open-items/verify</c>) for every account with party lines.</summary>
    public override async Task<VerifyOpenItemsReply> VerifyOpenItems(VerifyOpenItemsRequest request, ServerCallContext context)
    {
        var organizationId = ParseId(request.OrganizationId, "organization_id");
        var rows = await RunAsync(context, () => openItems.VerifyAsync(organizationId, null, context.CancellationToken));
        var reply = new VerifyOpenItemsReply();
        reply.Accounts.AddRange(rows.OrderBy(r => r.LedgerAccountId).Select(r => new OpenItemVerification
        {
            LedgerAccountId = r.LedgerAccountId.ToString(),
            PartyLinesBalance = Amount(r.PartyLinesBalance),
            OpenItemsBalance = Amount(r.OpenItemsBalance),
            UnassignedBalance = Amount(r.UnassignedBalance),
        }));
        return reply;
    }

    private static ProcessedSourceEvent ToSourceEvent(FeedSourceEventRow r) => new()
    {
        SourceEventId = r.SourceEventId.ToString(),
        EventCode = r.EventCode,
        SourceModule = r.SourceModule,
        SourceDocumentType = r.SourceDocumentType,
        SourceDocumentId = r.SourceDocumentId,
        DocumentDate = Date(r.DocumentDate),
        Outcome = r.Outcome,
        JournalId = r.JournalId?.ToString() ?? string.Empty,
        JournalNumber = r.JournalNumber ?? string.Empty,
        JournalReversed = r.JournalReversed,
        ExceptionId = r.ExceptionId?.ToString() ?? string.Empty,
        ExceptionStatus = r.ExceptionStatus ?? string.Empty,
        ExceptionReason = r.ExceptionReason ?? string.Empty,
    };

    private static Guid? OptionalId(string value) => string.IsNullOrEmpty(value) ? null : ParseId(value, "after_id");

    private static DateOnly ParseDate(string value, string field) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : throw new RpcException(new Status(StatusCode.InvalidArgument, $"{field} must be a date (yyyy-MM-dd)."));

    /// <summary>Service clients with <c>accounts.ledger.feed</c> only; the read runs without data scope.</summary>
    private async Task<T> RunAsync<T>(ServerCallContext context, Func<Task<T>> call)
    {
        var http = context.GetHttpContext();
        if (ServiceIdentity.ClientId(http.User) is null)
        {
            throw new RpcException(new Status(StatusCode.PermissionDenied, "The ledger feed is available to service clients only."));
        }

        ServiceIdentity.EnsureServicePermission(http, context.Method, EnginePermissions.LedgerFeed);
        using var unscoped = dataScope.IgnoreDataScope($"service client {ServiceIdentity.ClientId(http.User)}: ledger feed filters by the requested company");
        return await call();
    }

    private (Guid OrganizationId, Guid? AfterId, int Limit) Page(GetFeedPageRequest request)
    {
        var organizationId = ParseId(request.OrganizationId, "organization_id");
        Guid? afterId = string.IsNullOrEmpty(request.AfterId) ? null : ParseId(request.AfterId, "after_id");
        var max = options.Value.MaxPageSize;
        var limit = request.Limit <= 0 ? max : Math.Min(request.Limit, max);
        return (organizationId, afterId, limit);
    }

    private static string Amount(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Date(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static Guid ParseId(string value, string field) =>
        Guid.TryParse(value, out var id) && id != Guid.Empty ? id : throw new RpcException(new Status(StatusCode.InvalidArgument, $"{field} must be a non-empty GUID."));
}
