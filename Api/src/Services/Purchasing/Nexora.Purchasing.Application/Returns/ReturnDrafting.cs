using FluentValidation;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Purchasing.Application.Bills;
using Nexora.Purchasing.Application.Organizations;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.Organizations;
using Nexora.Purchasing.Domain.Returns;

namespace Nexora.Purchasing.Application.Returns;

/// <summary>A return line as entered (SupplierBills.md §2.1).</summary>
/// <param name="BillLineId">The bill line returned.</param>
/// <param name="GrossWeight">Gross weight taken from the bill's lot (Metal / Jewellery); null = the rest of the line. Ignored for a piece return.</param>
/// <param name="TagNumbers">Tag numbers of jewellery pieces tagged from the bill's lot (piece return); empty = lot return.</param>
/// <param name="Amount">Taxable value returned; null = proportional to the weight (stock lines) or the rest of the line (value lines).</param>
public sealed record ReturnLineInput(Guid? BillLineId, decimal? GrossWeight, IReadOnlyList<string>? TagNumbers, decimal? Amount);

/// <summary>A purchase return as entered (SupplierBills.md §2.1); <c>ReturnDate</c> null = today.</summary>
public sealed record ReturnInput(Guid? BillId, DateOnly? ReturnDate, string? Reason, decimal? RoundOff, IReadOnlyList<ReturnLineInput>? Lines);

public sealed class ReturnInputValidator : AbstractValidator<ReturnInput>
{
    public const int MaxTags = 100;

    public ReturnInputValidator()
    {
        RuleFor(r => r.BillId).NotNull().WithErrorCode(ReturnErrors.BillInvalid).WithMessage("Choose the posted supplier bill to return against.");
        RuleFor(r => r.Reason).MaximumLength(PurchaseReturn.ReasonMaxLength).WithErrorCode(ReturnErrors.ReasonInvalid);
        RuleFor(r => r.RoundOff).Must(a => a is null || BillMath.IsMoney(a.Value)).WithErrorCode(BillErrors.RoundOffInvalid)
            .WithMessage("The round-off has at most 2 decimals.");
        RuleFor(r => r.Lines).Must(l => l is null || l.Count <= PurchaseReturn.MaxLines).WithErrorCode(ReturnErrors.LineInvalid)
            .WithMessage($"A return has at most {PurchaseReturn.MaxLines} lines.");
        RuleForEach(r => r.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.BillLineId).NotNull().WithErrorCode(ReturnErrors.LineInvalid).WithMessage("Choose the bill line.");
            line.RuleFor(l => l.GrossWeight).Must(w => w is null || (w > 0 && BillMath.IsWeight(w.Value))).WithErrorCode(ReturnErrors.LineInvalid)
                .WithMessage("The returned gross weight is above 0 grams with at most 3 decimals.");
            line.RuleFor(l => l.Amount).Must(a => a is null || (a > 0 && BillMath.IsMoney(a.Value))).WithErrorCode(ReturnErrors.LineInvalid)
                .WithMessage("The amount is above zero with at most 2 decimals.");
            line.RuleFor(l => l.TagNumbers).Must(t => t is null || (t.Count <= MaxTags && t.All(n => !string.IsNullOrWhiteSpace(n) && n.Trim().Length <= PurchaseReturnLine.TagMaxLength)))
                .WithErrorCode(ReturnErrors.LineInvalid).WithMessage($"At most {MaxTags} tag numbers of 1 to {PurchaseReturnLine.TagMaxLength} characters.");
        });
    }
}

/// <summary>Save rules on top of <see cref="ReturnInputValidator"/>: reason and at least one line.</summary>
public sealed class ReturnSaveInputValidator : AbstractValidator<ReturnInput>
{
    public ReturnSaveInputValidator()
    {
        Include(new ReturnInputValidator());
        RuleFor(r => r.Reason).Must(r => r is not null && r.Trim().Length >= PurchaseReturn.ReasonMinLength).WithErrorCode(ReturnErrors.ReasonInvalid)
            .WithMessage($"Give the reason of the return ({PurchaseReturn.ReasonMinLength} to {PurchaseReturn.ReasonMaxLength} characters).");
        RuleFor(r => r.Lines).NotEmpty().WithErrorCode(ReturnErrors.LineInvalid).WithMessage("Return at least one bill line.");
    }
}

/// <summary>A return line computed from the input, the bill line and the returns already made against it.</summary>
public sealed record DraftedReturnLine(PurchaseBillLine BillLine, ReturnLineValues Values, ReturnedShare Remaining);

