using FluentValidation;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Reporting.Domain.Operational;

namespace Nexora.Reporting.Application.Reports;

// Phase 4 C12a operational reports (OperationalReports.md §2.1–§2.4): sales register, purchase register, GST summary, order book.
// Each equals its source screen for the same filters (OP-R12). Author: admin@nexroa.com · © 2026 NEXORA.

public static class OperationalReportErrors
{
    public const string TypesInvalid = "report.types_invalid";
    public const string LevelInvalid = "report.level_invalid";
    public const string GroupInvalid = "report.group_invalid";
    public const string StatusesInvalid = "report.statuses_invalid";
    public const string KindsInvalid = "report.kinds_invalid";

    /// <summary>C12b (OperationalReports.md §4.3): an unknown group key, a missing metal or a range too long.</summary>
    public const string ParameterInvalid = "report.parameter_invalid";
}

public static class RegisterLevels
{
    public const string Document = "document";
    public const string Line = "line";

    public static bool IsValid(string? level) => level is null or Document or Line;
}

public static class GstGroups
{
    public const string Rate = "rate";
    public const string Hsn = "hsn";
    public const string State = "state";

    public static bool IsValid(string? group) => group is null or Rate or Hsn or State;
}

/// <summary>Sections of the GST summary.</summary>
public static class GstSections
{
    public const string Output = "Output";
    public const string Input = "Input";
    public const string CreditNotes = "CreditNotes";
    public const string DebitNotes = "DebitNotes";
}

/// <summary>Sales order statuses of the order book; the open ones are its default (R16).</summary>
public static class OrderBookStatuses
{
    public static IReadOnlyList<string> All { get; } = ["Confirmed", "InProduction", "Ready", "CancelPending", "Cancelled", "PartlyInvoiced", "Invoiced"];

    public static IReadOnlyList<string> Open { get; } = ["Confirmed", "InProduction", "Ready", "PartlyInvoiced", "CancelPending"];
}

public static class PurchaseLineKinds
{
    public static IReadOnlyList<string> All { get; } = ["Metal", "Jewellery", "Stone", "Service"];
}

// ---- Sales register ---------------------------------------------------------------------------------------------------

public sealed record GetSalesRegister(
    DateOnly? From, DateOnly? To, IReadOnlyList<Guid>? UnitIds, IReadOnlyList<string>? Types, Guid? CustomerId, IReadOnlyList<Guid>? MainCategoryIds,
    IReadOnlyList<Guid>? CategoryIds, string? Level,
    int PageNumber = PagingLimits.MinPageNumber, int PageSize = PagingLimits.DefaultPageSize);

/// <summary>A document row (returns negative).</summary>
public sealed record SalesRegisterDocumentDto(
    Guid DocumentId, DateOnly Date, string Number, string Type, Guid UnitId, string? UnitCode, Guid? PartyId, string PartyName, bool IsWalkIn, bool B2b, bool InterState,
    string? StateCode, string? OrderNumber, string? OriginalDocumentNumber, int Pieces, decimal GrossWeight, decimal NetWeight, decimal FineWeight, decimal MetalValue,
    decimal ValueAddition, decimal Making, decimal Stones, decimal Hallmarking, decimal Discount, decimal ServiceCharges, decimal Taxable, decimal Cgst, decimal Sgst,
    decimal Utgst, decimal Igst, decimal Cess, decimal RoundOff, decimal Total, string? TenderSummary);

/// <summary>A line row (returns negative).</summary>
public sealed record SalesRegisterLineDto(
    Guid DocumentId, DateOnly Date, string Number, string Type, Guid UnitId, string? UnitCode, string PartyName, int LineNo, string LineKind, string? TagNumber,
    string Description, Guid CategoryId, string CategoryCode, string? PurityCode, string? HsnCode, string? TaxCode, decimal TaxRatePercent, int Pieces, decimal GrossWeight,
    decimal StoneWeight, decimal NetWeight, decimal FineWeight, decimal? RatePerGram, decimal MetalValue, decimal ValueAddition, decimal Making, decimal Stones,
    decimal Hallmarking, decimal ServiceCharge, decimal Discount, decimal Taxable, decimal Cgst, decimal Sgst, decimal Utgst, decimal Igst, decimal Cess, decimal LineValue,
    string? MainCategoryName);

