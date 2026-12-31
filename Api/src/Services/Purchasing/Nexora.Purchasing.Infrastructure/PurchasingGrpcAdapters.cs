using System.Globalization;
using Grpc.Core;
using Grpc.Net.ClientFactory;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.Contracts.Protos.Accounts.V1;
using Nexora.Contracts.Protos.Inventory.V1;
using Nexora.Contracts.Protos.Parties.V1;
using Nexora.Purchasing.Application;
using Nexora.Purchasing.Domain.Bills;

namespace Nexora.Purchasing.Infrastructure;

/// <summary>Suppliers of the company (<c>PartyLookup</c>, service token with <c>parties.party.lookup</c>; GSTIN unmasked for services).</summary>
public sealed class GrpcPartyDirectory(GrpcClientFactory clients, IServiceTokenProvider tokens, IOptions<PurchasingOptions> options)
    : ServiceGrpcCaller(clients, tokens, options), IPartyDirectory
{
    public const int MaxSearch = 100;

    public async Task<SupplierFacts> GetAsync(Guid organizationId, Guid partyId, CancellationToken cancellationToken)
    {
        try
        {
            var reply = await CallAsync<PartyLookup.PartyLookupClient, PartyInfo>("The supplier (Party service)",
                (c, h, d) => c.GetAsync(new GetPartyRequest { OrganizationId = organizationId.ToString(), PartyId = partyId.ToString() }, h, d, cancellationToken).ResponseAsync,
                cancellationToken);
            return Facts(reply);
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.NotFound or StatusCode.InvalidArgument)
        {
            return new SupplierFacts(partyId, false, string.Empty, string.Empty, string.Empty, null, false, null, null, null, null, 0, [], null);
        }
    }

    public async Task<IReadOnlyList<SupplierFacts>> SearchAsync(Guid organizationId, string? query, Guid? unitId, int take, CancellationToken cancellationToken)
    {
        var reply = await CallAsync<PartyLookup.PartyLookupClient, Nexora.Contracts.Protos.Parties.V1.GetPartiesReply>("The suppliers (Party service)",
            (c, h, d) => c.SearchAsync(new SearchPartiesRequest
            {
                OrganizationId = organizationId.ToString(),
                Query = query ?? string.Empty,
                Kind = "Supplier",
                UnitId = unitId?.ToString() ?? string.Empty,
                Take = Math.Clamp(take, 1, MaxSearch),
            }, h, d, cancellationToken).ResponseAsync,
            cancellationToken);
        return reply.Parties.Select(Facts).ToList();
    }

    private static SupplierFacts Facts(PartyInfo p) => new(
        Guid.Parse(p.Id), true, p.Code, p.Name, p.PartyType, Text(p.SupplierType), p.Active, Text(p.RegistrationType), Text(p.StateCode), Text(p.Gstin),
        Id(p.DefaultPayableAccountId), p.Terms?.CreditDays ?? 0, p.BranchUnitIds.Select(Id).Where(i => i is not null).Select(i => i!.Value).ToList(), Address(p.BillingAddress),
        PurchasingFormat.Decimal(p.Terms?.EarlyDiscountPercent), p.Terms?.EarlyDiscountDays ?? 0, Text(p.Terms?.DefaultPaymentMode));

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static string? Address(PartyAddressInfo? a)
    {
        if (a is null)
        {
            return null;
        }

        var parts = new[] { a.Line1, a.Line2, a.City, a.Region, a.PostalCode, a.CountryCode }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim());
        var text = string.Join(", ", parts);
        return text.Length == 0 ? null : text;
    }
}

