using System.Globalization;
using Grpc.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.Protos.Accounts.V1;
using Nexora.Contracts.Protos.UserAdmin.V1;
using Nexora.Reporting.Application.Companies;
using Nexora.Reporting.Application.Ledger;
using Nexora.Reporting.Domain.Ledger;
using Nexora.Reporting.Domain.Reference;
using AccountFacts = Nexora.Reporting.Domain.Reference.AccountFacts;

namespace Nexora.Reporting.Infrastructure.Sync;

/// <summary>
/// The accounting services read with the Reporting service's own token (P2B-Q17, client <c>nexora-reporting</c>): used only
/// by the sync worker, which runs in its own scope (gRPC clients are factory-registered singletons, so this class is too).
/// Any failure to answer is transient: <see cref="DependencyUnavailableException"/> leaves the company for a later retry.
/// </summary>
public sealed class GrpcAccountingSource(
    AccountLookup.AccountLookupClient accounts, PeriodService.PeriodServiceClient periods, LedgerFeed.LedgerFeedClient ledger,
    IServiceTokenProvider tokens, IOptions<ReportingOptions> options) : IAccountingSource
{
    public async Task<ChartFacts> GetChartAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var reply = await CallAsync("Accounting Configuration (chart)", (h, d) => accounts.GetChartAsync(new GetChartRequest { OrganizationId = organizationId.ToString() }, h, d, cancellationToken).ResponseAsync, cancellationToken);
        return new ChartFacts(
            reply.Groups.Select(g => new GroupFacts(Guid.Parse(g.Id), organizationId, OptionalId(g.ParentId), g.Code, g.Name, g.AccountTypeCode, g.Path, g.Depth, g.Active)).ToList(),
            reply.Accounts.Select(a => new AccountFacts(Guid.Parse(a.Id), organizationId, Guid.Parse(a.GroupId), a.Code, a.Name, a.AccountTypeCode, a.NormalBalance,
                a.StatementClassificationCode, a.CashFlowCategory, Empty(a.ControlKind), a.IsContra, a.IsPostingAllowed, a.IsOpeningDifference, a.IsRetainedEarnings, a.Active)).ToList(),
            reply.Classifications.Select(c => new ClassificationFacts(c.Code, c.Name, c.AccountTypeCode, c.SortOrder)).ToList());
    }

    public async Task<IReadOnlyList<PeriodListing>> ListPeriodsAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var request = new ListPeriodsRequest { OrganizationId = organizationId.ToString(), From = "1900-01-01", To = "9999-12-31" };
        var reply = await CallAsync("Accounting Configuration (periods)", (h, d) => periods.ListPeriodsAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
        return reply.Periods.Where(p => p.Found).Select(p => new PeriodListing(
            new PeriodFacts(Guid.Parse(p.PeriodId), organizationId, Guid.Parse(p.YearId), p.Number, p.Name, Date(p.StartDate), Date(p.EndDate), p.Status), p.YearCode)).ToList();
    }

    public async Task<IReadOnlyList<PartyFacts>> GetPartiesAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var reply = await CallAsync("Accounting Engine (parties)", (h, d) => ledger.GetPartiesAsync(new GetPartiesRequest { OrganizationId = organizationId.ToString() }, h, d, cancellationToken).ResponseAsync, cancellationToken);
        return reply.Parties.Select(p => new PartyFacts(Guid.Parse(p.Id), organizationId, p.PartyType, p.Code, p.Name, Empty(p.Category), p.Active)).ToList();
    }

    public async Task<FeedPage<LedgerRow>> GetEntriesAsync(Guid organizationId, Guid? afterId, int limit, CancellationToken cancellationToken)
    {
        var request = new GetFeedPageRequest { OrganizationId = organizationId.ToString(), AfterId = afterId?.ToString() ?? string.Empty, Limit = limit };
        var reply = await CallAsync("Accounting Engine (ledger feed)", (h, d) => ledger.GetEntriesAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
        return new FeedPage<LedgerRow>(reply.Entries.Select(ToLedgerRow).ToList(), OptionalId(reply.LastId), reply.HasMore);
    }

    public async Task<IReadOnlyList<LedgerRow>> GetEntriesByIdsAsync(Guid organizationId, IReadOnlyCollection<Guid> glEntryIds, CancellationToken cancellationToken)
    {
        var request = new GetEntriesByIdsRequest { OrganizationId = organizationId.ToString() };
        request.GlEntryIds.AddRange(glEntryIds.Select(id => id.ToString()));
        var reply = await CallAsync("Accounting Engine (ledger verification)", (h, d) => ledger.GetEntriesByIdsAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
        return reply.Entries.Select(ToLedgerRow).ToList();
    }

    private static LedgerRow ToLedgerRow(FeedEntry e) => new(
        Guid.Parse(e.GlEntryId), Guid.Parse(e.UnitId), Guid.Parse(e.LedgerAccountId), Guid.Parse(e.PeriodId), Guid.Parse(e.YearId), Guid.Parse(e.JournalId),
        e.JournalNumber, e.JournalType, JournalClasses.Of(e.JournalType, Empty(e.ReversalOfJournalType)), Date(e.PostingDate), e.LineNo, Guid.Parse(e.HeaderUnitId),
        OptionalId(e.PartyId), Empty(e.DocumentRef), e.Description, Amount(e.BaseDebit), Amount(e.BaseCredit), OptionalId(e.ReversalOfJournalId),
        e.SourceModule, Empty(e.SourceDocumentType), Empty(e.SourceDocumentId), DateTimeOffset.Parse(e.PostedAt, CultureInfo.InvariantCulture), OptionalId(e.PostedByUserId),
        Empty(e.Narration), Empty(e.VoucherMode), OptionalId(e.BankAccountId), OptionalId(e.CounterBankAccountId), Empty(e.InstrumentNo),
        string.IsNullOrEmpty(e.InstrumentDate) ? null : Date(e.InstrumentDate), Empty(e.Payee), OptionalId(e.HeaderPartyId));

    /// <summary>C5 (E-C5-1): the company's allocations, paged by id; dates as UTC calendar dates (Z4).</summary>
    public async Task<FeedPage<AllocationRow>> GetAllocationsAsync(Guid organizationId, Guid? afterId, int limit, CancellationToken cancellationToken)
    {
        var request = new GetFeedPageRequest { OrganizationId = organizationId.ToString(), AfterId = afterId?.ToString() ?? string.Empty, Limit = limit };
        var reply = await CallAsync("Accounting Engine (allocations)", (h, d) => ledger.GetAllocationsAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
        var rows = reply.Allocations.Select(a => new AllocationRow(
            Guid.Parse(a.Id), Guid.Parse(a.PartyId), Guid.Parse(a.DebitOpenItemId), Guid.Parse(a.CreditOpenItemId), Amount(a.Amount), a.Source, OptionalId(a.JournalId),
            UtcDate(a.AllocatedAt)!.Value, UtcDate(a.ReversedAt), a.Version)).ToList();
        return new FeedPage<AllocationRow>(rows, OptionalId(reply.LastId), reply.HasMore);
    }

    private static DateOnly? UtcDate(string value) =>
        string.IsNullOrEmpty(value) ? null : DateOnly.FromDateTime(DateTimeOffset.Parse(value, CultureInfo.InvariantCulture).UtcDateTime);

    public async Task<FeedPage<OpenItemRow>> GetOpenItemsAsync(Guid organizationId, Guid? afterId, int limit, CancellationToken cancellationToken)
    {
        var request = new GetFeedPageRequest { OrganizationId = organizationId.ToString(), AfterId = afterId?.ToString() ?? string.Empty, Limit = limit };
        var reply = await CallAsync("Accounting Engine (open items)", (h, d) => ledger.GetOpenItemsAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
        var rows = reply.Items.Select(i => new OpenItemRow(
            Guid.Parse(i.Id), Guid.Parse(i.UnitId), Guid.Parse(i.PartyId), Guid.Parse(i.LedgerAccountId), Guid.Parse(i.JournalId), i.JournalNumber, i.Kind, i.Side,
            Empty(i.DocumentRef), Date(i.DocumentDate), Date(i.DueDate), Amount(i.OriginalAmount), Amount(i.OpenAmount), i.Status, i.Version)).ToList();
        return new FeedPage<OpenItemRow>(rows, OptionalId(reply.LastId), reply.HasMore);
    }

    public async Task<IReadOnlyList<EngineBalance>> GetBalancesAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var reply = await CallAsync("Accounting Engine (balances)", (h, d) => ledger.GetBalancesAsync(new GetBalancesRequest { OrganizationId = organizationId.ToString() }, h, d, cancellationToken).ResponseAsync, cancellationToken);
        return reply.Balances.Select(b => new EngineBalance(Guid.Parse(b.LedgerAccountId), Guid.Parse(b.UnitId), Guid.Parse(b.PeriodId), Amount(b.DebitTotal), Amount(b.CreditTotal))).ToList();
    }

    public async Task<EngineHead> GetHeadAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var reply = await CallAsync("Accounting Engine (ledger head)", (h, d) => ledger.GetHeadAsync(new GetHeadRequest { OrganizationId = organizationId.ToString() }, h, d, cancellationToken).ResponseAsync, cancellationToken);
        return new EngineHead(reply.EntryCount, string.IsNullOrEmpty(reply.LastPostedAt) ? null : DateTimeOffset.Parse(reply.LastPostedAt, CultureInfo.InvariantCulture));
    }

    private static decimal Amount(string value) => decimal.Parse(value, NumberStyles.Number, CultureInfo.InvariantCulture);

    private async Task<TReply> CallAsync<TReply>(string what, Func<Metadata, DateTime, Task<TReply>> call, CancellationToken cancellationToken)
    {
        var token = await tokens.GetTokenAsync(cancellationToken);
        try
        {
            return await call(new Metadata { { "Authorization", $"Bearer {token}" } }, DateTime.UtcNow.AddSeconds(options.Value.CallTimeoutSeconds));
        }
        catch (RpcException ex)
        {
            throw new DependencyUnavailableException($"{what} did not answer ({ex.StatusCode}); the reporting data will be loaded on the next attempt.", ex);
        }
    }

    private static Guid? OptionalId(string value) => Guid.TryParse(value, out var id) && id != Guid.Empty ? id : null;

    private static string? Empty(string value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static DateOnly Date(string value) => DateOnly.ParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>
/// X13 Plan 3: organisation units from User Administration with the Reporting <b>service</b> token (permission
/// <c>admin.organization.view</c>) – sync worker and reconciliation only. Any failure to answer is transient.
/// </summary>
public sealed class GrpcServiceOrganizationSource(
    OrganizationService.OrganizationServiceClient organizations, IServiceTokenProvider tokens, IOptions<ReportingOptions> options) : IOrganizationSource
{
    public async Task<IReadOnlyList<OrganizationFacts>> GetSubtreeAsync(Guid companyId, CancellationToken cancellationToken)
    {
        var token = await tokens.GetTokenAsync(cancellationToken);
        var headers = new Metadata { { "Authorization", $"Bearer {token}" } };
        try
        {
            var company = await organizations.GetOrganizationAsync(new GetOrganizationRequest { OrganizationId = companyId.ToString() }, headers,
                DateTime.UtcNow.AddSeconds(options.Value.CallTimeoutSeconds), cancellationToken);
            var below = await organizations.GetDescendantsAsync(new GetDescendantsRequest { OrganizationId = companyId.ToString(), IncludeInactive = true }, headers,
                DateTime.UtcNow.AddSeconds(options.Value.CallTimeoutSeconds), cancellationToken);
            return new[] { company }.Concat(below.Units).DistinctBy(u => u.Id).Select(ToFacts).ToList();
        }
        catch (RpcException ex)
        {
            throw new DependencyUnavailableException($"User Administration (organisations) did not answer ({ex.StatusCode}); the organisation re-read will be retried.", ex);
        }
    }

    internal static OrganizationFacts ToFacts(OrganizationReply reply) => new(
        Guid.Parse(reply.Id), Guid.TryParse(reply.ParentId, out var parentId) ? parentId : null, reply.TypeCode, reply.Code, reply.Name, reply.IsFinancialEntity,
        string.IsNullOrWhiteSpace(reply.BaseCurrencyCode) ? null : reply.BaseCurrencyCode, string.IsNullOrWhiteSpace(reply.Path) ? null : reply.Path, reply.Active);
}

/// <summary>
/// Organisation units from User Administration with the caller's bearer token (request scopes only, like the accounting
/// services). The client comes from the request's services: Wolverine's generated handler code cannot construct
/// factory-registered gRPC clients.
/// </summary>
public sealed class GrpcOrganizationDirectory(IHttpContextAccessor httpContextAccessor, IOptions<ReportingOptions> options) : IOrganizationDirectory
{
    public async Task<OrganizationFacts?> FindAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var context = httpContextAccessor.HttpContext ?? throw new ForbiddenAccessException("No authenticated request.");
        var client = context.RequestServices.GetRequiredService<OrganizationService.OrganizationServiceClient>();
        try
        {
            var reply = await client.GetOrganizationAsync(
                new GetOrganizationRequest { OrganizationId = organizationId.ToString() },
                new Metadata { { "Authorization", context.Request.Headers.Authorization.ToString() } },
                DateTime.UtcNow.AddSeconds(options.Value.CallTimeoutSeconds),
                cancellationToken);
            return new OrganizationFacts(Guid.Parse(reply.Id), Guid.TryParse(reply.ParentId, out var parentId) ? parentId : null, reply.TypeCode, reply.Code, reply.Name,
                reply.IsFinancialEntity, string.IsNullOrWhiteSpace(reply.BaseCurrencyCode) ? null : reply.BaseCurrencyCode, string.IsNullOrWhiteSpace(reply.Path) ? null : reply.Path, reply.Active);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            return null;
        }
        catch (RpcException ex)
        {
            throw new DependencyUnavailableException($"The organisation could not be read (User Administration answered {ex.StatusCode}). Please try again shortly.", ex);
        }
    }
}
