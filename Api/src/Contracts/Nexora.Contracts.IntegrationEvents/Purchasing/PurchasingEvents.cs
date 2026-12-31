namespace Nexora.Contracts.IntegrationEvents.Purchasing;

/// <summary>A stock line of a posted supplier bill (<see cref="PurchaseBillPostedV1"/>); weights in grams, 3 decimals.</summary>
/// <param name="LineId">The bill line (the lot answer refers to it).</param>
/// <param name="LineNo">Line number.</param>
/// <param name="Kind"><c>Metal</c> or <c>Jewellery</c>.</param>
/// <param name="CategoryId">Inventory item category.</param>
/// <param name="MetalId">Metal.</param>
/// <param name="PurityId">Purity.</param>
/// <param name="PurityPercent">Purity percent of the line.</param>
/// <param name="GrossWeight">Gross weight.</param>
/// <param name="StoneWeight">Stone weight (0 for metal).</param>
/// <param name="NetWeight">Net weight.</param>
/// <param name="FineWeight">Fine weight.</param>
/// <param name="Amount">Cost of the line (taxable value).</param>
/// <param name="Description">Line description.</param>
public sealed record PurchaseBillStockLine(
    Guid LineId, int LineNo, string Kind, Guid CategoryId, Guid MetalId, Guid PurityId, decimal PurityPercent, decimal GrossWeight, decimal StoneWeight,
    decimal NetWeight, decimal FineWeight, decimal Amount, string Description);

/// <summary>
/// Published by Purchasing when a supplier bill with stock lines is posted (SupplierBills.md §1.9): Inventory receives the lines
/// into the receiving location as a posted receipt and answers <c>StockReceiptRecordedV1</c>. Contains no GSTIN.
/// </summary>
/// <param name="BillId">The bill.</param>
/// <param name="Number">Bill number.</param>
/// <param name="UnitId">Branch of the bill.</param>
/// <param name="LocationId">Receiving location (Inventory).</param>
/// <param name="BillDate">Bill date (the receipt's date).</param>
/// <param name="PartyId">Supplier.</param>
/// <param name="Lines">The Metal and Jewellery lines.</param>
public sealed record PurchaseBillPostedV1(
    Guid BillId, string Number, Guid UnitId, Guid LocationId, DateOnly BillDate, Guid PartyId, IReadOnlyList<PurchaseBillStockLine> Lines) : IntegrationEvent;

/// <summary>A stock line of a posted purchase return (<see cref="PurchaseReturnPostedV1"/>); weights in grams, 3 decimals.</summary>
/// <param name="LineId">The return line (the stock answer refers to it).</param>
/// <param name="LineNo">Line number.</param>
/// <param name="Kind"><c>Metal</c> or <c>Jewellery</c>.</param>
/// <param name="LotId">The bill's lot the weight is taken from (lot return), or null.</param>
/// <param name="LotWeight">Metal weight taken from the lot (the returned gross without its share of stones), or null.</param>
/// <param name="PieceIds">Tagged pieces made from the bill's lot (piece return); empty for a lot return.</param>
/// <param name="GrossWeight">Returned gross weight (counted against the bill line).</param>
public sealed record PurchaseReturnStockLine(Guid LineId, int LineNo, string Kind, Guid? LotId, decimal? LotWeight, IReadOnlyList<Guid> PieceIds, decimal GrossWeight);

/// <summary>
/// Published by Purchasing when a purchase return (debit note) with stock lines is posted (SupplierBills.md §2.4): Inventory issues
/// the lot weight / pieces back to the supplier as a posted <c>PurchaseReturn</c> stock document and answers
/// <c>StockReturnRecordedV1</c> with the stock value, or <c>StockReturnRefusedV1</c>. Published again by <i>Retry stock issue</i>
/// after a refusal. Contains no GSTIN.
/// </summary>
/// <param name="ReturnId">The purchase return.</param>
/// <param name="Number">Its number (<c>DN/…</c>).</param>
/// <param name="BillId">The supplier bill returned against.</param>
/// <param name="BillNumber">The bill number.</param>
/// <param name="UnitId">Branch of the bill and the return.</param>
/// <param name="ReturnDate">Return date (the stock document's date).</param>
/// <param name="PartyId">Supplier.</param>
/// <param name="Lines">The stock lines.</param>
public sealed record PurchaseReturnPostedV1(
    Guid ReturnId, string Number, Guid BillId, string BillNumber, Guid UnitId, DateOnly ReturnDate, Guid PartyId, IReadOnlyList<PurchaseReturnStockLine> Lines) : IntegrationEvent;

