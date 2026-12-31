using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Sales.Application.Organizations;
using Nexora.Sales.Domain.OldGold;
using Nexora.Sales.Domain.Orders;
using Nexora.Sales.Domain.Pricing;

namespace Nexora.Sales.Application.OldGold;

/// <summary>Reads of old-gold receipts and customer metal balances, the preview and the drawer options (OldGoldExchange.md §5).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class OldGoldQueryService(
    CompanyGuard guard, ISalesOrganizationRepository units, IOldGoldRepository receipts, OldGoldPreparation preparation, SalesOrganizationResolver organizations,
    IInventoryCatalogue inventory, IBankAccounts bankAccounts, IOrderRepository orders, ISalesSettings settings, IPermissionProbe permissions, IDataScope dataScope)
{
    public async Task<OldGoldReceiptDto> GetAsync(GetOldGoldReceipt query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var receipt = await receipts.GetAsync(company.Id, query.Id, cancellationToken) ?? throw new NotFoundException("Old-gold receipt", query.Id);
        return await DetailAsync(receipt, cancellationToken);
    }

    public async Task<PagedResult<OldGoldReceiptSummaryDto>> ListAsync(ListOldGoldReceipts query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (items, total) = await receipts.ListAsync(company.Id, new OldGoldListFilter(
            query.Search, query.Status, query.Settlement, query.StockStatus, query.UnitId, query.CustomerId, query.From, query.To, query.SortBy, query.Descending,
            query.PageNumber, query.PageSize), null, cancellationToken);
        return new PagedResult<OldGoldReceiptSummaryDto>(await SummariesAsync(items, cancellationToken), query.PageNumber, query.PageSize, total);
    }

    public async Task<IReadOnlyList<OldGoldReceiptSummaryDto>> ExportRowsAsync(ExportOldGoldReceipts query, int maxRows, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (items, _) = await receipts.ListAsync(company.Id, new OldGoldListFilter(
            query.Search, query.Status, query.Settlement, query.StockStatus, query.UnitId, query.CustomerId, query.From, query.To, null, true, 1, maxRows + 1), maxRows + 1,
            cancellationToken);
        return await SummariesAsync(items, cancellationToken);
    }

    /// <summary>Print data of a posted receipt (409 <c>sales.status_invalid</c> otherwise): the purchase voucher, walk-in mobile masked (OG-R12).</summary>
    public async Task<OldGoldReceiptPrintDto> PrintAsync(GetOldGoldReceiptPrint query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var receipt = await receipts.GetAsync(company.Id, query.Id, cancellationToken) ?? throw new NotFoundException("Old-gold receipt", query.Id);
        if (receipt.Status != OldGoldStatuses.Posted)
        {
            throw new ConflictException(SalesErrors.StatusInvalid, $"The old-gold receipt is {receipt.Status}; only posted receipts are printed.");
        }

        var unit = await units.GetAsync(receipt.OrganizationUnitId, cancellationToken);
        var detail = await DetailAsync(receipt, cancellationToken);
        return new OldGoldReceiptPrintDto(detail with { WalkInMobile = SalesFormat.Mask(receipt.WalkInMobile) }, unit?.Code ?? string.Empty, unit?.Name ?? string.Empty, company.Name);
    }

    /// <summary>The figures as the save would store them (same checks; walk-in name and payment not required yet).</summary>
    public Task<OldGoldPreviewDto> PreviewAsync(PreviewOldGoldReceipt query, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var existing = query.ReceiptId is { } id ? await receipts.GetAsync(company.Id, id, cancellationToken) ?? throw new NotFoundException("Old-gold receipt", id) : null;
        var p = await preparation.PrepareAsync(company, query.Receipt, existing, true, cancellationToken);
        var lines = p.Lines.Select((l, i) =>
        {
            var net = OldGoldPricing.Net(l.GrossWeight, l.LessWeight);
            var fine = OldGoldPricing.Fine(net, l.TestedPurityPercent);
            var credited = OldGoldPricing.Credited(fine, l.DeductionPercent);
            return new OldGoldPreviewLineDto(i + 1, net, l.TestedPurityPercent, fine, l.DeductionPercent, credited, OldGoldPricing.Value(credited, l.FineRate));
        }).ToList();
        var value = lines.Sum(l => l.Value);
        var threshold = p.Settings.KycThreshold;
        var kyc = threshold > 0m && value >= threshold && !(p.Party is { IsWalkIn: false, HasVerifiedKyc: true });
        return new OldGoldPreviewDto(p.Lines[0].MetalCode, p.Rate.Basis.Code, p.Rate.Basis.PurityPercent, p.Rate.BasisRate, p.Rate.FineRate, lines, lines.Sum(l => l.NetWeight),
            lines.Sum(l => l.FineWeight), lines.Sum(l => l.CreditedFineWeight), value, kyc);
    });

    /// <summary>The drawer's options for a branch in the user's scope (and the customer's open Custom orders).</summary>
    public async Task<OldGoldFormDto> FormAsync(GetOldGoldForm query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var unit = await organizations.RequireUnitAsync(company, query.UnitId, "unitId", cancellationToken);
        if (!(dataScope.IsIgnored || (dataScope.Current is { Granted: true } scope && (scope.AllUnits || scope.UnitIds.Contains(unit.Id)))))
        {
            throw new DataScopeDeniedException(OldGoldService.EntityType, company.Id, unit.Id);
        }

        var locationsTask = inventory.GetLocationsAsync(company.Id, unit.Id, [], cancellationToken);
        var accountsTask = bankAccounts.ListAsync(company.Id, unit.Id, cancellationToken);
        var categoriesTask = inventory.GetCategoriesAsync(company.Id, [], cancellationToken);
        var puritiesTask = inventory.GetPuritiesAsync(company.Id, cancellationToken);
        var settingsTask = settings.GetAsync(company.Id, cancellationToken);
        var walkInTask = preparation.WalkInAsync(company.Id, unit.Id, cancellationToken);
        await Task.WhenAll(locationsTask, accountsTask, categoriesTask, puritiesTask, settingsTask, walkInTask);
        var locations = (await locationsTask).Where(l => l.Receivable && l.UnitId == unit.Id).OrderBy(l => l.Code, StringComparer.Ordinal)
            .Select(l => new OldGoldOptionDto(l.Id, l.Code, l.Name)).ToList();
        var accounts = (await accountsTask).Select(a => new OldGoldBankAccountOptionDto(a.Id, a.MaskedNumber is null ? a.Name : $"{a.Name} {a.MaskedNumber}", a.Kind)).ToList();
        var categories = (await categoriesTask).Where(c => c is { Active: true, Kind: CategoryKinds.Metal, MetalId: not null }).OrderBy(c => c.Code, StringComparer.Ordinal)
            .Select(c => new OldGoldCategoryOptionDto(c.Id, c.Code, c.Name, c.MetalId!.Value, c.MetalCode, c.PurityId, c.PurityCode, c.MainCategoryName)).ToList();
        var purities = (await puritiesTask).Where(p => p.Active).OrderBy(p => p.MetalCode, StringComparer.Ordinal).ThenByDescending(p => p.PurityPercent)
            .Select(p => new OldGoldPurityOptionDto(p.Id, p.MetalId, p.MetalCode, p.Code, p.PurityPercent)).ToList();
        var canOverride = await permissions.HasAsync(SalesPermissions.OldGoldOverride, cancellationToken);
        return new OldGoldFormDto(locations, accounts, categories, purities, (await settingsTask).OldGoldDeductionPercent, canOverride,
            await OpenOrdersAsync(company.Id, unit.Id, query.CustomerId, cancellationToken), await walkInTask is not null);
    }

    public async Task<PagedResult<CustomerMetalBalanceDto>> BalancesAsync(ListCustomerMetalBalances query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (items, total) = await receipts.ListBalancesAsync(company.Id, new MetalBalanceFilter(query.Search, query.UnitId, query.CustomerId, query.OpenOnly, query.PageNumber,
            query.PageSize), null, cancellationToken);
        return new PagedResult<CustomerMetalBalanceDto>(await BalanceRowsAsync(items, cancellationToken), query.PageNumber, query.PageSize, total);
    }

    public async Task<IReadOnlyList<CustomerMetalBalanceDto>> ExportBalancesAsync(ExportCustomerMetalBalances query, int maxRows, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (items, _) = await receipts.ListBalancesAsync(company.Id, new MetalBalanceFilter(query.Search, query.UnitId, query.CustomerId, query.OpenOnly, 1, maxRows + 1),
            maxRows + 1, cancellationToken);
        return await BalanceRowsAsync(items, cancellationToken);
    }

    public async Task<CustomerMetalLedgerPageDto> LedgerAsync(GetCustomerMetalLedger query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var balance = await receipts.GetBalanceAsync(company.Id, query.BalanceId, cancellationToken) ?? throw new NotFoundException("Customer metal balance", query.BalanceId);
        var cost = await permissions.HasAsync(SalesPermissions.CostView, cancellationToken);
        var rows = (await receipts.LedgerAsync(balance.Id, cancellationToken)).Select(e => Ledger(e, cost)).ToList();
        return new CustomerMetalLedgerPageDto((await BalanceRowsAsync([balance], cancellationToken))[0], rows);
    }

    public async Task<OldGoldReceiptDto> DetailAsync(OldGoldReceipt r, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(r);
        var unit = await units.GetAsync(r.OrganizationUnitId, cancellationToken);
        var cost = await permissions.HasAsync(SalesPermissions.CostView, cancellationToken);
        var ledger = r.Status == OldGoldStatuses.Posted ? (await receipts.LedgerOfSourceAsync(r.Id, cancellationToken)).Select(e => Ledger(e, cost)).ToList() : [];
        var lines = r.Lines.OrderBy(l => l.LineNo).Select(l => new OldGoldLineDto(
            l.Id, l.LineNo, l.CategoryId, l.CategoryCode, l.PurityId, l.PurityCode, l.Description, l.Pieces, l.GrossWeight, l.LessWeight, l.NetWeight, l.TestedPurityPercent,
            l.FineWeight, l.DeductionPercent, l.CreditedFineWeight, l.FineRate, Money(l.Value), l.LotId, l.LotNumber)).ToList();
        return new OldGoldReceiptDto(
            r.Id, r.Number, r.DraftRef, r.Status, r.OrganizationUnitId, unit?.Name, r.CustomerId, r.CustomerName, r.CustomerCode, r.IsWalkIn, r.WalkInName, r.WalkInMobile,
            r.ReceiptDate, r.Settlement, r.OrderId, r.OrderNumber, r.LocationId, r.LocationName, r.PaymentMode, r.BankAccountId, r.BankAccountName, r.BankAccountKind,
            r.PaymentReference, r.MetalId, r.MetalCode, r.FineWeight, r.CreditedFineWeight, Money(r.TotalValue), r.Note, r.RejectionReason, r.SubmittedAt, r.SubmittedBy,
            r.PostedAt, r.PostedBy, r.CancelledAt, r.CancelledBy, r.StockStatus, r.StockDocumentNumber, r.StockMessage, r.AccountingStatus, r.JournalNumber,
            r.AccountingMessage, r.CreatedAt, r.CreatedBy, r.ModifiedAt, r.ModifiedBy, r.RowVersion, lines, ledger);
    }

    private static decimal Money(decimal value) => PriceEngine.Money(value);

    private static CustomerMetalLedgerDto Ledger(CustomerMetalLedgerEntry e, bool cost) =>
        new(e.Id, e.EntryDate, e.SourceType, e.SourceId, e.SourceNumber, e.FineWeight, cost ? Money(e.CarriedValue) : null, e.BalanceFineAfter);

    private async Task<IReadOnlyList<OldGoldOptionDto>> OpenOrdersAsync(Guid organizationId, Guid unitId, Guid? customerId, CancellationToken cancellationToken)
    {
        if (customerId is not { } id)
        {
            return [];
        }

        var (items, _) = await orders.ListAsync(organizationId, new OrderListFilter(
            null, null, SalesOrderTypes.Custom, null, unitId, id, null, null, null, null, true, 1, 100), 100, cancellationToken);
        return items.Where(o => o.Number is not null && o.Status is SalesOrderStatuses.Confirmed or SalesOrderStatuses.InProduction or SalesOrderStatuses.Ready
            or SalesOrderStatuses.PartlyInvoiced).Select(o => new OldGoldOptionDto(o.Id, o.Number!, o.Status)).ToList();
    }

    private async Task<Dictionary<Guid, string?>> UnitNamesAsync(IEnumerable<Guid> unitIds, CancellationToken cancellationToken)
    {
        var names = new Dictionary<Guid, string?>();
        foreach (var unitId in unitIds.Distinct())
        {
            names[unitId] = (await units.GetAsync(unitId, cancellationToken))?.Name;
        }

        return names;
    }

    private async Task<IReadOnlyList<CustomerMetalBalanceDto>> BalanceRowsAsync(IReadOnlyList<CustomerMetalBalance> items, CancellationToken cancellationToken)
    {
        var names = await UnitNamesAsync(items.Select(b => b.OrganizationUnitId), cancellationToken);
        var cost = await permissions.HasAsync(SalesPermissions.CostView, cancellationToken);
        return items.Select(b => new CustomerMetalBalanceDto(b.Id, b.OrganizationUnitId, names.GetValueOrDefault(b.OrganizationUnitId), b.CustomerId, b.CustomerName,
            b.CustomerCode, b.MetalId, b.MetalCode, b.FineWeight, cost ? Money(b.CarriedValue) : null, b.UpdatedAt)).ToList();
    }

    private async Task<IReadOnlyList<OldGoldReceiptSummaryDto>> SummariesAsync(IReadOnlyList<OldGoldReceipt> items, CancellationToken cancellationToken)
    {
        var names = await UnitNamesAsync(items.Select(i => i.OrganizationUnitId), cancellationToken);
        return items.Select(r => new OldGoldReceiptSummaryDto(
            r.Id, r.Number, r.DraftRef, r.Status, r.OrganizationUnitId, names.GetValueOrDefault(r.OrganizationUnitId), r.CustomerId, r.CustomerName, r.CustomerCode, r.IsWalkIn,
            r.WalkInName, SalesFormat.Mask(r.WalkInMobile), r.ReceiptDate, r.Settlement, r.OrderNumber, r.MetalCode, r.Lines.Count, r.FineWeight, r.CreditedFineWeight,
            Money(r.TotalValue), r.PaymentMode, r.StockStatus, r.StockDocumentNumber, r.AccountingStatus, r.JournalNumber, r.CreatedAt)).ToList();
    }
}

