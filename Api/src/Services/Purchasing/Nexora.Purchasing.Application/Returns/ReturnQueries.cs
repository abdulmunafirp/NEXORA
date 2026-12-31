using FluentValidation;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Purchasing.Application.Bills;
using Nexora.Purchasing.Application.Organizations;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.Returns;

namespace Nexora.Purchasing.Application.Returns;

public sealed record ReturnLineDto(
    Guid Id, int LineNo, Guid BillLineId, int? BillLineNo, string LineKind, Guid CategoryId, string CategoryCode, string? Description, Guid? LotId, string? LotNumber,
    IReadOnlyList<Guid> PieceIds, IReadOnlyList<string> TagNumbers, decimal? GrossWeight, decimal? NetWeight, decimal? FineWeight, decimal Amount, decimal CgstAmount,
    decimal SgstAmount, decimal UtgstAmount, decimal IgstAmount, decimal CessAmount, decimal TaxAmount, decimal? StockValue);

/// <summary>A purchase return with its lines; the supplier's GSTIN is masked without <c>parties.taxid.reveal</c>.</summary>
public sealed record ReturnDto(
    Guid Id, string? Number, string DraftRef, string Status, Guid UnitId, string? UnitName, Guid BillId, string BillNumber, Guid PartyId, string PartyName, string PartyCode,
    string? PartyGstin, DateOnly ReturnDate, Guid YearId, string Reason, bool InterState, string TaxTreatment, decimal TaxableAmount, decimal TaxAmount, decimal RoundOff,
    decimal TotalAmount, decimal? StockValue, Guid? ApprovalSubmissionId, string? ApprovedBy, DateTimeOffset? ApprovedAt, string? PostedBy, DateTimeOffset? PostedAt,
    string? RejectionReason, string AccountingStatus, Guid? JournalId, string? JournalNumber, string? AccountingMessage, string StockStatus, Guid? StockDocumentId,
    string? StockDocumentNumber, string? StockMessage, DateTimeOffset CreatedAt, string? CreatedBy, DateTimeOffset? ModifiedAt, string? ModifiedBy, uint RowVersion,
    IReadOnlyList<ReturnLineDto> Lines);

public sealed record ReturnSummaryDto(
    Guid Id, string? Number, string DraftRef, string Status, Guid UnitId, string? UnitName, Guid BillId, string BillNumber, Guid PartyId, string PartyName, string PartyCode,
    DateOnly ReturnDate, int LineCount, decimal TaxableAmount, decimal TaxAmount, decimal TotalAmount, string StockStatus, string? StockDocumentNumber, string AccountingStatus,
    string? JournalNumber, DateTimeOffset CreatedAt);

public sealed record ReturnPreviewLineDto(
    int LineNo, Guid BillLineId, int BillLineNo, string LineKind, string CategoryCode, Guid? LotId, IReadOnlyList<Guid> PieceIds, IReadOnlyList<string> TagNumbers,
    decimal? GrossWeight, decimal? NetWeight, decimal? FineWeight, decimal Amount, decimal CgstAmount, decimal SgstAmount, decimal UtgstAmount, decimal IgstAmount,
    decimal CessAmount, decimal TaxAmount, decimal? RemainingGrossWeight, decimal RemainingAmount);

/// <summary>What the drawer shows: lines with their tax shares and totals. Nothing is saved.</summary>
public sealed record ReturnPreviewDto(
    Guid BillId, string BillNumber, Guid UnitId, DateOnly ReturnDate, string YearCode, bool PeriodOpen, decimal TaxableAmount, decimal TaxAmount, decimal RoundOff,
    decimal TotalAmount, IReadOnlyList<ReturnPreviewLineDto> Lines);

/// <summary>A bill line with what it can still return (live returns deducted) and the stock of its lot.</summary>
public sealed record ReturnableLineDto(
    Guid BillLineId, int LineNo, string LineKind, Guid CategoryId, string CategoryCode, string Description, decimal? PurityPercent, decimal? GrossWeight, decimal? NetWeight,
    decimal Amount, decimal TaxAmount, decimal? ReturnedGrossWeight, decimal ReturnedAmount, decimal? RemainingGrossWeight, decimal RemainingAmount, Guid? LotId,
    string? LotNumber, decimal? LotOpenWeight);

