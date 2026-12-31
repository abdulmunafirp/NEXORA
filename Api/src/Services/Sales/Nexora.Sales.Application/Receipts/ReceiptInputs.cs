using FluentValidation;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Sales.Domain.Orders;
using Nexora.Sales.Domain.Receipts;

namespace Nexora.Sales.Application.Receipts;

/// <summary>Workflow types of receipts and refunds (E-C10-8; no rule → approved at once by Workflow).</summary>
public static class CustomerMoneyApprovalTypes
{
    public const string ReceiptPost = "sales.receipt";
    public const string RefundPost = "sales.refund";
}

/// <summary>An allocation of the <i>New receipt</i> grid: the Engine's open debit item, the amount allocated and the settlement discount.</summary>
public sealed record ReceiptAllocationInput(Guid? OpenItemId, decimal? Amount, decimal? Discount = null);

/// <summary>
/// A customer receipt as entered (SalesReturnsAndReceipts.md §2): branch, named customer, mode with its bank / cash account, reference, cheque
/// number and date (<c>Cheque</c>), amount, notes and the allocations; the date is always today (N3); the rest stays on account.
/// </summary>
public sealed record CustomerReceiptInput(
    Guid? UnitId, Guid? CustomerId, string? Mode, Guid? BankAccountId, decimal? Amount, string? Reference = null, string? ChequeNumber = null, DateOnly? ChequeDate = null,
    string? Notes = null, IReadOnlyList<ReceiptAllocationInput>? Allocations = null);

/// <summary>A refund of an open credit item of the customer (AR advance, on-account CR, credit note).</summary>
public sealed record RefundAllocationInput(Guid? OpenItemId, decimal? Amount);

/// <summary>A customer refund as entered (§3): branch, named customer, money mode with its account, reference, amount, reason and the items refunded.</summary>
public sealed record CustomerRefundInput(
    Guid? UnitId, Guid? CustomerId, string? Mode, Guid? BankAccountId, decimal? Amount, string? Reason, string? Reference = null, string? ChequeNumber = null,
    DateOnly? ChequeDate = null, IReadOnlyList<RefundAllocationInput>? Allocations = null);

internal static class MoneyRules
{
    public static bool IsMoney(decimal? value, bool allowZero) => value is null || ((allowZero ? value >= 0m : value > 0m) && decimal.Round(value.Value, 2) == value.Value);
}

public sealed class CustomerReceiptInputValidator : AbstractValidator<CustomerReceiptInput>
{
    public CustomerReceiptInputValidator()
    {
        RuleFor(r => r.UnitId).NotNull().WithErrorCode(SalesErrors.UnitInvalid).WithMessage("Choose the branch.");
        RuleFor(r => r.CustomerId).NotNull().WithErrorCode(CustomerMoneyErrors.ReceiptCustomerInvalid).WithMessage("Choose the customer.");
        RuleFor(r => r.Mode).NotEmpty().WithErrorCode(CustomerMoneyErrors.ReceiptAccountInvalid).WithMessage("Choose the mode.")
            .Must(m => m is null || AdvanceModes.All.Contains(m)).WithErrorCode(CustomerMoneyErrors.ReceiptAccountInvalid)
            .WithMessage("The mode is Cash, Card, Upi, BankTransfer or Cheque.");
        RuleFor(r => r.BankAccountId).NotNull().WithErrorCode(CustomerMoneyErrors.ReceiptAccountInvalid).WithMessage("Choose the bank or cash account.");
        RuleFor(r => r.Amount).NotNull().WithErrorCode(CustomerMoneyErrors.ReceiptAmountInvalid).WithMessage("Enter the amount received.")
            .Must(a => MoneyRules.IsMoney(a, false)).WithErrorCode(CustomerMoneyErrors.ReceiptAmountInvalid).WithMessage("The amount is above zero, 2 decimals.");
        RuleFor(r => r.ChequeNumber).NotEmpty().When(r => r.Mode == AdvanceModes.Cheque).WithErrorCode(CustomerMoneyErrors.ReceiptChequeInvalid)
            .WithMessage("Enter the cheque number.").MaximumLength(CustomerMoneyDocument.ChequeMaxLength).WithErrorCode(CustomerMoneyErrors.ReceiptChequeInvalid);
        RuleFor(r => r.Reference).MaximumLength(CustomerMoneyDocument.ReferenceMaxLength);
        RuleFor(r => r.Notes).MaximumLength(CustomerMoneyDocument.NoteMaxLength);
        RuleFor(r => r.Allocations).Must(a => a is null || a.Count <= CustomerMoneyDocument.MaxAllocations).WithErrorCode(CustomerMoneyErrors.ReceiptAllocationInvalid)
            .WithMessage($"A receipt allocates to at most {CustomerMoneyDocument.MaxAllocations} documents.");
        RuleForEach(r => r.Allocations).ChildRules(a =>
        {
            a.RuleFor(x => x.OpenItemId).NotNull().WithErrorCode(CustomerMoneyErrors.ReceiptAllocationInvalid).WithMessage("Choose the document to allocate to.");
            a.RuleFor(x => x.Amount).Must(v => MoneyRules.IsMoney(v, true)).WithErrorCode(CustomerMoneyErrors.ReceiptAllocationInvalid)
                .WithMessage("The allocated amount is zero or more, 2 decimals.");
            a.RuleFor(x => x.Discount).Must(v => MoneyRules.IsMoney(v, true)).WithErrorCode(CustomerMoneyErrors.ReceiptAllocationInvalid)
                .WithMessage("The discount is zero or more, 2 decimals.");
        });
    }
}

