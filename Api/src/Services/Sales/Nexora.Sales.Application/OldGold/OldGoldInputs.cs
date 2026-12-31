using FluentValidation;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Sales.Domain.Invoices;
using Nexora.Sales.Domain.OldGold;
using Nexora.Sales.Domain.Orders;

namespace Nexora.Sales.Application.OldGold;

/// <summary>Workflow type of old-gold documents (V22; no rule → approved at once by Workflow).</summary>
public static class OldGoldApprovalTypes
{
    public const string OldGold = "sales.old-gold";
}

/// <summary>
/// An old-gold line as entered (OldGoldExchange.md §1.2): a category of kind <c>Metal</c>, the declared purity (default the category's), the
/// weights, the tested purity (default the declared purity's %) and the deduction (default <c>sales.old-gold.deduction-percent</c>).
/// </summary>
public sealed record OldGoldLineInput(
    Guid? CategoryId, Guid? PurityId, string? Description, int? Pieces, decimal? GrossWeight, decimal? LessWeight, decimal? TestedPurityPercent, decimal? DeductionPercent);

/// <summary>
/// An old-gold receipt as entered: branch, customer (none = the branch's walk-in customer with name and mobile, PayOut only), settlement,
/// optional Custom order of the customer (MetalCredit), receiving location, payment (PayOut) and the lines. The date is always today and
/// every figure is computed by the server.
/// </summary>
public sealed record OldGoldReceiptInput(
    Guid? UnitId, Guid? CustomerId, string? WalkInName, string? WalkInMobile, string? Settlement, Guid? OrderId, Guid? LocationId, string? PaymentMode, Guid? BankAccountId,
    string? PaymentReference, string? Note, IReadOnlyList<OldGoldLineInput>? Lines);

public sealed class OldGoldReceiptInputValidator : AbstractValidator<OldGoldReceiptInput>
{
    public OldGoldReceiptInputValidator()
    {
        RuleFor(r => r.UnitId).NotNull().WithErrorCode(SalesErrors.UnitInvalid).WithMessage("Choose the branch.");
        RuleFor(r => r.Settlement).NotEmpty().WithErrorCode(OldGoldErrors.SettlementInvalid).WithMessage("Choose PayOut or MetalCredit.")
            .Must(s => s is null || OldGoldSettlements.All.Contains(s)).WithErrorCode(OldGoldErrors.SettlementInvalid).WithMessage("The settlement is PayOut or MetalCredit.");
        RuleFor(r => r.LocationId).NotNull().WithErrorCode(OldGoldErrors.LocationInvalid).WithMessage("Choose the location the old gold is received into.");
        RuleFor(r => r.WalkInName).MaximumLength(SalesInvoice.NameMaxLength);
        RuleFor(r => r.WalkInMobile).MaximumLength(SalesInvoice.MobileMaxLength).Matches("^[0-9+ -]*$").WithMessage("The mobile number has digits only.");
        RuleFor(r => r.PaymentMode).Must(m => m is null || AdvanceModes.All.Contains(m)).WithErrorCode(OldGoldErrors.AccountInvalid)
            .WithMessage("The payment mode is Cash, Card, Upi, BankTransfer or Cheque.");
        RuleFor(r => r.PaymentReference).MaximumLength(OldGoldReceipt.ReferenceMaxLength);
        RuleFor(r => r.Note).MaximumLength(OldGoldReceipt.NoteMaxLength);
        RuleFor(r => r.Lines).NotEmpty().WithErrorCode(OldGoldErrors.LineInvalid).WithMessage("Enter the old gold received.")
            .Must(l => l is null || l.Count <= OldGoldReceipt.MaxLines).WithErrorCode(OldGoldErrors.LineInvalid).WithMessage($"At most {OldGoldReceipt.MaxLines} lines.");
        RuleForEach(r => r.Lines).ChildRules(l =>
        {
            l.RuleFor(x => x.CategoryId).NotNull().WithErrorCode(OldGoldErrors.LineInvalid).WithMessage("Choose the old-gold category.");
            l.RuleFor(x => x.Description).MaximumLength(OldGoldReceipt.DescriptionMaxLength);
            l.RuleFor(x => x.Pieces).Must(p => p is null or >= 1 and <= 9999).WithErrorCode(OldGoldErrors.LineInvalid).WithMessage("Pieces are 1 or more.");
            l.RuleFor(x => x.GrossWeight).NotNull().WithErrorCode(OldGoldErrors.LineInvalid).WithMessage("Enter the gross weight.")
                .Must(g => g is null || (g > 0m && g <= 100000m && decimal.Round(g.Value, 3) == g.Value)).WithErrorCode(OldGoldErrors.LineInvalid)
                .WithMessage("The gross weight is above zero, 3 decimals.");
            l.RuleFor(x => x.LessWeight).Must(w => w is null || (w >= 0m && decimal.Round(w.Value, 3) == w.Value)).WithErrorCode(OldGoldErrors.LineInvalid)
                .WithMessage("The less weight is zero or more, 3 decimals.");
            l.RuleFor(x => x).Must(x => x.GrossWeight is null || (x.LessWeight ?? 0m) < x.GrossWeight).WithName("lessWeight").WithErrorCode(OldGoldErrors.LineInvalid)
                .WithMessage("The less weight is below the gross weight.");
            l.RuleFor(x => x.TestedPurityPercent).Must(p => p is null || (p > 0m && p <= 100m && decimal.Round(p.Value, 4) == p.Value)).WithErrorCode(OldGoldErrors.LineInvalid)
                .WithMessage("The tested purity is above 0 up to 100 %, 4 decimals.");
            l.RuleFor(x => x.DeductionPercent)
                .Must(d => d is null || (d >= 0m && d <= OldGoldPricing.MaxDeductionPercent && decimal.Round(d.Value, 2) == d.Value)).WithErrorCode(OldGoldErrors.LineInvalid)
                .WithMessage($"The deduction is 0 to {OldGoldPricing.MaxDeductionPercent} %, 2 decimals.");
        });
    }
}

