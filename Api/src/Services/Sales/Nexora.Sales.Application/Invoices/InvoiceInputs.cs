using FluentValidation;
using Nexora.Sales.Domain.Invoices;
using Nexora.Sales.Domain.Orders;
using Nexora.Sales.Domain.Pricing;

namespace Nexora.Sales.Application.Invoices;

/// <summary>
/// A line of the <i>New sale invoice</i> drawer: the tag of a piece of the branch; <c>Rate</c> null = the board rate of the karat (a value
/// different from it is an override, <c>sales.invoice.override-rate</c>); <c>Discount</c> on the making charges (<c>sales.invoice.discount</c>);
/// <c>StoneValue</c> of the piece's stones; <c>Description</c> null = the piece's. C9b: <c>OrderLineId</c> = the line of the invoice's order
/// sold here (a made or reserved piece by its tag, or a repair without a tag).
/// </summary>
public sealed record SalesInvoiceLineInput(
    string? TagNo, decimal? Rate = null, decimal? Discount = null, decimal? StoneValue = null, string? Description = null, Guid? OrderLineId = null);

/// <summary>
/// A tender: mode, amount, the bank / cash account it is received into (money modes; cash → cash account) and an optional reference. C9b:
/// <c>Advance</c> names the AR number to adjust (<c>AdvanceNumber</c>); <c>Credit</c> leaves the amount open on a named customer.
/// </summary>
public sealed record SalesInvoiceTenderInput(string? Mode, decimal? Amount, Guid? BankAccountId, string? Reference = null, string? AdvanceNumber = null);

/// <summary>
/// C14b (OldGoldExchange.md §2): the customer's old-gold credit applied on the invoice – the metal and the fine weight (3 dp, ≤ the open
/// balance of the invoice's branch and metal, ≤ the fine weight of the invoice's lines of that metal). The server allocates it to the lines and
/// builds the <c>OldGold</c> tender.
/// </summary>
public sealed record SalesInvoiceOldGoldInput(Guid? MetalId, decimal? FineWeight);

/// <summary>
/// A sales invoice as entered (SalesInvoices.md §2): <c>CustomerId</c> null = the branch's walk-in customer, whose buyer name is required and
/// mobile optional (10 digits). The invoice date is always today (M4). Tenders may be empty while drafting; posting needs Σ = total.
/// C9b: <c>OrderId</c> = the order whose lines are invoiced (its customer and branch). C14b: <c>OldGold</c> = the old gold applied (none: null).
/// </summary>
public sealed record SalesInvoiceInput(
    Guid? UnitId, Guid? CustomerId, string? WalkInName, string? WalkInMobile, IReadOnlyList<SalesInvoiceLineInput>? Lines, IReadOnlyList<SalesInvoiceTenderInput>? Tenders,
    Guid? OrderId = null, SalesInvoiceOldGoldInput? OldGold = null);

public sealed class SalesInvoiceLineInputValidator : AbstractValidator<SalesInvoiceLineInput>
{
    public SalesInvoiceLineInputValidator()
    {
        RuleFor(l => l.TagNo).NotEmpty().When(l => l.OrderLineId is null).WithErrorCode(InvoiceErrors.LineInvalid).WithMessage("Enter the tag number of the piece.")
            .MaximumLength(40).WithErrorCode(InvoiceErrors.LineInvalid);
        RuleFor(l => l.Rate).Must(r => r is null || (r > 0m && PriceEngine.IsMoney(r.Value))).WithErrorCode(InvoiceErrors.LineInvalid)
            .WithMessage("The rate is above zero, 2 decimals.");
        RuleFor(l => l.Discount).Must(d => d is null || (d >= 0m && PriceEngine.IsMoney(d.Value))).WithErrorCode(InvoiceErrors.DiscountInvalid)
            .WithMessage("The discount is zero or more, 2 decimals.");
        RuleFor(l => l.StoneValue).Must(v => v is null || (v >= 0m && PriceEngine.IsMoney(v.Value))).WithErrorCode(InvoiceErrors.LineInvalid)
            .WithMessage("The stone value is zero or more, 2 decimals.");
        RuleFor(l => l.Description).MaximumLength(SalesOrder.DescriptionMaxLength).WithErrorCode(InvoiceErrors.LineInvalid);
    }
}

