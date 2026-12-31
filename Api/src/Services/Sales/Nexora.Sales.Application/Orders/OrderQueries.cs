using FluentValidation;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Sales.Application.Organizations;
using Nexora.Sales.Domain.Orders;
using Nexora.Sales.Domain.Pricing;

namespace Nexora.Sales.Application.Orders;

public sealed record SalesOrderLineDto(
    Guid Id, int LineNo, string Description, Guid CategoryId, string CategoryCode, string CategoryKind, Guid? MetalId, Guid? PurityId, string? PurityCode,
    decimal? PurityPercent, decimal? EstGrossWeight, decimal? EstNetWeight, decimal? EstFineWeight, int Pieces, string? MakingBasis, decimal? MakingValue,
    decimal? DefaultMakingValue, decimal? WastagePercent, decimal? DefaultWastagePercent, decimal HallmarkCharge, string? StoneDetails, decimal EstStoneValue,
    decimal? ServiceCharge, string? CustomerPiece, string? DesignRef, string? HsnCode, string? TaxCode, decimal? RatePerGram, decimal EstMetalValue,
    decimal EstValueAddition, decimal EstMaking, decimal EstHallmarking, decimal EstLineValue, decimal EstTax, bool PricingOverridden, int PhotoCount, Guid? PieceId,
    string? TagNo, Guid? InvoicedInvoiceId = null, DateTimeOffset? InvoicedAt = null);

/// <summary>A rate lock of the order; C9b: <c>InvoicedWeight</c> = the locked weight consumed by posted invoices.</summary>
public sealed record SalesOrderRateLockDto(
    Guid PurityId, Guid MetalId, string? PurityCode, Guid LockId, decimal RatePerGram, DateTimeOffset LockedAt, decimal EstNetWeight, decimal LockedNetWeight,
    decimal TolerancePercent, decimal InvoicedWeight = 0m);

/// <summary>An advance receipt of the order (C8b); the account name carries the masked number only. C9b: the amount adjusted on invoices.</summary>
public sealed record SalesOrderAdvanceDto(
    Guid Id, string Number, DateOnly AdvanceDate, string Mode, Guid BankAccountId, string BankAccountName, decimal Amount, string? Reference, string AccountingStatus,
    string? JournalNumber, string? AccountingMessage, DateTimeOffset CreatedAt, string? CreatedBy, decimal AdjustedAmount = 0m);

public sealed record SalesOrderDto(
    Guid Id, string? Number, string DraftRef, string Status, string OrderType, string RateOption, Guid UnitId, string? UnitName, Guid CustomerId, string CustomerName,
    string CustomerCode, string? CustomerGstin, string? CustomerStateCode, string? CustomerRegistrationType, DateOnly BookingDate, DateOnly PromisedDate, Guid YearId,
    Guid? KarigarId, string? KarigarName, string? KarigarCode, decimal EstTaxable, decimal EstTax, decimal EstTotal, decimal SuggestedAdvance, bool InterState,
    string? Note, DateTimeOffset? ConfirmedAt, string? ConfirmedBy, DateTimeOffset? ReadyAt, string? ReadyBy, DateTimeOffset? CancelledAt, string? CancelledBy,
    string? CancelReason, DateTimeOffset CreatedAt, string? CreatedBy, DateTimeOffset? ModifiedAt, string? ModifiedBy, uint RowVersion,
    IReadOnlyList<SalesOrderLineDto> Lines, IReadOnlyList<SalesOrderRateLockDto> RateLocks, decimal AdvanceHeld, IReadOnlyList<SalesOrderAdvanceDto> Advances,
    string JobOrderStatus, Guid? JobOrderId, string? JobOrderNumber, string? JobOrderMessage, decimal RefundAmount, decimal ForfeitAmount, string? RefundMode,
    string? RefundBankAccountName, string? PreviousStatus, string? RejectionReason, string AccountingStatus, string? JournalNumber, string? AccountingMessage);