public static class OldGoldQueryHandler
{
    public static Task<OldGoldReceiptDto> Handle(GetOldGoldReceipt query, OldGoldQueryService service, CancellationToken cancellationToken) =>
        service.GetAsync(query, cancellationToken);

    public static Task<PagedResult<OldGoldReceiptSummaryDto>> Handle(ListOldGoldReceipts query, OldGoldQueryService service, CancellationToken cancellationToken) =>
        service.ListAsync(query, cancellationToken);

    public static Task<OldGoldReceiptPrintDto> Handle(GetOldGoldReceiptPrint query, OldGoldQueryService service, CancellationToken cancellationToken) =>
        service.PrintAsync(query, cancellationToken);

    public static Task<OldGoldPreviewDto> Handle(PreviewOldGoldReceipt query, OldGoldQueryService service, CancellationToken cancellationToken) =>
        service.PreviewAsync(query, cancellationToken);

    public static Task<OldGoldFormDto> Handle(GetOldGoldForm query, OldGoldQueryService service, CancellationToken cancellationToken) =>
        service.FormAsync(query, cancellationToken);

    public static Task<PagedResult<CustomerMetalBalanceDto>> Handle(ListCustomerMetalBalances query, OldGoldQueryService service, CancellationToken cancellationToken) =>
        service.BalancesAsync(query, cancellationToken);