/// <summary>Totals of the whole filtered set (line level: round-off 0, total = Σ line value).</summary>
public sealed record SalesRegisterTotalsDto(
    long Documents, long Lines, long Pieces, decimal GrossWeight, decimal NetWeight, decimal FineWeight, decimal MetalValue, decimal ValueAddition, decimal Making,
    decimal Stones, decimal Hallmarking, decimal Discount, decimal ServiceCharges, decimal Taxable, decimal Cgst, decimal Sgst, decimal Utgst, decimal Igst, decimal Cess,
    decimal RoundOff, decimal Total)
{
    public decimal Tax => Cgst + Sgst + Utgst + Igst + Cess;
}

public sealed record SalesRegisterDto(
    DateOnly From, DateOnly To, string Level, PagedResult<SalesRegisterDocumentDto>? Documents, PagedResult<SalesRegisterLineDto>? Lines, SalesRegisterTotalsDto Totals,
    IReadOnlyList<MainCategoryTotalDto> CategoryTotals, OperationalReportMeta Meta);

public sealed class GetSalesRegisterValidator : AbstractValidator<GetSalesRegister>
{
    public GetSalesRegisterValidator()
    {
        OperationalRules.Range(this, q => q.From, q => q.To);
        RuleFor(q => q.Types).Must(t => t is null || t.All(x => SalesDocumentTypes.All.Contains(x))).WithErrorCode(OperationalReportErrors.TypesInvalid)
            .WithMessage("Types are Invoice and Return.");
        RuleFor(q => q.Level).Must(RegisterLevels.IsValid).WithErrorCode(OperationalReportErrors.LevelInvalid).WithMessage("Level is document or line.");
        RuleFor(q => q.PageNumber).GreaterThanOrEqualTo(PagingLimits.MinPageNumber);
        RuleFor(q => q.PageSize).InclusiveBetween(PagingLimits.MinPageSize, PagingLimits.MaxPageSize);
    }
}

public static class GetSalesRegisterHandler
{
    public static async Task<SalesRegisterDto> Handle(GetSalesRegister query, OperationalReportGate gate, CancellationToken cancellationToken)
    {
        await using var report = await gate.OpenAsync(query.UnitIds, cancellationToken);
        var filter = new SalesRegisterFilter(query.From!.Value, query.To!.Value, query.Types is { Count: > 0 } t ? t : SalesDocumentTypes.All, query.CustomerId,
            await gate.CategoryFilterAsync(report, query.MainCategoryIds, query.CategoryIds, cancellationToken));
        var level = query.Level ?? RegisterLevels.Document;
        var offset = PagingLimits.Skip(query.PageNumber, query.PageSize);
        PagedResult<SalesRegisterDocumentDto>? documents = null;
        PagedResult<SalesRegisterLineDto>? lines = null;
        SalesRegisterTotalsDto totals;
        if (level == RegisterLevels.Line)
        {
            (totals, var rows) = await gate.Reader.SalesLinesAsync(report.CompanyId, report.Scope, filter, offset, query.PageSize, cancellationToken);
            gate.EnsureWithinCap(totals.Lines);
            var codes = await gate.UnitCodesAsync(rows.Select(r => r.UnitId), cancellationToken);
            lines = new PagedResult<SalesRegisterLineDto>([.. rows.Select(r => r with { UnitCode = codes.GetValueOrDefault(r.UnitId) })], query.PageNumber, query.PageSize, totals.Lines);
        }
        else
        {
            (totals, var rows) = await gate.Reader.SalesDocumentsAsync(report.CompanyId, report.Scope, filter, offset, query.PageSize, cancellationToken);
            gate.EnsureWithinCap(totals.Documents);
            var codes = await gate.UnitCodesAsync(rows.Select(r => r.UnitId), cancellationToken);
            documents = new PagedResult<SalesRegisterDocumentDto>([.. rows.Select(r => r with { UnitCode = codes.GetValueOrDefault(r.UnitId) })], query.PageNumber, query.PageSize,
                totals.Documents);
        }

        var categories = CategoryTotals.Build(await gate.Reader.SalesCategoryTotalsAsync(report.CompanyId, report.Scope, filter, cancellationToken));
        return new SalesRegisterDto(filter.From, filter.To, level, documents, lines, totals, categories, await gate.MetaAsync(report, cancellationToken));
    }
}

