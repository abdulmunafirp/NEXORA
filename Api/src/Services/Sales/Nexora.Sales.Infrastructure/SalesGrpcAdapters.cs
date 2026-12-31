using System.Globalization;
using Grpc.Core;
using Grpc.Net.ClientFactory;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.Protos.Accounts.V1;
using Nexora.Contracts.Protos.Inventory.V1;
using Nexora.Contracts.Protos.Parties.V1;
using Nexora.Sales.Application;
using Nexora.Sales.Domain.Orders;

namespace Nexora.Sales.Infrastructure;

/// <summary>Customers and karigars of the company (<c>PartyLookup</c>, service token with <c>parties.party.lookup</c>; GSTIN unmasked for services).</summary>
public sealed class GrpcPartyDirectory(GrpcClientFactory clients, IServiceTokenProvider tokens, IOptions<SalesOptions> options)
    : ServiceGrpcCaller(clients, tokens, options), IPartyDirectory
{
    public const int MaxSearch = 100;

    public async Task<PartyFacts> GetAsync(Guid organizationId, Guid partyId, CancellationToken cancellationToken)
    {
        try
        {
            var reply = await CallAsync<PartyLookup.PartyLookupClient, PartyInfo>("The party (Party service)",
                (c, h, d) => c.GetAsync(new GetPartyRequest { OrganizationId = organizationId.ToString(), PartyId = partyId.ToString() }, h, d, cancellationToken).ResponseAsync,
                cancellationToken);
            return Facts(reply);
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.NotFound or StatusCode.InvalidArgument)
        {
            return new PartyFacts(partyId, false, string.Empty, string.Empty, string.Empty, null, false, false, null, null, null, []);
        }
    }

    public async Task<IReadOnlyList<PartyFacts>> SearchAsync(
        Guid organizationId, string kind, string? supplierType, string? query, Guid? unitId, int take, CancellationToken cancellationToken)
    {
        var reply = await CallAsync<PartyLookup.PartyLookupClient, Nexora.Contracts.Protos.Parties.V1.GetPartiesReply>("The parties (Party service)",
            (c, h, d) => c.SearchAsync(new SearchPartiesRequest
            {
                OrganizationId = organizationId.ToString(),
                Query = query ?? string.Empty,
                Kind = kind,
                SupplierType = supplierType ?? string.Empty,
                UnitId = unitId?.ToString() ?? string.Empty,
                Take = Math.Clamp(take, 1, MaxSearch),
            }, h, d, cancellationToken).ResponseAsync,
            cancellationToken);
        return reply.Parties.Select(Facts).ToList();
    }

    private static PartyFacts Facts(PartyInfo p) => new(
        Guid.Parse(p.Id), true, p.Code, p.Name, p.PartyType, Text(p.SupplierType), p.Active, p.IsWalkIn, Text(p.RegistrationType), Text(p.StateCode), Text(p.Gstin),
        p.BranchUnitIds.Select(Id).Where(i => i is not null).Select(i => i!.Value).ToList(), Id(p.WalkInUnitId), p.Terms?.CreditDays ?? 0,
        SalesFormat.Decimal(p.Terms?.CreditLimit), p.HasVerifiedKyc);
}

