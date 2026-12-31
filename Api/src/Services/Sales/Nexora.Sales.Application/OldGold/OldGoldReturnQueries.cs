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

/// <summary>Reads of old-gold balance returns, the preview and the Return balance drawer's options (OldGoldExchange.md §3, §5, C14b).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class OldGoldReturnQueryService(
    CompanyGuard guard, ISalesOrganizationRepository units, IOldGoldRepository repository, OldGoldReturnPreparation preparation, IBankAccounts bankAccounts,
    IPermissionProbe permissions)
{
    public async Task<OldGoldReturnDto> GetAsync(GetOldGoldReturn query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var document = await repository.GetReturnAsync(company.Id, query.Id, cancellationToken) ?? throw new NotFoundException("Old-gold balance return", query.Id);
        return await DetailAsync(document, cancellationToken);
    }

    public async Task<PagedResult<OldGoldReturnSummaryDto>> ListAsync(ListOldGoldReturns query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (items, total) = await repository.ListReturnsAsync(company.Id, new OldGoldReturnListFilter(
            query.Search, query.Status, query.Mode, query.StockStatus, query.UnitId, query.CustomerId, query.From, query.To, query.SortBy, query.Descending, query.PageNumber,
            query.PageSize), null, cancellationToken);
        return new PagedResult<OldGoldReturnSummaryDto>(await SummariesAsync(items, cancellationToken), query.PageNumber, query.PageSize, total);
    }

    public async Task<IReadOnlyList<OldGoldReturnSummaryDto>> ExportRowsAsync(ExportOldGoldReturns query, int maxRows, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (items, _) = await repository.ListReturnsAsync(company.Id, new OldGoldReturnListFilter(
            query.Search, query.Status, query.Mode, query.StockStatus, query.UnitId, query.CustomerId, query.From, query.To, null, true, 1, maxRows + 1), maxRows + 1,
            cancellationToken);
        return await SummariesAsync(items, cancellationToken);
    }

    /// <summary>Print data of a posted return (409 <c>sales.status_invalid</c> otherwise).</summary>
    public async Task<OldGoldReturnPrintDto> PrintAsync(GetOldGoldReturnPrint query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var document = await repository.GetReturnAsync(company.Id, query.Id, cancellationToken) ?? throw new NotFoundException("Old-gold balance return", query.Id);
        if (document.Status != OldGoldStatuses.Posted)
        {
            throw new ConflictException(SalesErrors.StatusInvalid, $"The old-gold balance return is {document.Status}; only posted returns are printed.");
        }

        var unit = await units.GetAsync(document.OrganizationUnitId, cancellationToken);
        return new OldGoldReturnPrintDto(await DetailAsync(document, cancellationToken), unit?.Code ?? string.Empty, unit?.Name ?? string.Empty, company.Name);
    }

    /// <summary>The figures as the save would store them (same checks; payment and lots not required yet).</summary>
    public Task<OldGoldReturnPreviewDto> PreviewAsync(PreviewOldGoldReturn query, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var existing = query.ReturnId is { } id ? await repository.GetReturnAsync(company.Id, id, cancellationToken) ?? throw new NotFoundException("Old-gold balance return", id) : null;
        var p = await preparation.PrepareAsync(company, query.Return, existing, true, cancellationToken);
        var cost = await permissions.HasAsync(SalesPermissions.CostView, cancellationToken);
        var fine = query.Return.FineWeight ?? 0m;
        var lines = p.Lines.Select((l, i) => new OldGoldReturnPreviewLineDto(i + 1, l.LotId, l.LotNumber, l.PurityPercent, l.GrossWeight,
            OldGoldPricing.Fine(l.GrossWeight, l.PurityPercent))).ToList();
        decimal? amount = p.Rate is { } rate ? OldGoldPricing.Value(fine, rate.FineRate) : null;
        var carried = p.Balance.CarriedFor(fine);
        return new OldGoldReturnPreviewDto(
            p.Balance.MetalCode, p.Balance.FineWeight, p.Available, cost ? Money(p.Balance.CarriedValue) : null, fine, p.Rate?.Basis.Code, p.Rate?.BasisRate, p.Rate?.FineRate,
            amount, cost ? carried : null, cost && amount is { } paid ? Money(carried - paid) : null, lines, lines.Sum(l => l.FineWeight));
    });

    /// <summary>The drawer's options: the customer's open balances at the branch, the branch's accounts and (metal given) the lots that may be given back.</summary>
    public async Task<OldGoldReturnFormDto> FormAsync(GetOldGoldReturnForm query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var unit = await preparation.RequireUnitAsync(company, query.UnitId, cancellationToken);
        var cost = await permissions.HasAsync(SalesPermissions.CostView, cancellationToken);
        var balances = new List<OldGoldReturnBalanceDto>();
        foreach (var b in (await repository.CustomerBalancesAsync(company.Id, unit.Id, query.CustomerId, null, cancellationToken)).Where(b => b.FineWeight > 0m))
        {
            var pending = await repository.PendingReturnFineAsync(company.Id, unit.Id, query.CustomerId, b.MetalId, Guid.Empty, cancellationToken);
            balances.Add(new OldGoldReturnBalanceDto(b.MetalId, b.MetalCode, b.FineWeight, Math.Max(0m, b.FineWeight - pending), cost ? Money(b.CarriedValue) : null));
        }

        var accounts = (await bankAccounts.ListAsync(company.Id, unit.Id, cancellationToken))
            .Select(a => new OldGoldBankAccountOptionDto(a.Id, a.MaskedNumber is null ? a.Name : $"{a.Name} {a.MaskedNumber}", a.Kind)).ToList();
        var lots = query.MetalId is { } metalId
            ? (await preparation.AvailableLotsAsync(company.Id, unit.Id, metalId, [], cancellationToken)).OrderBy(l => l.LotNo, StringComparer.Ordinal)
                .Select(l => new OldGoldReturnLotDto(l.Id, l.LotNo, l.CategoryCode, l.PurityCode, l.PurityPercent, l.OpenGrossWeight, l.OpenFineWeight)).ToList()
            : [];
        return new OldGoldReturnFormDto(balances, accounts, lots);
    }

    public async Task<OldGoldReturnDto> DetailAsync(OldGoldReturn r, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(r);
        var unit = await units.GetAsync(r.OrganizationUnitId, cancellationToken);
        var cost = await permissions.HasAsync(SalesPermissions.CostView, cancellationToken);
        var ledger = r.Status == OldGoldStatuses.Posted
            ? (await repository.LedgerOfSourceAsync(r.Id, cancellationToken)).Select(e => new CustomerMetalLedgerDto(
                e.Id, e.EntryDate, e.SourceType, e.SourceId, e.SourceNumber, e.FineWeight, cost ? Money(e.CarriedValue) : null, e.BalanceFineAfter)).ToList()
            : [];
        var lines = r.Lines.OrderBy(l => l.LineNo).Select(l => new OldGoldReturnLineDto(
            l.Id, l.LineNo, l.LotId, l.LotNumber, l.CategoryCode, l.PurityCode, l.PurityPercent, l.GrossWeight, l.FineWeight, cost && l.Cost is { } c ? Money(c) : null)).ToList();
        return new OldGoldReturnDto(
            r.Id, r.Number, r.DraftRef, r.Status, r.OrganizationUnitId, unit?.Name, r.CustomerId, r.CustomerName, r.CustomerCode, r.MetalId, r.MetalCode, r.ReturnDate, r.Mode,
            r.PaymentMode, r.BankAccountId, r.BankAccountName, r.BankAccountKind, r.PaymentReference, r.FineWeight, r.FineRate, Money(r.Amount),
            cost && r.CarriedReleased is { } carried ? Money(carried) : null, cost && r.Cost is { } total ? Money(total) : null, cost ? r.GainLoss : null, r.Note,
            r.RejectionReason, r.SubmittedAt, r.SubmittedBy, r.PostedAt, r.PostedBy, r.CancelledAt, r.CancelledBy, r.StockStatus, r.StockDocumentNumber, r.StockMessage,
            r.AccountingStatus, r.JournalNumber, r.AccountingMessage, r.CreatedAt, r.CreatedBy, r.ModifiedAt, r.ModifiedBy, r.RowVersion, lines, ledger);
    }

    private static decimal Money(decimal value) => PriceEngine.Money(value);

    private async Task<IReadOnlyList<OldGoldReturnSummaryDto>> SummariesAsync(IReadOnlyList<OldGoldReturn> items, CancellationToken cancellationToken)
    {
        var names = new Dictionary<Guid, string?>();
        foreach (var unitId in items.Select(i => i.OrganizationUnitId).Distinct())
        {
            names[unitId] = (await units.GetAsync(unitId, cancellationToken))?.Name;
        }

        return items.Select(r => new OldGoldReturnSummaryDto(
            r.Id, r.Number, r.DraftRef, r.Status, r.OrganizationUnitId, names.GetValueOrDefault(r.OrganizationUnitId), r.CustomerId, r.CustomerName, r.CustomerCode, r.ReturnDate,
            r.Mode, r.MetalCode, r.FineWeight, Money(r.Amount), r.Lines.Count, r.PaymentMode, r.StockStatus, r.StockDocumentNumber, r.AccountingStatus, r.JournalNumber,
            r.CreatedAt)).ToList();
    }
}