// ---- Purchase register ------------------------------------------------------------------------------------------------

public sealed record GetPurchaseRegister(
    DateOnly? From, DateOnly? To, IReadOnlyList<Guid>? UnitIds, IReadOnlyList<string>? Types, Guid? PartyId, IReadOnlyList<string>? Kinds,
    IReadOnlyList<Guid>? MainCategoryIds, IReadOnlyList<Guid>? CategoryIds, string? Level,
    int PageNumber = PagingLimits.MinPageNumber, int PageSize = PagingLimits.DefaultPageSize);

public sealed record PurchaseRegisterDocumentDto(
    Guid DocumentId, DateOnly Date, string Number, string Type, Guid UnitId, string? UnitCode, Guid PartyId, string PartyName, string? SupplierBillNo, DateOnly? DueDate,
    bool B2b, bool InterState, string? StateCode, string TaxTreatment, string? OriginalDocumentNumber, decimal GrossWeight, decimal NetWeight, decimal FineWeight,
    decimal Taxable, decimal Cgst, decimal Sgst, decimal Utgst, decimal Igst, decimal Cess, decimal Tax, decimal RoundOff, decimal Total);

public sealed record PurchaseRegisterLineDto(
    Guid DocumentId, DateOnly Date, string Number, string Type, Guid UnitId, string? UnitCode, string PartyName, string? SupplierBillNo, int LineNo, string LineKind,
    string Description, Guid CategoryId, string CategoryCode, decimal? PurityPercent, string? HsnCode, string? TaxCode, decimal? TaxRatePercent, decimal? GrossWeight,
    decimal? StoneWeight, decimal? NetWeight, decimal? FineWeight, decimal Amount, decimal Cgst, decimal Sgst, decimal Utgst, decimal Igst, decimal Cess, decimal Tax,
    string? MainCategoryName);

public sealed record PurchaseRegisterTotalsDto(
    long Documents, long Lines, decimal GrossWeight, decimal NetWeight, decimal FineWeight, decimal Taxable, decimal Cgst, decimal Sgst, decimal Utgst, decimal Igst,
    decimal Cess, decimal Tax, decimal RoundOff, decimal Total);

public sealed record PurchaseRegisterDto(
    DateOnly From, DateOnly To, string Level, PagedResult<PurchaseRegisterDocumentDto>? Documents, PagedResult<PurchaseRegisterLineDto>? Lines,
    PurchaseRegisterTotalsDto Totals, IReadOnlyList<MainCategoryTotalDto> CategoryTotals, OperationalReportMeta Meta);

public sealed class GetPurchaseRegisterValidator : AbstractValidator<GetPurchaseRegister>
{
    public GetPurchaseRegisterValidator()
    {
        OperationalRules.Range(this, q => q.From, q => q.To);
        RuleFor(q => q.Types).Must(t => t is null || t.All(x => PurchaseDocumentTypes.All.Contains(x))).WithErrorCode(OperationalReportErrors.TypesInvalid)
            .WithMessage("Types are Bill and Return.");
        RuleFor(q => q.Kinds).Must(k => k is null || k.All(x => PurchaseLineKinds.All.Contains(x))).WithErrorCode(OperationalReportErrors.KindsInvalid)
            .WithMessage($"Line kinds are {string.Join(", ", PurchaseLineKinds.All)}.");
        RuleFor(q => q.Level).Must(RegisterLevels.IsValid).WithErrorCode(OperationalReportErrors.LevelInvalid).WithMessage("Level is document or line.");
        RuleFor(q => q.PageNumber).GreaterThanOrEqualTo(PagingLimits.MinPageNumber);
        RuleFor(q => q.PageSize).InclusiveBetween(PagingLimits.MinPageSize, PagingLimits.MaxPageSize);
    }
}

