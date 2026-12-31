using FluentValidation;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Sales.Domain.Invoices;
using Nexora.Sales.Domain.OldGold;
using Nexora.Sales.Domain.Pricing;

namespace Nexora.Sales.Application.OldGold;

/// <summary>A lot given back by a gold return: the lot and the gross weight issued from it (3 decimals).</summary>
public sealed record OldGoldReturnLineInput(Guid? LotId, decimal? GrossWeight);

/// <summary>
/// A balance return as entered (OldGoldExchange.md §3.1, C14b): branch, named customer and metal (the balance key), the fine weight to return,
/// the mode (<c>Cash</c> / <c>Bank</c> with payment mode and account, or <c>Gold</c> with lots) and a note.
/// </summary>
public sealed record OldGoldReturnInput(
    Guid? UnitId, Guid? CustomerId, Guid? MetalId, decimal? FineWeight, string? Mode, string? PaymentMode, Guid? BankAccountId, string? PaymentReference, string? Note,
    IReadOnlyList<OldGoldReturnLineInput>? Lines);

public sealed class OldGoldReturnInputValidator : AbstractValidator<OldGoldReturnInput>
{
    public OldGoldReturnInputValidator()
    {
        RuleFor(x => x.UnitId).NotEmpty().WithMessage("Choose the branch.");
        RuleFor(x => x.CustomerId).NotEmpty().WithMessage("Choose the customer.");
        RuleFor(x => x.MetalId).NotEmpty().WithMessage("Choose the metal.");
        RuleFor(x => x.FineWeight).NotNull().Must(f => f is > 0m && PriceEngine.Weight(f.Value) == f.Value).WithErrorCode(OldGoldReturnErrors.FineInvalid)
            .WithMessage("The fine weight to return is above zero, 3 decimals.");
        RuleFor(x => x.Mode).NotEmpty().Must(m => m is not null && OldGoldReturnModes.All.Contains(m)).WithErrorCode(OldGoldReturnErrors.ModeInvalid)
            .WithMessage("The return is paid in Cash, from a Bank account, or given back in Gold.");
        RuleFor(x => x.PaymentMode).Must(m => m is null || OldGoldReturnModes.BankPaymentModes.Contains(m) || m == Domain.Orders.AdvanceModes.Cash)
            .WithErrorCode(OldGoldErrors.AccountInvalid).WithMessage("Unknown payment mode.");
        RuleFor(x => x.PaymentReference).MaximumLength(OldGoldReturn.ReferenceMaxLength);
        RuleFor(x => x.Note).MaximumLength(OldGoldReturn.NoteMaxLength);
        RuleFor(x => x.Lines).Must(l => l is null || l.Count <= OldGoldReturn.MaxLines).WithErrorCode(OldGoldReturnErrors.LotInvalid)
            .WithMessage($"A gold return gives back at most {OldGoldReturn.MaxLines} lots.");
        RuleForEach(x => x.Lines).ChildRules(l =>
        {
            l.RuleFor(x => x.LotId).NotEmpty().WithErrorCode(OldGoldReturnErrors.LotInvalid).WithMessage("Choose the lot.");
            l.RuleFor(x => x.GrossWeight).NotNull().Must(g => g is > 0m && PriceEngine.Weight(g.Value) == g.Value).WithErrorCode(OldGoldReturnErrors.LotInvalid)
                .WithMessage("The weight given from the lot is above zero, 3 decimals.");
        });
    }
}

public sealed record CreateOldGoldReturn(OldGoldReturnInput Return);

public sealed record UpdateOldGoldReturn(Guid Id, OldGoldReturnInput Return, uint RowVersion);

/// <summary>Cancels a draft return (<c>sales.oldgold.return</c>).</summary>
public sealed record CancelOldGoldReturn(Guid Id, uint RowVersion);

/// <summary><i>Post</i> (<c>sales.oldgold.return</c>): balance, cash payout, today's fine rate and the lots checked; submitted to Workflow <c>sales.old-gold</c> (kind Return).</summary>
public sealed record PostOldGoldReturn(Guid Id, uint RowVersion);

