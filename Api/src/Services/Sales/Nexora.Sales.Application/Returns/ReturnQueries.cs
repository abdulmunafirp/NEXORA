using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Sales.Application.Invoices;
using Nexora.Sales.Application.Organizations;
using Nexora.Sales.Domain.Invoices;
using Nexora.Sales.Domain.Orders;
using Nexora.Sales.Domain.Pricing;
using Nexora.Sales.Domain.Returns;

namespace Nexora.Sales.Application.Returns;

/// <summary>Reads of sales returns and the lookups of the return drawer (SalesReturnsAndReceipts.md §6).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class SalesReturnQueryService(
    CompanyGuard guard, ISalesOrganizationRepository units, ISalesReturnRepository returns, IInvoiceRepository invoices, SalesReturnPreparation preparation,
    ISalesSettings settings, ITaxResolver taxes, IPermissionProbe permissions, TimeProvider clock)
{
    public async Task<SalesReturnDto> GetAsync(GetSalesReturn query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var document = await returns.GetAsync(company.Id, query.Id, cancellationToken) ?? throw new NotFoundException("Sales return", query.Id);
        return await DetailAsync(document, cancellationToken);
    }

    public async Task<PagedResult<SalesReturnSummaryDto>> ListAsync(ListSalesReturns query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (items, total) = await returns.ListAsync(company.Id, new SalesReturnListFilter(
            query.Search, query.Status, query.StockStatus, query.UnitId, query.CustomerId, query.InvoiceId, query.From, query.To, query.SortBy, query.Descending,
            query.PageNumber, query.PageSize), null, cancellationToken);
        return new PagedResult<SalesReturnSummaryDto>(await SummariesAsync(items, cancellationToken), query.PageNumber, query.PageSize, total);
    }

    public async Task<IReadOnlyList<SalesReturnSummaryDto>> ExportRowsAsync(ExportSalesReturns query, int maxRows, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (items, _) = await returns.ListAsync(company.Id, new SalesReturnListFilter(
            query.Search, query.Status, query.StockStatus, query.UnitId, query.CustomerId, query.InvoiceId, query.From, query.To, null, true, 1, maxRows + 1), maxRows + 1,
            cancellationToken);
        return await SummariesAsync(items, cancellationToken);
    }

    /// <summary>Print data of a posted return (409 <c>sales.status_invalid</c> otherwise): the GST credit note with the seller's registration.</summary>
    public async Task<SalesReturnPrintDto> PrintAsync(GetSalesReturnPrint query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var document = await returns.GetAsync(company.Id, query.Id, cancellationToken) ?? throw new NotFoundException("Sales return", query.Id);
        if (document.Status != SalesReturnStatuses.Posted)
        {
            throw new ConflictException(SalesErrors.StatusInvalid, $"The sales return is {document.Status}; only posted credit notes are printed.");
        }

        var unit = await units.GetAsync(document.OrganizationUnitId, cancellationToken);
        var registration = await taxes.GetRegistrationAsync(company.Id, document.OrganizationUnitId, document.ReturnDate, cancellationToken);
        var seller = new SalesInvoiceSellerDto(unit?.Code ?? string.Empty, unit?.Name ?? string.Empty, registration?.Gstin, registration?.LegalName, registration?.TradeName,
            registration?.StateCode, registration?.StateName);
        return new SalesReturnPrintDto(await DtoAsync(document, reveal: true, cancellationToken), seller, company.Name);
    }

    /// <summary>
    /// The invoice as a return starts from (scoped invoice, 404 otherwise): window, stock status, credit allowed and every line with whether it
    /// can still be returned (piece lines not held by an active return).
    /// </summary>
    public async Task<ReturnableInvoiceDto> ReturnableAsync(GetReturnableInvoice query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var invoice = await invoices.GetAsync(company.Id, query.InvoiceId, cancellationToken) ?? throw new NotFoundException("Sales invoice", query.InvoiceId);
        var companySettings = await settings.GetAsync(company.Id, cancellationToken);
        var today = companySettings.LocalDate(clock.GetUtcNow());
        var ends = SalesReturnPreparation.WindowEnds(invoice, companySettings.ReturnMaxDays);
        var held = (await returns.ActiveLinesAsync(invoice.Id, Guid.Empty, cancellationToken)).ToDictionary(h => h.InvoiceLineId);
        var posted = invoice.Status == SalesInvoiceStatuses.Posted && invoice.StockStatus == SalesStockStatuses.Issued;
        var lines = invoice.Lines.OrderBy(l => l.LineNo).Select(l =>
        {
            var piece = l.Kind is InvoiceLineKinds.Piece or InvoiceLineKinds.OrderPiece;
            var holder = held.GetValueOrDefault(l.Id);
            var heldBy = holder is not null ? $"{holder.Reference} ({holder.Status})" : piece ? null : "Service line";
            return new ReturnableLineDto(l.Id, l.LineNo, l.Kind, l.TagNo, l.Huid, l.Description, l.CategoryCode, l.PurityCode, l.NetWeight, Money(l.Taxable), Money(l.Tax),
                Money(l.LineValue), posted && piece && holder is null, heldBy);
        }).ToList();
        return new ReturnableInvoiceDto(invoice.Id, invoice.Number ?? invoice.DraftRef, invoice.InvoiceDate, invoice.OrganizationUnitId, invoice.CustomerId,
            invoice.CustomerName, invoice.CustomerCode, invoice.IsWalkIn, invoice.WalkInName, Money(invoice.Total), ends, ends is null || today <= ends, invoice.StockStatus,
            !invoice.IsWalkIn, lines);
    }

    /// <summary>The figures of the chosen lines as the save would store them, with the refund limits (same checks as the save, tenders aside).</summary>
    public Task<SalesReturnPreviewDto> PreviewAsync(PreviewSalesReturn query, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var existing = query.ReturnId is { } id ? await returns.GetAsync(company.Id, id, cancellationToken) ?? throw new NotFoundException("Sales return", id) : null;
        var p = await preparation.PrepareAsync(company, query.InvoiceId!.Value, query.InvoiceLineIds ?? [], null, existing, cancellationToken);
        var t = p.Totals;
        return new SalesReturnPreviewDto(t.MetalValue, t.ValueAddition, t.Making, t.Discount, t.Stones, t.Hallmarking, t.Taxable, t.Cgst, t.Sgst, t.Utgst, t.Igst, t.Cess,
            t.Tax, t.RoundOff, t.Total, p.Limits.InvoiceOpen, Math.Max(0m, t.Total - p.Limits.InvoiceOpen), p.Limits.CashRefundable);
    });

    /// <summary>The returns of an invoice for its detail (SR-R8), in the invoice's scope.</summary>
    public async Task<IReadOnlyList<SalesInvoiceReturnDto>> ForInvoiceAsync(Guid invoiceId, CancellationToken cancellationToken) =>
        (await returns.ForInvoiceAsync(invoiceId, Guid.Empty, cancellationToken)).OrderBy(r => r.CreatedAt)
        .Select(r => new SalesInvoiceReturnDto(r.Id, r.Number, r.DraftRef, r.Status, r.ReturnDate, Money(r.Total), r.StockStatus)).ToList();

    public async Task<SalesReturnDto> DetailAsync(SalesReturn document, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        var reveal = await permissions.HasAsync(SalesPermissions.TaxIdReveal, cancellationToken);
        return await DtoAsync(document, reveal, cancellationToken);
    }

    private static decimal Money(decimal value) => PriceEngine.Money(value);

    private async Task<SalesReturnDto> DtoAsync(SalesReturn r, bool reveal, CancellationToken cancellationToken)
    {
        var unit = await units.GetAsync(r.OrganizationUnitId, cancellationToken);
        var cost = await permissions.HasAsync(SalesPermissions.CostView, cancellationToken);
        var lines = r.Lines.OrderBy(l => l.LineNo).Select(l => new SalesReturnLineDto(
            l.Id, l.LineNo, l.InvoiceLineId, l.InvoiceLineNo, l.PieceId, l.TagNo, l.Huid, l.Description, l.CategoryCode, l.PurityCode, l.PurityPercent, l.GrossWeight,
            l.StoneWeight, l.NetWeight, l.FineWeight, Money(l.MetalValue), Money(l.ValueAddition), Money(l.Making), Money(l.Discount), Money(l.Stones), Money(l.Hallmarking),
            Money(l.Taxable), Money(l.Tax), l.HsnCode, cost && l.Cost is { } c ? Money(c) : null)).ToList();
        var tenders = r.Tenders.OrderBy(t => t.LineNo).Select(t => new SalesReturnTenderDto(
            t.Id, t.LineNo, t.Mode, Money(t.Amount), t.BankAccountId, t.BankAccountName, t.BankAccountKind, t.Reference)).ToList();
        return new SalesReturnDto(
            r.Id, r.Number, r.DraftRef, r.Status, r.OrganizationUnitId, unit?.Name, r.InvoiceId, r.InvoiceNumber, r.InvoiceDate, r.CustomerId, r.CustomerName, r.CustomerCode,
            r.IsWalkIn, r.WalkInName, r.WalkInMobile, reveal ? r.CustomerGstin : SalesFormat.Mask(r.CustomerGstin), r.CustomerStateCode, r.ReturnDate, r.Reason,
            Money(r.MetalValue), Money(r.ValueAddition), Money(r.Making), Money(r.Discount), Money(r.Stones), Money(r.Hallmarking), Money(r.Taxable), Money(r.Cgst),
            Money(r.Sgst), Money(r.Utgst), Money(r.Igst), Money(r.Cess), Money(r.Cgst + r.Sgst + r.Utgst + r.Igst + r.Cess), Money(r.RoundOff), Money(r.Total),
            Money(r.Refunded), Money(r.Credit), Money(r.InvoiceOpen), r.RejectionReason, r.SubmittedAt, r.SubmittedBy, r.PostedAt, r.PostedBy, r.CancelledAt, r.CancelledBy,
            r.StockStatus, r.StockDocumentNumber, r.StockMessage, r.AccountingStatus, r.JournalNumber, r.AccountingMessage, r.CreatedAt, r.CreatedBy, r.ModifiedAt,
            r.ModifiedBy, r.RowVersion, lines, tenders);
    }

    private async Task<IReadOnlyList<SalesReturnSummaryDto>> SummariesAsync(IReadOnlyList<SalesReturn> items, CancellationToken cancellationToken)
    {
        var names = new Dictionary<Guid, string?>();
        foreach (var unitId in items.Select(i => i.OrganizationUnitId).Distinct())
        {
            names[unitId] = (await units.GetAsync(unitId, cancellationToken))?.Name;
        }

        return items.Select(r => new SalesReturnSummaryDto(
            r.Id, r.Number, r.DraftRef, r.Status, r.OrganizationUnitId, names.GetValueOrDefault(r.OrganizationUnitId), r.InvoiceId, r.InvoiceNumber, r.CustomerId,
            r.CustomerName, r.CustomerCode, r.IsWalkIn, r.WalkInName, SalesFormat.Mask(r.WalkInMobile), r.ReturnDate, r.Lines.Count, Money(r.Taxable),
            Money(r.Cgst + r.Sgst + r.Utgst + r.Igst + r.Cess), Money(r.Total), Money(r.Refunded), Money(r.Credit), r.StockStatus, r.StockDocumentNumber,
            r.AccountingStatus, r.JournalNumber, r.CreatedAt)).ToList();
    }
}