public sealed record CreateOldGoldReceipt(OldGoldReceiptInput Receipt);

public sealed record UpdateOldGoldReceipt(Guid Id, OldGoldReceiptInput Receipt, uint RowVersion);

/// <summary>Cancels a draft (<c>sales.oldgold.create</c>).</summary>
public sealed record CancelOldGoldReceipt(Guid Id, uint RowVersion);

/// <summary><i>Post</i> (<c>sales.oldgold.post</c>): KYC, cash payout and today's fine rate checked, submitted to Workflow <c>sales.old-gold</c>.</summary>
public sealed record PostOldGoldReceipt(Guid Id, uint RowVersion);

/// <summary><i>Retry stock</i> (<c>sales.oldgold.create</c>): asks Inventory again to receive the gold of a posted receipt whose stock receipt was refused.</summary>
public sealed record RetryOldGoldStock(Guid Id, uint RowVersion);

/// <summary><c>POST old-gold/preview</c>: the weights, fine rate and values as the save computes them; stores nothing (walk-in name and payment not required yet).</summary>
public sealed record PreviewOldGoldReceipt(OldGoldReceiptInput Receipt, Guid? ReceiptId = null);

public sealed class CreateOldGoldReceiptValidator : AbstractValidator<CreateOldGoldReceipt>
{
    public CreateOldGoldReceiptValidator() => RuleFor(c => c.Receipt).NotNull().SetValidator(new OldGoldReceiptInputValidator());
}

public sealed class UpdateOldGoldReceiptValidator : AbstractValidator<UpdateOldGoldReceipt>
{
    public UpdateOldGoldReceiptValidator() => RuleFor(c => c.Receipt).NotNull().SetValidator(new OldGoldReceiptInputValidator());
}

public sealed class PreviewOldGoldReceiptValidator : AbstractValidator<PreviewOldGoldReceipt>
{
    public PreviewOldGoldReceiptValidator() => RuleFor(c => c.Receipt).NotNull().SetValidator(new OldGoldReceiptInputValidator());
}

// ---- Reads ---------------------------------------------------------------------------------------------------------

public sealed record OldGoldLineDto(
    Guid Id, int LineNo, Guid CategoryId, string CategoryCode, Guid PurityId, string PurityCode, string? Description, int Pieces, decimal GrossWeight, decimal LessWeight,
    decimal NetWeight, decimal TestedPurityPercent, decimal FineWeight, decimal DeductionPercent, decimal CreditedFineWeight, decimal FineRate, decimal Value, Guid? LotId,
    string? LotNumber);