public static class GetPurchaseRegisterHandler
{
    public static async Task<PurchaseRegisterDto> Handle(GetPurchaseRegister query, OperationalReportGate gate, CancellationToken cancellationToken)
    {
        await using var report = await gate.OpenAsync(query.UnitIds, cancellationToken);
        var filter = new PurchaseRegisterFilter(query.From!.Value, query.To!.Value, query.Types is { Count: > 0 } t ? t : PurchaseDocumentTypes.All, query.PartyId,
            query.Kinds is { Count: > 0 } k ? k : null, await gate.CategoryFilterAsync(report, query.MainCategoryIds, query.CategoryIds, cancellationToken));
        var level = query.Level ?? RegisterLevels.Document;
        var offset = PagingLimits.Skip(query.PageNumber, query.PageSize);
        PagedResult<PurchaseRegisterDocumentDto>? documents = null;
        PagedResult<PurchaseRegisterLineDto>? lines = null;
        PurchaseRegisterTotalsDto totals;
        if (level == RegisterLevels.Line)
        {
            (totals, var rows) = await gate.Reader.PurchaseLinesAsync(report.CompanyId, report.Scope, filter, offset, query.PageSize, cancellationToken);
            gate.EnsureWithinCap(totals.Lines);
            var codes = await gate.UnitCodesAsync(rows.Select(r => r.UnitId), cancellationToken);
            lines = new PagedResult<PurchaseRegisterLineDto>([.. rows.Select(r => r with { UnitCode = codes.GetValueOrDefault(r.UnitId) })], query.PageNumber, query.PageSize, totals.Lines);
        }
        else
        {
            (totals, var rows) = await gate.Reader.PurchaseDocumentsAsync(report.CompanyId, report.Scope, filter, offset, query.PageSize, cancellationToken);
            gate.EnsureWithinCap(totals.Documents);
            var codes = await gate.UnitCodesAsync(rows.Select(r => r.UnitId), cancellationToken);
            documents = new PagedResult<PurchaseRegisterDocumentDto>([.. rows.Select(r => r with { UnitCode = codes.GetValueOrDefault(r.UnitId) })], query.PageNumber,
                query.PageSize, totals.Documents);
        }

        var categories = CategoryTotals.Build(await gate.Reader.PurchaseCategoryTotalsAsync(report.CompanyId, report.Scope, filter, cancellationToken));
        return new PurchaseRegisterDto(filter.From, filter.To, level, documents, lines, totals, categories, await gate.MetaAsync(report, cancellationToken));
    }
}

// ---- GST summary ------------------------------------------------------------------------------------------------------

public sealed record GetGstSummary(DateOnly? From, DateOnly? To, IReadOnlyList<Guid>? UnitIds, string? GroupBy);

/// <summary>
/// One group of a section: the key parts that apply (rate always; HSN or place-of-supply state by the grouping), the B2B and inter-state
/// split, the documents and the amounts (Output / Input: invoices − returns; notes: returns, positive).
/// </summary>
public sealed record GstSummaryRowDto(
    string Section, decimal RatePercent, string? HsnCode, string? StateCode, string? StateName, bool B2b, bool InterState, long Documents, decimal Taxable, decimal Cgst,
    decimal Sgst, decimal Utgst, decimal Igst, decimal Cess, decimal Tax);

public sealed record GstTotalsDto(long Documents, decimal Taxable, decimal Cgst, decimal Sgst, decimal Utgst, decimal Igst, decimal Cess, decimal Tax)
{
    public static GstTotalsDto Of(IEnumerable<GstSummaryRowDto> rows)
    {
        var list = rows.ToList();
        return new GstTotalsDto(list.Sum(r => r.Documents), list.Sum(r => r.Taxable), list.Sum(r => r.Cgst), list.Sum(r => r.Sgst), list.Sum(r => r.Utgst),
            list.Sum(r => r.Igst), list.Sum(r => r.Cess), list.Sum(r => r.Tax));
    }

