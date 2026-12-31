using FluentValidation;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Purchasing.Application.Organizations;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.Organizations;

namespace Nexora.Purchasing.Application.Bills;

public sealed record BillLineDto(
    Guid Id, int LineNo, string LineKind, Guid CategoryId, string CategoryCode, Guid? MetalId, Guid? PurityId, decimal? PurityPercent, string Description,
    decimal? GrossWeight, decimal? StoneWeight, decimal? NetWeight, decimal? FineWeight, decimal Amount, string? HsnCode, Guid? TaxCodeId, string? TaxCode, Guid? DefaultTaxCodeId,
    decimal? TaxRatePercent, decimal CgstAmount, decimal SgstAmount, decimal UtgstAmount, decimal IgstAmount, decimal CessAmount, decimal TaxAmount, Guid? LotId, string? LotNumber);

/// <summary>A supplier bill with its lines; the supplier's GSTIN is masked without <c>parties.taxid.reveal</c>.</summary>
public sealed record BillDto(
    Guid Id, string? Number, string DraftRef, string Status, Guid UnitId, string? UnitName, Guid PartyId, string PartyName, string PartyCode, string? PartyGstin,
    string? PartyStateCode, string? PartyRegistrationType, string? PartyAddress, string SupplierBillNo, DateOnly BillDate, DateOnly DueDate, Guid YearId, Guid? LocationId,
    string? LocationName, bool InterState, string TaxTreatment, string GstLabel, decimal TaxableAmount, decimal TaxAmount, decimal RoundOff, decimal TotalAmount, bool TaxOverridden,
    int AttachmentCount, string? Note, string? ApprovalType, Guid? ApprovalSubmissionId, string? ApprovedBy, DateTimeOffset? ApprovedAt, string? PostedBy, DateTimeOffset? PostedAt,
    string? RejectionReason, string AccountingStatus, Guid? JournalId, string? JournalNumber, string? AccountingMessage, string StockStatus, Guid? StockDocumentId,
    string? StockDocumentNumber, DateTimeOffset CreatedAt, string? CreatedBy, DateTimeOffset? ModifiedAt, string? ModifiedBy, uint RowVersion, IReadOnlyList<BillLineDto> Lines);

public sealed record BillSummaryDto(
    Guid Id, string? Number, string DraftRef, string Status, Guid UnitId, string? UnitName, Guid PartyId, string PartyName, string PartyCode, string SupplierBillNo,
    DateOnly BillDate, DateOnly DueDate, int LineCount, decimal TaxableAmount, decimal TaxAmount, decimal TotalAmount, string AccountingStatus, string? JournalNumber,
    string StockStatus, string? StockDocumentNumber, int AttachmentCount, bool TaxOverridden, DateTimeOffset CreatedAt);

public sealed record BillPreviewLineDto(
    int LineNo, string LineKind, Guid CategoryId, string CategoryCode, Guid? PurityId, decimal? PurityPercent, string Description, decimal? GrossWeight, decimal? StoneWeight,
    decimal? NetWeight, decimal? FineWeight, decimal Amount, string? HsnCode, Guid? TaxCodeId, string? TaxCode, Guid? DefaultTaxCodeId, decimal? TaxRatePercent,
    decimal CgstAmount, decimal SgstAmount, decimal UtgstAmount, decimal IgstAmount, decimal CessAmount, decimal TaxAmount);

/// <summary>What the drawer shows: computed lines, tax, totals, the default due date and the board-rate hints. Nothing is saved.</summary>
public sealed record BillPreviewDto(
    Guid UnitId, Guid? PartyId, DateOnly BillDate, DateOnly DueDate, string YearCode, bool InterState, string TaxTreatment, string GstLabel, bool TaxPending, bool TaxOverridden,
    decimal TaxableAmount, decimal TaxAmount, decimal RoundOff, decimal TotalAmount, IReadOnlyList<BillPreviewLineDto> Lines, IReadOnlyList<BoardRateHint> BoardRates);

