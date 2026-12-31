namespace Nexora.Contracts.IntegrationEvents.Sales;

/// <summary>A line of a posted sales document (<see cref="SalesDocumentRecordedV1"/>); weights in grams (3 decimals), amounts in base currency.</summary>
/// <param name="LineNo">Line number.</param>
/// <param name="Kind">Line kind as Sales records it (e.g. <c>Piece</c>, <c>OrderLine</c>).</param>
/// <param name="TagNumber">Tag number of the piece, or null.</param>
/// <param name="Description">Line description.</param>
/// <param name="CategoryId">Inventory item category.</param>
/// <param name="CategoryCode">Its code.</param>
/// <param name="PurityId">Karat, or null.</param>
/// <param name="PurityCode">Its code, or null.</param>
/// <param name="HsnCode">HSN / SAC code, or null.</param>
/// <param name="TaxCode">Tax code, or null.</param>
/// <param name="TaxRatePercent">Tax rate of the line.</param>
/// <param name="Pieces">Pieces on the line (1 for a tagged piece, else 0).</param>
/// <param name="GrossWeight">Gross weight.</param>
/// <param name="StoneWeight">Stone weight.</param>
/// <param name="NetWeight">Net weight.</param>
/// <param name="FineWeight">Fine weight.</param>
/// <param name="RatePerGram">Rate used, or null.</param>
/// <param name="MetalValue">Metal value.</param>
/// <param name="ValueAddition">Wastage / value addition.</param>
/// <param name="Making">Making charges.</param>
/// <param name="Stones">Stone value.</param>
/// <param name="Hallmarking">Hallmarking charges.</param>
/// <param name="ServiceCharge">Service charge.</param>
/// <param name="Discount">Discount.</param>
/// <param name="Taxable">Taxable value.</param>
/// <param name="Cgst">CGST of the line (header amount allocated by line tax – OperationalReports.md OP-R5).</param>
/// <param name="Sgst">SGST of the line.</param>
/// <param name="Utgst">UTGST of the line.</param>
/// <param name="Igst">IGST of the line.</param>
/// <param name="Cess">Cess of the line.</param>
/// <param name="LineValue">Line value (taxable + tax).</param>
public sealed record SalesDocumentLine(
    int LineNo, string Kind, string? TagNumber, string Description, Guid CategoryId, string CategoryCode, Guid? PurityId, string? PurityCode, string? HsnCode, string? TaxCode,
    decimal TaxRatePercent, int Pieces, decimal GrossWeight, decimal StoneWeight, decimal NetWeight, decimal FineWeight, decimal? RatePerGram, decimal MetalValue,
    decimal ValueAddition, decimal Making, decimal Stones, decimal Hallmarking, decimal ServiceCharge, decimal Discount, decimal Taxable, decimal Cgst, decimal Sgst,
    decimal Utgst, decimal Igst, decimal Cess, decimal LineValue);

/// <summary>A tender (settlement) of a posted sales document.</summary>
/// <param name="LineNo">Tender line number.</param>
/// <param name="Mode">Mode (Cash, Card, Upi, BankTransfer, Cheque, Advance, Credit, …).</param>
/// <param name="Amount">Amount.</param>
/// <param name="BankAccountName">Bank / cash account name, or null.</param>
/// <param name="AdvanceNumber">Advance adjusted, or null.</param>
/// <param name="DueDate">Due date of a credit tender, or null.</param>
public sealed record SalesDocumentTender(int LineNo, string Mode, decimal Amount, string? BankAccountName, string? AdvanceNumber, DateOnly? DueDate);

/// <summary>
/// Phase 4 C12a (OperationalReports.md §1.2, E-C12-1): the complete posted sales invoice or sales return (credit note), published by Sales in
/// the posting transaction for the Reporting projections; the same record is served by the <c>ReportingFeed</c> RPC for loads and rebuilds.
/// Posted documents are immutable, so a document is recorded once (consumers key on <paramref name="DocumentId"/>, never on the event id).
/// <b>Contains no GSTIN, PAN or mobile number</b> (OP-R4): the party is described by its id, display name, registration type, state and the
/// <paramref name="B2b"/> flag.
/// </summary>
/// <param name="DocumentId">The invoice or return id.</param>
/// <param name="DocumentType"><c>Invoice</c> or <c>Return</c>.</param>
/// <param name="DocumentNumber">Number (<c>SI/…</c>, <c>CN/…</c>).</param>
/// <param name="DocumentDate">Document date.</param>
/// <param name="UnitId">Branch.</param>
/// <param name="PostedAt">Posting time.</param>
/// <param name="PartyId">Customer party (walk-in documents: the branch's walk-in party).</param>
/// <param name="PartyName">Display name (walk-in: the name typed on the invoice, never the mobile).</param>
/// <param name="IsWalkIn">Walk-in sale.</param>
/// <param name="RegistrationType">Customer's GST registration type at posting.</param>
/// <param name="StateCode">Place of supply recorded at posting (R22): the customer's state, else the branch's own GST registration state (walk-in); a return carries its invoice's. Null only when neither was known.</param>
/// <param name="B2b">The customer had a GSTIN at posting.</param>
/// <param name="InterState">Inter-state supply (IGST).</param>
/// <param name="OrderNumber">Sales order the invoice came from, or null.</param>
/// <param name="OriginalDocumentId">Return: the invoice; otherwise null.</param>
/// <param name="OriginalDocumentNumber">Return: the invoice number; otherwise null.</param>
/// <param name="MetalValue">Metal value.</param>
/// <param name="ValueAddition">Wastage / value addition.</param>
/// <param name="Making">Making charges.</param>
/// <param name="Discount">Discount.</param>
/// <param name="Stones">Stone value.</param>
/// <param name="Hallmarking">Hallmarking charges.</param>
/// <param name="ServiceCharges">Service charges.</param>
/// <param name="Taxable">Taxable value.</param>
/// <param name="Cgst">CGST.</param>
/// <param name="Sgst">SGST.</param>
/// <param name="Utgst">UTGST.</param>
/// <param name="Igst">IGST.</param>
/// <param name="Cess">Cess.</param>
/// <param name="RoundOff">Round-off.</param>
/// <param name="Total">Document total.</param>
/// <param name="Lines">Lines.</param>
/// <param name="Tenders">Tenders (refund tenders of a return).</param>
public sealed record SalesDocumentRecordedV1(
    Guid DocumentId, string DocumentType, string DocumentNumber, DateOnly DocumentDate, Guid UnitId, DateTimeOffset PostedAt, Guid? PartyId, string PartyName, bool IsWalkIn,
    string RegistrationType, string? StateCode, bool B2b, bool InterState, string? OrderNumber, Guid? OriginalDocumentId, string? OriginalDocumentNumber,
    decimal MetalValue, decimal ValueAddition, decimal Making, decimal Discount, decimal Stones, decimal Hallmarking, decimal ServiceCharges, decimal Taxable,
    decimal Cgst, decimal Sgst, decimal Utgst, decimal Igst, decimal Cess, decimal RoundOff, decimal Total,
    IReadOnlyList<SalesDocumentLine> Lines, IReadOnlyList<SalesDocumentTender> Tenders) : IntegrationEvent;