    public GstTotalsDto Minus(GstTotalsDto other) =>
        new(0, Taxable - other.Taxable, Cgst - other.Cgst, Sgst - other.Sgst, Utgst - other.Utgst, Igst - other.Igst, Cess - other.Cess, Tax - other.Tax);
}

/// <summary>
/// The GST summary (R23): output (sales) and input (purchases) per group, credit / debit notes listed separately, and the net per tax head
/// (output − input, information only – no set-off rules). A state without a name is the branch's own state (walk-in sales carry none).
/// </summary>
public sealed record GstSummaryDto(
    DateOnly From, DateOnly To, string GroupBy, IReadOnlyList<GstSummaryRowDto> Output, IReadOnlyList<GstSummaryRowDto> Input, IReadOnlyList<GstSummaryRowDto> Notes,
    GstTotalsDto OutputTotal, GstTotalsDto InputTotal, GstTotalsDto Net, OperationalReportMeta Meta);

public sealed class GetGstSummaryValidator : AbstractValidator<GetGstSummary>
{
    public GetGstSummaryValidator()
    {
        OperationalRules.Range(this, q => q.From, q => q.To);
        RuleFor(q => q.GroupBy).Must(GstGroups.IsValid).WithErrorCode(OperationalReportErrors.GroupInvalid).WithMessage("Group by rate, hsn or state.");
    }
}

public static class GetGstSummaryHandler
{
    public static async Task<GstSummaryDto> Handle(GetGstSummary query, OperationalReportGate gate, CancellationToken cancellationToken)
    {
        await using var report = await gate.OpenAsync(query.UnitIds, cancellationToken);
        var group = query.GroupBy ?? GstGroups.Rate;
        var rows = await gate.Reader.GstAsync(report.CompanyId, report.Scope, query.From!.Value, query.To!.Value, group, cancellationToken);
        if (group == GstGroups.State)
        {
            var names = await gate.Reader.TaxRegionNamesAsync(report.CompanyId, cancellationToken);
            rows = [.. rows.Select(r => r with { StateName = r.StateCode is { } code && names.TryGetValue(code, out var name) ? name : null })];
        }

        var output = rows.Where(r => r.Section == GstSections.Output).ToList();
        var input = rows.Where(r => r.Section == GstSections.Input).ToList();
        var notes = rows.Where(r => r.Section is GstSections.CreditNotes or GstSections.DebitNotes).ToList();
        var outputTotal = GstTotalsDto.Of(output);
        var inputTotal = GstTotalsDto.Of(input);
        return new GstSummaryDto(query.From!.Value, query.To!.Value, group, output, input, notes, outputTotal, inputTotal, outputTotal.Minus(inputTotal),
            await gate.MetaAsync(report, cancellationToken));
    }
}

// ---- Order book -------------------------------------------------------------------------------------------------------

public sealed record GetOrderBook(
    DateOnly? AsOf, IReadOnlyList<Guid>? UnitIds, IReadOnlyList<string>? Statuses, Guid? KarigarId, Guid? CustomerId,
    IReadOnlyList<Guid>? MainCategoryIds, IReadOnlyList<Guid>? CategoryIds, bool OverdueOnly,
    int PageNumber = PagingLimits.MinPageNumber, int PageSize = PagingLimits.DefaultPageSize);

public sealed record OrderRateLockDto(string PurityCode, decimal RatePerGram, decimal LockedNetWeight, decimal InvoicedWeight, decimal TolerancePercent);