public sealed record SalesOrderSummaryDto(
    Guid Id, string? Number, string DraftRef, string Status, string OrderType, string RateOption, Guid UnitId, string? UnitName, Guid CustomerId, string CustomerName,
    string CustomerCode, string? KarigarName, DateOnly BookingDate, DateOnly PromisedDate, int LineCount, decimal EstNetWeight, decimal EstTotal, decimal SuggestedAdvance,
    decimal? LockedRatePerGram, DateTimeOffset CreatedAt, decimal AdvanceHeld, string JobOrderStatus, string? JobOrderNumber);

public sealed record ListSalesOrders(
    string? Search = null, string? Status = null, string? OrderType = null, string? RateOption = null, Guid? UnitId = null, Guid? CustomerId = null, Guid? KarigarId = null,
    DateOnly? From = null, DateOnly? To = null, string? SortBy = null, bool Descending = true, int PageNumber = PagingLimits.MinPageNumber,
    int PageSize = PagingLimits.DefaultPageSize);

public sealed class ListSalesOrdersValidator : AbstractValidator<ListSalesOrders>
{
    public ListSalesOrdersValidator()
    {
        RuleFor(q => q.PageNumber).ValidPageNumber();
        RuleFor(q => q.PageSize).ValidPageSize();
        RuleFor(q => q.Search).MaximumLength(100);
        RuleFor(q => q.Status).Must(s => s is null || SalesOrderStatuses.All.Contains(s)).WithMessage("Unknown status.");
        RuleFor(q => q.OrderType).Must(s => s is null || SalesOrderTypes.All.Contains(s)).WithMessage("Unknown order type.");
        RuleFor(q => q.RateOption).Must(s => s is null || RateOptions.All.Contains(s)).WithMessage("Unknown gold rate option.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithName("from").WithMessage("'From' must not be after 'To'.");
    }
}

public sealed record GetSalesOrder(Guid Id);

/// <summary>C9b: <c>GET orders/{id}/print</c> (<c>sales.order.print</c>): the data of the order PDF (confirmed orders only).</summary>
public sealed record GetSalesOrderPrint(Guid Id);

/// <summary>C9b: <c>GET orders/{id}/advances/{advanceId}/print</c> (<c>sales.order.print</c>): the data of the advance receipt PDF.</summary>
public sealed record GetSalesAdvancePrint(Guid Id, Guid AdvanceId);

/// <summary>The order PDF: the order (GSTIN masked without <c>parties.taxid.reveal</c>), the branch's registration and the company name.</summary>
public sealed record SalesOrderPrintDto(SalesOrderDto Order, Invoices.SalesInvoiceSellerDto Seller, string CompanyName);

/// <summary>The advance receipt PDF: the order, the advance and the branch's registration.</summary>
public sealed record SalesAdvancePrintDto(SalesOrderDto Order, SalesOrderAdvanceDto Advance, Invoices.SalesInvoiceSellerDto Seller, string CompanyName);

public sealed record ExportSalesOrders(
    string? Search = null, string? Status = null, string? OrderType = null, string? RateOption = null, Guid? UnitId = null, Guid? CustomerId = null, Guid? KarigarId = null,
    DateOnly? From = null, DateOnly? To = null);

public sealed record GetSalesFormOptions;

public sealed record SearchSalesCustomers(string? Query = null, Guid? UnitId = null, int Take = 20);

public sealed record SearchSalesKarigars(string? Query = null, Guid? UnitId = null, int Take = 20);

public sealed record GetSalesRates(DateOnly? Date = null);

public sealed record BranchOptionDto(Guid Id, string Code, string Name);

public sealed record SalesCategoryOptionDto(
    Guid Id, string Code, string Name, string Kind, Guid? MetalId, string? MetalCode, Guid? PurityId, string? PurityCode, decimal? PurityPercent, string MakingBasis,
    decimal MakingValue, decimal WastagePercent, decimal HallmarkCharge, string? HsnCode, Guid? TaxCodeId, string? MainCategoryName);

public sealed record SalesPurityOptionDto(Guid Id, Guid MetalId, string MetalCode, string Code, string Name, decimal PurityPercent, bool IsRateBasis);

/// <summary>Options of the order and invoice drawers; C9: the invoice keys of the user and the company's discount / override limits.</summary>
public sealed record SalesFormOptionsDto(
    IReadOnlyList<BranchOptionDto> Branches, IReadOnlyList<SalesCategoryOptionDto> Categories, IReadOnlyList<SalesPurityOptionDto> Purities, DateOnly Today,
    decimal SuggestedAdvancePercent, decimal RateLockTolerancePercent, bool CanOverridePricing, bool CanOverrideRate = false, bool CanDiscount = false,
    decimal MaxDiscountPercent = 0m, decimal RateOverrideTolerancePercent = 0m, bool RoundOff = false, bool CanCredit = false);

public sealed record SalesPartyOptionDto(Guid Id, string Code, string Name, string? StateCode, string? RegistrationType);

/// <summary><c>GET form/bank-accounts?unitId</c>: bank and cash accounts of the branch for advances and refunds (numbers masked).</summary>
public sealed record GetSalesBankAccounts(Guid? UnitId = null);

public sealed record SalesBankAccountDto(Guid Id, string Name, string Kind, string? MaskedNumber);

/// <summary><c>GET form/pieces?unitId&amp;tagNo</c>: a tagged piece of the branch for a Stock Reservation line.</summary>
public sealed record GetSalesPiece(Guid? UnitId = null, string? TagNo = null);

public sealed record SalesPieceDto(
    Guid Id, string TagNo, Guid CategoryId, string? CategoryCode, string? Description, Guid? PurityId, string? PurityCode, decimal GrossWeight, decimal NetWeight,
    string Status, bool Available);

public sealed record SalesRateDto(Guid MetalId, string MetalCode, Guid PurityId, string PurityCode, decimal PurityPercent, decimal? RatePerGram, DateOnly? RateDate);

/// <summary>Reads of sales orders and the option endpoints of the <i>New order</i> drawer (SalesOrders.md §5).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class SalesOrderQueryService(
    CompanyGuard guard, ISalesOrganizationRepository units, IOrderRepository orders, IPartyDirectory parties, IInventoryCatalogue inventory, ISalesSettings settings,
    IPermissionProbe permissions, IDataScope dataScope, IBankAccounts bankAccounts, IStockReservations stock, SalesOrganizationResolver organizations, ITaxResolver taxes,
    TimeProvider clock)
{
    /// <summary>C9b: print data of a confirmed order (409 <c>sales.status_invalid</c> for drafts).</summary>
    public async Task<SalesOrderPrintDto> PrintAsync(GetSalesOrderPrint query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var (order, seller, company) = await PrintableAsync(query.Id, cancellationToken);
        return new SalesOrderPrintDto(await DetailAsync(order, cancellationToken), seller, company);
    }

    /// <summary>C9b: print data of an advance receipt of the order (404 when the advance is not of the order).</summary>
    public async Task<SalesAdvancePrintDto> AdvancePrintAsync(GetSalesAdvancePrint query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var (order, seller, company) = await PrintableAsync(query.Id, cancellationToken);
        var detail = await DetailAsync(order, cancellationToken);
        var advance = detail.Advances.FirstOrDefault(a => a.Id == query.AdvanceId) ?? throw new NotFoundException("Advance receipt", query.AdvanceId);
        return new SalesAdvancePrintDto(detail, advance, seller, company);
    }

    private async Task<(SalesOrder Order, Invoices.SalesInvoiceSellerDto Seller, string CompanyName)> PrintableAsync(Guid id, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var order = await orders.GetAsync(company.Id, id, cancellationToken) ?? throw new NotFoundException("Sales order", id);
        if (order.Number is null)
        {
            throw new ConflictException(SalesErrors.StatusInvalid, $"The order is {order.Status}; only confirmed orders are printed.");
        }

        var unit = await units.GetAsync(order.OrganizationUnitId, cancellationToken);
        var registration = await taxes.GetRegistrationAsync(company.Id, order.OrganizationUnitId, order.BookingDate, cancellationToken);
        var seller = new Invoices.SalesInvoiceSellerDto(unit?.Code ?? string.Empty, unit?.Name ?? string.Empty, registration?.Gstin, registration?.LegalName,
            registration?.TradeName, registration?.StateCode, registration?.StateName);
        return (order, seller, company.Name);
    }

    public async Task<SalesOrderDto> GetAsync(GetSalesOrder query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var order = await orders.GetAsync(company.Id, query.Id, cancellationToken) ?? throw new NotFoundException("Sales order", query.Id);
        return await DetailAsync(order, cancellationToken);
    }

    public async Task<PagedResult<SalesOrderSummaryDto>> ListAsync(ListSalesOrders query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (items, total) = await orders.ListAsync(company.Id, new OrderListFilter(
            query.Search, query.Status, query.OrderType, query.RateOption, query.UnitId, query.CustomerId, query.KarigarId, query.From, query.To, query.SortBy, query.Descending,
            query.PageNumber, query.PageSize), null, cancellationToken);
        return new PagedResult<SalesOrderSummaryDto>(await SummariesAsync(items, cancellationToken), query.PageNumber, query.PageSize, total);
    }

    public async Task<IReadOnlyList<SalesOrderSummaryDto>> ExportRowsAsync(ExportSalesOrders query, int maxRows, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (items, _) = await orders.ListAsync(company.Id, new OrderListFilter(
            query.Search, query.Status, query.OrderType, query.RateOption, query.UnitId, query.CustomerId, query.KarigarId, query.From, query.To, null, true, 1, maxRows + 1),
            maxRows + 1, cancellationToken);
        return await SummariesAsync(items, cancellationToken);
    }

    /// <summary>The detail; the customer's GSTIN is masked without <c>parties.taxid.reveal</c>.</summary>
    public async Task<SalesOrderDto> DetailAsync(SalesOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        var unit = await units.GetAsync(order.OrganizationUnitId, cancellationToken);
        var reveal = await permissions.HasAsync(SalesPermissions.TaxIdReveal, cancellationToken);
        var purityCodes = order.Lines.Where(l => l.PurityId is not null).GroupBy(l => l.PurityId!.Value).ToDictionary(g => g.Key, g => g.First().PurityCode);
        var o = order;
        return new SalesOrderDto(
            o.Id, o.Number, o.DraftRef, o.Status, o.OrderType, o.RateOption, o.OrganizationUnitId, unit?.Name, o.CustomerId, o.CustomerName, o.CustomerCode,
            reveal ? o.CustomerGstin : SalesFormat.Mask(o.CustomerGstin), o.CustomerStateCode, o.CustomerRegistrationType, o.BookingDate, o.PromisedDate, o.YearId, o.KarigarId,
            o.KarigarName, o.KarigarCode, Money(o.EstTaxable), Money(o.EstTax), Money(o.EstTotal), Money(o.SuggestedAdvance), o.InterState, o.Note, o.ConfirmedAt, o.ConfirmedBy,
            o.ReadyAt, o.ReadyBy, o.CancelledAt, o.CancelledBy, o.CancelReason, o.CreatedAt, o.CreatedBy, o.ModifiedAt, o.ModifiedBy, o.RowVersion,
            o.Lines.OrderBy(l => l.LineNo).Select(Line).ToList(),
            o.RateLocks.OrderBy(l => l.LockedAt).Select(l => new SalesOrderRateLockDto(
                l.PurityId, l.MetalId, purityCodes.GetValueOrDefault(l.PurityId), l.LockId, l.RatePerGram, l.LockedAt, l.EstNetWeight, l.LockedNetWeight, l.TolerancePercent,
                l.InvoicedWeight)).ToList(),
            Money(o.AdvanceHeld),
            o.Advances.OrderBy(a => a.Number, StringComparer.Ordinal).Select(a => new SalesOrderAdvanceDto(
                a.Id, a.Number, a.AdvanceDate, a.Mode, a.BankAccountId, a.BankAccountName, Money(a.Amount), a.Reference, a.AccountingStatus, a.JournalNumber, a.AccountingMessage,
                a.CreatedAt, a.CreatedBy, Money(a.AdjustedAmount))).ToList(),
            o.JobOrderStatus, o.JobOrderId, o.JobOrderNumber, o.JobOrderMessage, Money(o.RefundAmount), Money(o.ForfeitAmount), o.RefundMode, o.RefundBankAccountName,
            o.PreviousStatus, o.RejectionReason, o.AccountingStatus, o.JournalNumber, o.AccountingMessage);
    }

    public static SalesOrderLineDto Line(SalesOrderLine l)
    {
        ArgumentNullException.ThrowIfNull(l);
        return new SalesOrderLineDto(
            l.Id, l.LineNo, l.Description, l.CategoryId, l.CategoryCode, l.CategoryKind, l.MetalId, l.PurityId, l.PurityCode, l.PurityPercent, l.EstGrossWeight, l.EstNetWeight,
            l.EstFineWeight, l.Pieces, l.MakingBasis, l.MakingValue, l.DefaultMakingValue, l.WastagePercent, l.DefaultWastagePercent, Money(l.HallmarkCharge), l.StoneDetails,
            Money(l.EstStoneValue), l.ServiceCharge, l.CustomerPiece, l.DesignRef, l.HsnCode, l.TaxCode, l.RatePerGram, Money(l.EstMetalValue), Money(l.EstValueAddition),
            Money(l.EstMaking), Money(l.EstHallmarking), Money(l.EstLineValue), Money(l.EstTax), l.PricingOverridden, l.PhotoCount, l.PieceId, l.TagNo, l.InvoicedInvoiceId,
            l.InvoicedAt);
    }

    /// <summary>
    /// The drawer lookups serve the order, invoice and (C10a) receipt / refund screens: <c>sales.order.view</c>, <c>sales.invoice.view</c> or
    /// <c>sales.receipt.view</c> (one key per attribute, so the service checks); C14a: and the old-gold screen (<c>sales.oldgold.view</c>).
    /// </summary>
    public async Task RequireDrawerAccessAsync(CancellationToken cancellationToken)
    {
        if (!await permissions.HasAsync(SalesPermissions.OrderView, cancellationToken) && !await permissions.HasAsync(SalesPermissions.InvoiceView, cancellationToken)
            && !await permissions.HasAsync(SalesPermissions.ReceiptView, cancellationToken) && !await permissions.HasAsync(SalesPermissions.OldGoldView, cancellationToken))
        {
            throw new ForbiddenAccessException(
                $"This needs {SalesPermissions.OrderView}, {SalesPermissions.InvoiceView}, {SalesPermissions.ReceiptView} or {SalesPermissions.OldGoldView}.");
        }
    }

    /// <summary>Branches in the user's scope, sale categories with their pricing defaults, karats, today, the order settings and (C9) the invoice limits.</summary>
    public async Task<SalesFormOptionsDto> FormOptionsAsync(CancellationToken cancellationToken)
    {
        await RequireDrawerAccessAsync(cancellationToken);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var companySettings = await settings.GetAsync(company.Id, cancellationToken);
        var categoriesTask = inventory.GetCategoriesAsync(company.Id, [], cancellationToken);
        var puritiesTask = inventory.GetPuritiesAsync(company.Id, cancellationToken);
        await Task.WhenAll(categoriesTask, puritiesTask);
        var branches = (await units.ListSubtreeAsync(company, cancellationToken)).Where(u => u.Active && Visible(u.Id))
            .OrderBy(u => u.Path ?? u.Code, StringComparer.Ordinal).Select(u => new BranchOptionDto(u.Id, u.Code, u.Name)).ToList();
        var categories = (await categoriesTask)
            .Where(c => c.Active && c.Kind is CategoryKinds.Jewellery or CategoryKinds.Metal or CategoryKinds.Service)
            .OrderBy(c => c.MainCategoryName is null).ThenBy(c => c.MainCategoryName, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Select(c => new SalesCategoryOptionDto(
                c.Id, c.Code, c.Name, c.Kind, c.MetalId, c.MetalCode, c.PurityId, c.PurityCode, c.PurityPercent,
                MakingBases.IsKnown(c.MakingBasis) ? c.MakingBasis! : MakingBases.PerGram, c.MakingValue ?? 0m, c.WastagePercent ?? 0m, c.HallmarkCharge, c.HsnCode, c.TaxCodeId,
                c.MainCategoryName))
            .ToList();
        var purities = (await puritiesTask).Where(p => p.Active).OrderBy(p => p.MetalCode).ThenByDescending(p => p.PurityPercent)
            .Select(p => new SalesPurityOptionDto(p.Id, p.MetalId, p.MetalCode, p.Code, p.Name, p.PurityPercent, p.IsRateBasis)).ToList();
        return new SalesFormOptionsDto(
            branches, categories, purities, companySettings.LocalDate(clock.GetUtcNow()), companySettings.SuggestedAdvancePercent, companySettings.RateLockTolerancePercent,
            await permissions.HasAsync(SalesPermissions.OrderOverridePricing, cancellationToken), await permissions.HasAsync(SalesPermissions.InvoiceOverrideRate, cancellationToken),
            await permissions.HasAsync(SalesPermissions.InvoiceDiscount, cancellationToken), companySettings.MaxDiscountPercent, companySettings.RateOverrideTolerancePercent,
            companySettings.RoundOff, await permissions.HasAsync(SalesPermissions.InvoiceCredit, cancellationToken));
    }

    /// <summary>Active named customers for orders and invoices (the walk-in customer is left out, SO-R1; invoices default to it).</summary>
    public async Task<IReadOnlyList<SalesPartyOptionDto>> CustomersAsync(SearchSalesCustomers query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        await RequireDrawerAccessAsync(cancellationToken);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var found = await parties.SearchAsync(company.Id, "Customer", null, query.Query?.Trim(), query.UnitId, Math.Clamp(query.Take, 1, 50), cancellationToken);
        return found.Where(p => p.Active && !p.IsWalkIn).Select(p => new SalesPartyOptionDto(p.Id, p.Code, p.Name, p.StateCode, p.RegistrationType)).ToList();
    }

    /// <summary>Active karigars (suppliers of type job worker) used by the branch.</summary>
    public async Task<IReadOnlyList<SalesPartyOptionDto>> KarigarsAsync(SearchSalesKarigars query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var found = await parties.SearchAsync(company.Id, "Supplier", SalesOrderService.JobWorker, query.Query?.Trim(), query.UnitId, Math.Clamp(query.Take, 1, 50),
            cancellationToken);
        return found.Where(p => p.Active).Select(p => new SalesPartyOptionDto(p.Id, p.Code, p.Name, p.StateCode, p.RegistrationType)).ToList();
    }

    /// <summary>The board rates in force now (or at the end of an earlier day) for the rate text of the drawer.</summary>
    public async Task<IReadOnlyList<SalesRateDto>> RatesAsync(GetSalesRates query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        await RequireDrawerAccessAsync(cancellationToken);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var companySettings = await settings.GetAsync(company.Id, cancellationToken);
        var now = clock.GetUtcNow();
        var today = companySettings.LocalDate(now);
        var date = query.Date ?? today;
        if (date > today)
        {
            throw SalesValidation.Invalid(SalesErrors.DatesInvalid, "date", "The date cannot be in the future.");
        }

        var at = date == today
            ? now
            : new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new TimeOnly(23, 59, 59), DateTimeKind.Unspecified), companySettings.TimeZone), TimeSpan.Zero);
        return (await inventory.GetRatesAsync(company.Id, at, cancellationToken))
            .Select(r => new SalesRateDto(r.MetalId, r.MetalCode, r.PurityId, r.PurityCode, r.PurityPercent, r.RatePerGram, r.RateDate)).ToList();
    }

    /// <summary>Bank and cash accounts of a branch in the user's scope (Engine, <c>accounts.receivables.lookup</c> held by Sales).</summary>
    public async Task<IReadOnlyList<SalesBankAccountDto>> BankAccountsAsync(GetSalesBankAccounts query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        await RequireDrawerAccessAsync(cancellationToken);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var unit = await ScopedUnitAsync(company, query.UnitId, cancellationToken);
        return (await bankAccounts.ListAsync(company.Id, unit.Id, cancellationToken)).OrderBy(a => a.Kind, StringComparer.Ordinal).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .Select(a => new SalesBankAccountDto(a.Id, a.Name, a.Kind, a.MaskedNumber)).ToList();
    }

    /// <summary>A tagged piece of the branch (Stock Reservation line); <c>Available</c> = in stock and not reserved. No cost is returned.</summary>
    public async Task<SalesPieceDto> PieceAsync(GetSalesPiece query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var unit = await ScopedUnitAsync(company, query.UnitId, cancellationToken);
        var tag = query.TagNo?.Trim();
        if (string.IsNullOrEmpty(tag) || tag.Length > 40)
        {
            throw SalesValidation.Invalid(SalesErrors.LineInvalid, "tagNo", "Enter the tag number of the piece.");
        }

        var piece = (await stock.GetPiecesAsync(company.Id, [tag], cancellationToken))
            .FirstOrDefault(p => string.Equals(p.TagNo, tag, StringComparison.OrdinalIgnoreCase) && p.UnitId == unit.Id)
            ?? throw new NotFoundException("Piece", tag);
        return new SalesPieceDto(
            piece.Id, piece.TagNo, piece.CategoryId, piece.CategoryCode, piece.Description, piece.PurityId, piece.PurityCode, piece.GrossWeight, piece.NetWeight, piece.Status,
            piece.ReservedById is null && string.Equals(piece.Status, "InStock", StringComparison.Ordinal));
    }

    public static decimal Money(decimal value) => PriceEngine.Money(value);

    private async Task<Domain.Organizations.SalesOrganization> ScopedUnitAsync(Domain.Organizations.SalesOrganization company, Guid? unitId, CancellationToken cancellationToken)
    {
        var unit = await organizations.RequireUnitAsync(company, unitId ?? Guid.Empty, "unitId", cancellationToken);
        return Visible(unit.Id) ? unit : throw new DataScopeDeniedException(SalesOrderService.EntityType, company.Id, unit.Id);
    }

    private bool Visible(Guid unitId) => dataScope.Current is { Granted: true } scope && (scope.AllUnits || scope.UnitIds.Contains(unitId));

    private async Task<IReadOnlyList<SalesOrderSummaryDto>> SummariesAsync(IReadOnlyList<SalesOrder> items, CancellationToken cancellationToken)
    {
        var names = new Dictionary<Guid, string?>();
        foreach (var unitId in items.Select(o => o.OrganizationUnitId).Distinct())
        {
            names[unitId] = (await units.GetAsync(unitId, cancellationToken))?.Name;
        }

        return items.Select(o => new SalesOrderSummaryDto(
            o.Id, o.Number, o.DraftRef, o.Status, o.OrderType, o.RateOption, o.OrganizationUnitId, names.GetValueOrDefault(o.OrganizationUnitId), o.CustomerId, o.CustomerName,
            o.CustomerCode, o.KarigarName, o.BookingDate, o.PromisedDate, o.Lines.Count, o.Lines.Sum(l => l.EstNetWeight ?? 0m), Money(o.EstTotal), Money(o.SuggestedAdvance),
            o.RateLocks.Count == 1 ? o.RateLocks[0].RatePerGram : null, o.CreatedAt, Money(o.AdvanceHeld), o.JobOrderStatus, o.JobOrderNumber)).ToList();
    }
}

