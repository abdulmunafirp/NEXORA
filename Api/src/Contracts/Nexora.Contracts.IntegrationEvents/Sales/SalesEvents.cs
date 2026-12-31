namespace Nexora.Contracts.IntegrationEvents.Sales;

/// <summary>A line of a confirmed custom order that the karigar makes (<see cref="SalesOrderConfirmedV1"/>); weights in grams, 3 decimals.</summary>
/// <param name="LineId">The sales order line (stable id).</param>
/// <param name="LineNo">Line number.</param>
/// <param name="CategoryId">Inventory item category (the karigar terms come from its defaults).</param>
/// <param name="PurityId">Karat.</param>
/// <param name="Description">What is made.</param>
/// <param name="DesignRef">Design reference, or null.</param>
/// <param name="StoneDetails">Stone details, or null.</param>
/// <param name="EstGrossWeight">Estimated gross weight, or null.</param>
/// <param name="EstNetWeight">Estimated net weight, or null.</param>
/// <param name="Pieces">Pieces ordered.</param>
public sealed record SalesOrderJobLine(
    Guid LineId, int LineNo, Guid CategoryId, Guid? PurityId, string Description, string? DesignRef, string? StoneDetails, decimal? EstGrossWeight, decimal? EstNetWeight,
    int Pieces);

/// <summary>
/// Published by Sales when a custom order with an assigned karigar is confirmed (SalesOrders.md §3), and again by <i>Retry job order</i>:
/// Purchasing creates one Draft job order per sales order (idempotent) and answers <c>SalesJobOrderCreatedV1</c> or
/// <c>SalesJobOrderRefusedV1</c>. Contains no customer contact data and no GSTIN.
/// </summary>
/// <param name="SalesOrderId">The sales order.</param>
/// <param name="SalesOrderNumber">Its number (<c>SO/…</c>).</param>
/// <param name="UnitId">Branch of the order.</param>
/// <param name="BookingDate">Booking date (the job order's date).</param>
/// <param name="PromisedDate">Promised delivery.</param>
/// <param name="KarigarId">The assigned karigar (Party supplier of type JobWorker).</param>
/// <param name="CustomerName">Customer name (shown on the job order).</param>
/// <param name="Lines">The lines to make.</param>
public sealed record SalesOrderConfirmedV1(
    Guid SalesOrderId, string SalesOrderNumber, Guid UnitId, DateOnly BookingDate, DateOnly PromisedDate, Guid KarigarId, string CustomerName,
    IReadOnlyList<SalesOrderJobLine> Lines) : IntegrationEvent;

/// <summary>
/// Published by Sales when a confirmed order is cancelled (SalesOrders.md §3): Purchasing cancels the linked job order when it is Draft / Open
/// without receipts, otherwise it stays and Purchasing answers <c>JobOrderStatusChangedV1</c> with the reason.
/// </summary>
/// <param name="SalesOrderId">The sales order.</param>
/// <param name="SalesOrderNumber">Its number.</param>
/// <param name="Reason">Cancellation reason.</param>
public sealed record SalesOrderCancelledV1(Guid SalesOrderId, string? SalesOrderNumber, string Reason) : IntegrationEvent;

/// <summary>A tagged piece sold on a posted sales invoice (<see cref="SalesTaxInvoicePostedV1"/>).</summary>
/// <param name="LineId">The invoice line (stable id).</param>
/// <param name="LineNo">Line number.</param>
/// <param name="PieceId">The piece reserved for the invoice.</param>
/// <param name="TagNumber">Its tag number.</param>
public sealed record SalesInvoicePieceLine(Guid LineId, int LineNo, Guid PieceId, string TagNumber);

/// <summary>
/// Published by Sales when a sales invoice was posted (SalesInvoices.md §3), and again by <i>Retry stock</i>: Inventory issues the pieces
/// (stock document <c>Sale</c>, piece <c>Sold</c>, idempotent by invoice id), publishes the cost of sales and answers
/// <see cref="Inventory.StockSaleRecordedV1"/> or <see cref="Inventory.StockSaleRefusedV1"/>. Contains no customer data.
/// </summary>
/// <param name="InvoiceId">The sales invoice (also the owner id of the pieces' reservation, owner type <c>sales.invoice</c>).</param>
/// <param name="InvoiceNumber">Its number (<c>SI/…</c>).</param>
/// <param name="UnitId">Branch of the invoice.</param>
/// <param name="InvoiceDate">Invoice date (the stock document's date).</param>
/// <param name="Pieces">The pieces sold.</param>
public sealed record SalesTaxInvoicePostedV1(Guid InvoiceId, string InvoiceNumber, Guid UnitId, DateOnly InvoiceDate, IReadOnlyList<SalesInvoicePieceLine> Pieces) : IntegrationEvent;

/// <summary>A piece returned on a posted sales return (<see cref="SalesReturnPostedV1"/>).</summary>
/// <param name="LineId">The return line (stable id).</param>
/// <param name="InvoiceLineId">The invoice line the piece was sold on.</param>
/// <param name="LineNo">Line number.</param>
/// <param name="PieceId">The piece.</param>
/// <param name="TagNumber">Its tag number.</param>
public sealed record SalesReturnPieceLine(Guid LineId, Guid InvoiceLineId, int LineNo, Guid PieceId, string TagNumber);

