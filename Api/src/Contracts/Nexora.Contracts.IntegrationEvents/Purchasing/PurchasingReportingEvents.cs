namespace Nexora.Contracts.IntegrationEvents.Purchasing;

/// <summary>A line of a posted purchase document (<see cref="PurchaseDocumentRecordedV1"/>); weights in grams (3 decimals), amounts in base currency.</summary>
/// <param name="LineNo">Line number.</param>
/// <param name="Kind">Metal, Jewellery, Stone or Service.</param>
/// <param name="Description">Line description.</param>
/// <param name="CategoryId">Inventory item category.</param>
/// <param name="CategoryCode">Its code.</param>
/// <param name="MetalId">Metal, or null.</param>
/// <param name="PurityId">Purity, or null.</param>
/// <param name="PurityPercent">Purity %, or null.</param>
/// <param name="HsnCode">HSN / SAC code, or null.</param>
/// <param name="TaxCode">Tax code, or null.</param>
/// <param name="TaxRatePercent">Tax rate, or null.</param>
/// <param name="GrossWeight">Gross weight, or null.</param>
/// <param name="StoneWeight">Stone weight, or null.</param>
/// <param name="NetWeight">Net weight, or null.</param>
/// <param name="FineWeight">Fine weight, or null.</param>
/// <param name="Amount">Taxable amount.</param>
/// <param name="Cgst">CGST.</param>
/// <param name="Sgst">SGST.</param>
/// <param name="Utgst">UTGST.</param>
/// <param name="Igst">IGST.</param>
/// <param name="Cess">Cess.</param>
public sealed record PurchaseDocumentLine(
    int LineNo, string Kind, string Description, Guid CategoryId, string CategoryCode, Guid? MetalId, Guid? PurityId, decimal? PurityPercent, string? HsnCode, string? TaxCode,
    decimal? TaxRatePercent, decimal? GrossWeight, decimal? StoneWeight, decimal? NetWeight, decimal? FineWeight, decimal Amount, decimal Cgst, decimal Sgst, decimal Utgst,
    decimal Igst, decimal Cess);

/// <summary>
/// Phase 4 C12a (OperationalReports.md §1.2, E-C12-1): the complete posted supplier bill or purchase return (debit note), published by Purchasing
/// in the posting transaction for the Reporting projections; the same record is served by the <c>ReportingFeed</c> RPC for loads and rebuilds.
/// Recorded once per document (consumers key on <paramref name="DocumentId"/>). <b>Contains no GSTIN or PAN</b> (OP-R4).
/// </summary>
/// <param name="DocumentId">The bill or return id.</param>
/// <param name="DocumentType"><c>Bill</c> or <c>Return</c>.</param>
/// <param name="DocumentNumber">Number (<c>PB/…</c>, <c>DN/…</c>).</param>
/// <param name="SupplierBillNo">The supplier's bill number (bill), or null.</param>
/// <param name="DocumentDate">Document date.</param>
/// <param name="DueDate">Due date (bill), or null.</param>
/// <param name="UnitId">Branch.</param>
/// <param name="PostedAt">Posting time.</param>
/// <param name="PartyId">Supplier / karigar party.</param>
/// <param name="PartyName">Party name.</param>
/// <param name="RegistrationType">Party's GST registration type at posting.</param>
/// <param name="StateCode">Party state at posting, or null.</param>
/// <param name="B2b">The party had a GSTIN at posting.</param>
/// <param name="InterState">Inter-state supply (IGST).</param>
/// <param name="TaxTreatment">Tax treatment of the document.</param>
/// <param name="OriginalDocumentId">Return: the bill; otherwise null.</param>
/// <param name="OriginalDocumentNumber">Return: the bill number; otherwise null.</param>
/// <param name="Taxable">Taxable amount.</param>
/// <param name="Tax">Tax amount.</param>
/// <param name="RoundOff">Round-off.</param>
/// <param name="Total">Document total.</param>
/// <param name="Lines">Lines.</param>
public sealed record PurchaseDocumentRecordedV1(
    Guid DocumentId, string DocumentType, string DocumentNumber, string? SupplierBillNo, DateOnly DocumentDate, DateOnly? DueDate, Guid UnitId, DateTimeOffset PostedAt,
    Guid PartyId, string PartyName, string RegistrationType, string? StateCode, bool B2b, bool InterState, string TaxTreatment, Guid? OriginalDocumentId,
    string? OriginalDocumentNumber, decimal Taxable, decimal Tax, decimal RoundOff, decimal Total, IReadOnlyList<PurchaseDocumentLine> Lines) : IntegrationEvent;

/// <summary>One row of the karigar metal ledger in <see cref="KarigarMetalEntriesRecordedV1"/>; weights fine grams (3 decimals).</summary>
/// <param name="EntryId">The <c>karigar_metal_ledger</c> row (the Reporting projection key).</param>
/// <param name="UnitId">Branch.</param>
/// <param name="PartyId">The karigar.</param>
/// <param name="MetalId">Metal.</param>
/// <param name="EntryDate">Entry date.</param>
/// <param name="DebitWeight">Fine weight sent to the karigar (Dr).</param>
/// <param name="CreditWeight">Fine weight returned, consumed or settled (Cr).</param>
/// <param name="OwedValueChange">Change of the owed-metal carrying value (<i>Metal payable – job workers</i>).</param>
/// <param name="CreatedAt">Time the row was written.</param>
public sealed record KarigarMetalEntry(
    Guid EntryId, Guid UnitId, Guid PartyId, Guid MetalId, DateOnly EntryDate, decimal DebitWeight, decimal CreditWeight, decimal OwedValueChange, DateTimeOffset CreatedAt);

/// <summary>
/// Phase 4 C12b (OperationalReports.md §1.4, E-C12-1): the karigar metal ledger rows one Purchasing document wrote (metal issue, metal return, job-work
/// receipt, fine-gold settlement), published in the same transaction for the Reporting karigar balances; the same record is served by the
/// <c>ReportingFeed</c> RPC (kind <c>KarigarEntries</c>, one record per document). Ledger rows are immutable (consumers key on the entry id).
/// The owed fine weight is not sent: it is max(−fine balance, 0) per branch, karigar and metal (KarigarJobWork.md §1.5).
/// </summary>
/// <param name="DocumentId">The Purchasing document.</param>
/// <param name="DocumentType"><c>MetalIssue</c>, <c>MetalReturn</c>, <c>JobReceipt</c> or <c>MetalSettlement</c>.</param>
/// <param name="DocumentNumber">Its number.</param>
/// <param name="Entries">The ledger rows of the document.</param>
public sealed record KarigarMetalEntriesRecordedV1(Guid DocumentId, string DocumentType, string DocumentNumber, IReadOnlyList<KarigarMetalEntry> Entries) : IntegrationEvent;