public static class SalesOrderQueryHandler
{
    public static Task<SalesOrderDto> Handle(GetSalesOrder query, SalesOrderQueryService service, CancellationToken cancellationToken) => service.GetAsync(query, cancellationToken);

    public static Task<SalesOrderPrintDto> Handle(GetSalesOrderPrint query, SalesOrderQueryService service, CancellationToken cancellationToken) =>
        service.PrintAsync(query, cancellationToken);

    public static Task<SalesAdvancePrintDto> Handle(GetSalesAdvancePrint query, SalesOrderQueryService service, CancellationToken cancellationToken) =>
        service.AdvancePrintAsync(query, cancellationToken);

    public static Task<PagedResult<SalesOrderSummaryDto>> Handle(ListSalesOrders query, SalesOrderQueryService service, CancellationToken cancellationToken) =>
        service.ListAsync(query, cancellationToken);

    public static Task<SalesFormOptionsDto> Handle(GetSalesFormOptions query, SalesOrderQueryService service, CancellationToken cancellationToken) =>
        service.FormOptionsAsync(cancellationToken);

    public static Task<IReadOnlyList<SalesPartyOptionDto>> Handle(SearchSalesCustomers query, SalesOrderQueryService service, CancellationToken cancellationToken) =>
        service.CustomersAsync(query, cancellationToken);

