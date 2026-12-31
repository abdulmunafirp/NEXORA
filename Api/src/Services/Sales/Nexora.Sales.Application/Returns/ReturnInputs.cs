using FluentValidation;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Sales.Application.Invoices;
using Nexora.Sales.Domain.Returns;

namespace Nexora.Sales.Application.Returns;

/// <summary>Workflow type of sales returns (E-C10-8 b; no rule → approved at once by Workflow).</summary>
public static class SalesReturnApprovalTypes
{
    public const string ReturnPost = "sales.return";
}

/// <summary>A settlement of the credit note as entered: a refund (money mode, bank / cash account, reference) or <c>Credit</c> (named customers).</summary>
public sealed record SalesReturnTenderInput(string? Mode, decimal? Amount, Guid? BankAccountId = null, string? Reference = null);

/// <summary>
/// A sales return as entered (SalesReturnsAndReceipts.md §5): the posted invoice, the reason, the invoice lines returned (whole piece lines) and
/// the refunds / credit; the date is always today and the figures come from the invoice (never from the browser).
/// </summary>
public sealed record SalesReturnInput(Guid? InvoiceId, string? Reason, IReadOnlyList<Guid>? InvoiceLineIds, IReadOnlyList<SalesReturnTenderInput>? Tenders);

public sealed class SalesReturnInputValidator : AbstractValidator<SalesReturnInput>
{
    public SalesReturnInputValidator()
    {
        RuleFor(r => r.InvoiceId).NotNull().WithErrorCode(SalesReturnErrors.InvoiceInvalid).WithMessage("Choose the posted invoice.");
        RuleFor(r => r.Reason).NotEmpty().WithErrorCode(SalesReturnErrors.ReasonRequired).WithMessage("Enter the reason for the return.")
            .Length(SalesReturn.ReasonMinLength, SalesReturn.ReasonMaxLength).WithErrorCode(SalesReturnErrors.ReasonRequired).WithMessage("The reason has 3 to 500 characters.");
        RuleFor(r => r.InvoiceLineIds).NotEmpty().WithErrorCode(SalesReturnErrors.LineInvalid).WithMessage("Choose the pieces returned.")
            .Must(l => l is null || (l.Count <= SalesReturn.MaxLines && l.Distinct().Count() == l.Count)).WithErrorCode(SalesReturnErrors.LineInvalid)
            .WithMessage($"A return takes back at most {SalesReturn.MaxLines} lines, each once.");
        RuleFor(r => r.Tenders).NotEmpty().WithErrorCode(SalesReturnErrors.TenderMismatch).WithMessage("Enter the refunds or credit.")
            .Must(t => t is null || t.Count <= SalesReturn.MaxTenders).WithErrorCode(SalesReturnErrors.TenderMismatch)
            .WithMessage($"At most {SalesReturn.MaxTenders} refunds or credit lines.");
        RuleForEach(r => r.Tenders).ChildRules(t =>
        {
            t.RuleFor(x => x.Mode).NotEmpty().WithErrorCode(SalesReturnErrors.TenderMismatch).WithMessage("Choose the mode.")
                .Must(m => m is null || ReturnTenderModes.All.Contains(m)).WithErrorCode(SalesReturnErrors.TenderMismatch)
                .WithMessage("The mode is Cash, Card, Upi, BankTransfer, Cheque or Credit.");
            t.RuleFor(x => x.Amount).NotNull().WithErrorCode(SalesReturnErrors.TenderMismatch).WithMessage("Enter the amount.")
                .Must(a => a is null || (a > 0m && decimal.Round(a.Value, 2) == a.Value)).WithErrorCode(SalesReturnErrors.TenderMismatch)
                .WithMessage("The amount is above zero, 2 decimals.");
            t.RuleFor(x => x.BankAccountId).NotNull().When(x => x.Mode is not null && x.Mode != ReturnTenderModes.Credit).WithErrorCode(SalesReturnErrors.AccountInvalid)
                .WithMessage("Choose the bank or cash account the refund is paid from.");
            t.RuleFor(x => x.Reference).MaximumLength(SalesReturnTender.ReferenceMaxLength);
        });
    }
}

public sealed record CreateSalesReturn(SalesReturnInput Return);

public sealed record UpdateSalesReturn(Guid Id, SalesReturnInput Return, uint RowVersion);

/// <summary>Cancels a draft return (<c>sales.return.create</c>); its lines are free again.</summary>
public sealed record CancelSalesReturn(Guid Id, uint RowVersion);

/// <summary><i>Post return</i> (<c>sales.return.post</c>): re-checked and submitted to Workflow <c>sales.return</c>; the approval posts it.</summary>
public sealed record PostSalesReturn(Guid Id, uint RowVersion);