public sealed class CustomerRefundInputValidator : AbstractValidator<CustomerRefundInput>
{
    public CustomerRefundInputValidator()
    {
        RuleFor(r => r.UnitId).NotNull().WithErrorCode(SalesErrors.UnitInvalid).WithMessage("Choose the branch.");
        RuleFor(r => r.CustomerId).NotNull().WithErrorCode(CustomerMoneyErrors.RefundCustomerInvalid).WithMessage("Choose the customer.");
        RuleFor(r => r.Mode).NotEmpty().WithErrorCode(CustomerMoneyErrors.RefundAccountInvalid).WithMessage("Choose the mode.")
            .Must(m => m is null || AdvanceModes.All.Contains(m)).WithErrorCode(CustomerMoneyErrors.RefundAccountInvalid)
            .WithMessage("The mode is Cash, Card, Upi, BankTransfer or Cheque.");
        RuleFor(r => r.BankAccountId).NotNull().WithErrorCode(CustomerMoneyErrors.RefundAccountInvalid).WithMessage("Choose the bank or cash account.");
        RuleFor(r => r.Amount).NotNull().WithErrorCode(CustomerMoneyErrors.ReceiptAmountInvalid).WithMessage("Enter the amount refunded.")
            .Must(a => MoneyRules.IsMoney(a, false)).WithErrorCode(CustomerMoneyErrors.ReceiptAmountInvalid).WithMessage("The amount is above zero, 2 decimals.");
        RuleFor(r => r.Reason).NotEmpty().WithErrorCode(CustomerMoneyErrors.RefundReasonRequired).WithMessage("Enter the reason for the refund.")
            .Length(3, CustomerMoneyDocument.ReasonMaxLength).WithErrorCode(CustomerMoneyErrors.RefundReasonRequired)
            .WithMessage("The reason has 3 to 500 characters.");
        RuleFor(r => r.ChequeNumber).NotEmpty().When(r => r.Mode == AdvanceModes.Cheque).WithErrorCode(CustomerMoneyErrors.ReceiptChequeInvalid)
            .WithMessage("Enter the cheque number.").MaximumLength(CustomerMoneyDocument.ChequeMaxLength).WithErrorCode(CustomerMoneyErrors.ReceiptChequeInvalid);
        RuleFor(r => r.Reference).MaximumLength(CustomerMoneyDocument.ReferenceMaxLength);
        RuleFor(r => r.Allocations).NotEmpty().WithErrorCode(CustomerMoneyErrors.RefundAllocationInvalid).WithMessage("Choose the items to refund.")
            .Must(a => a is null || a.Count <= CustomerMoneyDocument.MaxAllocations).WithErrorCode(CustomerMoneyErrors.RefundAllocationInvalid)
            .WithMessage($"A refund pays back at most {CustomerMoneyDocument.MaxAllocations} items.");
        RuleForEach(r => r.Allocations).ChildRules(a =>
        {
            a.RuleFor(x => x.OpenItemId).NotNull().WithErrorCode(CustomerMoneyErrors.RefundAllocationInvalid).WithMessage("Choose the item to refund.");
            a.RuleFor(x => x.Amount).NotNull().WithErrorCode(CustomerMoneyErrors.RefundAllocationInvalid).WithMessage("Enter the amount refunded.")
                .Must(v => MoneyRules.IsMoney(v, false)).WithErrorCode(CustomerMoneyErrors.RefundAllocationInvalid).WithMessage("The refund is above zero, 2 decimals.");
        });
    }
}