/// <summary>A line of a posted karigar metal issue or return (<see cref="JobWorkMetalPostedV1"/>); weights in grams, 3 decimals.</summary>
/// <param name="LineId">The Purchasing line (the stock answer refers to it).</param>
/// <param name="LineNo">Line number.</param>
/// <param name="LotId">Issue: the branch lot the metal is taken from; return: null.</param>
/// <param name="CategoryId">Item category (issue: the lot's; return: the returned metal's).</param>
/// <param name="PurityId">Purity.</param>
/// <param name="PurityPercent">Purity percent (issue: the lot's; return: as measured).</param>
/// <param name="GrossWeight">Gross weight issued or returned.</param>
/// <param name="FineWeight">Fine weight = gross × purity % (the karigar ledger's amount).</param>
/// <param name="LocationId">Return: the receiving location; issue: null.</param>
public sealed record JobWorkMetalLine(
    Guid LineId, int LineNo, Guid? LotId, Guid CategoryId, Guid PurityId, decimal PurityPercent, decimal GrossWeight, decimal FineWeight, Guid? LocationId);

/// <summary>
/// Published by Purchasing when a karigar metal issue or return is posted (KarigarJobWork.md §1.3): Inventory moves the lot weight to
/// the karigar's location (issue: a <c>Specific</c> lot carrying the issue value) or consumes the karigar's lots into a lot at the
/// receiving location (return) as a posted <c>KarigarIssue</c> / <c>KarigarReturn</c> document, and answers <c>JobWorkStockRecordedV1</c>
/// or <c>JobWorkStockRefusedV1</c>. Published again by <i>Retry stock</i> after a refusal. Contains no GSTIN.
/// </summary>
/// <param name="DocumentId">The Purchasing document.</param>
/// <param name="Kind"><c>Issue</c> or <c>Return</c>.</param>
/// <param name="Number">Its number (<c>MI/…</c>, <c>MR/…</c>).</param>
/// <param name="UnitId">Branch.</param>
/// <param name="DocumentDate">Document date (the stock document's date).</param>
/// <param name="PartyId">The karigar.</param>
/// <param name="PartyCode">Karigar code (name of an on-demand karigar location).</param>
/// <param name="PartyName">Karigar name.</param>
/// <param name="MetalId">Metal of every line.</param>
/// <param name="Lines">The lines.</param>
public sealed record JobWorkMetalPostedV1(
    Guid DocumentId, string Kind, string Number, Guid UnitId, DateOnly DocumentDate, Guid PartyId, string PartyCode, string PartyName, Guid MetalId,
    IReadOnlyList<JobWorkMetalLine> Lines) : IntegrationEvent;

/// <summary>A finished piece of a posted job-work receipt (<see cref="JobWorkReceiptPostedV1"/>); weights in grams, money 2 decimals.</summary>
/// <param name="LineId">The receipt piece line (the stock answer refers to it).</param>
/// <param name="LineNo">Line number.</param>
/// <param name="CategoryId">Item category (Jewellery).</param>
/// <param name="DesignId">Design, or null.</param>
/// <param name="PurityId">Purity.</param>
/// <param name="PurityPercent">Purity percent.</param>
/// <param name="Description">Description.</param>
/// <param name="GrossWeight">Gross weight.</param>
/// <param name="StoneWeight">Stone weight.</param>
/// <param name="ConsumedWeight">Fine metal consumed by the piece: net fine + wastage allowance (shares of the consumed karigar-lot value).</param>
/// <param name="StoneDetails">Stone details, or null.</param>
/// <param name="Huid">HUID, or null.</param>
/// <param name="OwedValue">The piece's share of the owed metal's value (board rate), part of its metal cost.</param>
/// <param name="MakingAmount">Making charges of the piece.</param>
/// <param name="StoneValue">Karigar's stone value.</param>
/// <param name="HallmarkCharge">Hallmarking charge.</param>
public sealed record JobWorkReceiptPiece(
    Guid LineId, int LineNo, Guid CategoryId, Guid? DesignId, Guid PurityId, decimal PurityPercent, string Description, decimal GrossWeight, decimal StoneWeight,
    decimal ConsumedWeight, string? StoneDetails, string? Huid, decimal OwedValue, decimal MakingAmount, decimal StoneValue, decimal HallmarkCharge);