public sealed record ListBills(
    string? Search = null, string? Status = null, Guid? UnitId = null, Guid? PartyId = null, DateOnly? From = null, DateOnly? To = null, string? SortBy = null,
    bool Descending = true, int PageNumber = PagingLimits.MinPageNumber, int PageSize = PagingLimits.DefaultPageSize);

public sealed class ListBillsValidator : AbstractValidator<ListBills>
{
    public ListBillsValidator()
    {
        RuleFor(q => q.PageNumber).ValidPageNumber();
        RuleFor(q => q.PageSize).ValidPageSize();
        RuleFor(q => q.Search).MaximumLength(100);
        RuleFor(q => q.Status).Must(s => s is null or BillStatuses.Draft or BillStatuses.Submitted or BillStatuses.Posted or BillStatuses.Rejected or BillStatuses.Cancelled)
            .WithMessage("Unknown status.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithName("from").WithMessage("'From' must not be after 'To'.");
    }
}

public sealed record GetBill(Guid Id);

public sealed record ExportBills(string? Search = null, string? Status = null, Guid? UnitId = null, Guid? PartyId = null, DateOnly? From = null, DateOnly? To = null);

// ---- Form options (drawer) -----------------------------------------------------------------------------------------

public sealed record SupplierOptionDto(Guid Id, string Code, string Name, string? SupplierType, bool IsKarigar, string? RegistrationType, string? StateCode, int CreditDays, bool ChargesGst);

public sealed record CategoryOptionDto(Guid Id, string Code, string Name, string Kind, Guid? MetalId, string? MetalCode, Guid? PurityId, string? PurityCode, decimal? PurityPercent,
    string? HsnCode, Guid? DefaultTaxCodeId, string? MainCategoryName);

public sealed record PurityOptionDto(Guid Id, Guid MetalId, string MetalCode, string Code, string Name, decimal PurityPercent, bool IsRateBasis);

public sealed record LocationOptionDto(Guid Id, string Code, string Name, string LocationType, string WarehouseName);

public sealed record TaxCodeOptionDto(Guid Id, string Code, string Name, string Treatment, decimal? RatePercent);

public sealed record BranchOptionDto(Guid Id, string Code, string Name);

/// <summary>Everything the drawer needs except suppliers (searched) and locations (per branch).</summary>
public sealed record BillFormOptionsDto(
    IReadOnlyList<BranchOptionDto> Branches, IReadOnlyList<CategoryOptionDto> Categories, IReadOnlyList<PurityOptionDto> Purities, IReadOnlyList<TaxCodeOptionDto> TaxCodes,
    DateOnly Today, decimal MaxRoundOff, bool AttachmentRequired, bool CanOverrideTax);

public sealed record GetBillFormOptions;

public sealed record SearchSuppliers(string? Query, Guid? UnitId, int Take = 20);

public sealed record GetBillLocations(Guid UnitId);

/// <summary>Reads of supplier bills (branch scope applies) and the drawer's options.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class BillQueryService(
    CompanyGuard guard, IBillRepository bills, IPurchasingOrganizationRepository organizations, IPartyDirectory parties, IInventoryCatalogue inventory, ITaxResolver tax,
    IPurchasingSettings settings, IPermissionProbe permissions, IDataScope dataScope, TimeProvider clock)
{
    public const int MaxPageSize = PagingLimits.MaxPageSize;

    public async Task<BillDto> GetAsync(GetBill query, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var bill = await bills.GetAsync(company.Id, query.Id, cancellationToken) ?? throw new NotFoundException("Supplier bill", query.Id);
        return await DetailAsync(bill, cancellationToken);
    }

    /// <summary>The detail of a bill: branch and location names, GSTIN masked unless the user may reveal it.</summary>
    public async Task<BillDto> DetailAsync(PurchaseBill bill, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bill);
        var unit = await organizations.GetAsync(bill.OrganizationUnitId, cancellationToken);
        string? locationName = null;
        if (bill.LocationId is { } locationId)
        {
            try
            {
                var location = (await inventory.GetLocationsAsync(bill.OrganizationId, null, [locationId], cancellationToken)).FirstOrDefault();
                locationName = location is null ? null : $"{location.WarehouseName} / {location.Name}";
            }
            catch (DependencyUnavailableException)
            {
                // The name is a convenience; the bill is shown without it while Inventory is unavailable.
            }
        }

        var reveal = bill.PartyGstin is not null && await permissions.HasAsync(PurchasingPermissions.TaxIdReveal, cancellationToken);
        return new BillDto(
            bill.Id, bill.Number, bill.DraftRef, bill.Status, bill.OrganizationUnitId, unit?.Name, bill.PartyId, bill.PartyName, bill.PartyCode,
            reveal ? bill.PartyGstin : PurchasingFormat.Mask(bill.PartyGstin), bill.PartyStateCode, bill.PartyRegistrationType, bill.PartyAddress, bill.SupplierBillNo,
            bill.BillDate, bill.DueDate, bill.YearId, bill.LocationId, locationName, bill.InterState, bill.TaxTreatment,
            GstLabel(bill.TaxTreatment, bill.Lines.Select(l => (l.TaxRatePercent, l.TaxCodeId))), Money(bill.TaxableAmount), Money(bill.TaxAmount), Money(bill.RoundOff),
            Money(bill.TotalAmount), bill.TaxOverridden, bill.AttachmentCount, bill.Note, bill.ApprovalType, bill.ApprovalSubmissionId, bill.ApprovedBy, bill.ApprovedAt,
            bill.PostedBy, bill.PostedAt, bill.RejectionReason, bill.AccountingStatus, bill.JournalId, bill.JournalNumber, bill.AccountingMessage, bill.StockStatus,
            bill.StockDocumentId, bill.StockDocumentNumber, bill.CreatedAt, bill.CreatedBy, bill.ModifiedAt, bill.ModifiedBy, bill.RowVersion,
            bill.Lines.OrderBy(l => l.LineNo).Select(l => new BillLineDto(
                l.Id, l.LineNo, l.LineKind, l.CategoryId, l.CategoryCode, l.MetalId, l.PurityId, l.PurityPercent, l.Description, l.GrossWeight, l.StoneWeight, l.NetWeight,
                l.FineWeight, Money(l.Amount), l.HsnCode, l.TaxCodeId, l.TaxCode, l.DefaultTaxCodeId, l.TaxRatePercent, Money(l.CgstAmount), Money(l.SgstAmount),
                Money(l.UtgstAmount), Money(l.IgstAmount), Money(l.CessAmount), Money(l.TaxAmount), l.LotId, l.LotNumber)).ToList());
    }

    public async Task<PagedResult<BillSummaryDto>> ListAsync(ListBills query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (items, total) = await bills.ListAsync(company.Id, Filter(query.Search, query.Status, query.UnitId, query.PartyId, query.From, query.To, query.SortBy, query.Descending,
            query.PageNumber, query.PageSize), null, cancellationToken);
        return new PagedResult<BillSummaryDto>(await SummariesAsync(items, cancellationToken), query.PageNumber, query.PageSize, total);
    }

    /// <summary>Rows of an export (at most <paramref name="maxRows"/> + 1, so the caller can flag a cut).</summary>
    public async Task<IReadOnlyList<BillSummaryDto>> ExportRowsAsync(ExportBills query, int maxRows, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (items, _) = await bills.ListAsync(company.Id, Filter(query.Search, query.Status, query.UnitId, query.PartyId, query.From, query.To, null, true, 1, maxRows + 1),
            maxRows + 1, cancellationToken);
        return await SummariesAsync(items, cancellationToken);
    }

    public async Task<BillFormOptionsDto> FormOptionsAsync(CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var companySettings = await settings.GetAsync(company.Id, cancellationToken);
        var today = companySettings.LocalDate(clock.GetUtcNow());
        var categoriesTask = inventory.GetCategoriesAsync(company.Id, [], cancellationToken);
        var puritiesTask = inventory.GetPuritiesAsync(company.Id, null, cancellationToken);
        var codesTask = tax.GetCodesAsync(company.Id, cancellationToken);
        await Task.WhenAll(categoriesTask, puritiesTask, codesTask);
        var codes = await codesTask;
        var hsnDefaults = codes.HsnCodes.Where(h => h.Active).GroupBy(h => h.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().DefaultTaxCodeId, StringComparer.OrdinalIgnoreCase);
        var units = (await organizations.ListSubtreeAsync(company, cancellationToken)).Where(u => u.Active && Visible(u.Id))
            .OrderBy(u => u.Path ?? u.Code, StringComparer.Ordinal).Select(u => new BranchOptionDto(u.Id, u.Code, u.Name)).ToList();
        return new BillFormOptionsDto(
            units,
            (await categoriesTask).Where(c => c.Active && BillLineKinds.All.Contains(c.Kind)).Select(c => new CategoryOptionDto(
                c.Id, c.Code, c.Name, c.Kind, c.MetalId, c.MetalCode, c.PurityId, c.PurityCode, c.PurityPercent, c.HsnCode,
                c.TaxCodeId ?? (c.HsnCode is { } hsn ? hsnDefaults.GetValueOrDefault(hsn) : null), c.MainCategoryName)).ToList(),
            (await puritiesTask).Where(p => p.Active).Select(p => new PurityOptionDto(p.Id, p.MetalId, p.MetalCode, p.Code, p.Name, p.PurityPercent, p.IsRateBasis)).ToList(),
            codes.Codes.Where(c => c.Active).OrderBy(c => c.Code, StringComparer.OrdinalIgnoreCase)
                .Select(c => new TaxCodeOptionDto(c.Id, c.Code, c.Name, c.Treatment, c.RateOn(today))).ToList(),
            today,
            companySettings.MaxRoundOff,
            companySettings.AttachmentRequired,
            await permissions.HasAsync(PurchasingPermissions.BillOverrideTax, cancellationToken));
    }

    public async Task<IReadOnlyList<SupplierOptionDto>> SuppliersAsync(SearchSuppliers query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var found = await parties.SearchAsync(company.Id, query.Query?.Trim(), query.UnitId, Math.Clamp(query.Take, 1, 50), cancellationToken);
        return found.Where(p => p.Active).Select(p => new SupplierOptionDto(
            p.Id, p.Code, p.Name, p.SupplierType, p.SupplierType == "JobWorker", p.RegistrationType, p.StateCode, p.CreditDays,
            !BillDrafter.NotChargingTypes.Contains(p.RegistrationType ?? string.Empty))).ToList();
    }

    public async Task<IReadOnlyList<LocationOptionDto>> LocationsAsync(GetBillLocations query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        if (!Visible(query.UnitId))
        {
            return [];
        }

        return (await inventory.GetLocationsAsync(company.Id, query.UnitId, [], cancellationToken))
            .Where(l => l.Active && !BillDrafter.RefusedLocationTypes.Contains(l.LocationType))
            .Select(l => new LocationOptionDto(l.Id, l.Code, l.Name, l.LocationType, l.WarehouseName)).ToList();
    }

    /// <summary><c>3</c> when every taxed line has one rate, <c>Mixed</c> otherwise, <c>Not charged</c> for suppliers without GST (§1.4).</summary>
    public static string GstLabel(string treatment, IEnumerable<(decimal? Rate, Guid? Code)> lines)
    {
        if (treatment == TaxTreatments.NotCharged)
        {
            return "Not charged";
        }

        var rates = lines.Where(l => l.Code is not null).Select(l => l.Rate ?? 0m).Distinct().ToList();
        return rates.Count switch
        {
            0 => "-",
            1 => PurchasingFormat.Number(rates[0] / 1.000000000000000000000000000000000m),
            _ => "Mixed",
        };
    }

    public static decimal Money(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>A branch the user may work in (data scope; the save itself is checked again by the write check).</summary>
    private bool Visible(Guid unitId) => dataScope.Current is { Granted: true } scope && (scope.AllUnits || scope.UnitIds.Contains(unitId));

    private static BillListFilter Filter(string? search, string? status, Guid? unitId, Guid? partyId, DateOnly? from, DateOnly? to, string? sortBy, bool descending, int page,
        int size) => new(search, status, unitId, partyId, from, to, sortBy, descending, page, size);

    private async Task<IReadOnlyList<BillSummaryDto>> SummariesAsync(IReadOnlyList<PurchaseBill> items, CancellationToken cancellationToken)
    {
        var names = new Dictionary<Guid, string?>();
        foreach (var unitId in items.Select(b => b.OrganizationUnitId).Distinct())
        {
            names[unitId] = (await organizations.GetAsync(unitId, cancellationToken))?.Name;
        }

        return items.Select(b => new BillSummaryDto(
            b.Id, b.Number, b.DraftRef, b.Status, b.OrganizationUnitId, names.GetValueOrDefault(b.OrganizationUnitId), b.PartyId, b.PartyName, b.PartyCode, b.SupplierBillNo,
            b.BillDate, b.DueDate, b.Lines.Count, Money(b.TaxableAmount), Money(b.TaxAmount), Money(b.TotalAmount), b.AccountingStatus, b.JournalNumber, b.StockStatus,
            b.StockDocumentNumber, b.AttachmentCount, b.TaxOverridden, b.CreatedAt)).ToList();
    }
}