/// <summary>A row of the customer metal ledger (credit +, debit −); the carried value only with <c>inventory.cost.view</c>.</summary>
public sealed record CustomerMetalLedgerDto(
    Guid Id, DateOnly EntryDate, string SourceType, Guid SourceId, string SourceNumber, decimal FineWeight, decimal? CarriedValue, decimal BalanceFineAfter);

/// <summary>The receipt detail: the walk-in mobile in full (as invoices), the ledger rows it wrote.</summary>
public sealed record OldGoldReceiptDto(
    Guid Id, string? Number, string DraftRef, string Status, Guid UnitId, string? UnitName, Guid CustomerId, string CustomerName, string CustomerCode, bool IsWalkIn,
    string? WalkInName, string? WalkInMobile, DateOnly ReceiptDate, string Settlement, Guid? OrderId, string? OrderNumber, Guid LocationId, string LocationName,
    string? PaymentMode, Guid? BankAccountId, string? BankAccountName, string? BankAccountKind, string? PaymentReference, Guid MetalId, string MetalCode, decimal FineWeight,
    decimal CreditedFineWeight, decimal TotalValue, string? Note, string? RejectionReason, DateTimeOffset? SubmittedAt, string? SubmittedBy, DateTimeOffset? PostedAt,
    string? PostedBy, DateTimeOffset? CancelledAt, string? CancelledBy, string StockStatus, string? StockDocumentNumber, string? StockMessage, string AccountingStatus,
    string? JournalNumber, string? AccountingMessage, DateTimeOffset CreatedAt, string? CreatedBy, DateTimeOffset? ModifiedAt, string? ModifiedBy, uint RowVersion,
    IReadOnlyList<OldGoldLineDto> Lines, IReadOnlyList<CustomerMetalLedgerDto> Ledger);

/// <summary>A row of the receipt list and export: the walk-in mobile masked.</summary>
public sealed record OldGoldReceiptSummaryDto(
    Guid Id, string? Number, string DraftRef, string Status, Guid UnitId, string? UnitName, Guid CustomerId, string CustomerName, string CustomerCode, bool IsWalkIn,
    string? WalkInName, string? WalkInMobile, DateOnly ReceiptDate, string Settlement, string? OrderNumber, string MetalCode, int LineCount, decimal FineWeight,
    decimal CreditedFineWeight, decimal TotalValue, string? PaymentMode, string StockStatus, string? StockDocumentNumber, string AccountingStatus, string? JournalNumber,
    DateTimeOffset CreatedAt);

/// <summary>Line figures of the preview (same rules as the save).</summary>
public sealed record OldGoldPreviewLineDto(int LineNo, decimal NetWeight, decimal TestedPurityPercent, decimal FineWeight, decimal DeductionPercent, decimal CreditedFineWeight,
    decimal Value);

/// <summary>
/// The figures of a receipt as the server computes them: the basis purity and its board rate, the fine rate, each line and the totals; and
/// whether <i>Post</i> will ask for a verified KYC (value ≥ <c>sales.kyc.threshold-amount</c>).
/// </summary>
public sealed record OldGoldPreviewDto(
    string MetalCode, string BasisPurityCode, decimal BasisPurityPercent, decimal BasisRate, decimal FineRate, IReadOnlyList<OldGoldPreviewLineDto> Lines, decimal NetWeight,
    decimal FineWeight, decimal CreditedFineWeight, decimal TotalValue, bool KycRequired);

public sealed record ListOldGoldReceipts(
    string? Search = null, string? Status = null, string? Settlement = null, string? StockStatus = null, Guid? UnitId = null, Guid? CustomerId = null, DateOnly? From = null,
    DateOnly? To = null, string? SortBy = null, bool Descending = true, int PageNumber = PagingLimits.MinPageNumber, int PageSize = PagingLimits.DefaultPageSize);