/// <summary><i>Retry stock</i> (<c>sales.return.post</c>): asks Inventory again to take back the pieces of a posted return whose stock return was refused.</summary>
public sealed record RetrySalesReturnStock(Guid Id, uint RowVersion);

/// <summary>
/// <c>POST returns/preview</c> (<c>sales.return.create</c>): the credit note figures of the chosen invoice lines as the server computes them
/// (shares N18, round-off) and the refund limits – the drawer never computes them.
/// </summary>
public sealed record PreviewSalesReturn(Guid? InvoiceId, IReadOnlyList<Guid>? InvoiceLineIds, Guid? ReturnId = null);

public sealed class CreateSalesReturnValidator : AbstractValidator<CreateSalesReturn>
{
    public CreateSalesReturnValidator() => RuleFor(c => c.Return).NotNull().SetValidator(new SalesReturnInputValidator());
}

public sealed class UpdateSalesReturnValidator : AbstractValidator<UpdateSalesReturn>
{
    public UpdateSalesReturnValidator() => RuleFor(c => c.Return).NotNull().SetValidator(new SalesReturnInputValidator());
}

public sealed class PreviewSalesReturnValidator : AbstractValidator<PreviewSalesReturn>
{
    public PreviewSalesReturnValidator()
    {
        RuleFor(p => p.InvoiceId).NotNull().WithErrorCode(SalesReturnErrors.InvoiceInvalid).WithMessage("Choose the posted invoice.");
        RuleFor(p => p.InvoiceLineIds).NotEmpty().WithErrorCode(SalesReturnErrors.LineInvalid).WithMessage("Choose the pieces returned.")
            .Must(l => l is null || (l.Count <= SalesReturn.MaxLines && l.Distinct().Count() == l.Count)).WithErrorCode(SalesReturnErrors.LineInvalid)
            .WithMessage($"A return takes back at most {SalesReturn.MaxLines} lines, each once.");
    }
}

// ---- Reads ---------------------------------------------------------------------------------------------------------

/// <summary>A returned line with the invoice line's figures; <c>Cost</c> only with <c>inventory.cost.view</c>.</summary>
public sealed record SalesReturnLineDto(
    Guid Id, int LineNo, Guid InvoiceLineId, int InvoiceLineNo, Guid PieceId, string TagNo, string? Huid, string Description, string CategoryCode, string? PurityCode,
    decimal? PurityPercent, decimal GrossWeight, decimal StoneWeight, decimal NetWeight, decimal FineWeight, decimal MetalValue, decimal ValueAddition, decimal Making,
    decimal Discount, decimal Stones, decimal Hallmarking, decimal Taxable, decimal Tax, string? HsnCode, decimal? Cost);

/// <summary>A refund or credit of the credit note; the account name carries the masked number only.</summary>
public sealed record SalesReturnTenderDto(
    Guid Id, int LineNo, string Mode, decimal Amount, Guid? BankAccountId, string? BankAccountName, string? BankAccountKind, string? Reference);

/// <summary>The return detail: the walk-in mobile in full (return screens, as the invoice), the customer's GSTIN masked without <c>parties.taxid.reveal</c>.</summary>
public sealed record SalesReturnDto(
    Guid Id, string? Number, string DraftRef, string Status, Guid UnitId, string? UnitName, Guid InvoiceId, string InvoiceNumber, DateOnly InvoiceDate, Guid CustomerId,
    string CustomerName, string CustomerCode, bool IsWalkIn, string? WalkInName, string? WalkInMobile, string? CustomerGstin, string? CustomerStateCode, DateOnly ReturnDate,
    string Reason, decimal MetalValue, decimal ValueAddition, decimal Making, decimal Discount, decimal Stones, decimal Hallmarking, decimal Taxable, decimal Cgst,
    decimal Sgst, decimal Utgst, decimal Igst, decimal Cess, decimal Tax, decimal RoundOff, decimal Total, decimal Refunded, decimal Credit, decimal InvoiceOpen,
    string? RejectionReason, DateTimeOffset? SubmittedAt, string? SubmittedBy, DateTimeOffset? PostedAt, string? PostedBy, DateTimeOffset? CancelledAt, string? CancelledBy,
    string StockStatus, string? StockDocumentNumber, string? StockMessage, string AccountingStatus, string? JournalNumber, string? AccountingMessage, DateTimeOffset CreatedAt,
    string? CreatedBy, DateTimeOffset? ModifiedAt, string? ModifiedBy, uint RowVersion, IReadOnlyList<SalesReturnLineDto> Lines, IReadOnlyList<SalesReturnTenderDto> Tenders);