/// <summary>
/// Inventory masters, board rates and rate locks (<c>CategoryLookup</c>, <c>RateService</c>; service token with <c>inventory.master.view</c>,
/// <c>inventory.rate.view</c> and <c>inventory.rate.lock</c>).
/// </summary>
public sealed class GrpcInventoryCatalogue(GrpcClientFactory clients, IServiceTokenProvider tokens, IOptions<SalesOptions> options)
    : ServiceGrpcCaller(clients, tokens, options), IInventoryCatalogue
{
    public async Task<IReadOnlyList<CategoryFacts>> GetCategoriesAsync(Guid organizationId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        var request = new GetCategoriesRequest { OrganizationId = organizationId.ToString() };
        request.CategoryIds.AddRange(ids.Select(i => i.ToString()));
        var reply = await CallAsync<CategoryLookup.CategoryLookupClient, GetCategoriesReply>("The item categories (Inventory)",
            (c, h, d) => c.GetCategoriesAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
        return reply.Categories.Select(c => new CategoryFacts(
            Guid.Parse(c.Id), c.Code, c.Name, c.Kind, Id(c.MetalId), Text(c.MetalCode), Id(c.PurityId), Text(c.PurityCode), Number(c.PurityPercent), Text(c.MakingBasis),
            Number(c.MakingValue), Number(c.WastagePercent), Number(c.HallmarkCharge) ?? 0m, Text(c.HsnCode), Id(c.TaxCodeId), c.Active, c.HuidRequired, Text(c.MainCategoryName))).ToList();
    }

    public async Task<IReadOnlyList<StockLocationFacts>> GetLocationsAsync(Guid organizationId, Guid? unitId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        var request = new GetLocationsRequest { OrganizationId = organizationId.ToString(), UnitId = unitId?.ToString() ?? string.Empty };
        request.LocationIds.AddRange(ids.Select(i => i.ToString()));
        var reply = await CallAsync<CategoryLookup.CategoryLookupClient, GetLocationsReply>("The stock locations (Inventory)",
            (c, h, d) => c.GetLocationsAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
        return reply.Locations.Select(l => new StockLocationFacts(Guid.Parse(l.Id), l.Code, l.Name, l.LocationType, Guid.Parse(l.UnitId), l.Active)).ToList();
    }

    public async Task<IReadOnlyList<PurityFacts>> GetPuritiesAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var reply = await CallAsync<CategoryLookup.CategoryLookupClient, GetPuritiesReply>("The purities (Inventory)",
            (c, h, d) => c.GetPuritiesAsync(new GetPuritiesRequest { OrganizationId = organizationId.ToString() }, h, d, cancellationToken).ResponseAsync,
            cancellationToken);
        return reply.Purities.Select(p => new PurityFacts(Guid.Parse(p.Id), Guid.Parse(p.MetalId), p.MetalCode, p.Code, p.Name, Number(p.PurityPercent) ?? 0m, p.IsRateBasis, p.Active))
            .ToList();
    }

    public async Task<IReadOnlyList<BoardRateFacts>> GetRatesAsync(Guid organizationId, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var reply = await CallAsync<RateService.RateServiceClient, GetRatesReply>("The board rates (Inventory)",
            (c, h, d) => c.GetRatesAsync(new GetRatesRequest { OrganizationId = organizationId.ToString(), At = Instant(at) }, h, d, cancellationToken).ResponseAsync,
            cancellationToken);
        return reply.Rates.Select(r => new BoardRateFacts(Guid.Parse(r.MetalId), r.MetalCode, Guid.Parse(r.PurityId), r.PurityCode, Number(r.PurityPercent) ?? 0m,
            r.Missing ? null : Number(r.RatePerGram), Date(r.RateDate) ?? Date(reply.RateDate))).ToList();
    }

    /// <summary>Locks the rate in force (L6/L8: never released). No rate → 422 <c>rate.missing</c> (the callee's code).</summary>
    public async Task<RateLockFacts> LockRateAsync(Guid organizationId, Guid purityId, DateTimeOffset at, string ownerType, Guid ownerId, CancellationToken cancellationToken)
    {
        RateLock reply;
        try
        {
            reply = await CallAsync<RateService.RateServiceClient, RateLock>("The gold rate lock (Inventory)",
                (c, h, d) => c.LockRateAsync(new LockRateRequest
                {
                    OrganizationId = organizationId.ToString(),
                    PurityId = purityId.ToString(),
                    At = Instant(at),
                    OwnerType = ownerType,
                    OwnerId = ownerId.ToString(),
                }, h, d, cancellationToken).ResponseAsync,
                cancellationToken);
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.NotFound or StatusCode.InvalidArgument)
        {
            throw Rule(ex.Status.Detail, SalesErrors.RateMissing);
        }

        return new RateLockFacts(
            Guid.Parse(reply.LockId), Guid.Parse(reply.RateId), Guid.Parse(reply.MetalId), Guid.Parse(reply.PurityId), Number(reply.RatePerGram) ?? 0m,
            DateTimeOffset.TryParse(reply.LockedAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var lockedAt) ? lockedAt : at);
    }
}

/// <summary>
/// Output GST by Accounting Configuration (<c>TaxService.Resolve</c> with direction <c>Outward</c>; service token with
/// <c>accounts.tax.resolve</c>). A resolution rule (<c>FailedPrecondition</c> "code: message") becomes a 422 with that code.
/// </summary>
public sealed class GrpcTaxResolver(GrpcClientFactory clients, IServiceTokenProvider tokens, IOptions<SalesOptions> options)
    : ServiceGrpcCaller(clients, tokens, options), ITaxResolver
{
    /// <summary>The branch's GST registration (<c>TaxService.GetRegistration</c>); none → null.</summary>
    public async Task<SellerRegistration?> GetRegistrationAsync(Guid organizationId, Guid unitId, DateOnly date, CancellationToken cancellationToken)
    {
        try
        {
            var reply = await CallAsync<TaxService.TaxServiceClient, TaxRegistrationReply>("The GST registration (Accounting Configuration)",
                (c, h, d) => c.GetRegistrationAsync(new GetTaxRegistrationRequest
                {
                    OrganizationId = organizationId.ToString(), UnitId = unitId.ToString(), Date = SalesFormat.Date(date),
                }, h, d, cancellationToken).ResponseAsync,
                cancellationToken);
            return string.IsNullOrWhiteSpace(reply.Gstin)
                ? null
                : new SellerRegistration(reply.Gstin, reply.LegalName, Text(reply.TradeName), reply.StateCode, Text(reply.StateName));
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.NotFound or StatusCode.InvalidArgument)
        {
            return null;
        }
        catch (Nexora.BuildingBlocks.Domain.DomainException)
        {
            // No registration in force (FailedPrecondition tax.registration_missing): the print shows none.
            return null;
        }
    }

    public async Task<TaxResolution> ResolveOutwardAsync(Guid organizationId, Guid unitId, DateOnly date, string? customerStateCode, string? customerRegistrationType,
        IReadOnlyList<TaxLineRequest> lines, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var request = new ResolveTaxRequest
        {
            OrganizationId = organizationId.ToString(),
            SellerUnitId = unitId.ToString(),
            DocumentDate = SalesFormat.Date(date),
            Direction = "Outward",
            CounterpartyStateCode = customerStateCode ?? string.Empty,
            CounterpartyRegistrationType = customerRegistrationType ?? string.Empty,
        };
        request.Lines.AddRange(lines.Select(l => new ResolveTaxLine
        {
            LineRef = l.LineRef,
            TaxCodeId = l.TaxCodeId?.ToString() ?? string.Empty,
            HsnCode = l.HsnCode ?? string.Empty,
            TaxableAmount = SalesFormat.Number(l.TaxableAmount),
        }));

        ResolveTaxReply reply;
        try
        {
            reply = await CallAsync<TaxService.TaxServiceClient, ResolveTaxReply>("The GST of the order (Accounting Configuration)",
                (c, h, d) => c.ResolveAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.InvalidArgument)
        {
            throw Rule(ex.Status.Detail, SalesErrors.LineInvalid);
        }

        var rates = reply.Groups.GroupBy(g => g.TaxCodeId).ToDictionary(g => g.Key, g => SalesFormat.Decimal(g.First().RatePercent) ?? 0m);
        var results = reply.Lines.Select(l =>
        {
            decimal Part(string component) => l.Components.Where(c => c.Component == component).Sum(c => SalesFormat.Decimal(c.Amount) ?? 0m);
            return new TaxLineResult(l.LineRef, Guid.Parse(l.TaxCodeId), l.TaxCode, Id(l.RateVersionId), rates.GetValueOrDefault(l.TaxCodeId),
                Part("CGST"), Part("SGST"), Part("UTGST"), Part("IGST"), Part("Cess"));
        }).ToList();
        return new TaxResolution(reply.InterState, results, reply.RateVersionIds.Select(Id).Where(i => i is not null).Select(i => i!.Value).Distinct().ToList());
    }
}

/// <summary>
/// Pieces of Stock Reservation orders (Inventory <c>StockService</c>, L25): read by tag number, reserved for <c>sales.order</c> without expiry,
/// released at cancellation. A piece reserved by another document or no longer in stock is a 409 <c>stock.piece_reserved</c>.
/// </summary>
public sealed class GrpcStockReservations(GrpcClientFactory clients, IServiceTokenProvider tokens, IOptions<SalesOptions> options)
    : ServiceGrpcCaller(clients, tokens, options), IStockReservations
{
    private const string PieceUnavailable = "stock.piece_unavailable";

    public async Task<IReadOnlyList<StockLotFacts>> GetMetalLotsAsync(Guid organizationId, Guid metalId, IReadOnlyCollection<Guid> lotIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lotIds);
        var request = new GetLotsRequest { OrganizationId = organizationId.ToString(), MetalId = metalId.ToString() };
        request.LotIds.AddRange(lotIds.Select(i => i.ToString()));
        try
        {
            var reply = await CallAsync<StockService.StockServiceClient, LotsReply>("The stock (Inventory)",
                (c, h, d) => c.GetLotsAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
            return reply.Lots.Where(l => Id(l.Id) is not null && Id(l.UnitId) is not null && Id(l.LocationId) is not null)
                .Select(l => new StockLotFacts(
                    Id(l.Id)!.Value, Id(l.UnitId)!.Value, l.LotNo, Id(l.CategoryId) ?? Guid.Empty, Text(l.CategoryCode), Id(l.MetalId), Id(l.PurityId), Text(l.PurityCode),
                    Number(l.PurityPercent) ?? 0m, Number(l.OpenGrossWeight) ?? 0m, Number(l.OpenFineWeight) ?? 0m, Id(l.LocationId)!.Value, Text(l.LocationType)))
                .ToList();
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
                    Id(p.Id)!.Value, p.TagNo, Id(p.UnitId)!.Value, Id(p.CategoryId) ?? Guid.Empty, Text(p.CategoryCode), Text(p.Description), Id(p.PurityId), Text(p.PurityCode),
                    Number(p.PurityPercent), Number(p.GrossWeight) ?? 0m, Number(p.NetWeight) ?? 0m, p.Status, Text(p.ReservedByType), Id(p.ReservedById), Text(p.Huid),
                    Number(p.StoneWeight) ?? 0m, Number(p.FineWeight) ?? 0m))
                .ToList();
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.NotFound or StatusCode.InvalidArgument)
        {
            return [];
        }
    }

    public async Task ReserveAsync(Guid organizationId, string ownerType, Guid ownerId, IReadOnlyCollection<Guid> pieceIds, CancellationToken cancellationToken,
        bool expires = false, string? takeOverOwnerType = null, Guid? takeOverOwnerId = null)
    {
        ArgumentNullException.ThrowIfNull(pieceIds);
        if (pieceIds.Count == 0)
        {
            return;
        }

        var request = new ReserveRequest
        {
            OrganizationId = organizationId.ToString(), OwnerType = ownerType, OwnerId = ownerId.ToString(), Expires = expires,
            TakeOverOwnerType = takeOverOwnerType ?? string.Empty, TakeOverOwnerId = takeOverOwnerId?.ToString() ?? string.Empty,
        };
        request.PieceIds.AddRange(pieceIds.Select(i => i.ToString()));
        try
        {
            await CallAsync<StockService.StockServiceClient, PiecesReply>("The stock reservation (Inventory)",
                (c, h, d) => c.ReserveAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
        }
        catch (Nexora.BuildingBlocks.Domain.DomainException ex) when (ex.Code == PieceUnavailable)
        {
            throw new ConflictException(SalesErrors.PieceReserved, ex.Message);
        }
    }

    public async Task<int> ReleaseAsync(Guid organizationId, string ownerType, Guid ownerId, CancellationToken cancellationToken, IReadOnlyCollection<Guid>? pieceIds = null)
    {
        var request = new ReleaseRequest { OrganizationId = organizationId.ToString(), OwnerType = ownerType, OwnerId = ownerId.ToString() };
        request.PieceIds.AddRange((pieceIds ?? []).Select(i => i.ToString()));
        var reply = await CallAsync<StockService.StockServiceClient, ReleaseReply>("The stock reservation (Inventory)",
            (c, h, d) => c.ReleaseAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
        return reply.Released;
    }
}

/// <summary>Bank and cash accounts of a branch (Engine <c>BankAccountLookup.List</c>, <c>accounts.receivables.lookup</c>); numbers come masked.</summary>
public sealed class GrpcBankAccounts(GrpcClientFactory clients, IServiceTokenProvider tokens, IOptions<SalesOptions> options)
    : ServiceGrpcCaller(clients, tokens, options), IBankAccounts
{
    public async Task<IReadOnlyList<BankAccountFacts>> ListAsync(Guid organizationId, Guid unitId, CancellationToken cancellationToken)
    {
        var reply = await CallAsync<BankAccountLookup.BankAccountLookupClient, ListBankAccountsReply>("The bank accounts (Accounting Engine)",
            (c, h, d) => c.ListAsync(new ListBankAccountsRequest { OrganizationId = organizationId.ToString(), UnitId = unitId.ToString() }, h, d, cancellationToken).ResponseAsync,
            cancellationToken);
        return reply.Accounts.Where(a => Id(a.Id) is not null)
            .Select(a => new BankAccountFacts(Id(a.Id)!.Value, a.Name, a.Kind, Text(a.MaskedNumber)))
            .ToList();
    }
}

/// <summary>
/// C10a: the customer's open items in the Accounting Engine (<c>OpenItems.ListForParty</c>, <c>accounts.receivables.lookup</c>), every branch;
/// an unknown party has none. The Engine unanswered → 503.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class GrpcCustomerLedger(GrpcClientFactory clients, IServiceTokenProvider tokens, IOptions<SalesOptions> options)
    : ServiceGrpcCaller(clients, tokens, options), ICustomerLedger
{
    public async Task<CustomerLedgerFacts> GetAsync(Guid organizationId, Guid customerId, string? side, CancellationToken cancellationToken)
    {
        var request = new ListForPartyRequest { OrganizationId = organizationId.ToString(), PartyId = customerId.ToString(), Side = side ?? string.Empty };
        ListForPartyReply reply;
        try
        {
            reply = await CallAsync<OpenItems.OpenItemsClient, ListForPartyReply>("The customer's open items (Accounting Engine)",
                (c, h, d) => c.ListForPartyAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.NotFound or StatusCode.InvalidArgument)
        {
            return new CustomerLedgerFacts([], 0m, 0m);
        }

        var items = reply.Items
            .Where(i => Guid.TryParse(i.Id, out _))
            .Select(i => new CustomerOpenItem(
                Guid.Parse(i.Id), Id(i.UnitId), i.Kind, i.Side, i.DocumentRef.Trim(), Date(i.DocumentDate), Date(i.DueDate), SalesFormat.Decimal(i.OriginalAmount) ?? 0m,
                SalesFormat.Decimal(i.OpenAmount) ?? 0m))
            .ToList();
        return new CustomerLedgerFacts(items, SalesFormat.Decimal(reply.OpenDebit) ?? 0m, SalesFormat.Decimal(reply.OpenCredit) ?? 0m);
    }
}

/// <summary>
/// C9b (SI-R11): a customer's open advances – the Engine's open credit items of kind <c>Advance</c> (<c>OpenItems.ListForParty</c>,
/// <c>accounts.receivables.lookup</c>); the AR number is the item's document ref. No answer → 503.
/// </summary>
public sealed class GrpcOpenAdvances(GrpcClientFactory clients, IServiceTokenProvider tokens, IOptions<SalesOptions> options)
    : ServiceGrpcCaller(clients, tokens, options), IOpenAdvances
{
    public async Task<IReadOnlyList<OpenAdvanceFacts>> ListAsync(Guid organizationId, Guid customerId, CancellationToken cancellationToken)
    {
        var request = new ListForPartyRequest { OrganizationId = organizationId.ToString(), PartyId = customerId.ToString(), Side = "Cr" };
        ListForPartyReply reply;
        try
        {
            reply = await CallAsync<OpenItems.OpenItemsClient, ListForPartyReply>("The customer's open advances (Accounting Engine)",
                (c, h, d) => c.ListForPartyAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.NotFound or StatusCode.InvalidArgument)
        {
            return [];
        }

        return reply.Items
            .Where(i => i.Kind is "Advance" or "CreditNote" && !string.IsNullOrWhiteSpace(i.DocumentRef))
            .Select(i => new OpenAdvanceFacts(i.DocumentRef.Trim(), DateOnly.TryParse(i.DocumentDate, CultureInfo.InvariantCulture, out var d) ? d : null, Id(i.UnitId),
                SalesFormat.Decimal(i.OriginalAmount) ?? 0m, SalesFormat.Decimal(i.OpenAmount) ?? 0m, i.Kind))
            .Where(a => a.OpenAmount > 0m)
            .ToList();
    }
}