/// <summary>A line of a sales order snapshot (<see cref="SalesOrderSnapshotV1"/>).</summary>
/// <param name="LineNo">Line number.</param>
/// <param name="Description">What is ordered.</param>
/// <param name="CategoryCode">Item category code.</param>
/// <param name="PurityCode">Karat code, or null.</param>
/// <param name="EstNetWeight">Estimated net weight, or null.</param>
/// <param name="Invoiced">The line has been invoiced.</param>
/// <param name="CategoryId">Additive (2026-12-27): the item category, for the category filter of the order book.</param>
public sealed record SalesOrderSnapshotLine(
    int LineNo, string Description, string CategoryCode, string? PurityCode, decimal? EstNetWeight, bool Invoiced, Guid? CategoryId = null);

/// <summary>A rate lock of a rate-fixed order (one per karat).</summary>
/// <param name="PurityCode">Karat code.</param>
/// <param name="RatePerGram">Locked rate.</param>
/// <param name="LockedNetWeight">Weight covered by the lock (estimate + tolerance).</param>
/// <param name="InvoicedWeight">Weight already invoiced at the locked rate.</param>
/// <param name="TolerancePercent">Tolerance.</param>
public sealed record SalesOrderRateLockSnapshot(string PurityCode, decimal RatePerGram, decimal LockedNetWeight, decimal InvoicedWeight, decimal TolerancePercent);

/// <summary>
/// Phase 4 C12a (OperationalReports.md §1.3, E-C12-1): the complete state of a sales order that is no longer a draft, published by Sales in
/// the transaction of every change (confirmation, schedule, advance, job order, ready, invoicing, cancellation) for the Reporting order book;
/// the same record is served by the <c>ReportingFeed</c> RPC. <paramref name="SnapshotVersion"/> rises with every change – consumers keep the
/// highest. Contains no GSTIN, PAN or mobile number.
/// </summary>
/// <param name="OrderId">The order.</param>
/// <param name="SnapshotVersion">Change counter (newest wins).</param>
/// <param name="OrderNumber">Number (<c>SO/…</c>).</param>
/// <param name="OrderType">Custom, StockReservation or Repair.</param>
/// <param name="Status">Order status.</param>
/// <param name="UnitId">Branch.</param>
/// <param name="BookingDate">Booking date.</param>
/// <param name="PromisedDate">Promised delivery.</param>
/// <param name="ReadyAt">When marked ready, or null.</param>
/// <param name="PartyId">Customer party.</param>
/// <param name="PartyName">Customer name.</param>
/// <param name="KarigarId">Assigned karigar, or null.</param>
/// <param name="KarigarName">Karigar name, or null.</param>
/// <param name="JobOrderNumber">Job order number, or null.</param>
/// <param name="JobOrderStatus">Job order status.</param>
/// <param name="RateOption">Fixed, Unfixed or NotApplicable.</param>
/// <param name="EstNetWeight">Σ estimated net weight of the lines.</param>
/// <param name="EstTotal">Estimated total.</param>
/// <param name="AdvanceHeld">Advance held (received − adjusted − refunded).</param>
/// <param name="RateLocks">Rate locks (rate-fixed orders).</param>
/// <param name="Lines">Lines.</param>
public sealed record SalesOrderSnapshotV1(
    Guid OrderId, long SnapshotVersion, string OrderNumber, string OrderType, string Status, Guid UnitId, DateOnly BookingDate, DateOnly PromisedDate, DateTimeOffset? ReadyAt,
    Guid PartyId, string PartyName, Guid? KarigarId, string? KarigarName, string? JobOrderNumber, string JobOrderStatus, string RateOption, decimal EstNetWeight,
    decimal EstTotal, decimal AdvanceHeld, IReadOnlyList<SalesOrderRateLockSnapshot> RateLocks, IReadOnlyList<SalesOrderSnapshotLine> Lines) : IntegrationEvent;
