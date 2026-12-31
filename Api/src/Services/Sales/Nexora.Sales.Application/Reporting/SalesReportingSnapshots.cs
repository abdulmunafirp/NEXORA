using Nexora.Contracts.IntegrationEvents.Sales;
using Nexora.Sales.Domain.Invoices;
using Nexora.Sales.Domain.Orders;
using Nexora.Sales.Domain.Returns;

namespace Nexora.Sales.Application.Reporting;

/// <summary>
/// Phase 4 C12a (OperationalReports.md §1.2–§1.3, E-C12-2): the records Sales serves to the Reporting projections – one builder used for the
/// live event (published in the posting / change transaction) and for the <c>ReportingFeed</c> RPC, so a load and the events always agree.
/// No GSTIN, PAN or mobile number leaves Sales (OP-R4).
/// </summary>
public static class SalesReportingSnapshots
{
    public const string Invoice = "Invoice";
    public const string Return = "Return";
    private const string Unregistered = "Unregistered";

    /// <summary>The posted invoice; header tax heads allocated to the lines by line tax (R12).</summary>
    public static SalesDocumentRecordedV1 ForInvoice(SalesInvoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        var lines = invoice.Lines.OrderBy(l => l.LineNo).ToList();
        var split = TaxSplit.Allocate(new TaxHeads(invoice.Cgst, invoice.Sgst, invoice.Utgst, invoice.Igst, invoice.Cess), lines.Select(l => (l.Tax, l.Taxable)).ToList());
        var documentLines = lines.Select((l, i) => new SalesDocumentLine(
            l.LineNo, l.Kind, l.TagNo, l.Description, l.CategoryId, l.CategoryCode, l.PurityId, l.PurityCode, l.HsnCode, l.TaxCode, l.TaxRatePercent, l.PieceId is null ? 0 : 1,
            l.GrossWeight, l.StoneWeight, l.NetWeight, l.FineWeight, l.Rate, l.MetalValue, l.ValueAddition, l.Making, l.Stones, l.Hallmarking, l.ServiceCharge, l.Discount,
            l.Taxable, split[i].Cgst, split[i].Sgst, split[i].Utgst, split[i].Igst, split[i].Cess, l.LineValue)).ToList();
        var tenders = invoice.Tenders.OrderBy(t => t.LineNo)
            .Select(t => new SalesDocumentTender(t.LineNo, t.Mode, t.Amount, t.BankAccountName, t.AdvanceNumber, t.DueDate)).ToList();
        return new SalesDocumentRecordedV1(
            invoice.Id, Invoice, invoice.Number ?? invoice.DraftRef, invoice.InvoiceDate, invoice.OrganizationUnitId, invoice.PostedAt ?? invoice.CreatedAt, invoice.CustomerId,
            DisplayName(invoice.IsWalkIn, invoice.WalkInName, invoice.CustomerName), invoice.IsWalkIn, invoice.CustomerRegistrationType ?? Unregistered,
            invoice.PlaceOfSupply ?? invoice.CustomerStateCode, !string.IsNullOrEmpty(invoice.CustomerGstin), invoice.InterState, invoice.OrderNumber, null, null,
            invoice.MetalValue, invoice.ValueAddition, invoice.Making, invoice.Discount, invoice.Stones, invoice.Hallmarking, invoice.ServiceCharges, invoice.Taxable,
            invoice.Cgst, invoice.Sgst, invoice.Utgst, invoice.Igst, invoice.Cess, invoice.RoundOff, invoice.Total, documentLines, tenders)
        {
            OrganizationId = invoice.OrganizationId,
            OccurredAt = invoice.PostedAt ?? DateTimeOffset.UtcNow,
        };
    }