/// <summary>A row of the return list and export: the walk-in mobile masked, no GSTIN.</summary>
public sealed record SalesReturnSummaryDto(
    Guid Id, string? Number, string DraftRef, string Status, Guid UnitId, string? UnitName, Guid InvoiceId, string InvoiceNumber, Guid CustomerId, string CustomerName,
    string CustomerCode, bool IsWalkIn, string? WalkInName, string? WalkInMobile, DateOnly ReturnDate, int LineCount, decimal Taxable, decimal Tax, decimal Total,
    decimal Refunded, decimal Credit, string StockStatus, string? StockDocumentNumber, string AccountingStatus, string? JournalNumber, DateTimeOffset CreatedAt);

/// <summary>A return listed on its invoice's detail (SR-R8: the invoice itself never changes).</summary>
public sealed record SalesInvoiceReturnDto(Guid Id, string? Number, string DraftRef, string Status, DateOnly ReturnDate, decimal Total, string StockStatus);

public sealed record ListSalesReturns(
    string? Search = null, string? Status = null, string? StockStatus = null, Guid? UnitId = null, Guid? CustomerId = null, Guid? InvoiceId = null, DateOnly? From = null,
    DateOnly? To = null, string? SortBy = null, bool Descending = true, int PageNumber = PagingLimits.MinPageNumber, int PageSize = PagingLimits.DefaultPageSize);

public sealed class ListSalesReturnsValidator : AbstractValidator<ListSalesReturns>
{
    public ListSalesReturnsValidator()
    {
        RuleFor(q => q.PageNumber).ValidPageNumber();
        RuleFor(q => q.PageSize).ValidPageSize();
        RuleFor(q => q.Search).MaximumLength(100);
        RuleFor(q => q.Status).Must(s => s is null || SalesReturnStatuses.All.Contains(s)).WithMessage("Unknown status.");
        RuleFor(q => q.StockStatus).Must(s => s is null || SalesReturnStockStatuses.All.Contains(s)).WithMessage("Unknown stock status.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithName("from").WithMessage("'From' must not be after 'To'.");
    }
}

public sealed record ExportSalesReturns(
    string? Search = null, string? Status = null, string? StockStatus = null, Guid? UnitId = null, Guid? CustomerId = null, Guid? InvoiceId = null, DateOnly? From = null,
    DateOnly? To = null);

public sealed record GetSalesReturn(Guid Id);

/// <summary><c>GET returns/{id}/print</c> (<c>sales.return.print</c>): the GST credit note data (posted returns only).</summary>
public sealed record GetSalesReturnPrint(Guid Id);

/// <summary>The credit note print data: the return, the seller's registration (as the tax invoice) and the company name.</summary>
public sealed record SalesReturnPrintDto(SalesReturnDto Return, SalesInvoiceSellerDto Seller, string CompanyName);

/// <summary><c>GET invoices/{id}/returnable</c> (<c>sales.return.view</c>): the invoice's lines with what can still be returned and the limits.</summary>
public sealed record GetReturnableInvoice(Guid InvoiceId);

/// <summary>A line of the invoice: returnable (a piece line not held by another return), else the return holding it or why not.</summary>
public sealed record ReturnableLineDto(
    Guid InvoiceLineId, int LineNo, string Kind, string? TagNo, string? Huid, string Description, string CategoryCode, string? PurityCode, decimal NetWeight, decimal Taxable,
    decimal Tax, decimal LineValue, bool Returnable, string? HeldBy);

/// <summary>
/// The invoice as a return starts from: customer, total, the return window (last day; null = no window), whether it is still open, the stock
/// status, whether credit can be left (named customers) and the invoice's lines.
/// </summary>
public sealed record ReturnableInvoiceDto(
    Guid InvoiceId, string InvoiceNumber, DateOnly InvoiceDate, Guid UnitId, Guid CustomerId, string CustomerName, string CustomerCode, bool IsWalkIn, string? WalkInName,
    decimal Total, DateOnly? WindowEnds, bool WindowOpen, string StockStatus, bool CreditAllowed, IReadOnlyList<ReturnableLineDto> Lines);

/// <summary>The figures of a return as the server computes them, with the refund limits (refund ≤ total − invoice open; cash ≤ refundable cash).</summary>
public sealed record SalesReturnPreviewDto(
    decimal MetalValue, decimal ValueAddition, decimal Making, decimal Discount, decimal Stones, decimal Hallmarking, decimal Taxable, decimal Cgst, decimal Sgst,
    decimal Utgst, decimal Igst, decimal Cess, decimal Tax, decimal RoundOff, decimal Total, decimal InvoiceOpen, decimal RefundableMax, decimal CashRefundable);