public sealed class SalesInvoiceTenderInputValidator : AbstractValidator<SalesInvoiceTenderInput>
{
    public SalesInvoiceTenderInputValidator()
    {
        RuleFor(t => t.Mode).NotEmpty().WithErrorCode(InvoiceErrors.TenderMismatch).WithMessage("Choose the payment mode.")
            .Must(m => m is null || TenderModes.Entered.Contains(m)).WithErrorCode(InvoiceErrors.TenderMismatch)
            .WithMessage("The payment mode is Cash, Card, Upi, BankTransfer, Cheque, Advance or Credit (old gold is applied in its own block).");
        RuleFor(t => t.Amount).NotNull().WithErrorCode(InvoiceErrors.TenderMismatch).WithMessage("Enter the amount.")
            .Must(a => a is null || (a > 0m && PriceEngine.IsMoney(a.Value))).WithErrorCode(InvoiceErrors.TenderMismatch)
            .WithMessage("The amount is above zero, 2 decimals.");
        RuleFor(t => t.BankAccountId).NotNull().When(t => TenderModes.IsMoney(t.Mode)).WithErrorCode(InvoiceErrors.AccountInvalid)
            .WithMessage("Choose the bank or cash account.");
        RuleFor(t => t.BankAccountId).Null().When(t => !TenderModes.IsMoney(t.Mode)).WithErrorCode(InvoiceErrors.AccountInvalid)
            .WithMessage("An advance or credit tender has no bank account.");
        RuleFor(t => t.AdvanceNumber).NotEmpty().When(t => t.Mode == TenderModes.Advance).WithErrorCode(InvoiceErrors.AdvanceInvalid)
            .WithMessage("Choose the advance receipt to adjust.").MaximumLength(40).WithErrorCode(InvoiceErrors.AdvanceInvalid);
        RuleFor(t => t.Reference).MaximumLength(SalesInvoiceTender.ReferenceMaxLength);
    }
}

public sealed class SalesInvoiceOldGoldInputValidator : AbstractValidator<SalesInvoiceOldGoldInput>
{
    public SalesInvoiceOldGoldInputValidator()
    {
        RuleFor(o => o.MetalId).NotNull().WithErrorCode(InvoiceErrors.OldGoldInvalid).WithMessage("Choose the metal of the old gold to apply.");
        RuleFor(o => o.FineWeight).NotNull().WithErrorCode(InvoiceErrors.OldGoldInvalid).WithMessage("Enter the fine weight to apply.")
            .Must(f => f is null || (f > 0m && PriceEngine.IsWeight(f.Value))).WithErrorCode(InvoiceErrors.OldGoldInvalid)
            .WithMessage("The fine weight to apply is above zero, 3 decimals.");
    }
}

public sealed class SalesInvoiceInputValidator : AbstractValidator<SalesInvoiceInput>
{
    public SalesInvoiceInputValidator()
    {
        RuleFor(i => i.UnitId).NotNull().WithErrorCode(SalesErrors.UnitInvalid).WithMessage("Choose the branch.");
        RuleFor(i => i.WalkInName).MaximumLength(SalesInvoice.NameMaxLength).WithErrorCode(InvoiceErrors.CustomerInvalid);
        RuleFor(i => i.WalkInMobile).Matches("^[0-9]{10}$").When(i => !string.IsNullOrWhiteSpace(i.WalkInMobile))
            .WithErrorCode(InvoiceErrors.CustomerInvalid).WithMessage("The mobile number has 10 digits.");
        RuleFor(i => i.Lines).NotEmpty().WithErrorCode(InvoiceErrors.LineInvalid).WithMessage("Add at least one item.")
            .Must(l => l is null || l.Count <= SalesInvoice.MaxLines).WithErrorCode(InvoiceErrors.LineInvalid)
            .WithMessage($"An invoice has at most {SalesInvoice.MaxLines} items.");
        RuleForEach(i => i.Lines).SetValidator(new SalesInvoiceLineInputValidator());
        RuleFor(i => i.Tenders).Must(t => t is null || t.Count <= SalesInvoice.MaxTenders).WithErrorCode(InvoiceErrors.TenderMismatch)
            .WithMessage($"At most {SalesInvoice.MaxTenders} tenders.");
        RuleForEach(i => i.Tenders).SetValidator(new SalesInvoiceTenderInputValidator());
        RuleFor(i => i.OldGold!).SetValidator(new SalesInvoiceOldGoldInputValidator()).When(i => i.OldGold is not null);
    }
}

public sealed record CreateSalesInvoice(SalesInvoiceInput Invoice);

public sealed record UpdateSalesInvoice(Guid Id, SalesInvoiceInput Invoice, uint RowVersion);

/// <summary><i>Post invoice</i> (<c>sales.invoice.post</c>): posted at once, or <c>PendingApproval</c> when a discount / override exceeds the limits.</summary>
public sealed record PostSalesInvoice(Guid Id, uint RowVersion);

/// <summary>Cancels a draft (<c>sales.invoice.create</c>); its reservations are released.</summary>
public sealed record CancelSalesInvoice(Guid Id, uint RowVersion);

/// <summary><i>Retry stock</i> after Inventory refused the issue (<c>sales.invoice.post</c>).</summary>
public sealed record RetrySalesInvoiceStock(Guid Id, uint RowVersion);

public sealed class CreateSalesInvoiceValidator : AbstractValidator<CreateSalesInvoice>
{
    public CreateSalesInvoiceValidator() => RuleFor(c => c.Invoice).NotNull().SetValidator(new SalesInvoiceInputValidator());
}

public sealed class UpdateSalesInvoiceValidator : AbstractValidator<UpdateSalesInvoice>
{
    public UpdateSalesInvoiceValidator() => RuleFor(c => c.Invoice).NotNull().SetValidator(new SalesInvoiceInputValidator());
}

/// <summary>Workflow type of invoices needing approval (E-C9-8).</summary>
public static class InvoiceApprovalTypes
{
    public const string InvoicePost = "sales.invoice";
}