/// <summary>
/// Published by Purchasing when a job-work receipt is posted (KarigarJobWork.md §1.4): Inventory consumes <c>FromBalanceWeight</c> fine
/// from the karigar's lots of the branch (oldest first) and creates the tagged pieces at the receiving location as a posted
/// <c>KarigarReceipt</c> document, then answers <c>JobWorkStockRecordedV1</c> or <c>JobWorkStockRefusedV1</c>. Contains no GSTIN.
/// </summary>
/// <param name="ReceiptId">The job-work receipt.</param>
/// <param name="Number">Its number (<c>JR/…</c>).</param>
/// <param name="JobOrderNumber">The job order (<c>JO/…</c>).</param>
/// <param name="UnitId">Branch.</param>
/// <param name="LocationId">Receiving location.</param>
/// <param name="ReceiptDate">Receipt date.</param>
/// <param name="PartyId">The karigar.</param>
/// <param name="MetalId">Metal of the pieces.</param>
/// <param name="FromBalanceWeight">Fine weight consumed from the karigar's lots (the rest of the consumption is owed metal).</param>
/// <param name="Pieces">The pieces.</param>
public sealed record JobWorkReceiptPostedV1(
    Guid ReceiptId, string Number, string JobOrderNumber, Guid UnitId, Guid LocationId, DateOnly ReceiptDate, Guid PartyId, Guid MetalId, decimal FromBalanceWeight,
    IReadOnlyList<JobWorkReceiptPiece> Pieces) : IntegrationEvent;

/// <summary>A lot line of a posted fine-gold settlement (<see cref="MetalSettlementPostedV1"/>); weights in grams, 3 decimals.</summary>
/// <param name="LineId">The Purchasing line (the stock answer refers to it).</param>
/// <param name="LineNo">Line number.</param>
/// <param name="LotId">The branch metal lot the weight is given from.</param>
/// <param name="GrossWeight">Gross weight given.</param>
/// <param name="FineWeight">Fine weight = gross × purity % (the karigar ledger's amount).</param>
public sealed record MetalSettlementLotLine(Guid LineId, int LineNo, Guid LotId, decimal GrossWeight, decimal FineWeight);

/// <summary>
/// Published by Purchasing when a fine-gold settlement is posted (KarigarJobWork.md §2.1): Inventory gives the lot weight out of the company
/// as a posted <c>MetalSettlement</c> stock document (movement <c>SettlementIssue</c>, valued as every issue) and answers
/// <c>JobWorkStockRecordedV1</c> (source type <c>MetalSettlement</c>) with the inventory cost per line, or <c>JobWorkStockRefusedV1</c>.
/// Published again by <i>Retry stock</i> after a refusal. Contains no GSTIN.
/// </summary>
/// <param name="SettlementId">The settlement.</param>
/// <param name="Number">Its number (<c>MS/…</c>).</param>
/// <param name="UnitId">Branch.</param>
/// <param name="SettlementDate">Settlement date (the stock document's date).</param>
/// <param name="PartyId">The karigar.</param>
/// <param name="PartyName">Karigar name (narration).</param>
/// <param name="MetalId">Metal of every lot.</param>
/// <param name="Lines">The lot lines.</param>
public sealed record MetalSettlementPostedV1(
    Guid SettlementId, string Number, Guid UnitId, DateOnly SettlementDate, Guid PartyId, string PartyName, Guid MetalId,
    IReadOnlyList<MetalSettlementLotLine> Lines) : IntegrationEvent;


/// <summary>
/// Purchasing created (or already holds) the Draft job order of a sales order (SalesOrders.md §3, answer to <c>SalesOrderConfirmedV1</c>).
/// </summary>
/// <param name="SalesOrderId">The sales order.</param>
/// <param name="JobOrderId">The job order.</param>
/// <param name="JobOrderReference">Its number, or its draft reference (<c>DRAFT-…</c>) until Purchasing confirms it.</param>
/// <param name="Status">Job order status (<c>Draft</c>, <c>Open</c>, …).</param>
public sealed record SalesJobOrderCreatedV1(Guid SalesOrderId, Guid JobOrderId, string JobOrderReference, string Status) : IntegrationEvent;

/// <summary>Purchasing could not create the job order of a sales order (karigar no longer a job worker, category inactive …).</summary>
/// <param name="SalesOrderId">The sales order.</param>
/// <param name="ReasonCode">Error code.</param>
/// <param name="Message">Message shown on the sales order.</param>
public sealed record SalesJobOrderRefusedV1(Guid SalesOrderId, string ReasonCode, string Message) : IntegrationEvent;

/// <summary>
/// A job order linked to a sales order changed (SalesOrders.md §3): <c>Open</c> (confirmed, number <c>JO/…</c>), <c>Completed</c> (all
/// pieces received), <c>Cancelled</c>; or it was kept on a sales cancellation (<paramref name="Message"/> says why, status unchanged).
/// </summary>
/// <param name="SalesOrderId">The sales order.</param>
/// <param name="JobOrderId">The job order.</param>
/// <param name="JobOrderReference">Its number or draft reference.</param>
/// <param name="Status">The job order status now.</param>
/// <param name="Message">Message shown on the sales order, or null.</param>
public sealed record JobOrderStatusChangedV1(Guid SalesOrderId, Guid JobOrderId, string JobOrderReference, string Status, string? Message) : IntegrationEvent;
