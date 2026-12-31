using FluentValidation;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Sales.Application.OldGold;
using Nexora.Sales.Application.Organizations;
using Nexora.Sales.Application.Returns;
using Nexora.Sales.Domain.Invoices;
using Nexora.Sales.Domain.OldGold;
using Nexora.Sales.Domain.Organizations;
using Nexora.Sales.Domain.Pricing;

namespace Nexora.Sales.Application.Invoices;

/// <summary>
/// A line of an invoice; <c>Cost</c> only with <c>inventory.cost.view</c>. C9b: the order line it sells, the locked rate and the weight priced
/// at it (the rest at <c>Rate</c>), and the service charge of a repair line. C14b: the net weight and value covered by the customer's old gold.
/// </summary>
public sealed record SalesInvoiceLineDto(
    Guid Id, int LineNo, string Kind, Guid? PieceId, string? TagNo, string? Huid, string Description, Guid CategoryId, string CategoryCode, Guid? PurityId, string? PurityCode,
    decimal? PurityPercent, decimal GrossWeight, decimal StoneWeight, decimal NetWeight, decimal FineWeight, string RateSource, decimal? BoardRate, decimal? Rate,
    decimal WastagePercent, string MakingBasis, decimal MakingValue, decimal MetalValue, decimal ValueAddition, decimal Making, decimal Discount, decimal Stones,
    decimal Hallmarking, decimal Taxable, decimal Tax, decimal LineValue, string? TaxCode, decimal TaxRatePercent, string? HsnCode, decimal? Cost, Guid? OrderLineId = null,
    decimal? LockedRate = null, decimal LockedWeight = 0m, decimal ServiceCharge = 0m, decimal OldGoldCoveredNet = 0m, decimal OldGoldCoveredValue = 0m);

/// <summary>
/// A tender; the account name carries the masked number only. C9b: the AR advance adjusted, the due date of a credit tender. C14b: the old
/// gold applied (metal, fine weight) and the carried value released at the posting – only with <c>inventory.cost.view</c>.
/// </summary>
public sealed record SalesInvoiceTenderDto(
    Guid Id, int LineNo, string Mode, decimal Amount, Guid? BankAccountId, string? BankAccountName, string? BankAccountKind, string? Reference, string? AdvanceNumber = null,
    DateOnly? DueDate = null, Guid? OldGoldMetalId = null, string? OldGoldMetalCode = null, decimal? OldGoldFine = null, decimal? OldGoldCarried = null);

/// <summary>
/// The invoice detail (the invoice screens): the walk-in mobile in full (SI-R9: shown on the invoice screens), the customer's GSTIN masked
/// without <c>parties.taxid.reveal</c>; totals from the server price engine. C10a: the credit-limit warning stored at posting (<i>Warn</i>). C10b: its
/// sales returns (SR-R8 – the invoice itself never changes).
/// </summary>
public sealed record SalesInvoiceDto(
    Guid Id, string? Number, string DraftRef, string Status, Guid UnitId, string? UnitName, Guid CustomerId, string CustomerName, string CustomerCode, bool IsWalkIn,
    string? WalkInName, string? WalkInMobile, string? CustomerGstin, string? CustomerStateCode, string? CustomerRegistrationType, DateOnly InvoiceDate, bool InterState,
    decimal NetWeight, decimal FineWeight, decimal MetalValue, decimal ValueAddition, decimal Making, decimal Discount, decimal Stones, decimal Hallmarking,
    decimal ServiceCharges, decimal Taxable, decimal Cgst, decimal Sgst, decimal Utgst, decimal Igst, decimal Cess, decimal Tax, decimal RoundOff, decimal Total,
    decimal Tendered, string? ApprovalReasons, string? RejectionReason, DateTimeOffset? SubmittedAt, string? SubmittedBy, DateTimeOffset? PostedAt, string? PostedBy,
    DateTimeOffset? CancelledAt, string? CancelledBy, string StockStatus, string? StockDocumentNumber, string? StockMessage, string AccountingStatus, string? JournalNumber,
    string? AccountingMessage, DateTimeOffset CreatedAt, string? CreatedBy, DateTimeOffset? ModifiedAt, string? ModifiedBy, uint RowVersion,
    IReadOnlyList<SalesInvoiceLineDto> Lines, IReadOnlyList<SalesInvoiceTenderDto> Tenders, Guid? OrderId = null, string? OrderNumber = null, DateOnly? DueDate = null,
    string? CreditWarning = null, IReadOnlyList<SalesInvoiceReturnDto>? Returns = null);