    /// <summary>The posted return (credit note); registration type, inter-state flag, tax code and rate come from the invoice it returns.</summary>
    public static SalesDocumentRecordedV1 ForReturn(SalesReturn document, SalesInvoice invoice)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(invoice);
        var invoiceLines = invoice.Lines.ToDictionary(l => l.Id);
        var lines = document.Lines.Where(l => l.IsActive).OrderBy(l => l.LineNo).ToList();
        var split = TaxSplit.Allocate(new TaxHeads(document.Cgst, document.Sgst, document.Utgst, document.Igst, document.Cess), lines.Select(l => (l.Tax, l.Taxable)).ToList());
        var documentLines = lines.Select((l, i) =>
        {
            var source = invoiceLines.GetValueOrDefault(l.InvoiceLineId);
            return new SalesDocumentLine(
                l.LineNo, source?.Kind ?? InvoiceLineKinds.Piece, l.TagNo, l.Description, l.CategoryId, l.CategoryCode, l.PurityId, l.PurityCode, l.HsnCode, source?.TaxCode,
                source?.TaxRatePercent ?? 0m, 1, l.GrossWeight, l.StoneWeight, l.NetWeight, l.FineWeight, source?.Rate, l.MetalValue, l.ValueAddition, l.Making, l.Stones,
                l.Hallmarking, 0m, l.Discount, l.Taxable, split[i].Cgst, split[i].Sgst, split[i].Utgst, split[i].Igst, split[i].Cess, l.Taxable + l.Tax);
        }).ToList();
        var tenders = document.Tenders.OrderBy(t => t.LineNo)
            .Select(t => new SalesDocumentTender(t.LineNo, t.Mode, t.Amount, t.BankAccountName, null, null)).ToList();
        return new SalesDocumentRecordedV1(
            document.Id, Return, document.Number ?? document.DraftRef, document.ReturnDate, document.OrganizationUnitId, document.PostedAt ?? document.CreatedAt,
            document.CustomerId, DisplayName(document.IsWalkIn, document.WalkInName, document.CustomerName), document.IsWalkIn,
            invoice.CustomerRegistrationType ?? Unregistered, invoice.PlaceOfSupply ?? document.CustomerStateCode, !string.IsNullOrEmpty(document.CustomerGstin), invoice.InterState, invoice.OrderNumber,
            invoice.Id, document.InvoiceNumber, document.MetalValue, document.ValueAddition, document.Making, document.Discount, document.Stones, document.Hallmarking, 0m,
            document.Taxable, document.Cgst, document.Sgst, document.Utgst, document.Igst, document.Cess, document.RoundOff, document.Total, documentLines, tenders)
        {
            OrganizationId = document.OrganizationId,
            OccurredAt = document.PostedAt ?? DateTimeOffset.UtcNow,
        };
    }

    /// <summary>The order as the order book shows it (confirmed orders only – drafts are never sent, R10).</summary>
    public static SalesOrderSnapshotV1 ForOrder(SalesOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        var purities = order.Lines.Where(l => l.PurityId is not null && l.PurityCode is not null)
            .GroupBy(l => l.PurityId!.Value).ToDictionary(g => g.Key, g => g.First().PurityCode!);
        var locks = order.RateLocks.Select(l => new SalesOrderRateLockSnapshot(
            purities.GetValueOrDefault(l.PurityId, string.Empty), l.RatePerGram, l.LockedNetWeight, l.InvoicedWeight, l.TolerancePercent)).ToList();
        var lines = order.Lines.OrderBy(l => l.LineNo)
            .Select(l => new SalesOrderSnapshotLine(l.LineNo, l.Description, l.CategoryCode, l.PurityCode, l.EstNetWeight, l.InvoicedInvoiceId is not null, l.CategoryId)).ToList();
        return new SalesOrderSnapshotV1(
            order.Id, order.SnapshotVersion, order.Number ?? order.DraftRef, order.OrderType, order.Status, order.OrganizationUnitId, order.BookingDate, order.PromisedDate,
            order.ReadyAt, order.CustomerId, order.CustomerName, order.KarigarId, order.KarigarName, order.JobOrderNumber, order.JobOrderStatus, order.RateOption,
            order.Lines.Sum(l => l.EstNetWeight ?? 0m), order.EstTotal, order.AdvanceHeld, locks, lines)
        {
            OrganizationId = order.OrganizationId,
        };
    }

    private static string DisplayName(bool isWalkIn, string? walkInName, string customerName) =>
        isWalkIn && !string.IsNullOrWhiteSpace(walkInName) ? walkInName : customerName;
}

/// <summary>Tax heads of a document or a line.</summary>
public sealed record TaxHeads(decimal Cgst, decimal Sgst, decimal Utgst, decimal Igst, decimal Cess);

/// <summary>
/// R12: allocation of the header tax heads to the lines in proportion to each line's tax (its taxable value when no line carries tax), in paise
/// by the largest-remainder method, so the lines add up to the header exactly.
/// </summary>
public static class TaxSplit
{
    public static IReadOnlyList<TaxHeads> Allocate(TaxHeads header, IReadOnlyList<(decimal Tax, decimal Taxable)> lines)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(lines);
        if (lines.Count == 0)
        {
            return [];
        }

        var weights = lines.Sum(l => l.Tax) != 0m ? lines.Select(l => l.Tax).ToList() : lines.Select(l => l.Taxable).ToList();
        var cgst = Share(header.Cgst, weights);
        var sgst = Share(header.Sgst, weights);
        var utgst = Share(header.Utgst, weights);
        var igst = Share(header.Igst, weights);
        var cess = Share(header.Cess, weights);
        return lines.Select((_, i) => new TaxHeads(cgst[i], sgst[i], utgst[i], igst[i], cess[i])).ToList();
    }

    private static decimal[] Share(decimal amount, IReadOnlyList<decimal> weights)
    {
        var result = new decimal[weights.Count];
        var total = weights.Sum();
        if (amount == 0m || total == 0m)
        {
            if (amount != 0m)
            {
                result[0] = amount;
            }

            return result;
        }

        var paise = (long)Math.Round(amount * 100m, MidpointRounding.AwayFromZero);
        var raw = weights.Select(w => paise * w / total).ToList();
        var floors = raw.Select(r => (long)Math.Truncate(r)).ToArray();
        var rest = paise - floors.Sum();
        var step = Math.Sign(rest);
        foreach (var index in Enumerable.Range(0, weights.Count).OrderByDescending(i => Math.Abs(raw[i] - floors[i])).ThenBy(i => i).Take((int)Math.Abs(rest)))
        {
            floors[index] += step;
        }

        for (var i = 0; i < result.Length; i++)
        {
            result[i] = floors[i] / 100m;
        }

        return result;
    }
}