    public static Task<IReadOnlyList<SalesPartyOptionDto>> Handle(SearchSalesKarigars query, SalesOrderQueryService service, CancellationToken cancellationToken) =>
        service.KarigarsAsync(query, cancellationToken);

    public static Task<IReadOnlyList<SalesBankAccountDto>> Handle(GetSalesBankAccounts query, SalesOrderQueryService service, CancellationToken cancellationToken) =>
        service.BankAccountsAsync(query, cancellationToken);

    public static Task<SalesPieceDto> Handle(GetSalesPiece query, SalesOrderQueryService service, CancellationToken cancellationToken) =>
        service.PieceAsync(query, cancellationToken);

    public static Task<IReadOnlyList<SalesRateDto>> Handle(GetSalesRates query, SalesOrderQueryService service, CancellationToken cancellationToken) =>
        service.RatesAsync(query, cancellationToken);

    /// <summary>Export (shared list conventions): up to <c>Export:MaxRows</c>, audited <c>Transaction</c> (filters only, no values).</summary>
    public static async Task<ExportResult<SalesOrderSummaryDto>> Handle(
        ExportSalesOrders query, SalesOrderQueryService service, IAuditPublisher audit, IUnitOfWork unitOfWork, IOptions<ExportOptions> options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var result = ExportResult<SalesOrderSummaryDto>.FromList(await service.ExportRowsAsync(query, options.Value.MaxRows, cancellationToken), options.Value.MaxRows);
        var filters = new Dictionary<string, object?>
        {
            ["search"] = query.Search,
            ["status"] = query.Status,
            ["orderType"] = query.OrderType,
            ["rateOption"] = query.RateOption,
            ["unitId"] = query.UnitId,
            ["customerId"] = query.CustomerId,
            ["karigarId"] = query.KarigarId,
            ["from"] = query.From is { } f ? SalesFormat.Date(f) : null,
            ["to"] = query.To is { } t ? SalesFormat.Date(t) : null,
        };
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.Transaction, "sales.order.exported", SalesOrderService.EntityType, result, filters), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }
}