public static class SalesReturnQueryHandler
{
    public static Task<SalesReturnDto> Handle(GetSalesReturn query, SalesReturnQueryService service, CancellationToken cancellationToken) =>
        service.GetAsync(query, cancellationToken);

    public static Task<PagedResult<SalesReturnSummaryDto>> Handle(ListSalesReturns query, SalesReturnQueryService service, CancellationToken cancellationToken) =>
        service.ListAsync(query, cancellationToken);

    public static Task<SalesReturnPrintDto> Handle(GetSalesReturnPrint query, SalesReturnQueryService service, CancellationToken cancellationToken) =>
        service.PrintAsync(query, cancellationToken);

    public static Task<ReturnableInvoiceDto> Handle(GetReturnableInvoice query, SalesReturnQueryService service, CancellationToken cancellationToken) =>
        service.ReturnableAsync(query, cancellationToken);

    public static Task<SalesReturnPreviewDto> Handle(PreviewSalesReturn query, SalesReturnQueryService service, CancellationToken cancellationToken) =>
        service.PreviewAsync(query, cancellationToken);

    /// <summary>Export (shared list conventions): up to <c>Export:MaxRows</c>, audited <c>Transaction</c> (filters only, no values).</summary>
    public static async Task<ExportResult<SalesReturnSummaryDto>> Handle(
        ExportSalesReturns query, SalesReturnQueryService service, IAuditPublisher audit, IUnitOfWork unitOfWork, IOptions<ExportOptions> options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var result = ExportResult<SalesReturnSummaryDto>.FromList(await service.ExportRowsAsync(query, options.Value.MaxRows, cancellationToken), options.Value.MaxRows);
        var filters = new Dictionary<string, object?>
        {
            ["search"] = query.Search,
            ["status"] = query.Status,
            ["stockStatus"] = query.StockStatus,
            ["unitId"] = query.UnitId,
            ["customerId"] = query.CustomerId,
            ["invoiceId"] = query.InvoiceId,
            ["from"] = query.From is { } f ? SalesFormat.Date(f) : null,
            ["to"] = query.To is { } t ? SalesFormat.Date(t) : null,
        };
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.Transaction, "sales.return.exported", SalesReturnService.EntityType, result, filters), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }
}