/// <summary>A return computed from its input: the bill, branch, period, lines and totals. Nothing is saved.</summary>
public sealed record DraftedReturn(
    PurchaseBill Bill, PurchasingOrganization Unit, DateOnly ReturnDate, FinancialYearFacts Year, bool PeriodOpen, decimal RoundOff, string Reason,
    IReadOnlyList<DraftedReturnLine> Lines)
{
    public decimal TaxableAmount => Lines.Sum(l => l.Values.Amount);

    public decimal TaxAmount => Lines.Sum(l => l.Values.Cgst + l.Values.Sgst + l.Values.Utgst + l.Values.Igst + l.Values.Cess);

    public decimal TotalAmount => TaxableAmount + TaxAmount + RoundOff;

    public ReturnHeader Header() => new(
        Bill.Id, Bill.Number!, Bill.PartyId, Bill.PartyName, Bill.PartyCode,
        new PartySnapshot(Bill.PartyGstin, Bill.PartyStateCode, Bill.PartyRegistrationType, Bill.PartyAddress), ReturnDate, Year.YearId, Bill.InterState, Bill.TaxTreatment,
        RoundOff, Reason);
}

/// <summary>
/// Computes a purchase return from its input (SupplierBills.md §2.1–§2.3): the posted bill of the user's branches, return date and period,
/// per line the rest of the bill line after the live returns (422 <c>return.exceeds_bill</c>), the proportional amount, the tax shares at
/// the bill's rates (the return that takes the rest of a line takes the rest of its tax) and the stock it takes back – the bill line's
/// open lot or pieces tagged from it, in the bill's branch (Inventory <c>StockService</c>; 422 <c>return.stock_unavailable</c>, Z12).
/// Used by save, preview and the posting re-check; the caller holds the bill's row lock for save and posting.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class ReturnDrafter(
    PurchasingOrganizationResolver organizations, IBillRepository bills, IReturnRepository returns, IStockDirectory stock, IFinancialYears years,
    IPurchasingSettings settings, TimeProvider clock)
{
    public const string InStock = "InStock";

    /// <param name="company">The active company.</param>
    /// <param name="input">The return as entered.</param>
    /// <param name="forSave">Save and posting: the period must be open.</param>
    /// <param name="exceptId">The return being changed or posted (its own lines do not count against the bill).</param>
    /// <param name="cancellationToken">Cancels the calls.</param>
    public async Task<DraftedReturn> DraftAsync(PurchasingOrganization company, ReturnInput input, bool forSave, Guid exceptId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(input);
        var billId = input.BillId ?? throw PurchasingValidation.Invalid(ReturnErrors.BillInvalid, "billId", "Choose the posted supplier bill to return against.");
        var bill = await bills.GetAsync(company.Id, billId, cancellationToken) ?? throw new NotFoundException("Supplier bill", billId);
        if (bill.Status != BillStatuses.Posted || bill.Number is null)
        {
            throw new DomainException(ReturnErrors.BillInvalid, $"The bill is {bill.Status}; only a posted supplier bill can be returned.");
        }

        var unit = await organizations.FindAsync(bill.OrganizationUnitId, cancellationToken) ?? throw new NotFoundException("Organisation", bill.OrganizationUnitId);
        var companySettings = await settings.GetAsync(company.Id, cancellationToken);
        var today = companySettings.LocalDate(clock.GetUtcNow());
        var returnDate = input.ReturnDate ?? today;
        if (returnDate > today)
        {
            throw PurchasingValidation.Invalid(BillErrors.DateInvalid, "returnDate", "The return date cannot be in the future.");
        }

        if (returnDate < bill.BillDate)
        {
            throw PurchasingValidation.Invalid(BillErrors.DateInvalid, "returnDate", $"The return date is on or after the bill date ({PurchasingFormat.Date(bill.BillDate)}).");
        }

        var year = await years.ForDateAsync(company.Id, returnDate, cancellationToken)
            ?? throw new DomainException(BillDrafter.PeriodNotFound, $"No financial year covers {PurchasingFormat.Date(returnDate)}.");
        var periodOpen = string.Equals(year.PeriodStatus, "Open", StringComparison.Ordinal);
        if (forSave && !periodOpen)
        {
            throw new DomainException(BillPosting.PeriodNotOpen, $"The accounting period of {PurchasingFormat.Date(returnDate)} is not open.");
        }

        var roundOff = input.RoundOff ?? 0m;
        if (Math.Abs(roundOff) > companySettings.MaxRoundOff)
        {
            throw PurchasingValidation.Invalid(BillErrors.RoundOffInvalid, "roundOff",
                $"The round-off is at most {PurchasingFormat.Number(companySettings.MaxRoundOff)} plus or minus.");
        }

        var entered = input.Lines ?? [];
        if (entered.GroupBy(l => l.BillLineId).Any(g => g.Count() > 1))
        {
            throw PurchasingValidation.Invalid(ReturnErrors.LineInvalid, "lines", "Each bill line appears once on a return.");
        }

        var returned = await returns.ReturnedAsync(bill.Id, exceptId, cancellationToken);
        var stockFacts = await StockAsync(company, bill, entered, cancellationToken);
        var lines = new List<DraftedReturnLine>();
        var index = 0;
        foreach (var line in entered)
        {
            index++;
            var billLine = bill.Lines.FirstOrDefault(l => l.Id == line.BillLineId)
                ?? throw PurchasingValidation.Invalid(ReturnErrors.LineInvalid, $"lines[{index - 1}].billLineId", $"Line {index}: not a line of bill {bill.Number}.");
            lines.Add(Line(bill, billLine, line, index, returned.GetValueOrDefault(billLine.Id) ?? Nothing, stockFacts));
        }

        return new DraftedReturn(bill, unit, returnDate, year, periodOpen, roundOff, input.Reason?.Trim() ?? string.Empty, lines);
    }

    /// <summary>What a bill line can still return: the bill line less <paramref name="returned"/> (the live returns).</summary>
    public static ReturnedShare Remaining(PurchaseBillLine billLine, ReturnedShare returned)
    {
        ArgumentNullException.ThrowIfNull(billLine);
        ArgumentNullException.ThrowIfNull(returned);
        return new ReturnedShare(
            Math.Max(0m, (billLine.GrossWeight ?? 0m) - returned.Gross), Math.Max(0m, (billLine.NetWeight ?? 0m) - returned.Net), Math.Max(0m, billLine.Amount - returned.Amount),
            Math.Max(0m, billLine.CgstAmount - returned.Cgst), Math.Max(0m, billLine.SgstAmount - returned.Sgst), Math.Max(0m, billLine.UtgstAmount - returned.Utgst),
            Math.Max(0m, billLine.IgstAmount - returned.Igst), Math.Max(0m, billLine.CessAmount - returned.Cess));
    }

    public static ReturnedShare Nothing { get; } = new(0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m);

    private static DraftedReturnLine Line(PurchaseBill bill, PurchaseBillLine billLine, ReturnLineInput input, int no, ReturnedShare returned, StockFacts facts)
    {
        var remaining = Remaining(billLine, returned);
        var tags = (input.TagNumbers ?? []).Select(t => t.Trim()).ToList();
        decimal? gross = null;
        decimal? net = null;
        decimal? fine = null;
        Guid? lotId = null;
        IReadOnlyList<Guid> pieceIds = [];
        var takesRestOfWeight = false;
        if (BillLineKinds.IsStock(billLine.LineKind))
        {
            var billGross = billLine.GrossWeight ?? 0m;
            var billNet = billLine.NetWeight ?? billGross;
            if (billLine.LotId is not { } lot)
            {
                throw new DomainException(ReturnErrors.StockUnavailable, $"Line {no}: the stock of bill line {billLine.LineNo} is not in Inventory yet (the receipt is pending).");
            }

            if (tags.Count > 0)
            {
                if (billLine.LineKind != BillLineKinds.Jewellery)
                {
                    throw PurchasingValidation.Invalid(ReturnErrors.LineInvalid, $"lines[{no - 1}].tagNumbers", $"Line {no}: only jewellery lines return tagged pieces.");
                }

                if (tags.Distinct(StringComparer.OrdinalIgnoreCase).Count() != tags.Count)
                {
                    throw PurchasingValidation.Invalid(ReturnErrors.LineInvalid, $"lines[{no - 1}].tagNumbers", $"Line {no}: a tag number appears twice.");
                }

                var pieces = new List<StockPieceFacts>();
                foreach (var tag in tags)
                {
                    var piece = facts.Pieces.FirstOrDefault(p => string.Equals(p.TagNo, tag, StringComparison.OrdinalIgnoreCase));
                    if (piece is null || piece.SourceLotId != lot || piece.Status != InStock || piece.UnitId != bill.OrganizationUnitId)
                    {
                        throw new DomainException(ReturnErrors.StockUnavailable,
                            $"Line {no}: piece {tag} is not in stock in the bill's branch as a piece tagged from lot {billLine.LotNumber}.");
                    }

                    pieces.Add(piece);
                }

                gross = pieces.Sum(p => p.GrossWeight);
                net = pieces.Sum(p => p.NetWeight);
                pieceIds = pieces.Select(p => p.Id).ToList();
                tags = pieces.Select(p => p.TagNo).ToList();
            }
            else
            {
                gross = input.GrossWeight ?? remaining.Gross;
                lotId = lot;
            }

            if (gross is not { } g || g <= 0)
            {
                throw PurchasingValidation.Invalid(ReturnErrors.LineInvalid, $"lines[{no - 1}].grossWeight", $"Line {no}: enter the returned gross weight.");
            }

            if (g > remaining.Gross)
            {
                throw new DomainException(ReturnErrors.ExceedsBill,
                    $"Line {no}: {PurchasingFormat.Number(g)} g is more than bill line {billLine.LineNo} can still return ({PurchasingFormat.Number(remaining.Gross)} g).");
            }

            takesRestOfWeight = g == remaining.Gross;
            if (lotId is not null)
            {
                // The lot holds metal (net) weight: the return takes the gross's share of it; the last return takes the rest (sums stay exact).
                net = takesRestOfWeight ? remaining.Net : decimal.Round(g * billNet / billGross, 3, MidpointRounding.AwayFromZero);
                net = Math.Min(Math.Max(net.Value, 0.001m), g);
                var open = facts.Lots.FirstOrDefault(l => l.Id == lot);
                if (open is null || open.UnitId != bill.OrganizationUnitId || open.OpenGrossWeight < net)
                {
                    throw new DomainException(ReturnErrors.StockUnavailable,
                        $"Line {no}: lot {billLine.LotNumber} no longer holds {PurchasingFormat.Number(net.Value)} g in the bill's branch (moved, melted, tagged or sold).");
                }
            }

            fine = BillMath.Fine(net!.Value, billLine.PurityPercent ?? 0m);
            if (fine <= 0)
            {
                fine = 0.001m;
            }
        }
        else if (input.GrossWeight is not null || tags.Count > 0)
        {
            throw PurchasingValidation.Invalid(ReturnErrors.LineInvalid, $"lines[{no - 1}]", $"Line {no}: stone and service lines return a value only (no weight or tags).");
        }

        var amount = input.Amount ?? (gross is { } returnedGross && !takesRestOfWeight
            ? BillMath.Money(billLine.Amount * returnedGross / (billLine.GrossWeight ?? returnedGross))
            : remaining.Amount);
        if (amount <= 0)
        {
            throw new DomainException(ReturnErrors.ExceedsBill, $"Line {no}: nothing of bill line {billLine.LineNo} is left to return.");
        }

        if (amount > remaining.Amount)
        {
            throw new DomainException(ReturnErrors.ExceedsBill,
                $"Line {no}: {PurchasingFormat.Number(amount)} is more than bill line {billLine.LineNo} can still return ({PurchasingFormat.Number(remaining.Amount)}).");
        }

        // Tax at the bill's rates (Z13): a share of each component; the return that takes the rest of the amount takes the rest of the tax.
        var takesRest = amount == remaining.Amount;
        decimal Share(decimal billTax, decimal left) => takesRest ? left : Math.Min(BillMath.Money(billTax * amount / billLine.Amount), left);
        var values = new ReturnLineValues(
            billLine.Id, billLine.LineKind, billLine.CategoryId, billLine.CategoryCode, lotId, pieceIds, tags, gross, net, fine, amount,
            Share(billLine.CgstAmount, remaining.Cgst), Share(billLine.SgstAmount, remaining.Sgst), Share(billLine.UtgstAmount, remaining.Utgst),
            Share(billLine.IgstAmount, remaining.Igst), Share(billLine.CessAmount, remaining.Cess));
        return new DraftedReturnLine(billLine, values, remaining);
    }

    private sealed record StockFacts(IReadOnlyList<StockLotFacts> Lots, IReadOnlyList<StockPieceFacts> Pieces);

    /// <summary>One call per kind for the whole return: the bill lines' lots and the tagged pieces entered.</summary>
    private async Task<StockFacts> StockAsync(PurchasingOrganization company, PurchaseBill bill, IReadOnlyList<ReturnLineInput> lines, CancellationToken cancellationToken)
    {
        var stockLines = lines.Select(l => bill.Lines.FirstOrDefault(b => b.Id == l.BillLineId) is { } b && BillLineKinds.IsStock(b.LineKind) ? (Input: l, Bill: b) : default)
            .Where(p => p.Bill is not null).ToList();
        var lotIds = stockLines.Where(p => (p.Input.TagNumbers ?? []).Count == 0 && p.Bill.LotId is not null).Select(p => p.Bill.LotId!.Value).Distinct().ToList();
        var tags = stockLines.SelectMany(p => p.Input.TagNumbers ?? []).Select(t => t.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        IReadOnlyList<StockLotFacts> lots = lotIds.Count == 0 ? [] : await stock.GetOpenLotsAsync(company.Id, lotIds, cancellationToken);
        IReadOnlyList<StockPieceFacts> pieces = tags.Count == 0 ? [] : await stock.GetPiecesAsync(company.Id, tags, cancellationToken);
        return new StockFacts(lots, pieces);
    }
}