public sealed record CreateCustomerReceipt(CustomerReceiptInput Receipt);

public sealed record UpdateCustomerReceipt(Guid Id, CustomerReceiptInput Receipt, uint RowVersion);

/// <summary><i>Post receipt</i> (<c>sales.receipt.post</c>): submitted to Workflow <c>sales.receipt</c>; the approval posts it.</summary>
public sealed record PostCustomerReceipt(Guid Id, uint RowVersion);

/// <summary>Cancels a draft receipt (<c>sales.receipt.create</c>).</summary>
public sealed record CancelCustomerReceipt(Guid Id, uint RowVersion);

public sealed record CreateCustomerRefund(CustomerRefundInput Refund);

public sealed record UpdateCustomerRefund(Guid Id, CustomerRefundInput Refund, uint RowVersion);

/// <summary><i>Post refund</i> (<c>sales.receipt.refund</c>): submitted to Workflow <c>sales.refund</c>; the approval posts it.</summary>
public sealed record PostCustomerRefund(Guid Id, uint RowVersion);

/// <summary>Cancels a draft refund (<c>sales.receipt.refund</c>).</summary>
public sealed record CancelCustomerRefund(Guid Id, uint RowVersion);

public sealed class CreateCustomerReceiptValidator : AbstractValidator<CreateCustomerReceipt>
{
    public CreateCustomerReceiptValidator() => RuleFor(c => c.Receipt).NotNull().SetValidator(new CustomerReceiptInputValidator());
}

public sealed class UpdateCustomerReceiptValidator : AbstractValidator<UpdateCustomerReceipt>
{
    public UpdateCustomerReceiptValidator() => RuleFor(c => c.Receipt).NotNull().SetValidator(new CustomerReceiptInputValidator());
}

public sealed class CreateCustomerRefundValidator : AbstractValidator<CreateCustomerRefund>
{
    public CreateCustomerRefundValidator() => RuleFor(c => c.Refund).NotNull().SetValidator(new CustomerRefundInputValidator());
}

public sealed class UpdateCustomerRefundValidator : AbstractValidator<UpdateCustomerRefund>
{
    public UpdateCustomerRefundValidator() => RuleFor(c => c.Refund).NotNull().SetValidator(new CustomerRefundInputValidator());
}

// ---- Reads ---------------------------------------------------------------------------------------------------------

/// <summary>An allocation of a receipt (as chosen; the open amount when chosen).</summary>
public sealed record CustomerReceiptAllocationDto(
    Guid Id, int LineNo, Guid OpenItemId, string DocumentRef, DateOnly? DocumentDate, DateOnly? DueDate, decimal OpenAmount, decimal Amount, decimal Discount);

/// <summary>An allocation of a refund: the credit item, its kind, the open amount when chosen, the refund and the sales order behind an AR advance.</summary>
public sealed record CustomerRefundAllocationDto(
    Guid Id, int LineNo, Guid OpenItemId, string DocumentRef, string Kind, DateOnly? DocumentDate, decimal OpenAmount, decimal Amount, Guid? AdvanceId);

