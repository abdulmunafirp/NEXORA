using Nexora.BuildingBlocks.Domain;

namespace Nexora.Sales.Domain.Pricing;

/// <summary>How a category charges making (P4-Q11, SalesOrders.md §1.1).</summary>
public static class MakingBases
{
    public const string PerGram = "PerGram";
    public const string Fixed = "Fixed";
    public const string PercentOfMetal = "PercentOfMetal";

    public static bool IsKnown(string? basis) => basis is PerGram or Fixed or PercentOfMetal;
}

/// <summary>Kinds of priced lines: weight lines (jewellery / metal, priced at a rate per gram) and service lines (repair charge).</summary>
public static class PriceLineKinds
{
    public const string Weight = "Weight";
    public const string Service = "Service";
}

/// <summary>One line to price. Weight lines use the weight, rate, wastage, making, stones and hallmark; service lines only the charge.</summary>
/// <param name="LineRef">Caller's reference of the line (returned unchanged).</param>
/// <param name="Kind"><see cref="PriceLineKinds"/>.</param>
/// <param name="NetWeight">Net (metal) weight in grams, 3 decimals.</param>
/// <param name="PurityPercent">Purity of the karat (fine weight for display only).</param>
/// <param name="Pieces">Number of pieces (fixed making and hallmarking are per piece).</param>
/// <param name="RatePerGram">Board or locked rate of the karat per gram.</param>
/// <param name="WastagePercent">Value addition percentage of the metal value.</param>
/// <param name="MakingBasis"><see cref="MakingBases"/>.</param>
/// <param name="MakingValue">₹ per gram, ₹ per piece or % of the metal value.</param>
/// <param name="StoneValue">Stone value entered.</param>
/// <param name="HallmarkCharge">Hallmark charge per piece (0 = none).</param>
/// <param name="ServiceCharge">Charge of a service line.</param>
/// <param name="Discount">C9: amount taken off the making charges (invoices, SalesInvoices.md §1.2); never above the making.</param>
/// <param name="LockedWeight">C9b: part of the net weight priced at <paramref name="LockedRate"/> (an order's rate lock); the rest at <paramref name="RatePerGram"/>.</param>
/// <param name="LockedRate">C9b: the order's locked rate per gram.</param>
public sealed record PriceLineInput(
    string LineRef, string Kind, decimal NetWeight, decimal PurityPercent, int Pieces, decimal RatePerGram, decimal WastagePercent, string MakingBasis,
    decimal MakingValue, decimal StoneValue, decimal HallmarkCharge, decimal ServiceCharge, decimal Discount = 0m, decimal LockedWeight = 0m, decimal LockedRate = 0m);

/// <summary>
/// The components of a priced line (money 2 decimals each, weights 3 decimals). <c>Making</c> is the full making charge; <c>Discount</c> (C9)
/// is taken off it, so the line value holds the making after discount.
/// </summary>
public sealed record PriceLineResult(
    string LineRef, decimal FineWeight, decimal MetalValue, decimal ValueAddition, decimal Making, decimal Stones, decimal Hallmarking, decimal LineValue,
    decimal Discount = 0m);

/// <summary>Tax of the priced lines as resolved by Accounting Configuration (amounts already rounded there).</summary>
public sealed record PriceTax(decimal Cgst, decimal Sgst, decimal Utgst, decimal Igst, decimal Cess)
{
    public static PriceTax None { get; } = new(0m, 0m, 0m, 0m, 0m);

    public decimal Total => Cgst + Sgst + Utgst + Igst + Cess;
}

/// <summary>The totals of a priced document (<c>Discount</c>: C9 invoices; the taxable value is after it).</summary>
public sealed record PriceTotals(
    decimal MetalValue, decimal ValueAddition, decimal Making, decimal Stones, decimal Hallmarking, decimal Taxable, PriceTax Tax, decimal RoundOff, decimal Total,
    decimal Discount = 0m);