/// <summary>A row of the invoice list and export: the walk-in mobile masked, no GSTIN (SI-R9).</summary>
public sealed record SalesInvoiceSummaryDto(
    Guid Id, string? Number, string DraftRef, string Status, Guid UnitId, string? UnitName, Guid CustomerId, string CustomerName, string CustomerCode, bool IsWalkIn,
    string? WalkInName, string? WalkInMobile, DateOnly InvoiceDate, int LineCount, decimal NetWeight, decimal Taxable, decimal Tax, decimal Total, string? PaymentModes,
    string StockStatus, string? StockDocumentNumber, string AccountingStatus, string? JournalNumber, DateTimeOffset CreatedAt, string? OrderNumber = null,
    DateOnly? DueDate = null);

public sealed record ListSalesInvoices(
    string? Search = null, string? Status = null, string? StockStatus = null, Guid? UnitId = null, Guid? CustomerId = null, DateOnly? From = null, DateOnly? To = null,
    string? SortBy = null, bool Descending = true, int PageNumber = PagingLimits.MinPageNumber, int PageSize = PagingLimits.DefaultPageSize);

public sealed class ListSalesInvoicesValidator : AbstractValidator<ListSalesInvoices>
{
    public ListSalesInvoicesValidator()
    {
        RuleFor(q => q.PageNumber).ValidPageNumber();
        RuleFor(q => q.PageSize).ValidPageSize();
        RuleFor(q => q.Search).MaximumLength(100);
        RuleFor(q => q.Status).Must(s => s is null || SalesInvoiceStatuses.All.Contains(s)).WithMessage("Unknown status.");
        RuleFor(q => q.StockStatus).Must(s => s is null || SalesStockStatuses.All.Contains(s)).WithMessage("Unknown stock status.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithName("from").WithMessage("'From' must not be after 'To'.");
    }
}

public sealed record ExportSalesInvoices(
    string? Search = null, string? Status = null, string? StockStatus = null, Guid? UnitId = null, Guid? CustomerId = null, DateOnly? From = null, DateOnly? To = null);

public sealed record GetSalesInvoice(Guid Id);

/// <summary><c>GET invoices/{id}/print</c> (<c>sales.invoice.print</c>): the data of the GST tax invoice PDF.</summary>
public sealed record GetSalesInvoicePrint(Guid Id);

/// <summary>The seller block of the tax invoice: the branch and its GST registration (GSTIN unmasked: legal content).</summary>
public sealed record SalesInvoiceSellerDto(string UnitCode, string UnitName, string? Gstin, string? LegalName, string? TradeName, string? StateCode, string? StateName);

/// <summary>
/// The print data (M28): the invoice with the customer's GSTIN and the walk-in mobile unmasked (legal content of a tax invoice), the seller's
/// registration and the company name. Only posted invoices are printed as tax invoices.
/// </summary>
public sealed record SalesInvoicePrintDto(SalesInvoiceDto Invoice, SalesInvoiceSellerDto Seller, string CompanyName);

/// <summary><c>GET form/walk-in?unitId</c>: the branch's walk-in customer (P4-Q16).</summary>
public sealed record GetSalesWalkIn(Guid? UnitId = null);

public sealed record SalesWalkInDto(Guid Id, string Code, string Name);

/// <summary>
/// C9b: <c>GET form/open-advances?customerId&amp;unitId</c> (<c>sales.invoice.view</c>): the customer's open AR advances in the Engine for an
/// <c>Advance</c> tender (the Engine unanswered → 503).
/// </summary>
public sealed record GetSalesOpenAdvances(Guid? CustomerId = null, Guid? UnitId = null);

/// <summary>An open advance: AR number, date, branch, amount received and still open; the sales order it was received on, if any.</summary>
public sealed record SalesOpenAdvanceDto(string Number, DateOnly? Date, Guid? UnitId, decimal Amount, decimal OpenAmount, Guid? OrderId, string? OrderNumber, string Kind = "Advance");

/// <summary><c>GET form/invoice-piece?unitId&amp;tagNo</c>: a piece for an invoice line with its HUID and the category's rule; no cost.</summary>
public sealed record GetSalesInvoicePiece(Guid? UnitId = null, string? TagNo = null, Guid? InvoiceId = null);

public sealed record SalesInvoicePieceDto(
    Guid Id, string TagNo, Guid CategoryId, string? CategoryCode, string? Description, Guid? PurityId, string? PurityCode, decimal? PurityPercent, decimal GrossWeight,
    decimal StoneWeight, decimal NetWeight, decimal FineWeight, string? Huid, bool HuidRequired, string Status, bool Available);

/// <summary>
/// <c>POST invoices/preview</c> (<c>sales.invoice.create</c>): the live summary of the <i>New sale invoice</i> drawer from the same pricing as the
/// draft save and the posting (SI-P4); <c>InvoiceId</c> = the draft being changed (its pieces and stored overrides count as its own).
/// </summary>
public sealed record PreviewSalesInvoice(SalesInvoiceInput Invoice, Guid? InvoiceId = null);

public sealed class PreviewSalesInvoiceValidator : AbstractValidator<PreviewSalesInvoice>
{
    public PreviewSalesInvoiceValidator() =>
        RuleFor(p => p.Invoice).NotNull().WithErrorCode(InvoiceErrors.LineInvalid).WithMessage("Add at least one item.").SetValidator(new SalesInvoiceInputValidator());
}

/// <summary>A priced line of the preview: the piece, the rate used and the components.</summary>
public sealed record SalesInvoicePreviewLineDto(
    int LineNo, string? TagNo, string? Huid, string Description, string CategoryCode, string? PurityCode, decimal NetWeight, decimal FineWeight, string RateSource,
    decimal? BoardRate, decimal? Rate, decimal WastagePercent, string MakingBasis, decimal MakingValue, decimal MetalValue, decimal ValueAddition, decimal Making,
    decimal Discount, decimal Stones, decimal Hallmarking, decimal Taxable, decimal Tax, decimal LineValue, string? TaxCode, decimal TaxRatePercent, string Kind = "Piece",
    Guid? OrderLineId = null, decimal? LockedRate = null, decimal LockedWeight = 0m, decimal ServiceCharge = 0m, decimal OldGoldCoveredNet = 0m,
    decimal OldGoldCoveredValue = 0m);

/// <summary>
/// C14b: the old gold of the preview – metal, fine weight applied, the <c>OldGold</c> tender amount, the open balance at the branch, and (only with
/// <c>inventory.cost.view</c>) the carried value it would release and the gain (+) / loss (−) of the exchange.
/// </summary>
public sealed record SalesInvoicePreviewOldGoldDto(
    Guid MetalId, string MetalCode, decimal FineWeight, decimal Amount, decimal BalanceFine, decimal? CarriedReleased, decimal? GainLoss);

/// <summary>C14b: Σ fine weight of the invoice's lines per metal (the <i>Old gold</i> block caps the fine to apply at it).</summary>
public sealed record SalesInvoiceMetalFineDto(Guid MetalId, string MetalCode, decimal FineWeight);

/// <summary>
/// The preview: lines, components, GST, round-off, total and the reasons the posting would need approval (none = posts at once). C14b: the old
/// gold applied and the fine weight of the lines per metal.
/// </summary>
public sealed record SalesInvoicePreviewDto(
    DateOnly Date, bool InterState, IReadOnlyList<SalesInvoicePreviewLineDto> Lines, decimal MetalValue, decimal ValueAddition, decimal Making, decimal Discount,
    decimal Stones, decimal Hallmarking, decimal Taxable, decimal Cgst, decimal Sgst, decimal Utgst, decimal Igst, decimal Cess, decimal Tax, decimal RoundOff,
    decimal Total, IReadOnlyList<string> ApprovalReasons, SalesInvoicePreviewOldGoldDto? OldGold = null, IReadOnlyList<SalesInvoiceMetalFineDto>? MetalFines = null);

/// <summary>
/// C14b: <c>GET form/old-gold-balance?customerId&amp;unitId&amp;metalId&amp;orderId</c> (<c>sales.invoice.view</c>, the invoice drawer's <i>Old gold</i>
/// block): the named customer's open old-gold balances at the branch, per metal (one metal with <c>metalId</c>).
/// </summary>
public sealed record GetSalesOldGoldBalance(Guid? CustomerId = null, Guid? UnitId = null, Guid? MetalId = null, Guid? OrderId = null);

/// <summary>
/// A balance of the drawer: metal, open fine weight; the carried value only with <c>inventory.cost.view</c>; <c>LinkedFine</c> = Σ credited fine
/// of the posted receipts linked to the order (<i>Invoice order</i> prefill, capped by the caller at the open fine weight).
/// </summary>
public sealed record SalesOldGoldBalanceDto(Guid MetalId, string MetalCode, decimal FineWeight, decimal? CarriedValue, decimal LinkedFine);

/// <summary>Reads of sales invoices and the lookups of the <i>New sale invoice</i> drawer (SalesInvoices.md §5).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class SalesInvoiceQueryService(
    CompanyGuard guard, ISalesOrganizationRepository units, IInvoiceRepository invoices, IInventoryCatalogue inventory, IStockReservations stock, ITaxResolver taxes,
    SalesOrganizationResolver organizations, SalesInvoicePricing pricing, IPermissionProbe permissions, IDataScope dataScope, IOpenAdvances openAdvances,
    IOrderRepository orders, IPartyDirectory parties, ISalesReturnRepository salesReturns, IOldGoldRepository oldGold)
{
    /// <summary>C14b: the named customer's open old-gold balances at the branch (400 <c>sales.invoice.customer_invalid</c> for a walk-in or unknown party).</summary>
    public async Task<IReadOnlyList<SalesOldGoldBalanceDto>> OldGoldBalanceAsync(GetSalesOldGoldBalance query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var unit = await ScopedUnitAsync(company, query.UnitId, cancellationToken);
        var party = query.CustomerId is { } id ? await parties.GetAsync(company.Id, id, cancellationToken) : null;
        if (party is not { Found: true, PartyType: "Customer" or "Both" } || party.IsWalkIn)
        {
            throw SalesValidation.Invalid(InvoiceErrors.CustomerInvalid, "customerId", "Choose a named customer of the company.");
        }

        var cost = await permissions.HasAsync(SalesPermissions.CostView, cancellationToken);
        var linked = query.OrderId is { } orderId ? await oldGold.LinkedFineAsync(company.Id, orderId, cancellationToken) : new Dictionary<Guid, decimal>();
        return (await oldGold.CustomerBalancesAsync(company.Id, unit.Id, party.Id, query.MetalId, cancellationToken))
            .Where(b => b.FineWeight > 0m)
            .Select(b => new SalesOldGoldBalanceDto(b.MetalId, b.MetalCode, b.FineWeight, cost ? Money(b.CarriedValue) : null, linked.GetValueOrDefault(b.MetalId)))
            .ToList();
    }

    /// <summary>C9b: the open AR advances of a named customer of the company (400 <c>sales.invoice.customer_invalid</c> otherwise).</summary>
    public async Task<IReadOnlyList<SalesOpenAdvanceDto>> OpenAdvancesAsync(GetSalesOpenAdvances query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        await ScopedUnitAsync(company, query.UnitId, cancellationToken);
        var party = query.CustomerId is { } id ? await parties.GetAsync(company.Id, id, cancellationToken) : null;
        if (party is not { Found: true, PartyType: "Customer" or "Both" } || party.IsWalkIn)
        {
            throw SalesValidation.Invalid(InvoiceErrors.CustomerInvalid, "customerId", "Choose a named customer of the company.");
        }

        var result = new List<SalesOpenAdvanceDto>();
        foreach (var a in (await openAdvances.ListAsync(company.Id, party.Id, cancellationToken)).OrderBy(a => a.DocumentDate).ThenBy(a => a.DocumentRef, StringComparer.Ordinal))
        {
            var receipt = a.Kind == "Advance" ? await orders.FindAdvanceByNumberAsync(company.Id, a.DocumentRef, cancellationToken) : null;
            var order = receipt is null ? null : await orders.GetAsync(company.Id, receipt.OrderId, cancellationToken);
            result.Add(new SalesOpenAdvanceDto(a.DocumentRef, a.DocumentDate, a.UnitId, Money(a.OriginalAmount), Money(a.OpenAmount), receipt?.OrderId, order?.Number, a.Kind));
        }

        return result;
    }

    public async Task<SalesInvoiceDto> GetAsync(GetSalesInvoice query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var invoice = await invoices.GetAsync(company.Id, query.Id, cancellationToken) ?? throw new NotFoundException("Sales invoice", query.Id);
        return await DetailAsync(invoice, cancellationToken);
    }

    public Task<SalesInvoicePreviewDto> PreviewAsync(PreviewSalesInvoice query, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        SalesInvoice? existing = null;
        if (query.InvoiceId is { } id)
        {
            existing = await invoices.GetAsync(company.Id, id, cancellationToken) ?? throw new NotFoundException("Sales invoice", id);
        }

        var p = await pricing.PrepareAsync(company, query.Invoice, existing, existing?.Id ?? Guid.Empty, cancellationToken, preview: true);
        var t = p.Totals;
        var lines = p.Lines.Select((l, i) => new SalesInvoicePreviewLineDto(
            i + 1, l.TagNo, l.Huid, l.Description, l.CategoryCode, l.PurityCode, l.NetWeight, l.FineWeight, l.RateSource, l.BoardRate, l.Rate, l.WastagePercent,
            l.MakingBasis, l.MakingValue, l.MetalValue, l.ValueAddition, l.Making, l.Discount, l.Stones, l.Hallmarking, l.Taxable, l.Tax, l.Taxable + l.Tax, l.TaxCode,
            l.TaxRatePercent, l.Kind, l.OrderLineId, l.LockedRate, l.LockedWeight, l.ServiceCharge, l.OldGoldCoveredNet,
            OldGoldPricing.CoveredValue(l.MetalValue, l.OldGoldCoveredNet, l.NetWeight))).ToList();
        var cost = p.OldGold is not null && await permissions.HasAsync(SalesPermissions.CostView, cancellationToken);
        var oldGoldDto = p.OldGold is { } o
            ? new SalesInvoicePreviewOldGoldDto(o.MetalId, o.MetalCode, o.FineWeight, o.Amount, o.BalanceFine, cost ? o.CarriedReleased : null,
                cost ? o.CarriedReleased - o.Amount : null)
            : null;
        var purities = p.Lines.Any(l => l.PurityId is not null)
            ? (await inventory.GetPuritiesAsync(company.Id, cancellationToken)).ToDictionary(x => x.Id)
            : new Dictionary<Guid, PurityFacts>();
        var metalFines = p.Lines.Where(l => l.PurityId is { } pid && purities.ContainsKey(pid)).GroupBy(l => purities[l.PurityId!.Value].MetalId)
            .Select(g => new SalesInvoiceMetalFineDto(g.Key, purities[g.First().PurityId!.Value].MetalCode, g.Sum(l => l.FineWeight))).ToList();
        return new SalesInvoicePreviewDto(
            p.Header.InvoiceDate, t.InterState, lines, t.MetalValue, t.ValueAddition, t.Making, t.Discount, t.Stones, t.Hallmarking, t.Taxable, t.Cgst, t.Sgst, t.Utgst,
            t.Igst, t.Cess, t.Tax, t.RoundOff, t.Total, p.Reasons, oldGoldDto, metalFines);
    });

    public async Task<PagedResult<SalesInvoiceSummaryDto>> ListAsync(ListSalesInvoices query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (items, total) = await invoices.ListAsync(company.Id, new InvoiceListFilter(
            query.Search, query.Status, query.StockStatus, query.UnitId, query.CustomerId, query.From, query.To, query.SortBy, query.Descending, query.PageNumber, query.PageSize),
            null, cancellationToken);
        return new PagedResult<SalesInvoiceSummaryDto>(await SummariesAsync(items, cancellationToken), query.PageNumber, query.PageSize, total);
    }

    public async Task<IReadOnlyList<SalesInvoiceSummaryDto>> ExportRowsAsync(ExportSalesInvoices query, int maxRows, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (items, _) = await invoices.ListAsync(company.Id, new InvoiceListFilter(
            query.Search, query.Status, query.StockStatus, query.UnitId, query.CustomerId, query.From, query.To, null, true, 1, maxRows + 1), maxRows + 1, cancellationToken);
        return await SummariesAsync(items, cancellationToken);
    }

    public async Task<SalesInvoiceDto> DetailAsync(SalesInvoice invoice, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        var reveal = await permissions.HasAsync(SalesPermissions.TaxIdReveal, cancellationToken);
        return await DtoAsync(invoice, reveal, cancellationToken);
    }

    /// <summary>Print data of a posted invoice (409 <c>sales.status_invalid</c> for drafts); seller registration from Accounting Configuration.</summary>
    public async Task<SalesInvoicePrintDto> PrintAsync(GetSalesInvoicePrint query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var invoice = await invoices.GetAsync(company.Id, query.Id, cancellationToken) ?? throw new NotFoundException("Sales invoice", query.Id);
        if (invoice.Status != SalesInvoiceStatuses.Posted)
        {
            throw new ConflictException(Domain.Orders.SalesErrors.StatusInvalid, $"The invoice is {invoice.Status}; only posted invoices are printed.");
        }

        var unit = await units.GetAsync(invoice.OrganizationUnitId, cancellationToken);
        var registration = await taxes.GetRegistrationAsync(company.Id, invoice.OrganizationUnitId, invoice.InvoiceDate, cancellationToken);
        var seller = new SalesInvoiceSellerDto(unit?.Code ?? string.Empty, unit?.Name ?? string.Empty, registration?.Gstin, registration?.LegalName, registration?.TradeName,
            registration?.StateCode, registration?.StateName);
        return new SalesInvoicePrintDto(await DtoAsync(invoice, reveal: true, cancellationToken), seller, company.Name);
    }

    /// <summary>The branch's walk-in customer (404 when the branch has none).</summary>
    public async Task<SalesWalkInDto> WalkInAsync(GetSalesWalkIn query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var unit = await ScopedUnitAsync(company, query.UnitId, cancellationToken);
        var walkIn = await pricing.WalkInAsync(company, unit, cancellationToken) ?? throw new NotFoundException("Walk-in customer", unit.Id);
        return new SalesWalkInDto(walkIn.Id, walkIn.Code, walkIn.Name);
    }

    /// <summary>
    /// A tagged piece of the branch for an invoice line: <c>Available</c> = in stock and not reserved (or reserved for this invoice); with its
    /// HUID and the category's HUID rule. No cost is returned.
    /// </summary>
    public async Task<SalesInvoicePieceDto> PieceAsync(GetSalesInvoicePiece query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var unit = await ScopedUnitAsync(company, query.UnitId, cancellationToken);
        var tag = query.TagNo?.Trim();
        if (string.IsNullOrEmpty(tag) || tag.Length > 40)
        {
            throw SalesValidation.Invalid(InvoiceErrors.LineInvalid, "tagNo", "Enter the tag number of the piece.");
        }

        var piece = (await stock.GetPiecesAsync(company.Id, [tag], cancellationToken))
            .FirstOrDefault(p => string.Equals(p.TagNo, tag, StringComparison.OrdinalIgnoreCase) && p.UnitId == unit.Id)
            ?? throw new NotFoundException("Piece", tag);
        var category = (await inventory.GetCategoriesAsync(company.Id, [piece.CategoryId], cancellationToken)).FirstOrDefault();
        var ours = query.InvoiceId is { } id && piece.ReservedById == id && piece.ReservedByType == SalesInvoicePricing.LockOwnerType;
        return new SalesInvoicePieceDto(
            piece.Id, piece.TagNo, piece.CategoryId, piece.CategoryCode, piece.Description, piece.PurityId, piece.PurityCode, piece.PurityPercent, piece.GrossWeight,
            piece.StoneWeight, piece.NetWeight, piece.FineWeight, piece.Huid, category?.HuidRequired ?? false, piece.Status,
            ours || (piece.ReservedById is null && string.Equals(piece.Status, "InStock", StringComparison.Ordinal)));
    }

    private static decimal Money(decimal value) => PriceEngine.Money(value);

    private async Task<SalesInvoiceDto> DtoAsync(SalesInvoice i, bool reveal, CancellationToken cancellationToken)
    {
        var unit = await units.GetAsync(i.OrganizationUnitId, cancellationToken);
        var cost = await permissions.HasAsync(SalesPermissions.CostView, cancellationToken);
        var lines = i.Lines.OrderBy(l => l.LineNo).Select(l => new SalesInvoiceLineDto(
            l.Id, l.LineNo, l.Kind, l.PieceId, l.TagNo, l.Huid, l.Description, l.CategoryId, l.CategoryCode, l.PurityId, l.PurityCode, l.PurityPercent, l.GrossWeight,
            l.StoneWeight, l.NetWeight, l.FineWeight, l.RateSource, l.BoardRate, l.Rate, l.WastagePercent, l.MakingBasis, l.MakingValue, Money(l.MetalValue),
            Money(l.ValueAddition), Money(l.Making), Money(l.Discount), Money(l.Stones), Money(l.Hallmarking), Money(l.Taxable), Money(l.Tax), Money(l.LineValue), l.TaxCode,
            l.TaxRatePercent, l.HsnCode, cost && l.Cost is { } c ? Money(c) : null, l.OrderLineId, l.LockedRate, l.LockedWeight, Money(l.ServiceCharge), l.OldGoldCoveredNet,
            OldGoldPricing.CoveredValue(Money(l.MetalValue), l.OldGoldCoveredNet, l.NetWeight))).ToList();
        var tenders = i.Tenders.OrderBy(t => t.LineNo).Select(t => new SalesInvoiceTenderDto(
            t.Id, t.LineNo, t.Mode, Money(t.Amount), t.BankAccountId, t.BankAccountName, t.BankAccountKind, t.Reference, t.AdvanceNumber, t.DueDate, t.OldGoldMetalId,
            t.OldGoldMetalCode, t.OldGoldFine, cost && t.OldGoldCarried is { } carried ? Money(carried) : null)).ToList();
        var returned = i.Status == SalesInvoiceStatuses.Posted
            ? (await salesReturns.ForInvoiceAsync(i.Id, Guid.Empty, cancellationToken)).OrderBy(r => r.CreatedAt)
                .Select(r => new SalesInvoiceReturnDto(r.Id, r.Number, r.DraftRef, r.Status, r.ReturnDate, Money(r.Total), r.StockStatus)).ToList()
            : [];
        return new SalesInvoiceDto(
            i.Id, i.Number, i.DraftRef, i.Status, i.OrganizationUnitId, unit?.Name, i.CustomerId, i.CustomerName, i.CustomerCode, i.IsWalkIn, i.WalkInName, i.WalkInMobile,
            reveal ? i.CustomerGstin : SalesFormat.Mask(i.CustomerGstin), i.CustomerStateCode, i.CustomerRegistrationType, i.InvoiceDate, i.InterState,
            i.Lines.Sum(l => l.NetWeight), i.Lines.Sum(l => l.FineWeight), Money(i.MetalValue), Money(i.ValueAddition), Money(i.Making), Money(i.Discount), Money(i.Stones),
            Money(i.Hallmarking), Money(i.ServiceCharges), Money(i.Taxable), Money(i.Cgst), Money(i.Sgst), Money(i.Utgst), Money(i.Igst), Money(i.Cess), Money(i.Tax()),
            Money(i.RoundOff), Money(i.Total), Money(i.Tenders.Sum(t => t.Amount)), i.ApprovalReasons, i.RejectionReason, i.SubmittedAt, i.SubmittedBy, i.PostedAt, i.PostedBy,
            i.CancelledAt, i.CancelledBy, i.StockStatus, i.StockDocumentNumber, i.StockMessage, i.AccountingStatus, i.JournalNumber, i.AccountingMessage, i.CreatedAt,
            i.CreatedBy, i.ModifiedAt, i.ModifiedBy, i.RowVersion, lines, tenders, i.OrderId, i.OrderNumber, i.DueDate, i.CreditWarning, returned);
    }

    private async Task<SalesOrganization> ScopedUnitAsync(SalesOrganization company, Guid? unitId, CancellationToken cancellationToken)
    {
        var unit = await organizations.RequireUnitAsync(company, unitId ?? Guid.Empty, "unitId", cancellationToken);
        return dataScope.Current is { Granted: true } scope && (scope.AllUnits || scope.UnitIds.Contains(unit.Id))
            ? unit
            : throw new DataScopeDeniedException(SalesInvoiceService.EntityType, company.Id, unit.Id);
    }

    private async Task<IReadOnlyList<SalesInvoiceSummaryDto>> SummariesAsync(IReadOnlyList<SalesInvoice> items, CancellationToken cancellationToken)
    {
        var names = new Dictionary<Guid, string?>();
        foreach (var unitId in items.Select(i => i.OrganizationUnitId).Distinct())
        {
            names[unitId] = (await units.GetAsync(unitId, cancellationToken))?.Name;
        }

        return items.Select(i => new SalesInvoiceSummaryDto(
            i.Id, i.Number, i.DraftRef, i.Status, i.OrganizationUnitId, names.GetValueOrDefault(i.OrganizationUnitId), i.CustomerId, i.CustomerName, i.CustomerCode, i.IsWalkIn,
            i.WalkInName, SalesFormat.Mask(i.WalkInMobile), i.InvoiceDate, i.Lines.Count, i.Lines.Sum(l => l.NetWeight), Money(i.Taxable), Money(i.Tax()), Money(i.Total),
            i.Tenders.Count == 0 ? null : string.Join(", ", i.Tenders.OrderBy(t => t.LineNo).Select(t => t.Mode).Distinct()), i.StockStatus, i.StockDocumentNumber,
            i.AccountingStatus, i.JournalNumber, i.CreatedAt, i.OrderNumber, i.DueDate)).ToList();
    }
}