public sealed class ListOldGoldReceiptsValidator : AbstractValidator<ListOldGoldReceipts>
{
    public ListOldGoldReceiptsValidator()
    {
        RuleFor(q => q.PageNumber).ValidPageNumber();
        RuleFor(q => q.PageSize).ValidPageSize();
        RuleFor(q => q.Search).MaximumLength(100);
        RuleFor(q => q.Status).Must(s => s is null || OldGoldStatuses.All.Contains(s)).WithMessage("Unknown status.");
        RuleFor(q => q.Settlement).Must(s => s is null || OldGoldSettlements.All.Contains(s)).WithMessage("Unknown settlement.");
        RuleFor(q => q.StockStatus).Must(s => s is null || OldGoldStockStatuses.All.Contains(s)).WithMessage("Unknown stock status.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithName("from").WithMessage("'From' must not be after 'To'.");
    }
}

public sealed record ExportOldGoldReceipts(
    string? Search = null, string? Status = null, string? Settlement = null, string? StockStatus = null, Guid? UnitId = null, Guid? CustomerId = null, DateOnly? From = null,
    DateOnly? To = null);

public sealed record GetOldGoldReceipt(Guid Id);

/// <summary><c>GET old-gold/{id}/print</c> (<c>sales.oldgold.print</c>): the purchase voucher data (posted receipts only).</summary>
public sealed record GetOldGoldReceiptPrint(Guid Id);

/// <summary>The voucher print data: the receipt (walk-in mobile masked), the branch and the company name.</summary>
public sealed record OldGoldReceiptPrintDto(OldGoldReceiptDto Receipt, string UnitCode, string UnitName, string CompanyName);

/// <summary>A customer's old-gold metal balance (branch + customer + metal); the carried value only with <c>inventory.cost.view</c>.</summary>
public sealed record CustomerMetalBalanceDto(
    Guid Id, Guid UnitId, string? UnitName, Guid CustomerId, string CustomerName, string CustomerCode, Guid MetalId, string MetalCode, decimal FineWeight, decimal? CarriedValue,
    DateTimeOffset UpdatedAt);

public sealed record ListCustomerMetalBalances(
    string? Search = null, Guid? UnitId = null, Guid? CustomerId = null, bool OpenOnly = true, int PageNumber = PagingLimits.MinPageNumber,
    int PageSize = PagingLimits.DefaultPageSize);

public sealed class ListCustomerMetalBalancesValidator : AbstractValidator<ListCustomerMetalBalances>
{
    public ListCustomerMetalBalancesValidator()
    {
        RuleFor(q => q.PageNumber).ValidPageNumber();
        RuleFor(q => q.PageSize).ValidPageSize();
        RuleFor(q => q.Search).MaximumLength(100);
    }
}

public sealed record ExportCustomerMetalBalances(string? Search = null, Guid? UnitId = null, Guid? CustomerId = null, bool OpenOnly = true);

/// <summary><c>GET old-gold/balances/{id}/ledger</c>: the ledger rows of one balance, newest first.</summary>
public sealed record GetCustomerMetalLedger(Guid BalanceId);

public sealed record CustomerMetalLedgerPageDto(CustomerMetalBalanceDto Balance, IReadOnlyList<CustomerMetalLedgerDto> Rows);

/// <summary><c>GET old-gold/form</c>: what the drawer offers for a branch (and a customer's open Custom orders).</summary>
public sealed record GetOldGoldForm(Guid UnitId, Guid? CustomerId = null);

public sealed record OldGoldOptionDto(Guid Id, string Code, string Name);

public sealed record OldGoldCategoryOptionDto(Guid Id, string Code, string Name, Guid MetalId, string? MetalCode, Guid? PurityId, string? PurityCode, string? MainCategoryName);

public sealed record OldGoldPurityOptionDto(Guid Id, Guid MetalId, string MetalCode, string Code, decimal PurityPercent);

public sealed record OldGoldBankAccountOptionDto(Guid Id, string Name, string Kind);

/// <summary>
/// The drawer's options: receiving locations of the branch, bank and cash accounts, old-gold categories (kind <c>Metal</c>), purities, the
/// default deduction, whether the user may lower it, the customer's open Custom orders and the branch's walk-in customer.
/// </summary>
public sealed record OldGoldFormDto(
    IReadOnlyList<OldGoldOptionDto> Locations, IReadOnlyList<OldGoldBankAccountOptionDto> BankAccounts, IReadOnlyList<OldGoldCategoryOptionDto> Categories,
    IReadOnlyList<OldGoldPurityOptionDto> Purities, decimal DefaultDeductionPercent, bool CanOverrideDeduction, IReadOnlyList<OldGoldOptionDto> Orders, bool HasWalkIn);