/// <summary>The receipt detail; the account name carries the masked number only.</summary>
public sealed record CustomerReceiptDto(
    Guid Id, string? Number, string DraftRef, string Status, Guid UnitId, string? UnitName, Guid CustomerId, string CustomerName, string CustomerCode, DateOnly ReceiptDate,
    string Mode, Guid BankAccountId, string BankAccountName, string BankAccountKind, string? Reference, string? ChequeNumber, DateOnly? ChequeDate, decimal Amount,
    decimal Allocated, decimal Discount, decimal OnAccount, string? Notes, string? RejectionReason, DateTimeOffset? SubmittedAt, string? SubmittedBy, DateTimeOffset? PostedAt,
    string? PostedBy, DateTimeOffset? CancelledAt, string? CancelledBy, string AccountingStatus, string? JournalNumber, string? AccountingMessage, DateTimeOffset CreatedAt,
    string? CreatedBy, DateTimeOffset? ModifiedAt, string? ModifiedBy, uint RowVersion, IReadOnlyList<CustomerReceiptAllocationDto> Allocations);

/// <summary>The refund detail.</summary>
public sealed record CustomerRefundDto(
    Guid Id, string? Number, string DraftRef, string Status, Guid UnitId, string? UnitName, Guid CustomerId, string CustomerName, string CustomerCode, DateOnly RefundDate,
    string Mode, Guid BankAccountId, string BankAccountName, string BankAccountKind, string? Reference, string? ChequeNumber, DateOnly? ChequeDate, decimal Amount,
    string Reason, string? RejectionReason, DateTimeOffset? SubmittedAt, string? SubmittedBy, DateTimeOffset? PostedAt, string? PostedBy, DateTimeOffset? CancelledAt,
    string? CancelledBy, string AccountingStatus, string? JournalNumber, string? AccountingMessage, DateTimeOffset CreatedAt, string? CreatedBy, DateTimeOffset? ModifiedAt,
    string? ModifiedBy, uint RowVersion, IReadOnlyList<CustomerRefundAllocationDto> Allocations);

/// <summary>A row of the receipt / refund lists and exports (<c>Allocated</c>, <c>Discount</c>, <c>OnAccount</c> zero for refunds).</summary>
public sealed record CustomerMoneySummaryDto(
    Guid Id, string? Number, string DraftRef, string Status, Guid UnitId, string? UnitName, Guid CustomerId, string CustomerName, string CustomerCode, DateOnly Date,
    string Mode, string BankAccountName, string? Reference, decimal Amount, decimal Allocated, decimal Discount, decimal OnAccount, int AllocationCount, string AccountingStatus,
    string? JournalNumber, DateTimeOffset CreatedAt);

public sealed record ListCustomerReceipts(
    string? Search = null, string? Status = null, string? Mode = null, Guid? UnitId = null, Guid? CustomerId = null, DateOnly? From = null, DateOnly? To = null,
    string? SortBy = null, bool Descending = true, int PageNumber = PagingLimits.MinPageNumber, int PageSize = PagingLimits.DefaultPageSize);

public sealed record ListCustomerRefunds(
    string? Search = null, string? Status = null, string? Mode = null, Guid? UnitId = null, Guid? CustomerId = null, DateOnly? From = null, DateOnly? To = null,
    string? SortBy = null, bool Descending = true, int PageNumber = PagingLimits.MinPageNumber, int PageSize = PagingLimits.DefaultPageSize);