/// <summary>A return of a bill as listed on the bill view.</summary>
public sealed record BillReturnDto(Guid Id, string? Number, string DraftRef, string Status, DateOnly ReturnDate, decimal TotalAmount, string StockStatus, string AccountingStatus);

/// <summary>
/// What a posted bill can still return (<c>GET /bills/{id}/returnable</c>): per line the rest after the live returns and the lot's open
/// weight (null when Inventory did not answer), with the bill's returns. A bill that is not posted has nothing to return.
/// </summary>
public sealed record ReturnableBillDto(
    Guid BillId, string? BillNumber, string Status, Guid UnitId, Guid PartyId, string PartyName, string PartyCode, DateOnly BillDate, decimal TotalAmount, string TaxTreatment,
    string StockStatus, bool StockAvailable, decimal MaxRoundOff, DateOnly Today, IReadOnlyList<ReturnableLineDto> Lines, IReadOnlyList<BillReturnDto> Returns);

public sealed record ListReturns(
    string? Search = null, string? Status = null, string? StockStatus = null, Guid? UnitId = null, Guid? PartyId = null, Guid? BillId = null, DateOnly? From = null,
    DateOnly? To = null, string? SortBy = null, bool Descending = true, int PageNumber = PagingLimits.MinPageNumber, int PageSize = PagingLimits.DefaultPageSize);