public static class OldGoldReturnQueryHandler
{
    public static Task<OldGoldReturnDto> Handle(GetOldGoldReturn query, OldGoldReturnQueryService service, CancellationToken cancellationToken) =>
        service.GetAsync(query, cancellationToken);

    public static Task<PagedResult<OldGoldReturnSummaryDto>> Handle(ListOldGoldReturns query, OldGoldReturnQueryService service, CancellationToken cancellationToken) =>
        service.ListAsync(query, cancellationToken);

    public static Task<OldGoldReturnPrintDto> Handle(GetOldGoldReturnPrint query, OldGoldReturnQueryService service, CancellationToken cancellationToken) =>
        service.PrintAsync(query, cancellationToken);

    public static Task<OldGoldReturnPreviewDto> Handle(PreviewOldGoldReturn query, OldGoldReturnQueryService service, CancellationToken cancellationToken) =>
        service.PreviewAsync(query, cancellationToken);

    public static Task<OldGoldReturnFormDto> Handle(GetOldGoldReturnForm query, OldGoldReturnQueryService service, CancellationToken cancellationToken) =>
        service.FormAsync(query, cancellationToken);

    /// <summary>Export (shared list conventions): up to <c>Export:MaxRows</c>, audited <c>Transaction</c> (filters only, no values).</summary>
    public static async Task<ExportResult<OldGoldReturnSummaryDto>> Handle(
        ExportOldGoldReturns query, OldGoldReturnQueryService service, IAuditPublisher audit, IUnitOfWork unitOfWork, IOptions<ExportOptions> options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var result = ExportResult<OldGoldReturnSummaryDto>.FromList(await service.ExportRowsAsync(query, options.Value.MaxRows, cancellationToken), options.Value.MaxRows);
        var filters = new Dictionary<string, object?>
        {
            ["search"] = query.Search,
            ["status"] = query.Status,
            ["mode"] = query.Mode,
            ["stockStatus"] = query.StockStatus,
            ["unitId"] = query.UnitId,
            ["customerId"] = query.CustomerId,
            ["from"] = query.From is { } f ? SalesFormat.Date(f) : null,
            ["to"] = query.To is { } t ? SalesFormat.Date(t) : null,
        };
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.Transaction, "sales.old-gold-returns.exported", OldGoldReturnService.EntityType, result, filters),
            cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }
}