/// <summary>
/// Published by Sales when a sales return / credit note was posted (SalesReturnsAndReceipts.md §5.3), and again by <i>Retry stock</i>: Inventory
/// takes the pieces back (stock document <c>SaleReturn</c>, piece <c>InStock</c> at the cost of its sale issue, idempotent by return id), publishes
/// the cost-of-sales reversal and answers <see cref="Inventory.StockSaleReturnRecordedV1"/> or <see cref="Inventory.StockSaleReturnRefusedV1"/>.
/// Contains no customer data.
/// </summary>
/// <param name="ReturnId">The sales return.</param>
/// <param name="CreditNoteNumber">Its number (<c>CN/…</c>).</param>
/// <param name="InvoiceId">The invoice the pieces were sold on.</param>
/// <param name="InvoiceNumber">Its number (<c>SI/…</c>).</param>
/// <param name="UnitId">Branch of the return (the invoice's).</param>
/// <param name="ReturnDate">Return date (the stock document's date).</param>
/// <param name="Pieces">The pieces returned.</param>
public sealed record SalesReturnPostedV1(
    Guid ReturnId, string CreditNoteNumber, Guid InvoiceId, string InvoiceNumber, Guid UnitId, DateOnly ReturnDate, IReadOnlyList<SalesReturnPieceLine> Pieces) : IntegrationEvent;

/// <summary>A line of a posted old-gold receipt for Inventory (<see cref="OldGoldReceivedV1"/>): one metal lot at the line's value.</summary>
/// <param name="LineId">The receipt line (stable id; the lot's source line).</param>
/// <param name="LineNo">Line number.</param>
/// <param name="CategoryId">Item category (kind <c>Metal</c>).</param>
/// <param name="MetalId">Metal of the category.</param>
/// <param name="PurityId">Declared purity (karat) of the metal.</param>
/// <param name="PurityPercent">Tested purity % (the lot's purity).</param>
/// <param name="NetWeight">Net weight received (the lot's gross weight).</param>
/// <param name="Cost">The line value (the lot's cost).</param>
public sealed record OldGoldStockLine(Guid LineId, int LineNo, Guid CategoryId, Guid MetalId, Guid PurityId, decimal PurityPercent, decimal NetWeight, decimal Cost);

/// <summary>
/// Published by Sales when an old-gold receipt was posted (OldGoldExchange.md §1.3, C14a), and again by <i>Retry stock</i>: Inventory receives
/// the gold (stock document <c>OldGoldReceipt</c>, one metal lot per line at its value, no accounting event of its own, idempotent by receipt
/// id) and answers <see cref="Inventory.OldGoldStockRecordedV1"/> or <see cref="Inventory.OldGoldStockRefusedV1"/>.
/// Contains no customer data.
/// </summary>
/// <param name="ReceiptId">The old-gold receipt.</param>
/// <param name="Number">Its number (<c>OG/…</c>).</param>
/// <param name="UnitId">Branch of the receipt.</param>
/// <param name="LocationId">Receiving location of the branch.</param>
/// <param name="ReceiptDate">Receipt date (the stock document's date).</param>
/// <param name="Lines">The lines received.</param>
public sealed record OldGoldReceivedV1(Guid ReceiptId, string Number, Guid UnitId, Guid LocationId, DateOnly ReceiptDate, IReadOnlyList<OldGoldStockLine> Lines) : IntegrationEvent;

/// <summary>A lot line of a posted gold balance return (<see cref="OldGoldReturnIssuedV1"/>): the lot weight given back; weights in grams, 3 decimals.</summary>
/// <param name="LineId">The return line (stable id; answered with its cost).</param>
/// <param name="LineNo">Line number.</param>
/// <param name="LotId">The lot issued.</param>
/// <param name="GrossWeight">Gross weight issued from the lot.</param>
/// <param name="FineWeight">Its fine weight (at the lot's purity).</param>
public sealed record OldGoldReturnStockLine(Guid LineId, int LineNo, Guid LotId, decimal GrossWeight, decimal FineWeight);

/// <summary>
/// Published by Sales when an old-gold balance return in gold was posted (OldGoldExchange.md §3.2, C14b), and again by <i>Retry stock</i>:
/// Inventory issues the lot weight (stock document <c>CustomerMetalIssue</c>, valued as every issue, no accounting event of its own, idempotent
/// by return id) and answers <see cref="Inventory.OldGoldReturnStockRecordedV1"/> or <see cref="Inventory.OldGoldReturnStockRefusedV1"/>.
/// Contains no customer data.
/// </summary>
/// <param name="ReturnId">The old-gold balance return.</param>
/// <param name="Number">Its number (<c>OGR/…</c>).</param>
/// <param name="UnitId">Branch of the return.</param>
/// <param name="MetalId">The metal given back.</param>
/// <param name="ReturnDate">Return date (the stock document's date).</param>
/// <param name="Lines">The lots issued.</param>
public sealed record OldGoldReturnIssuedV1(Guid ReturnId, string Number, Guid UnitId, Guid MetalId, DateOnly ReturnDate, IReadOnlyList<OldGoldReturnStockLine> Lines)
    : IntegrationEvent;