    public static Task<CustomerMetalLedgerPageDto> Handle(GetCustomerMetalLedger query, OldGoldQueryService service, CancellationToken cancellationToken) =>
        service.LedgerAsync(query, cancellationToken);

    /// <summary>Export (shared list conventions): up to <c>Export:MaxRows</c>, audited <c>Transaction</c> (filters only, no values).</summary>
    public static async Task<ExportResult<OldGoldReceiptSummaryDto>> Handle(
        ExportOldGoldReceipts query, OldGoldQueryService service, IAuditPublisher audit, IUnitOfWork unitOfWork, IOptions<ExportOptions> options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var result = ExportResult<OldGoldReceiptSummaryDto>.FromList(await service.ExportRowsAsync(query, options.Value.MaxRows, cancellationToken), options.Value.MaxRows);
        var filters = new Dictionary<string, object?>
        {
            ["search"] = query.Search,
            ["status"] = query.Status,
            ["settlement"] = query.Settlement,
            ["stockStatus"] = query.StockStatus,
            ["unitId"] = query.UnitId,
            ["customerId"] = query.CustomerId,
            ["from"] = query.From is { } f ? SalesFormat.Date(f) : null,
            ["to"] = query.To is { } t ? SalesFormat.Date(t) : null,
        };
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.Transaction, "sales.old-gold.exported", OldGoldService.EntityType, result, filters), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }

    public static async Task<ExportResult<CustomerMetalBalanceDto>> Handle(
        ExportCustomerMetalBalances query, OldGoldQueryService service, IAuditPublisher audit, IUnitOfWork unitOfWork, IOptions<ExportOptions> options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var result = ExportResult<CustomerMetalBalanceDto>.FromList(await service.ExportBalancesAsync(query, options.Value.MaxRows, cancellationToken), options.Value.MaxRows);
        var filters = new Dictionary<string, object?> { ["search"] = query.Search, ["unitId"] = query.UnitId, ["customerId"] = query.CustomerId, ["openOnly"] = query.OpenOnly };
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.Transaction, "sales.old-gold-balances.exported", "CustomerMetalBalance", result, filters), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }
}
