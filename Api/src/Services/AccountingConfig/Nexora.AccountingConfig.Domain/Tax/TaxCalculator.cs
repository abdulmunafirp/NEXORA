namespace Nexora.AccountingConfig.Domain.Tax;

/// <summary>GST components (TaxConfiguration.md §1.3).</summary>
public static class TaxComponents
{
    public const string Cgst = "CGST";
    public const string Sgst = "SGST";
    public const string Utgst = "UTGST";
    public const string Igst = "IGST";
    public const string Cess = "Cess";
}

/// <summary>Rounding levels of the setting <c>tax.rounding.level</c> (TaxConfiguration.md §1.5 step 2d).</summary>
public static class TaxRoundingLevels
{
    public const string Document = "Document";
    public const string Line = "Line";

    public static IReadOnlyList<string> All { get; } = [Document, Line];
}

/// <summary>One line to tax: its tax code with the rate version in force on the document date already chosen.</summary>
public sealed record TaxCalculationLine(string LineRef, Guid TaxCodeId, bool Taxable, decimal RatePercent, decimal? CessPercent, decimal TaxableAmount);

/// <summary>One component amount (<c>CGST</c>, <c>SGST</c>, <c>UTGST</c>, <c>IGST</c> or <c>Cess</c>).</summary>
public sealed record TaxComponentAmount(string Component, decimal RatePercent, decimal Amount);

/// <summary>The components of a line.</summary>
public sealed record TaxLineResult(string LineRef, Guid TaxCodeId, decimal TaxableAmount, IReadOnlyList<TaxComponentAmount> Components)
{
    public decimal TaxAmount => Components.Sum(c => c.Amount);
}

/// <summary>The components of all lines of one tax code.</summary>
public sealed record TaxGroupResult(Guid TaxCodeId, decimal TaxableAmount, IReadOnlyList<TaxComponentAmount> Components)
{
    public decimal TaxAmount => Components.Sum(c => c.Amount);
}

public sealed record TaxCalculationResult(IReadOnlyList<TaxGroupResult> Groups, IReadOnlyList<TaxLineResult> Lines)
{
    public decimal TaxableAmount => Groups.Sum(g => g.TaxableAmount);

    public decimal TaxAmount => Groups.Sum(g => g.TaxAmount);
}

/// <summary>
/// The GST arithmetic of <c>TaxService.Resolve</c> (TaxConfiguration.md §1.5 steps 2d–2e): pure, deterministic, decimal only.
/// Intra-state: CGST = rate / 2 and SGST or UTGST = rate / 2; inter-state: IGST = rate; Cess on top when set. Amounts are
/// rounded to 2 decimals away from zero. <c>Document</c> rounding sums the taxable amounts per tax code, rounds each
/// component once and spreads it back to the lines by the largest-remainder method (Σ lines = document); <c>Line</c>
/// rounding rounds per line and the document is the sum of the lines.
/// </summary>
public static class TaxCalculator
{
    private const decimal Cent = 0.01m;

    /// <summary>Taxes <c>lines</c>: <c>interState</c> gives IGST instead of CGST + SGST / UTGST (the own region's <c>intraStateComponent</c>);
    /// <c>noTax</c> (a composition seller's outward supply) gives no components; <c>roundingLevel</c> is one of
    /// <see cref="TaxRoundingLevels"/>.
    /// </summary>
    public static TaxCalculationResult Calculate(IReadOnlyList<TaxCalculationLine> lines, bool interState, string intraStateComponent, bool noTax, string roundingLevel)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var groups = new List<TaxGroupResult>();
        var results = new Dictionary<string, TaxLineResult>(StringComparer.Ordinal);
        foreach (var group in lines.GroupBy(l => l.TaxCodeId))
        {
            var members = group.ToList();
            var first = members[0];
            IReadOnlyList<(string Component, decimal Rate)> rates = noTax || !first.Taxable ? [] : Rates(first.RatePercent, first.CessPercent, interState, intraStateComponent);
            var taxable = members.Sum(l => l.TaxableAmount);
            var perLine = members.ToDictionary(l => l.LineRef, _ => new List<TaxComponentAmount>(), StringComparer.Ordinal);
            var groupComponents = new List<TaxComponentAmount>();
            foreach (var (component, rate) in rates)
            {
                if (roundingLevel == TaxRoundingLevels.Line)
                {
                    var total = 0m;
                    foreach (var line in members)
                    {
                        var amount = Round(line.TaxableAmount * rate / 100m);
                        perLine[line.LineRef].Add(new TaxComponentAmount(component, rate, amount));
                        total += amount;
                    }

                    groupComponents.Add(new TaxComponentAmount(component, rate, total));
                }
                else
                {
                    var amount = Round(taxable * rate / 100m);
                    var shares = Spread(amount, members.Select(l => l.TaxableAmount).ToList());
                    for (var i = 0; i < members.Count; i++)
                    {
                        perLine[members[i].LineRef].Add(new TaxComponentAmount(component, rate, shares[i]));
                    }

                    groupComponents.Add(new TaxComponentAmount(component, rate, amount));
                }
            }

            groups.Add(new TaxGroupResult(group.Key, taxable, groupComponents));
            foreach (var line in members)
            {
                results[line.LineRef] = new TaxLineResult(line.LineRef, line.TaxCodeId, line.TaxableAmount, perLine[line.LineRef]);
            }
        }

        return new TaxCalculationResult(groups, lines.Select(l => results[l.LineRef]).ToList());
    }

    /// <summary>Component rates of one tax rate: (component, rate %).</summary>
    public static IReadOnlyList<(string Component, decimal Rate)> Rates(decimal ratePercent, decimal? cessPercent, bool interState, string intraStateComponent)
    {
        var rates = new List<(string, decimal)>();
        if (ratePercent > 0)
        {
            if (interState)
            {
                rates.Add((TaxComponents.Igst, ratePercent));
            }
            else
            {
                var half = ratePercent / 2m;
                rates.Add((TaxComponents.Cgst, half));
                rates.Add((intraStateComponent == TaxComponents.Utgst ? TaxComponents.Utgst : TaxComponents.Sgst, half));
            }
        }

        if (cessPercent is { } cess && cess > 0m)
        {
            rates.Add((TaxComponents.Cess, cess));
        }

        return rates;
    }

    public static decimal Round(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Spreads <paramref name="amount"/> (2 decimals) over the weights in proportion: every share is first cut to whole
    /// cents towards zero, then the remaining cents go one each to the largest remainders (earlier lines first on a tie).
    /// Σ shares = amount exactly.
    /// </summary>
    public static IReadOnlyList<decimal> Spread(decimal amount, IReadOnlyList<decimal> weights)
    {
        ArgumentNullException.ThrowIfNull(weights);
        var shares = new decimal[weights.Count];
        var total = weights.Sum();
        if (weights.Count == 0 || total == 0m || amount == 0m)
        {
            return shares;
        }

        var remainders = new (int Index, decimal Remainder)[weights.Count];
        for (var i = 0; i < weights.Count; i++)
        {
            var exact = amount * weights[i] / total;
            shares[i] = decimal.Truncate(exact / Cent) * Cent;
            remainders[i] = (i, Math.Abs(exact - shares[i]));
        }

        var left = amount - shares.Sum();
        var step = left >= 0 ? Cent : -Cent;
        var cents = (int)decimal.Round(Math.Abs(left) / Cent);
        foreach (var (index, _) in remainders.OrderByDescending(r => r.Remainder).ThenBy(r => r.Index).Take(cents))
        {
            shares[index] += step;
        }

        return shares;
    }
}