/// <summary>
/// The price engine (SalesOrders.md §1.2, plan §7.2): one pure calculation shared by the preview, the order estimate and (C9) the invoice.
/// Money is rounded to 2 decimals per component and weights to 3 decimals, both <see cref="MidpointRounding.AwayFromZero"/>; tax comes from
/// Accounting Configuration and is only added here.
/// </summary>
public static class PriceEngine
{
    public const decimal MaxWastagePercent = 30m;

    public static decimal Money(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);

    public static decimal Weight(decimal value) => decimal.Round(value, 3, MidpointRounding.AwayFromZero);

    public static bool IsWeight(decimal value) => decimal.Round(value, 3) == value;

    public static bool IsMoney(decimal value) => decimal.Round(value, 2) == value;

    /// <summary>
    /// Prices one line: metal = net × rate (C9b: locked weight × locked rate + the rest × rate, SI-3), value addition = metal × wastage %,
    /// making by its basis, stones, hallmark × pieces; a discount (C9) comes off the making (400 <c>sales.invoice.discount_invalid</c> when above it).
    /// </summary>
    public static PriceLineResult Price(PriceLineInput line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (line.Kind == PriceLineKinds.Service)
        {
            var charge = Money(line.ServiceCharge);
            return new PriceLineResult(line.LineRef, 0m, 0m, 0m, 0m, 0m, 0m, charge);
        }

        var pieces = Math.Max(1, line.Pieces);
        var fine = Weight(line.NetWeight * line.PurityPercent / 100m);
        var locked = Math.Clamp(line.LockedWeight, 0m, line.NetWeight);
        var metal = Money((locked * line.LockedRate) + ((line.NetWeight - locked) * line.RatePerGram));
        var valueAddition = Money(metal * line.WastagePercent / 100m);
        var making = line.MakingBasis switch
        {
            MakingBases.Fixed => Money(line.MakingValue * pieces),
            MakingBases.PercentOfMetal => Money(metal * line.MakingValue / 100m),
            _ => Money(line.NetWeight * line.MakingValue),
        };
        var stones = Money(line.StoneValue);
        var hallmarking = Money(line.HallmarkCharge * pieces);
        var discount = Money(line.Discount);
        if (discount < 0m || discount > making)
        {
            throw new DomainException(DiscountInvalid, $"Line {line.LineRef}: the discount is between 0 and the making charges ({making:0.00}).");
        }

        return new PriceLineResult(line.LineRef, fine, metal, valueAddition, making, stones, hallmarking, metal + valueAddition + making - discount + stones + hallmarking,
            discount);
    }

    /// <summary>Error code of a discount above the line's making charges (SI-P3).</summary>
    public const string DiscountInvalid = "sales.invoice.discount_invalid";

    /// <summary>Totals of the priced lines with their tax; <paramref name="roundOffToRupee"/> rounds the total to the rupee (setting <c>sales.invoice.round-off</c>).</summary>
    public static PriceTotals Totals(IReadOnlyList<PriceLineResult> lines, PriceTax tax, bool roundOffToRupee)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(tax);
        var taxable = lines.Sum(l => l.LineValue);
        var exact = taxable + tax.Total;
        var total = roundOffToRupee ? decimal.Round(exact, 0, MidpointRounding.AwayFromZero) : exact;
        return new PriceTotals(
            lines.Sum(l => l.MetalValue), lines.Sum(l => l.ValueAddition), lines.Sum(l => l.Making), lines.Sum(l => l.Stones), lines.Sum(l => l.Hallmarking), taxable, tax,
            total - exact, total, lines.Sum(l => l.Discount));
    }

    /// <summary>Part of a total, 2 decimals (suggested advance = total × percent ÷ 100).</summary>
    public static decimal Percent(decimal amount, decimal percent) => Money(amount * percent / 100m);

    /// <summary>Net weight covered by a rate lock: estimated net × (1 + tolerance %) (P4-Q9), 3 decimals.</summary>
    public static decimal Covered(decimal estimatedNet, decimal tolerancePercent) => Weight(estimatedNet * (1m + (tolerancePercent / 100m)));
}