/// <summary><i>Retry stock</i> (<c>sales.oldgold.return</c>): asks Inventory again to issue the lots of a posted gold return whose issue was refused.</summary>
public sealed record RetryOldGoldReturnStock(Guid Id, uint RowVersion);

/// <summary><c>POST old-gold/returns/preview</c>: the balance, fine rate, amount, carried value released and lot fine as the save computes them; stores nothing.</summary>
public sealed record PreviewOldGoldReturn(OldGoldReturnInput Return, Guid? ReturnId = null);

public sealed class CreateOldGoldReturnValidator : AbstractValidator<CreateOldGoldReturn>
{
    public CreateOldGoldReturnValidator() => RuleFor(c => c.Return).NotNull().SetValidator(new OldGoldReturnInputValidator());
}

public sealed class UpdateOldGoldReturnValidator : AbstractValidator<UpdateOldGoldReturn>
{
    public UpdateOldGoldReturnValidator() => RuleFor(c => c.Return).NotNull().SetValidator(new OldGoldReturnInputValidator());
}

public sealed class PreviewOldGoldReturnValidator : AbstractValidator<PreviewOldGoldReturn>
{
    public PreviewOldGoldReturnValidator() => RuleFor(c => c.Return).NotNull().SetValidator(new OldGoldReturnInputValidator());
}

// ---- Reads ---------------------------------------------------------------------------------------------------------

/// <summary>A lot given back; the cost only with <c>inventory.cost.view</c>.</summary>
public sealed record OldGoldReturnLineDto(
    Guid Id, int LineNo, Guid LotId, string LotNumber, string CategoryCode, string? PurityCode, decimal PurityPercent, decimal GrossWeight, decimal FineWeight, decimal? Cost);

/// <summary>The return detail; carried value released, cost and gain / loss only with <c>inventory.cost.view</c>.</summary>
public sealed record OldGoldReturnDto(
    Guid Id, string? Number, string DraftRef, string Status, Guid UnitId, string? UnitName, Guid CustomerId, string CustomerName, string CustomerCode, Guid MetalId,
    string MetalCode, DateOnly ReturnDate, string Mode, string? PaymentMode, Guid? BankAccountId, string? BankAccountName, string? BankAccountKind, string? PaymentReference,
    decimal FineWeight, decimal FineRate, decimal Amount, decimal? CarriedReleased, decimal? Cost, decimal? GainLoss, string? Note, string? RejectionReason,
    DateTimeOffset? SubmittedAt, string? SubmittedBy, DateTimeOffset? PostedAt, string? PostedBy, DateTimeOffset? CancelledAt, string? CancelledBy, string StockStatus,
    string? StockDocumentNumber, string? StockMessage, string AccountingStatus, string? JournalNumber, string? AccountingMessage, DateTimeOffset CreatedAt, string? CreatedBy,
    DateTimeOffset? ModifiedAt, string? ModifiedBy, uint RowVersion, IReadOnlyList<OldGoldReturnLineDto> Lines, IReadOnlyList<CustomerMetalLedgerDto> Ledger);

/// <summary>A row of the return list and export.</summary>
public sealed record OldGoldReturnSummaryDto(
    Guid Id, string? Number, string DraftRef, string Status, Guid UnitId, string? UnitName, Guid CustomerId, string CustomerName, string CustomerCode, DateOnly ReturnDate,
    string Mode, string MetalCode, decimal FineWeight, decimal Amount, int LineCount, string? PaymentMode, string StockStatus, string? StockDocumentNumber,
    string AccountingStatus, string? JournalNumber, DateTimeOffset CreatedAt);

/// <summary>A lot line of the preview: its fine at the lot's purity.</summary>
public sealed record OldGoldReturnPreviewLineDto(int LineNo, Guid LotId, string LotNumber, decimal PurityPercent, decimal GrossWeight, decimal FineWeight);