internal static class MoneyListRules
{
    public static void Apply<T>(AbstractValidator<T> v, Func<T, int> page, Func<T, int> size, Func<T, string?> search, Func<T, string?> status, Func<T, string?> mode,
        Func<T, DateOnly?> from, Func<T, DateOnly?> to)
    {
        v.RuleFor(q => page(q)).ValidPageNumber().OverridePropertyName("pageNumber");
        v.RuleFor(q => size(q)).ValidPageSize().OverridePropertyName("pageSize");
        v.RuleFor(q => search(q)).MaximumLength(100).OverridePropertyName("search");
        v.RuleFor(q => status(q)).Must(s => s is null || CustomerMoneyStatuses.All.Contains(s)).OverridePropertyName("status").WithMessage("Unknown status.");
        v.RuleFor(q => mode(q)).Must(m => m is null || AdvanceModes.All.Contains(m)).OverridePropertyName("mode").WithMessage("Unknown mode.");
        v.RuleFor(q => q).Must(q => from(q) is null || to(q) is null || from(q) <= to(q)).WithName("from").WithMessage("'From' must not be after 'To'.");
    }
}

public sealed class ListCustomerReceiptsValidator : AbstractValidator<ListCustomerReceipts>
{
    public ListCustomerReceiptsValidator() =>
        MoneyListRules.Apply(this, q => q.PageNumber, q => q.PageSize, q => q.Search, q => q.Status, q => q.Mode, q => q.From, q => q.To);
}

public sealed class ListCustomerRefundsValidator : AbstractValidator<ListCustomerRefunds>
{
    public ListCustomerRefundsValidator() =>
        MoneyListRules.Apply(this, q => q.PageNumber, q => q.PageSize, q => q.Search, q => q.Status, q => q.Mode, q => q.From, q => q.To);
}

public sealed record ExportCustomerReceipts(
    string? Search = null, string? Status = null, string? Mode = null, Guid? UnitId = null, Guid? CustomerId = null, DateOnly? From = null, DateOnly? To = null);

public sealed record GetCustomerReceipt(Guid Id);

public sealed record GetCustomerRefund(Guid Id);

/// <summary><c>GET receipts/{id}/print</c> (<c>sales.receipt.print</c>): the data of the receipt PDF (posted receipts only).</summary>
public sealed record GetCustomerReceiptPrint(Guid Id);

/// <summary><c>GET refunds/{id}/print</c> (<c>sales.receipt.print</c>): the data of the refund voucher PDF (posted refunds only).</summary>
public sealed record GetCustomerRefundPrint(Guid Id);

/// <summary>The print data: the document, the branch and the company name.</summary>
public sealed record CustomerReceiptPrintDto(CustomerReceiptDto Receipt, string UnitCode, string UnitName, string CompanyName);

public sealed record CustomerRefundPrintDto(CustomerRefundDto Refund, string UnitCode, string UnitName, string CompanyName);

/// <summary><c>GET form/open-debits?customerId&amp;unitId</c> (<c>sales.receipt.view</c>): the receipt grid – open Invoice / Opening debit items, oldest due first.</summary>
public sealed record GetCustomerOpenDebits(Guid? CustomerId = null, Guid? UnitId = null);

/// <summary><c>GET form/open-credits?customerId&amp;unitId</c> (<c>sales.receipt.view</c>): the refund grid – open Advance / CreditNote credit items.</summary>
public sealed record GetCustomerOpenCredits(Guid? CustomerId = null, Guid? UnitId = null);

/// <summary>An open item of the grids: the Engine's id, kind, reference, dates, original and open amounts; the sales order behind an AR advance.</summary>
public sealed record CustomerOpenItemDto(
    Guid Id, Guid? UnitId, string Kind, string DocumentRef, DateOnly? DocumentDate, DateOnly? DueDate, decimal OriginalAmount, decimal OpenAmount, int? OverdueDays,
    Guid? OrderId = null, string? OrderNumber = null);

/// <summary><c>GET form/credit-status?customerId</c> (<c>sales.invoice.view</c>): the customer's credit position (§4.1).</summary>
public sealed record GetCustomerCreditStatus(Guid? CustomerId = null);

/// <summary>Credit limit (null = unlimited), Engine balance, credit of posted invoices whose journal is pending, exposure and the company's action.</summary>
public sealed record CustomerCreditStatusDto(Guid CustomerId, decimal? CreditLimit, decimal Balance, decimal PendingCredit, decimal Exposure, decimal? Available, string Action,
    int CreditDays);