public static class SalesInvoiceQueryHandler
{
    public static Task<SalesInvoiceDto> Handle(GetSalesInvoice query, SalesInvoiceQueryService service, CancellationToken cancellationToken) =>
        service.GetAsync(query, cancellationToken);

    public static Task<SalesInvoicePreviewDto> Handle(PreviewSalesInvoice query, SalesInvoiceQueryService service, CancellationToken cancellationToken) =>
        service.PreviewAsync(query, cancellationToken);

    public static Task<PagedResult<SalesInvoiceSummaryDto>> Handle(ListSalesInvoices query, SalesInvoiceQueryService service, CancellationToken cancellationToken) =>
        service.ListAsync(query, cancellationToken);

    public static Task<SalesInvoicePrintDto> Handle(GetSalesInvoicePrint query, SalesInvoiceQueryService service, CancellationToken cancellationToken) =>
        service.PrintAsync(query, cancellationToken);

    public static Task<SalesWalkInDto> Handle(GetSalesWalkIn query, SalesInvoiceQueryService service, CancellationToken cancellationToken) =>
        service.WalkInAsync(query, cancellationToken);

    public static Task<IReadOnlyList<SalesOpenAdvanceDto>> Handle(GetSalesOpenAdvances query, SalesInvoiceQueryService service, CancellationToken cancellationToken) =>
        service.OpenAdvancesAsync(query, cancellationToken);

