using Nexora.Contracts.IntegrationEvents.Purchasing;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.JobWork;
using Nexora.Purchasing.Domain.Returns;

namespace Nexora.Purchasing.Application.Reporting;

/// <summary>
/// Phase 4 C12a (OperationalReports.md §1.2, E-C12-3): the records Purchasing serves to the Reporting projections – one builder for the live
/// event (published in the posting transaction) and for the <c>ReportingFeed</c> RPC. No GSTIN or PAN leaves Purchasing (OP-R4).
/// </summary>
public static class PurchaseReportingSnapshots
{
    public const string Bill = "Bill";
    public const string Return = "Return";
    private const string Unregistered = "Unregistered";

    /// <summary>
    /// C12b (OperationalReports.md §1.4, E-C12-3): the karigar metal ledger rows of one document (all rows given must share the document), in
    /// entry id order. Used by the unit of work for the live event and by the feed (kind <c>KarigarEntries</c>).
    /// </summary>
    public static KarigarMetalEntriesRecordedV1 ForKarigarEntries(IReadOnlyCollection<KarigarMetalLedgerEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var first = entries.First();
        return new KarigarMetalEntriesRecordedV1(first.DocumentId, first.DocumentType, first.DocumentNumber, entries.OrderBy(e => e.Id).Select(e => new KarigarMetalEntry(
            e.Id, e.OrganizationUnitId, e.PartyId, e.MetalId, e.EntryDate, e.DebitWeight, e.CreditWeight, e.OwedValueChange, e.CreatedAt)).ToList())
        {
            OrganizationId = first.OrganizationId,
        };
    }

    /// <summary>The posted supplier bill.</summary>
    public static PurchaseDocumentRecordedV1 ForBill(PurchaseBill bill)
    {
        ArgumentNullException.ThrowIfNull(bill);
        var lines = bill.Lines.OrderBy(l => l.LineNo).Select(l => new PurchaseDocumentLine(
            l.LineNo, l.LineKind, l.Description, l.CategoryId, l.CategoryCode, l.MetalId, l.PurityId, l.PurityPercent, l.HsnCode, l.TaxCode, l.TaxRatePercent,
            l.GrossWeight, l.StoneWeight, l.NetWeight, l.FineWeight, l.Amount, l.CgstAmount, l.SgstAmount, l.UtgstAmount, l.IgstAmount, l.CessAmount)).ToList();
        return new PurchaseDocumentRecordedV1(
            bill.Id, Bill, bill.Number ?? bill.DraftRef, bill.SupplierBillNo, bill.BillDate, bill.DueDate, bill.OrganizationUnitId, bill.PostedAt ?? bill.CreatedAt,
            bill.PartyId, bill.PartyName, bill.PartyRegistrationType ?? Unregistered, bill.PartyStateCode, !string.IsNullOrEmpty(bill.PartyGstin), bill.InterState,
            bill.TaxTreatment, null, null, bill.TaxableAmount, bill.TaxAmount, bill.RoundOff, bill.TotalAmount, lines)
        {
            OrganizationId = bill.OrganizationId,
            OccurredAt = bill.PostedAt ?? DateTimeOffset.UtcNow,
        };
    }

    /// <summary>The posted purchase return (debit note); HSN, tax code, rate and purity come from the bill lines it returns.</summary>
    public static PurchaseDocumentRecordedV1 ForReturn(PurchaseReturn document, PurchaseBill bill)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(bill);
        var billLines = bill.Lines.ToDictionary(l => l.Id);
        var lines = document.Lines.OrderBy(l => l.LineNo).Select(l =>
        {
            var source = billLines.GetValueOrDefault(l.BillLineId);
            return new PurchaseDocumentLine(
                l.LineNo, l.LineKind, source?.Description ?? l.CategoryCode, l.CategoryId, l.CategoryCode, source?.MetalId, source?.PurityId, source?.PurityPercent,
                source?.HsnCode, source?.TaxCode, source?.TaxRatePercent, l.GrossWeight, null, l.NetWeight, l.FineWeight, l.Amount, l.CgstAmount, l.SgstAmount, l.UtgstAmount,
                l.IgstAmount, l.CessAmount);
        }).ToList();
        return new PurchaseDocumentRecordedV1(
            document.Id, Return, document.Number ?? document.DraftRef, null, document.ReturnDate, null, document.OrganizationUnitId, document.PostedAt ?? document.CreatedAt,
            document.PartyId, document.PartyName, document.PartyRegistrationType ?? Unregistered, document.PartyStateCode, !string.IsNullOrEmpty(document.PartyGstin),
            document.InterState, document.TaxTreatment, bill.Id, document.BillNumber, document.TaxableAmount, document.TaxAmount, document.RoundOff, document.TotalAmount, lines)
        {
            OrganizationId = document.OrganizationId,
            OccurredAt = document.PostedAt ?? DateTimeOffset.UtcNow,
        };
    }
}