/// <summary>An order: <see cref="DaysToPromise"/> = promised − as-of (negative when late); overdue = open status and promised date before as-of (R16).</summary>
public sealed record OrderBookRowDto(
    Guid OrderId, string Number, string OrderType, string Status, Guid UnitId, string? UnitCode, Guid PartyId, string PartyName, Guid? KarigarId, string? KarigarName,
    string? JobOrderNumber, string? JobOrderStatus, DateOnly BookingDate, DateOnly PromisedDate, DateTimeOffset? ReadyAt, int DaysToPromise, bool Overdue, int DaysOverdue,
    string RateOption, IReadOnlyList<OrderRateLockDto> RateLocks, decimal? LockedNetWeight, decimal? InvoicedWeight, decimal EstNetWeight, decimal EstTotal,
    decimal AdvanceHeld, long SnapshotVersion);

public sealed record OrderBookTotalsDto(long Orders, long Overdue, decimal AdvanceHeld, decimal EstTotal);

public sealed record OrderBookDto(
    DateOnly AsOf, IReadOnlyList<string> Statuses, PagedResult<OrderBookRowDto> Orders, OrderBookTotalsDto Totals, IReadOnlyList<MainCategoryTotalDto> CategoryTotals,
    OperationalReportMeta Meta);

public sealed class GetOrderBookValidator : AbstractValidator<GetOrderBook>
{
    public GetOrderBookValidator()
    {
        RuleFor(q => q.Statuses).Must(s => s is null || s.All(x => OrderBookStatuses.All.Contains(x))).WithErrorCode(OperationalReportErrors.StatusesInvalid)
            .WithMessage($"Statuses are {string.Join(", ", OrderBookStatuses.All)}.");
        RuleFor(q => q.PageNumber).GreaterThanOrEqualTo(PagingLimits.MinPageNumber);
        RuleFor(q => q.PageSize).InclusiveBetween(PagingLimits.MinPageSize, PagingLimits.MaxPageSize);
    }
}

public static class GetOrderBookHandler
{
    public static async Task<OrderBookDto> Handle(GetOrderBook query, OperationalReportGate gate, TimeProvider time, CancellationToken cancellationToken)
    {
        await using var report = await gate.OpenAsync(query.UnitIds, cancellationToken);
        var asOf = query.AsOf ?? DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var statuses = query.Statuses is { Count: > 0 } s ? s : OrderBookStatuses.Open;
        var filter = new OrderBookFilter(asOf, statuses, query.KarigarId, query.CustomerId, query.OverdueOnly,
            await gate.CategoryFilterAsync(report, query.MainCategoryIds, query.CategoryIds, cancellationToken));
        var (totals, rows) = await gate.Reader.OrdersAsync(report.CompanyId, report.Scope, filter, PagingLimits.Skip(query.PageNumber, query.PageSize), query.PageSize,
            cancellationToken);
        gate.EnsureWithinCap(totals.Orders);
        var codes = await gate.UnitCodesAsync(rows.Select(r => r.UnitId), cancellationToken);
        var page = new PagedResult<OrderBookRowDto>([.. rows.Select(r => r with { UnitCode = codes.GetValueOrDefault(r.UnitId) })], query.PageNumber, query.PageSize, totals.Orders);
        var categories = CategoryTotals.Build(await gate.Reader.OrderCategoryTotalsAsync(report.CompanyId, report.Scope, filter, cancellationToken));
        return new OrderBookDto(asOf, statuses, page, totals, categories, await gate.MetaAsync(report, cancellationToken));
    }
}

/// <summary>Shared parameter rules of the operational reports.</summary>
public static class OperationalRules
{
    public static void Range<T>(AbstractValidator<T> validator, Func<T, DateOnly?> from, Func<T, DateOnly?> to)
    {
        ArgumentNullException.ThrowIfNull(validator);
        validator.RuleFor(q => q).Must(q => from(q).HasValue && to(q).HasValue).WithName("from").WithErrorCode(ReportErrors.ModeInvalid)
            .WithMessage("Give the date range (from and to).");
        validator.RuleFor(q => q).Must(q => from(q) is null || to(q) is null || from(q) <= to(q)).WithName("to").WithErrorCode(ReportErrors.RangeInvalid)
            .WithMessage("The end date must not be before the start date.");
    }
}