    public static Task<SalesInvoicePieceDto> Handle(GetSalesInvoicePiece query, SalesInvoiceQueryService service, CancellationToken cancellationToken) =>
        service.PieceAsync(query, cancellationToken);

    public static Task<IReadOnlyList<SalesOldGoldBalanceDto>> Handle(GetSalesOldGoldBalance query, SalesInvoiceQueryService service, CancellationToken cancellationToken) =>
        service.OldGoldBalanceAsync(query, cancellationToken);

    /// <summary>Export (shared list conventions): up to <c>Export:MaxRows</c>, audited <c>Transaction</c> (filters only, no values).</summary>
    public static async Task<ExportResult<SalesInvoiceSummaryDto>> Handle(
        ExportSalesInvoices query, SalesInvoiceQueryService service, IAuditPublisher audit, IUnitOfWork unitOfWork, IOptions<ExportOptions> options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var result = ExportResult<SalesInvoiceSummaryDto>.FromList(await service.ExportRowsAsync(query, options.Value.MaxRows, cancellationToken), options.Value.MaxRows);
        var filters = new Dictionary<string, object?>
        {
            ["search"] = query.Search,
            ["status"] = query.Status,
            ["stockStatus"] = query.StockStatus,
            ["unitId"] = query.UnitId,
            ["customerId"] = query.CustomerId,
            ["from"] = query.From is { } f ? SalesFormat.Date(f) : null,
            ["to"] = query.To is { } t ? SalesFormat.Date(t) : null,
        };
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.Transaction, "sales.invoice.exported", SalesInvoiceService.EntityType, result, filters), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }
}