/// <summary>Inventory masters and board rates (<c>CategoryLookup</c>, <c>RateService</c>, service token with <c>inventory.master.view</c> / <c>inventory.rate.view</c>).</summary>
public sealed class GrpcInventoryCatalogue(GrpcClientFactory clients, IServiceTokenProvider tokens, IOptions<PurchasingOptions> options)
    : ServiceGrpcCaller(clients, tokens, options), IInventoryCatalogue
{
    public async Task<IReadOnlyList<CategoryFacts>> GetCategoriesAsync(Guid organizationId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        var request = new GetCategoriesRequest { OrganizationId = organizationId.ToString() };
        request.CategoryIds.AddRange(ids.Select(i => i.ToString()));
        var reply = await CallAsync<CategoryLookup.CategoryLookupClient, GetCategoriesReply>("The item categories (Inventory)",
            (c, h, d) => c.GetCategoriesAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
        return reply.Categories.Select(c => new CategoryFacts(Guid.Parse(c.Id), c.Code, c.Name, c.Kind, Id(c.MetalId), Text(c.MetalCode), Id(c.PurityId), Text(c.PurityCode),
            Number(c.PurityPercent), Text(c.HsnCode), Id(c.TaxCodeId), c.Active, Text(c.MakingBasis), Number(c.MakingValue), Number(c.WastagePercent), c.HuidRequired,
            Text(c.MainCategoryName))).ToList();
    }

    public async Task<IReadOnlyList<PurityFacts>> GetPuritiesAsync(Guid organizationId, Guid? metalId, CancellationToken cancellationToken)
    {
        var reply = await CallAsync<CategoryLookup.CategoryLookupClient, GetPuritiesReply>("The purities (Inventory)",
            (c, h, d) => c.GetPuritiesAsync(new GetPuritiesRequest { OrganizationId = organizationId.ToString(), MetalId = metalId?.ToString() ?? string.Empty }, h, d, cancellationToken)
                .ResponseAsync,
            cancellationToken);
        return reply.Purities.Select(p => new PurityFacts(Guid.Parse(p.Id), Guid.Parse(p.MetalId), p.MetalCode, p.Code, p.Name, Number(p.PurityPercent) ?? 0m, p.IsRateBasis, p.Active))
            .ToList();
    }

    public async Task<IReadOnlyList<LocationFacts>> GetLocationsAsync(Guid organizationId, Guid? unitId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        var request = new GetLocationsRequest { OrganizationId = organizationId.ToString(), UnitId = unitId?.ToString() ?? string.Empty };
        request.LocationIds.AddRange(ids.Select(i => i.ToString()));
        var reply = await CallAsync<CategoryLookup.CategoryLookupClient, GetLocationsReply>("The stock locations (Inventory)",
            (c, h, d) => c.GetLocationsAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
        return reply.Locations.Select(l => new LocationFacts(Guid.Parse(l.Id), l.Code, l.Name, l.LocationType, Guid.Parse(l.WarehouseId), l.WarehouseName, Guid.Parse(l.UnitId), l.Active))
            .ToList();
    }

    public async Task<IReadOnlyList<BoardRateFacts>> GetRatesAsync(Guid organizationId, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var reply = await CallAsync<RateService.RateServiceClient, GetRatesReply>("The board rates (Inventory)",
            (c, h, d) => c.GetRatesAsync(new GetRatesRequest
            {
                OrganizationId = organizationId.ToString(),
                At = at.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
            }, h, d, cancellationToken).ResponseAsync,
            cancellationToken);
        return reply.Rates.Select(r => new BoardRateFacts(Guid.Parse(r.MetalId), r.MetalCode, Guid.Parse(r.PurityId), r.PurityCode, Number(r.PurityPercent) ?? 0m,
            r.Missing ? null : Number(r.RatePerGram), Date(r.RateDate) ?? Date(reply.RateDate))).ToList();
    }

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static decimal? Number(string? value) => PurchasingFormat.Decimal(value);
}

/// <summary>
/// GST by Accounting Configuration (<c>TaxService.Resolve</c> with direction <c>Inward</c>, <c>GetCodes</c>; service token with
/// <c>accounts.tax.resolve</c>). A resolution rule (<c>FailedPrecondition</c> "code: message") becomes a 422 with that code.
/// </summary>
public sealed class GrpcTaxResolver(GrpcClientFactory clients, IServiceTokenProvider tokens, IOptions<PurchasingOptions> options)
    : ServiceGrpcCaller(clients, tokens, options), ITaxResolver
{
    public async Task<TaxResolution> ResolveInwardAsync(Guid organizationId, Guid unitId, DateOnly date, string? supplierStateCode, string? supplierRegistrationType,
        IReadOnlyList<TaxLineRequest> lines, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var request = new ResolveTaxRequest
        {
            OrganizationId = organizationId.ToString(),
            SellerUnitId = unitId.ToString(),
            DocumentDate = PurchasingFormat.Date(date),
            Direction = "Inward",
            CounterpartyStateCode = supplierStateCode ?? string.Empty,
            CounterpartyRegistrationType = supplierRegistrationType ?? string.Empty,
        };
        request.Lines.AddRange(lines.Select(l => new ResolveTaxLine
        {
            LineRef = l.LineRef,
            TaxCodeId = l.TaxCodeId?.ToString() ?? string.Empty,
            HsnCode = l.HsnCode ?? string.Empty,
            TaxableAmount = PurchasingFormat.Number(l.TaxableAmount),
        }));

        ResolveTaxReply reply;
        try
        {
            reply = await CallAsync<TaxService.TaxServiceClient, ResolveTaxReply>("The GST of the bill (Accounting Configuration)",
                (c, h, d) => c.ResolveAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.InvalidArgument)
        {
            throw Rule(ex.Status.Detail, BillErrors.LineInvalid);
        }

        var rates = reply.Groups.GroupBy(g => g.TaxCodeId).ToDictionary(g => g.Key, g => PurchasingFormat.Decimal(g.First().RatePercent) ?? 0m);
        var results = reply.Lines.Select(l =>
        {
            decimal Part(string component) => l.Components.Where(c => c.Component == component).Sum(c => PurchasingFormat.Decimal(c.Amount) ?? 0m);
            return new TaxLineResult(l.LineRef, Guid.Parse(l.TaxCodeId), l.TaxCode, Id(l.RateVersionId), rates.GetValueOrDefault(l.TaxCodeId),
                Part("CGST"), Part("SGST"), Part("UTGST"), Part("IGST"), Part("Cess"));
        }).ToList();
        return new TaxResolution(reply.InterState, results, reply.RateVersionIds.Select(Id).Where(i => i is not null).Select(i => i!.Value).Distinct().ToList());
    }

    public async Task<TaxCodeCatalogue> GetCodesAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var reply = await CallAsync<TaxService.TaxServiceClient, GetTaxCodesReply>("The tax codes (Accounting Configuration)",
            (c, h, d) => c.GetCodesAsync(new GetTaxCodesRequest { OrganizationId = organizationId.ToString() }, h, d, cancellationToken).ResponseAsync, cancellationToken);
        return new TaxCodeCatalogue(
            reply.Codes.Select(c => new TaxCodeOption(Guid.Parse(c.Id), c.Code, c.Name, c.Treatment, c.Active,
                c.Rates.Select(r => (From: Date(r.EffectiveFrom), Rate: PurchasingFormat.Decimal(r.RatePercent)))
                    .Where(r => r.From is not null && r.Rate is not null).Select(r => new TaxRateFacts(r.From!.Value, r.Rate!.Value)).ToList())).ToList(),
            reply.HsnCodes.Select(h => new HsnOption(h.Code, Id(h.DefaultTaxCodeId), h.Active)).ToList());
    }
}

/// <summary>
/// The Accounting Engine's party open items and bank / cash accounts for the payment screen (<c>OpenItems</c>, <c>BankAccountLookup</c>;
/// service token with <c>accounts.payables.lookup</c>, Z5). No answer → 503.
/// </summary>
public sealed class GrpcPayablesDirectory(GrpcClientFactory clients, IServiceTokenProvider tokens, IOptions<PurchasingOptions> options)
    : ServiceGrpcCaller(clients, tokens, options), IPayablesDirectory
{
    public async Task<PartyOpenItemsFacts> ListOpenItemsAsync(Guid organizationId, Guid partyId, string? side, IReadOnlyList<Guid> unitIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(unitIds);
        var request = new ListForPartyRequest { OrganizationId = organizationId.ToString(), PartyId = partyId.ToString(), Side = side ?? string.Empty };
        request.UnitIds.AddRange(unitIds.Select(u => u.ToString()));
        ListForPartyReply reply;
        try
        {
            reply = await CallAsync<OpenItems.OpenItemsClient, ListForPartyReply>("The supplier's open items (Accounting Engine)",
                (c, h, d) => c.ListForPartyAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.NotFound or StatusCode.InvalidArgument)
        {
            return new PartyOpenItemsFacts(false, [], 0m, 0m);
        }

        var items = reply.Items
            .Where(i => Id(i.Id) is not null && Date(i.DocumentDate) is not null && Date(i.DueDate) is not null)
            .Select(i => new OpenItemFacts(
                Id(i.Id)!.Value, Id(i.UnitId) ?? Guid.Empty, Id(i.LedgerAccountId) ?? Guid.Empty, Id(i.JournalId) ?? Guid.Empty, i.JournalNumber, i.Kind, i.Side, i.DocumentRef,
                Date(i.DocumentDate)!.Value, Date(i.DueDate)!.Value, PurchasingFormat.Decimal(i.OriginalAmount) ?? 0m, PurchasingFormat.Decimal(i.OpenAmount) ?? 0m))
            .ToList();
        return new PartyOpenItemsFacts(reply.PartyFound, items, PurchasingFormat.Decimal(reply.OpenDebit) ?? 0m, PurchasingFormat.Decimal(reply.OpenCredit) ?? 0m);
    }

    public async Task<IReadOnlyList<BankAccountFacts>> ListBankAccountsAsync(Guid organizationId, Guid? unitId, CancellationToken cancellationToken)
    {
        var reply = await CallAsync<BankAccountLookup.BankAccountLookupClient, ListBankAccountsReply>("The bank accounts (Accounting Engine)",
            (c, h, d) => c.ListAsync(new ListBankAccountsRequest { OrganizationId = organizationId.ToString(), UnitId = unitId?.ToString() ?? string.Empty }, h, d,
                cancellationToken).ResponseAsync,
            cancellationToken);
        return reply.Accounts.Where(a => Id(a.Id) is not null)
            .Select(a => new BankAccountFacts(Id(a.Id)!.Value, a.Name, a.Kind, string.IsNullOrEmpty(a.MaskedNumber) ? null : a.MaskedNumber, Id(a.LedgerAccountId)))
            .ToList();
    }
}

/// <summary>
/// Inventory stock for purchase returns (<c>StockService.GetLots</c> with <c>lot_ids</c>, <c>GetPieces</c> by tag number; service token
/// with <c>inventory.stock.view</c>, Z12). No answer → 503.
/// </summary>
public sealed class GrpcStockDirectory(GrpcClientFactory clients, IServiceTokenProvider tokens, IOptions<PurchasingOptions> options)
    : ServiceGrpcCaller(clients, tokens, options), IStockDirectory
{
    public async Task<IReadOnlyList<StockLotFacts>> GetOpenLotsAsync(Guid organizationId, IReadOnlyCollection<Guid> lotIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lotIds);
        if (lotIds.Count == 0)
        {
            return [];
        }

        var request = new GetLotsRequest { OrganizationId = organizationId.ToString() };
        request.LotIds.AddRange(lotIds.Select(i => i.ToString()));
        try
        {
            var reply = await CallAsync<StockService.StockServiceClient, LotsReply>("The stock (Inventory)",
                (c, h, d) => c.GetLotsAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
            return reply.Lots.Where(l => Id(l.Id) is not null && Id(l.UnitId) is not null)
                .Select(Lot).ToList();
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.NotFound or StatusCode.InvalidArgument)
        {
            return [];
        }
    }

    public async Task<IReadOnlyList<StockPieceFacts>> GetPiecesAsync(Guid organizationId, IReadOnlyCollection<string> tagNumbers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tagNumbers);
        if (tagNumbers.Count == 0)
        {
            return [];
        }

        var request = new GetPiecesRequest { OrganizationId = organizationId.ToString() };
        request.TagNos.AddRange(tagNumbers);
        try
        {
            var reply = await CallAsync<StockService.StockServiceClient, PiecesReply>("The stock (Inventory)",
                (c, h, d) => c.GetPiecesAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
            return reply.Pieces.Where(p => Id(p.Id) is not null && Id(p.UnitId) is not null)
                .Select(p => new StockPieceFacts(
                    Id(p.Id)!.Value, p.TagNo, Id(p.UnitId)!.Value, Id(p.CategoryId) ?? Guid.Empty, p.Status, Id(p.SourceLotId), PurchasingFormat.Decimal(p.GrossWeight) ?? 0m,
                    PurchasingFormat.Decimal(p.NetWeight) ?? 0m, string.IsNullOrEmpty(p.Huid) ? null : p.Huid))
                .ToList();
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.NotFound or StatusCode.InvalidArgument)
        {
            return [];
        }
    }

    public async Task<IReadOnlyList<StockLotFacts>> GetMetalLotsAsync(Guid organizationId, Guid metalId, CancellationToken cancellationToken)
    {
        var request = new GetLotsRequest { OrganizationId = organizationId.ToString(), MetalId = metalId.ToString() };
        try
        {
            var reply = await CallAsync<StockService.StockServiceClient, LotsReply>("The stock (Inventory)",
                (c, h, d) => c.GetLotsAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
            return reply.Lots.Where(l => Id(l.Id) is not null && Id(l.UnitId) is not null).Select(Lot).ToList();
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.NotFound or StatusCode.InvalidArgument)
        {
            return [];
        }
    }

    public async Task<IReadOnlyList<StockPieceFacts>> GetPiecesByHuidAsync(Guid organizationId, IReadOnlyCollection<string> huids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(huids);
        if (huids.Count == 0)
        {
            return [];
        }

        var request = new GetPiecesRequest { OrganizationId = organizationId.ToString() };
        request.Huids.AddRange(huids);
        try
        {
            var reply = await CallAsync<StockService.StockServiceClient, PiecesReply>("The stock (Inventory)",
                (c, h, d) => c.GetPiecesAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
            return reply.Pieces.Where(p => Id(p.Id) is not null && Id(p.UnitId) is not null)
                .Select(p => new StockPieceFacts(
                    Id(p.Id)!.Value, p.TagNo, Id(p.UnitId)!.Value, Id(p.CategoryId) ?? Guid.Empty, p.Status, Id(p.SourceLotId), PurchasingFormat.Decimal(p.GrossWeight) ?? 0m,
                    PurchasingFormat.Decimal(p.NetWeight) ?? 0m, string.IsNullOrEmpty(p.Huid) ? null : p.Huid))
                .ToList();
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.NotFound or StatusCode.InvalidArgument)
        {
            return [];
        }
    }

    private static StockLotFacts Lot(Contracts.Protos.Inventory.V1.StockLot l) => new(
        Id(l.Id)!.Value, Id(l.UnitId)!.Value, l.LotNo, Id(l.CategoryId) ?? Guid.Empty, PurchasingFormat.Decimal(l.OpenGrossWeight) ?? 0m, l.CategoryCode, Id(l.MetalId),
        Id(l.PurityId), PurchasingFormat.Decimal(l.PurityPercent) ?? 0m, PurchasingFormat.Decimal(l.OpenFineWeight) ?? 0m, Id(l.LocationId), l.LocationType);
}