public sealed class ListReturnsValidator : AbstractValidator<ListReturns>
{
    public ListReturnsValidator()
    {
        RuleFor(q => q.PageNumber).ValidPageNumber();
        RuleFor(q => q.PageSize).ValidPageSize();
        RuleFor(q => q.Search).MaximumLength(100);
        RuleFor(q => q.Status).Must(s => s is null or BillStatuses.Draft or BillStatuses.Submitted or BillStatuses.Posted or BillStatuses.Rejected or BillStatuses.Cancelled)
            .WithMessage("Unknown status.");
        RuleFor(q => q.StockStatus)
            .Must(s => s is null or ReturnStockStatuses.NotRequired or ReturnStockStatuses.Pending or ReturnStockStatuses.Issued or ReturnStockStatuses.Failed)
            .WithMessage("Unknown stock status.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithName("from").WithMessage("'From' must not be after 'To'.");
    }
}

public sealed record GetReturn(Guid Id);

public sealed record GetReturnableBill(Guid BillId);

public sealed record ExportReturns(
    string? Search = null, string? Status = null, string? StockStatus = null, Guid? UnitId = null, Guid? PartyId = null, Guid? BillId = null, DateOnly? From = null,
    DateOnly? To = null);

/// <summary>Reads of purchase returns (branch scope applies) and what a bill can still return.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class ReturnQueryService(
    CompanyGuard guard, IReturnRepository returns, IBillRepository bills, IPurchasingOrganizationRepository organizations, IStockDirectory stock,
    IPurchasingSettings settings, IPermissionProbe permissions, TimeProvider clock)
{
    public async Task<ReturnDto> GetAsync(GetReturn query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var purchaseReturn = await returns.GetAsync(company.Id, query.Id, cancellationToken) ?? throw new NotFoundException("Purchase return", query.Id);
        return await DetailAsync(purchaseReturn, cancellationToken);
    }

    /// <summary>The detail of a return with the branch name and the bill lines' numbers, descriptions and lots.</summary>
    public async Task<ReturnDto> DetailAsync(PurchaseReturn purchaseReturn, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(purchaseReturn);
        var unit = await organizations.GetAsync(purchaseReturn.OrganizationUnitId, cancellationToken);
        var bill = await bills.GetAsync(purchaseReturn.OrganizationId, purchaseReturn.BillId, cancellationToken);
        var billLines = bill?.Lines.ToDictionary(l => l.Id) ?? new Dictionary<Guid, PurchaseBillLine>();
        var reveal = purchaseReturn.PartyGstin is not null && await permissions.HasAsync(PurchasingPermissions.TaxIdReveal, cancellationToken);
        var r = purchaseReturn;
        return new ReturnDto(
            r.Id, r.Number, r.DraftRef, r.Status, r.OrganizationUnitId, unit?.Name, r.BillId, r.BillNumber, r.PartyId, r.PartyName, r.PartyCode,
            reveal ? r.PartyGstin : PurchasingFormat.Mask(r.PartyGstin), r.ReturnDate, r.YearId, r.Reason, r.InterState, r.TaxTreatment, Money(r.TaxableAmount),
            Money(r.TaxAmount), Money(r.RoundOff), Money(r.TotalAmount), r.StockValue is { } sv ? Money(sv) : null, r.ApprovalSubmissionId, r.ApprovedBy, r.ApprovedAt,
            r.PostedBy, r.PostedAt, r.RejectionReason, r.AccountingStatus, r.JournalId, r.JournalNumber, r.AccountingMessage, r.StockStatus, r.StockDocumentId,
            r.StockDocumentNumber, r.StockMessage, r.CreatedAt, r.CreatedBy, r.ModifiedAt, r.ModifiedBy, r.RowVersion,
            r.Lines.OrderBy(l => l.LineNo).Select(l =>
            {
                var b = billLines.GetValueOrDefault(l.BillLineId);
                return new ReturnLineDto(
                    l.Id, l.LineNo, l.BillLineId, b?.LineNo, l.LineKind, l.CategoryId, l.CategoryCode, b?.Description, l.LotId ?? (l.PieceIds.Length > 0 ? b?.LotId : null),
                    b?.LotNumber, l.PieceIds, l.TagNumbers, l.GrossWeight, l.NetWeight, l.FineWeight, Money(l.Amount), Money(l.CgstAmount), Money(l.SgstAmount),
                    Money(l.UtgstAmount), Money(l.IgstAmount), Money(l.CessAmount), Money(l.TaxAmount), l.StockValue is { } v ? Money(v) : null);
            }).ToList());
    }

    public async Task<PagedResult<ReturnSummaryDto>> ListAsync(ListReturns query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (items, total) = await returns.ListAsync(company.Id, new ReturnListFilter(
            query.Search, query.Status, query.StockStatus, query.UnitId, query.PartyId, query.BillId, query.From, query.To, query.SortBy, query.Descending, query.PageNumber,
            query.PageSize), null, cancellationToken);
        return new PagedResult<ReturnSummaryDto>(await SummariesAsync(items, cancellationToken), query.PageNumber, query.PageSize, total);
    }

    /// <summary>Rows of an export (at most <paramref name="maxRows"/> + 1, so the caller can flag a cut).</summary>
    public async Task<IReadOnlyList<ReturnSummaryDto>> ExportRowsAsync(ExportReturns query, int maxRows, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (items, _) = await returns.ListAsync(company.Id, new ReturnListFilter(
            query.Search, query.Status, query.StockStatus, query.UnitId, query.PartyId, query.BillId, query.From, query.To, null, true, 1, maxRows + 1), maxRows + 1,
            cancellationToken);
        return await SummariesAsync(items, cancellationToken);
    }

    /// <summary>
    /// What the bill can still return (§2.5). The lots' open weight comes from Inventory; when it does not answer the weights are null and
    /// <c>StockAvailable</c> false (the drawer still opens; the save checks the stock again).
    /// </summary>
    public async Task<ReturnableBillDto> ReturnableAsync(GetReturnableBill query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var bill = await bills.GetAsync(company.Id, query.BillId, cancellationToken) ?? throw new NotFoundException("Supplier bill", query.BillId);
        var companySettings = await settings.GetAsync(company.Id, cancellationToken);
        var returned = await returns.ReturnedAsync(bill.Id, Guid.Empty, cancellationToken);
        var lotIds = bill.Lines.Where(l => l.LotId is not null).Select(l => l.LotId!.Value).Distinct().ToList();
        IReadOnlyList<StockLotFacts>? lots = null;
        if (bill.Status == BillStatuses.Posted && lotIds.Count > 0)
        {
            try
            {
                lots = await stock.GetOpenLotsAsync(company.Id, lotIds, cancellationToken);
            }
            catch (DependencyUnavailableException)
            {
                lots = null;
            }
        }

        var posted = bill.Status == BillStatuses.Posted;
        var lines = bill.Lines.OrderBy(l => l.LineNo).Select(l =>
        {
            var done = returned.GetValueOrDefault(l.Id) ?? ReturnDrafter.Nothing;
            var left = ReturnDrafter.Remaining(l, done);
            var isStock = BillLineKinds.IsStock(l.LineKind);
            decimal? lotOpen = l.LotId is { } lotId && lots is not null
                ? lots.FirstOrDefault(x => x.Id == lotId && x.UnitId == bill.OrganizationUnitId)?.OpenGrossWeight ?? 0m
                : null;
            return new ReturnableLineDto(
                l.Id, l.LineNo, l.LineKind, l.CategoryId, l.CategoryCode, l.Description, l.PurityPercent, l.GrossWeight, l.NetWeight, Money(l.Amount), Money(l.TaxAmount),
                isStock ? done.Gross : null, Money(done.Amount), isStock ? (posted ? left.Gross : 0m) : null, posted ? Money(left.Amount) : 0m, l.LotId, l.LotNumber, lotOpen);
        }).ToList();
        var billReturns = (await returns.ListForBillAsync(bill.Id, cancellationToken))
            .Select(r => new BillReturnDto(r.Id, r.Number, r.DraftRef, r.Status, r.ReturnDate, Money(r.TotalAmount), r.StockStatus, r.AccountingStatus)).ToList();
        return new ReturnableBillDto(
            bill.Id, bill.Number, bill.Status, bill.OrganizationUnitId, bill.PartyId, bill.PartyName, bill.PartyCode, bill.BillDate, Money(bill.TotalAmount), bill.TaxTreatment,
            bill.StockStatus, lots is not null || lotIds.Count == 0, companySettings.MaxRoundOff, companySettings.LocalDate(clock.GetUtcNow()), lines, billReturns);
    }

    public static decimal Money(decimal value) => BillQueryService.Money(value);

    private async Task<IReadOnlyList<ReturnSummaryDto>> SummariesAsync(IReadOnlyList<PurchaseReturn> items, CancellationToken cancellationToken)
    {
        var names = new Dictionary<Guid, string?>();
        foreach (var unitId in items.Select(r => r.OrganizationUnitId).Distinct())
        {
            names[unitId] = (await organizations.GetAsync(unitId, cancellationToken))?.Name;
        }

        return items.Select(r => new ReturnSummaryDto(
            r.Id, r.Number, r.DraftRef, r.Status, r.OrganizationUnitId, names.GetValueOrDefault(r.OrganizationUnitId), r.BillId, r.BillNumber, r.PartyId, r.PartyName,
            r.PartyCode, r.ReturnDate, r.Lines.Count, Money(r.TaxableAmount), Money(r.TaxAmount), Money(r.TotalAmount), r.StockStatus, r.StockDocumentNumber, r.AccountingStatus,
            r.JournalNumber, r.CreatedAt)).ToList();
    }
}

