using System.Globalization;
using Grpc.Core;
using Grpc.Net.ClientFactory;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.Protos.Accounts.V1;
using Nexora.Contracts.Protos.Inventory.V1;
using Nexora.Contracts.Protos.Operations.V1;
using Nexora.Contracts.Protos.Purchasing.V1;
using Nexora.Contracts.Protos.Sales.V1;
using Nexora.Reporting.Application.Companies;
using Nexora.Reporting.Application.Operational;

namespace Nexora.Reporting.Infrastructure.Sync;

/// <summary>
/// The read sources of an operational reconciliation run (OperationalAccountingEvents.md §4.3), called with the Reporting
/// service token. Sales, Purchasing and Inventory are named <c>AccountingSourceLedger</c> clients (one per module address);
/// a module whose address is not configured, or any source that does not answer, throws
/// <see cref="DependencyUnavailableException"/> naming the service, which fails the run (OR-R5). Pages are read to the end here.
/// </summary>
public sealed class GrpcOperationalSources(
    GrpcClientFactory clients, LedgerFeed.LedgerFeedClient ledger, MappingResolver.MappingResolverClient mapping, IServiceTokenProvider tokens, IOptions<ReportingOptions> options)
    : IOperationalSources
{
    /// <summary>Named clients of <see cref="AccountingSourceLedger.AccountingSourceLedgerClient"/> (also the service names in messages).</summary>
    public static string ClientName(string module) => $"source-ledger-{module.ToLowerInvariant()}";

    public async Task<SourceEventSet> SourceEventsAsync(string module, Guid organizationId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var client = SourceClient(module);
        var events = new List<SourceEventFact>();
        var withoutEvent = new List<DocumentWithoutEventFact>();
        var afterId = string.Empty;
        while (true)
        {
            var request = new ListSourceEventsRequest { OrganizationId = organizationId.ToString(), From = Iso(from), To = Iso(to), AfterId = afterId, Limit = PageSize };
            var reply = await CallAsync(module, (h, d) => client.ListEventsAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
            events.AddRange(reply.Events.Select(ToFact));
            withoutEvent.AddRange(reply.DocumentsWithoutEvent.Select(w => new DocumentWithoutEventFact(w.DocumentType, w.DocumentId, Empty(w.DocumentNumber), OptionalDate(w.DocumentDate), w.AccountingStatus)));
            if (!reply.HasMore || string.IsNullOrEmpty(reply.LastId))
            {
                return new SourceEventSet(events, withoutEvent);
            }

            afterId = reply.LastId;
        }
    }

    public async Task<IReadOnlyList<SourceEventFact>> SourceEventsByIdsAsync(string module, Guid organizationId, IReadOnlyCollection<Guid> eventIds, CancellationToken cancellationToken)
    {
        if (eventIds.Count == 0)
        {
            return [];
        }

        var client = SourceClient(module);
        var request = new ListSourceEventsRequest { OrganizationId = organizationId.ToString(), Limit = PageSize };
        request.EventIds.AddRange(eventIds.Select(i => i.ToString()));
        var reply = await CallAsync(module, (h, d) => client.ListEventsAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
        return reply.Events.Select(ToFact).ToList();
    }

    public async Task<IReadOnlyList<StockLegFact>> StockLegsAsync(string module, Guid organizationId, DateTimeOffset olderThan, CancellationToken cancellationToken)
    {
        var client = SourceClient(module);
        var request = new ListStockLegsRequest { OrganizationId = organizationId.ToString(), OlderThan = olderThan.UtcDateTime.ToString("O", CultureInfo.InvariantCulture) };
        var reply = await CallAsync(module, (h, d) => client.ListStockLegsAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
        return reply.Legs.Select(l => new StockLegFact(l.DocumentType, l.DocumentId, Empty(l.DocumentNumber), OptionalDate(l.DocumentDate), l.StockStatus, Empty(l.Message), OptionalTime(l.PostedAt))).ToList();
    }

    public async Task<EngineEventSet> EngineEventsAsync(Guid organizationId, IReadOnlyCollection<string> modules, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var events = new List<EngineEventFact>();
        var duplicates = new List<DuplicateJournalFact>();
        var afterId = string.Empty;
        while (true)
        {
            var request = new GetSourceEventsRequest { OrganizationId = organizationId.ToString(), From = Iso(from), To = Iso(to), AfterId = afterId, Limit = PageSize };
            request.SourceModules.AddRange(modules);
            var reply = await CallAsync(Engine, (h, d) => ledger.GetSourceEventsAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
            events.AddRange(reply.Events.Select(ToFact));
            duplicates.AddRange(reply.Duplicates.Select(x => new DuplicateJournalFact(x.SourceModule, x.SourceDocumentType, x.SourceDocumentId, x.EventCode,
                x.JournalIds.Select(Guid.Parse).ToList(), x.JournalNumbers.ToList())));
            if (!reply.HasMore || string.IsNullOrEmpty(reply.LastId))
            {
                return new EngineEventSet(events, duplicates);
            }

            afterId = reply.LastId;
        }
    }

    public async Task<IReadOnlyList<EngineEventFact>> EngineEventsByIdsAsync(Guid organizationId, IReadOnlyCollection<Guid> eventIds, CancellationToken cancellationToken)
    {
        if (eventIds.Count == 0)
        {
            return [];
        }

        var request = new GetSourceEventsRequest { OrganizationId = organizationId.ToString(), Limit = PageSize };
        request.SourceEventIds.AddRange(eventIds.Select(i => i.ToString()));
        var reply = await CallAsync(Engine, (h, d) => ledger.GetSourceEventsAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
        return reply.Events.Select(ToFact).ToList();
    }

    public async Task<IReadOnlyDictionary<Guid, AccountBalanceFact>> AccountBalancesAsync(Guid organizationId, IReadOnlyCollection<Guid> accountIds, CancellationToken cancellationToken)
    {
        if (accountIds.Count == 0)
        {
            return new Dictionary<Guid, AccountBalanceFact>();
        }

        var request = new GetAccountBalancesRequest { OrganizationId = organizationId.ToString() };
        request.LedgerAccountIds.AddRange(accountIds.Select(i => i.ToString()));
        var reply = await CallAsync(Engine, (h, d) => ledger.GetAccountBalancesAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
        return reply.Balances.Select(b => new AccountBalanceFact(Guid.Parse(b.LedgerAccountId), Amount(b.DebitTotal), Amount(b.CreditTotal))).ToDictionary(b => b.LedgerAccountId);
    }

    public async Task<IReadOnlyList<OpenItemCheckFact>> VerifyOpenItemsAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var reply = await CallAsync(Engine, (h, d) => ledger.VerifyOpenItemsAsync(new VerifyOpenItemsRequest { OrganizationId = organizationId.ToString() }, h, d, cancellationToken).ResponseAsync, cancellationToken);
        return reply.Accounts.Select(a => new OpenItemCheckFact(Guid.Parse(a.LedgerAccountId), Amount(a.PartyLinesBalance), Amount(a.OpenItemsBalance), Amount(a.UnassignedBalance))).ToList();
    }

    public async Task<StockTotalsFact> StockTotalsAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var client = clients.CreateClient<StockValuation.StockValuationClient>(Configured(SourceModules.Inventory, "stock-valuation"));
        var reply = await CallAsync(SourceModules.Inventory, (h, d) => client.GetTotalsAsync(new GetStockTotalsRequest { OrganizationId = organizationId.ToString() }, h, d, cancellationToken).ResponseAsync, cancellationToken);
        static List<StockSplitFact> Rows(IEnumerable<StockValueRow> rows) => rows.Select(r => new StockSplitFact(r.Key, r.Name, Amount(r.Value))).ToList();
        return new StockTotalsFact(Amount(reply.Total), Rows(reply.ByLocationType), Rows(reply.ByCategory), reply.Pieces, reply.Lots);
    }

    public async Task<JobWorkFact> JobWorkAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var client = clients.CreateClient<JobWorkLedger.JobWorkLedgerClient>(Configured(SourceModules.Purchasing, "job-work-ledger"));
        var reply = await CallAsync(SourceModules.Purchasing, (h, d) => client.GetBalancesAsync(new GetJobWorkBalancesRequest { OrganizationId = organizationId.ToString() }, h, d, cancellationToken).ResponseAsync, cancellationToken);
        return new JobWorkFact(Amount(reply.OwedValueTotal),
            reply.Karigars.Select(k => new KarigarChargeFact(Guid.Parse(k.PartyId), Empty(k.PartyCode), Empty(k.PartyName), Amount(k.Accrued), Amount(k.Billed))).ToList());
    }

    public async Task<CustomerMetalFact> CustomerMetalAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var client = clients.CreateClient<CustomerMetalLedger.CustomerMetalLedgerClient>(Configured(SourceModules.Sales, "customer-metal-ledger"));
        var reply = await CallAsync(SourceModules.Sales, (h, d) => client.GetBalancesAsync(new GetCustomerMetalBalancesRequest { OrganizationId = organizationId.ToString() }, h, d, cancellationToken).ResponseAsync, cancellationToken);
        // Without the activity answer (Sales older than Reporting) check C cannot decide "not applicable": the run fails as for any source outage.
        return reply.HasHasActivity
            ? new CustomerMetalFact(Amount(reply.CarriedValueTotal), reply.HasActivity)
            : throw new DependencyUnavailableException("Sales did not report old-gold activity (restart Sales before Reporting).");
    }

    public async Task<IReadOnlyList<SlotTargetsFact>> TargetsAsync(Guid organizationId, IReadOnlyList<OperationalSlot> slots, CancellationToken cancellationToken)
    {
        var request = new ListTargetsRequest { OrganizationId = organizationId.ToString() };
        request.Slots.AddRange(slots.Select(s => new MappingSlot { EventCode = s.EventCode, Component = s.Component, Side = s.Side }));
        var reply = await CallAsync("Accounting Configuration", (h, d) => mapping.ListTargetsAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
        return reply.Slots.Select(s => new SlotTargetsFact(new OperationalSlot(s.Slot.EventCode, s.Slot.Component, s.Slot.Side),
            s.Accounts.Select(a => new SlotAccountFact(Guid.Parse(a.LedgerAccountId), Empty(a.AccountCode), a.Active)).ToList())).ToList();
    }

    private const string Engine = "Accounting Engine";

    private int PageSize => Math.Clamp(options.Value.FeedPageSize, 1, 5000);

    private AccountingSourceLedger.AccountingSourceLedgerClient SourceClient(string module) =>
        clients.CreateClient<AccountingSourceLedger.AccountingSourceLedgerClient>(Configured(module, ClientName(module)));

    /// <summary>The client name when the module's address is configured; otherwise the run fails as unavailable (OR-R5).</summary>
    private string Configured(string module, string name)
    {
        var address = module switch
        {
            SourceModules.Sales => options.Value.SalesAddress,
            SourceModules.Purchasing => options.Value.PurchasingAddress,
            SourceModules.Inventory => options.Value.InventoryAddress,
            _ => throw new ArgumentOutOfRangeException(nameof(module), module, "Unknown source module."),
        };
        return Uri.TryCreate(address, UriKind.Absolute, out _)
            ? name
            : throw new DependencyUnavailableException($"{module} is not configured for Reporting ('{ReportingOptions.SectionName}:{module}Address').");
    }

    private async Task<TReply> CallAsync<TReply>(string service, Func<Metadata, DateTime, Task<TReply>> call, CancellationToken cancellationToken)
    {
        var token = await tokens.GetTokenAsync(cancellationToken);
        try
        {
            return await call(new Metadata { { "Authorization", $"Bearer {token}" } }, DateTime.UtcNow.AddSeconds(options.Value.CallTimeoutSeconds));
        }
        catch (RpcException ex)
        {
            throw new DependencyUnavailableException($"{service} did not answer ({ex.StatusCode}).", ex);
        }
    }

    private static SourceEventFact ToFact(SourceEvent e) => new(
        Guid.Parse(e.EventId), e.EventCode, e.DocumentType, Empty(e.DocumentId), Empty(e.DocumentNumber), OptionalDate(e.DocumentDate), e.Status, OptionalId(e.JournalId),
        Empty(e.JournalNumber), Empty(e.ReasonCode), Empty(e.Message), OptionalTime(e.PublishedAt));

    private static EngineEventFact ToFact(ProcessedSourceEvent e) => new(
        Guid.Parse(e.SourceEventId), e.EventCode, e.SourceModule, e.SourceDocumentType, e.SourceDocumentId, OptionalDate(e.DocumentDate), e.Outcome, OptionalId(e.JournalId),
        Empty(e.JournalNumber), Empty(e.ExceptionStatus), Empty(e.ExceptionReason), e.JournalReversed);

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static decimal Amount(string value) => string.IsNullOrEmpty(value) ? 0m : decimal.Parse(value, NumberStyles.Number, CultureInfo.InvariantCulture);

    private static Guid? OptionalId(string value) => Guid.TryParse(value, out var id) && id != Guid.Empty ? id : null;

    private static string? Empty(string value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static DateOnly? OptionalDate(string value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    private static DateTimeOffset? OptionalTime(string value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time) ? time : null;
}