/// <summary>
/// The figures of a return as the server computes them: the open balance (less the returns waiting for approval), Cash / Bank the basis purity,
/// its rate, the fine rate and the amount; Gold the lot lines and Σ lot fine; with <c>inventory.cost.view</c> the carried value released and
/// (Cash / Bank) the gain / loss.
/// </summary>
public sealed record OldGoldReturnPreviewDto(
    string MetalCode, decimal BalanceFine, decimal AvailableFine, decimal? BalanceCarriedValue, decimal FineWeight, string? BasisPurityCode, decimal? BasisRate, decimal? FineRate,
    decimal? Amount, decimal? CarriedReleased, decimal? GainLoss, IReadOnlyList<OldGoldReturnPreviewLineDto> Lines, decimal LotFine);

public sealed record ListOldGoldReturns(
    string? Search = null, string? Status = null, string? Mode = null, string? StockStatus = null, Guid? UnitId = null, Guid? CustomerId = null, DateOnly? From = null,
    DateOnly? To = null, string? SortBy = null, bool Descending = true, int PageNumber = PagingLimits.MinPageNumber, int PageSize = PagingLimits.DefaultPageSize);

public sealed class ListOldGoldReturnsValidator : AbstractValidator<ListOldGoldReturns>
{
    public ListOldGoldReturnsValidator()
    {
        RuleFor(q => q.PageNumber).ValidPageNumber();
        RuleFor(q => q.PageSize).ValidPageSize();
        RuleFor(q => q.Search).MaximumLength(100);
        RuleFor(q => q.Status).Must(s => s is null || OldGoldStatuses.All.Contains(s)).WithMessage("Unknown status.");
        RuleFor(q => q.Mode).Must(s => s is null || OldGoldReturnModes.All.Contains(s)).WithMessage("Unknown mode.");
        RuleFor(q => q.StockStatus).Must(s => s is null || SalesStockStatuses.All.Contains(s)).WithMessage("Unknown stock status.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithName("from").WithMessage("'From' must not be after 'To'.");
    }
}

public sealed record ExportOldGoldReturns(
    string? Search = null, string? Status = null, string? Mode = null, string? StockStatus = null, Guid? UnitId = null, Guid? CustomerId = null, DateOnly? From = null,
    DateOnly? To = null);

public sealed record GetOldGoldReturn(Guid Id);

/// <summary><c>GET old-gold/returns/{id}/print</c> (<c>sales.oldgold.print</c>): the return voucher data (posted returns only).</summary>
public sealed record GetOldGoldReturnPrint(Guid Id);

/// <summary>The return voucher print data: the return, the branch and the company name.</summary>
public sealed record OldGoldReturnPrintDto(OldGoldReturnDto Return, string UnitCode, string UnitName, string CompanyName);

/// <summary><c>GET old-gold/returns/form</c>: what the Return balance drawer offers for a branch, a customer and (Gold) a metal.</summary>
public sealed record GetOldGoldReturnForm(Guid UnitId, Guid CustomerId, Guid? MetalId = null);

/// <summary>A balance of the customer at the branch; the carried value only with <c>inventory.cost.view</c>.</summary>
public sealed record OldGoldReturnBalanceDto(Guid MetalId, string MetalCode, decimal FineWeight, decimal AvailableFine, decimal? CarriedValue);

/// <summary>An open lot of the metal at the branch that may be given back (not at a karigar, in-transit or melting location).</summary>
public sealed record OldGoldReturnLotDto(Guid Id, string LotNo, string? CategoryCode, string? PurityCode, decimal PurityPercent, decimal OpenGrossWeight, decimal OpenFineWeight);

/// <summary>The drawer's options: the customer's open balances at the branch, the branch's bank and cash accounts and (metal given) its open lots.</summary>
public sealed record OldGoldReturnFormDto(
    IReadOnlyList<OldGoldReturnBalanceDto> Balances, IReadOnlyList<OldGoldBankAccountOptionDto> BankAccounts, IReadOnlyList<OldGoldReturnLotDto> Lots);