public static class ReturnQueryHandler
{
    public static Task<ReturnDto> Handle(GetReturn query, ReturnQueryService service, CancellationToken cancellationToken) => service.GetAsync(query, cancellationToken);

    public static Task<PagedResult<ReturnSummaryDto>> Handle(ListReturns query, ReturnQueryService service, CancellationToken cancellationToken) =>
        service.ListAsync(query, cancellationToken);

    public static Task<ReturnableBillDto> Handle(GetReturnableBill query, ReturnQueryService service, CancellationToken cancellationToken) =>
        service.ReturnableAsync(query, cancellationToken);

    /// <summary>Export (shared list conventions): up to <c>Export:MaxRows</c>, audited <c>Transaction</c> (filters only, no values).</summary>
    public static async Task<ExportResult<ReturnSummaryDto>> Handle(
        ExportReturns query, ReturnQueryService service, IAuditPublisher audit, IUnitOfWork unitOfWork, IOptions<ExportOptions> options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var result = ExportResult<ReturnSummaryDto>.FromList(await service.ExportRowsAsync(query, options.Value.MaxRows, cancellationToken), options.Value.MaxRows);
        var filters = new Dictionary<string, object?>
        {
            ["search"] = query.Search,
            ["status"] = query.Status,
            ["stockStatus"] = query.StockStatus,
            ["unitId"] = query.UnitId,
            ["partyId"] = query.PartyId,
            ["billId"] = query.BillId,
            ["from"] = query.From is { } f ? PurchasingFormat.Date(f) : null,
            ["to"] = query.To is { } t ? PurchasingFormat.Date(t) : null,
        };
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.Transaction, "purchasing.return.exported", ReturnService.EntityType, result, filters), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }
}