public static class BillQueryHandler
{
    public static Task<BillDto> Handle(GetBill query, BillQueryService service, CancellationToken cancellationToken) => service.GetAsync(query, cancellationToken);

    public static Task<PagedResult<BillSummaryDto>> Handle(ListBills query, BillQueryService service, CancellationToken cancellationToken) => service.ListAsync(query, cancellationToken);

    public static Task<BillFormOptionsDto> Handle(GetBillFormOptions query, BillQueryService service, CancellationToken cancellationToken) => service.FormOptionsAsync(cancellationToken);

    public static Task<IReadOnlyList<SupplierOptionDto>> Handle(SearchSuppliers query, BillQueryService service, CancellationToken cancellationToken) =>
        service.SuppliersAsync(query, cancellationToken);

    public static Task<IReadOnlyList<LocationOptionDto>> Handle(GetBillLocations query, BillQueryService service, CancellationToken cancellationToken) =>
        service.LocationsAsync(query, cancellationToken);

    /// <summary>Export (shared list conventions): up to <c>Export:MaxRows</c>, audited <c>Transaction</c> (filters only, no values).</summary>
    public static async Task<ExportResult<BillSummaryDto>> Handle(
        ExportBills query, BillQueryService service, IAuditPublisher audit, IUnitOfWork unitOfWork, IOptions<ExportOptions> options, CancellationToken cancellationToken)
    {
        var result = ExportResult<BillSummaryDto>.FromList(await service.ExportRowsAsync(query, options.Value.MaxRows, cancellationToken), options.Value.MaxRows);
        var filters = new Dictionary<string, object?>
        {
            ["search"] = query.Search,
            ["status"] = query.Status,
            ["unitId"] = query.UnitId,
            ["partyId"] = query.PartyId,
            ["from"] = query.From is { } f ? PurchasingFormat.Date(f) : null,
            ["to"] = query.To is { } t ? PurchasingFormat.Date(t) : null,
        };
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.Transaction, "purchasing.bill.exported", "SupplierBill", result, filters), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }
}
