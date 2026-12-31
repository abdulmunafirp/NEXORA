namespace Nexora.Contracts.IntegrationEvents.Inventory;

/// <summary>
/// Published by Inventory when an item category is created, changed or (de)activated (InventoryMasters.md §1.3, §1.6).
/// Accounting Configuration keeps its tax-code / HSN usage from it; consumers apply the newest event per category
/// (<see cref="IIntegrationEvent.OccurredAt"/>).
/// </summary>
/// <param name="CategoryId">The category.</param>
/// <param name="Code">Current code.</param>
/// <param name="Kind"><c>Jewellery</c>, <c>Metal</c>, <c>Stone</c> or <c>Service</c>.</param>
/// <param name="HsnCode">HSN / SAC code of the category, or null.</param>
/// <param name="TaxCodeId">Tax code override (Accounting Configuration id), or null.</param>
/// <param name="Active">Whether the category is active after the change.</param>
/// <param name="Change"><c>Created</c>, <c>Updated</c>, <c>Deactivated</c> or <c>Reactivated</c>.</param>
public sealed record ItemCategoryChangedV1(Guid CategoryId, string Code, string Kind, string? HsnCode, Guid? TaxCodeId, bool Active, string Change) : IntegrationEvent;

/// <summary>
/// Published by Inventory when the code, name or order of a main category changes (InventoryMasters.md §1.10). Reporting re-reads its copy of
/// the item categories, which carry the main category. Assigning a category is announced by <see cref="ItemCategoryChangedV1"/>.
/// </summary>
/// <param name="MainCategoryId">The main category.</param>
/// <param name="Code">Current code.</param>
/// <param name="Name">Current name.</param>
/// <param name="SortOrder">Current display order.</param>
public sealed record MainCategoryChangedV1(Guid MainCategoryId, string Code, string Name, int SortOrder) : IntegrationEvent;

/// <summary>
/// Published by Inventory when a board rate becomes active (BoardRates.md §1.1): entered without approval, or approved.
/// One event per metal / purity row; Reporting keeps the rate history, the screens refresh "today's rate".
/// </summary>
/// <param name="RateId">The board-rate row.</param>
/// <param name="MetalId">Metal.</param>
/// <param name="PurityId">Purity.</param>
/// <param name="PurityCode">Purity code (<c>22K</c>).</param>
/// <param name="RatePerGram">Rate per gram.</param>
/// <param name="RateDate">The company's business date the rate serves.</param>
/// <param name="EffectiveAt">Time the rate applies from.</param>
/// <param name="Source"><c>Manual</c> or <c>Derived</c>.</param>
/// <param name="ApprovedBy">C12b (additive, E-C12-1): the approver's user id for a rate activated by an approval, else null.</param>
public sealed record BoardRateChangedV1(
    Guid RateId, Guid MetalId, Guid PurityId, string PurityCode, decimal RatePerGram, DateOnly RateDate, DateTimeOffset EffectiveAt, string Source, string? ApprovedBy = null)
    : IntegrationEvent;

/// <summary>
/// One row of the stock ledger in <see cref="StockMovementRecordedV1"/>. C12b (E-C12-1) added the trailing fields (null from publishers
/// before C12b); the category, purity and metal are those of the moved piece or lot.
/// </summary>
/// <param name="LineNo">Document line number.</param>
/// <param name="MovementType">Movement type (e.g. <c>Receipt</c>, <c>TransferOut</c>).</param>
/// <param name="PieceId">The piece, or null.</param>
/// <param name="LotId">The lot, or null.</param>
/// <param name="CategoryId">Item category of the piece / lot.</param>
/// <param name="PurityId">Purity of the piece / lot.</param>
/// <param name="FromLocationId">Location the stock left, or null.</param>
/// <param name="ToLocationId">Location the stock entered, or null.</param>
/// <param name="Pieces">Pieces moved (1 for a piece, 0 for a lot).</param>
/// <param name="GrossWeight">Gross weight (grams).</param>
/// <param name="NetWeight">Net weight (grams).</param>
/// <param name="FineWeight">Fine weight (grams).</param>
/// <param name="CostValue">Cost value moved.</param>
/// <param name="MovementId">C12b: the <c>stock_movements</c> row (the Reporting projection key).</param>
/// <param name="MetalId">C12b: metal of the piece / lot.</param>
/// <param name="TagNumber">C12b: the piece's tag number, or null.</param>
/// <param name="LotNumber">C12b: the lot number, or null.</param>
/// <param name="ValuationMethod">C12b: <c>Specific</c> (pieces, untagged jewellery lots) or <c>Average</c> (metal pool lots).</param>
/// <param name="UnitId">C12b: branch of the movement (a transfer's receipt leg belongs to the receiving branch).</param>
/// <param name="OccurredAt">C12b: time the movement was posted (a transfer's two legs differ).</param>
public sealed record StockMovementLine(
    int LineNo, string MovementType, Guid? PieceId, Guid? LotId, Guid CategoryId, Guid PurityId, Guid? FromLocationId, Guid? ToLocationId, int Pieces,
    decimal GrossWeight, decimal NetWeight, decimal FineWeight, decimal CostValue, Guid? MovementId = null, Guid? MetalId = null, string? TagNumber = null,
    string? LotNumber = null, string? ValuationMethod = null, Guid? UnitId = null, DateTimeOffset? OccurredAt = null);

/// <summary>
/// Published by Inventory when a stock document posts movements (StockManagement.md §1.4): receipt, tagging, transfer dispatch /
/// receipt, adjustment, melt. Reporting keeps the stock ledger from it (C12). Cost values are for valuation reports only.
/// </summary>
/// <param name="DocumentId">The stock document.</param>
/// <param name="DocumentType"><c>Receipt</c>, <c>Tagging</c>, <c>Transfer</c>, <c>Adjustment</c>, <c>Melt</c>.</param>
/// <param name="DocumentNumber">The document number.</param>
/// <param name="UnitId">Branch of the movements.</param>
/// <param name="BusinessDate">Document date.</param>
/// <param name="Movements">The movements posted.</param>
public sealed record StockMovementRecordedV1(
    Guid DocumentId, string DocumentType, string DocumentNumber, Guid UnitId, DateOnly BusinessDate, IReadOnlyList<StockMovementLine> Movements) : IntegrationEvent;
/// <summary>A lot Inventory created for one line of a source document (<see cref="StockReceiptRecordedV1"/>).</summary>
/// <param name="SourceLineId">Line of the source document (e.g. the supplier bill line).</param>
/// <param name="LotId">The lot.</param>
/// <param name="LotNumber">The lot number.</param>
public sealed record StockReceiptLot(Guid SourceLineId, Guid LotId, string LotNumber);

/// <summary>
/// Published by Inventory when a document of another module was received into stock (SupplierBills.md §1.9): the posted
/// <c>Receipt</c> stock document and the lot of every source line. Published again for a repeated source event.
/// </summary>
/// <param name="SourceModule">Module of the source document, e.g. <c>Purchasing</c>.</param>
/// <param name="SourceDocumentId">The source document (e.g. the supplier bill).</param>
/// <param name="StockDocumentId">The posted receipt.</param>
/// <param name="StockDocumentNumber">Its number.</param>
/// <param name="Lots">Lot per source line.</param>
public sealed record StockReceiptRecordedV1(
    string SourceModule, Guid SourceDocumentId, Guid StockDocumentId, string StockDocumentNumber, IReadOnlyList<StockReceiptLot> Lots) : IntegrationEvent;

/// <summary>The value Inventory removed for one line of a returned source document (<see cref="StockReturnRecordedV1"/>).</summary>
/// <param name="SourceLineId">Line of the source document (the purchase return line).</param>
/// <param name="CostValue">Stock value of the returned lot weight / pieces (pool average or specific cost, 2 decimals).</param>
public sealed record StockReturnValue(Guid SourceLineId, decimal CostValue);

/// <summary>
/// Published by Inventory when the stock of another module's return was issued (SupplierBills.md §2.4): the posted
/// <c>PurchaseReturn</c> stock document and the stock value of every source line. Published again for a repeated source event.
/// </summary>
/// <param name="SourceModule">Module of the source document, e.g. <c>Purchasing</c>.</param>
/// <param name="SourceDocumentId">The source document (the purchase return).</param>
/// <param name="StockDocumentId">The posted stock document.</param>
/// <param name="StockDocumentNumber">Its number.</param>
/// <param name="Values">Stock value per source line.</param>
public sealed record StockReturnRecordedV1(
    string SourceModule, Guid SourceDocumentId, Guid StockDocumentId, string StockDocumentNumber, IReadOnlyList<StockReturnValue> Values) : IntegrationEvent;

/// <summary>
/// Published by Inventory when the stock of another module's return can no longer be issued (SupplierBills.md §2.4: lot short,
/// piece sold or moved since the source document was checked). Nothing was created; the source may publish its event again.
/// </summary>
/// <param name="SourceModule">Module of the source document.</param>
/// <param name="SourceDocumentId">The source document.</param>
/// <param name="ReasonCode">Rule code (e.g. <c>stock.lot_insufficient</c>).</param>
/// <param name="Message">Readable reason.</param>
public sealed record StockReturnRefusedV1(string SourceModule, Guid SourceDocumentId, string ReasonCode, string Message) : IntegrationEvent;

/// <summary>What Inventory did for one line of a job-work document (<see cref="JobWorkStockRecordedV1"/>).</summary>
/// <param name="SourceLineId">Line of the Purchasing document.</param>
/// <param name="CostValue">Value of the line (issue: value moved to the karigar; return: value of the returned metal; receipt: piece cost), 2 decimals.</param>
/// <param name="LotId">The lot created (issue: at the karigar location; return: at the receiving location), or null.</param>
/// <param name="LotNumber">Its number.</param>
/// <param name="PieceId">The piece created (receipt), or null.</param>
/// <param name="TagNumber">Its tag number.</param>
/// <param name="CategoryCode">Item category code of the line's item (mapping condition of the accounting line).</param>
public sealed record JobWorkStockLine(Guid SourceLineId, decimal CostValue, Guid? LotId, string? LotNumber, Guid? PieceId, string? TagNumber, string CategoryCode);

/// <summary>Value consumed from the karigar's lots of one item category (return, receipt).</summary>
/// <param name="CategoryCode">Item category code of the consumed karigar lots.</param>
/// <param name="CostValue">Consumed value (carrying value of the metal at the karigar), 2 decimals.</param>
public sealed record JobWorkConsumedValue(string CategoryCode, decimal CostValue);

/// <summary>
/// Published by Inventory when a job-work document of Purchasing was posted in stock (KarigarJobWork.md §1.3, §1.4): the stock document,
/// the value per source line and the karigar-lot value consumed per item category. Published again for a repeated source event.
/// </summary>
/// <param name="SourceModule">Module of the source document (<c>Purchasing</c>).</param>
/// <param name="SourceDocumentType"><c>MetalIssue</c>, <c>MetalReturn</c> or <c>JobReceipt</c>.</param>
/// <param name="SourceDocumentId">The source document.</param>
/// <param name="StockDocumentId">The posted stock document.</param>
/// <param name="StockDocumentNumber">Its number.</param>
/// <param name="Lines">Per source line.</param>
/// <param name="Consumed">Karigar-lot value consumed per item category (empty for an issue).</param>
public sealed record JobWorkStockRecordedV1(
    string SourceModule, string SourceDocumentType, Guid SourceDocumentId, Guid StockDocumentId, string StockDocumentNumber, IReadOnlyList<JobWorkStockLine> Lines,
    IReadOnlyList<JobWorkConsumedValue> Consumed) : IntegrationEvent;

/// <summary>
/// Published by Inventory when a job-work document of Purchasing can no longer be posted in stock (lot short, karigar metal short, HUID
/// taken since Purchasing's check). Nothing was created; Purchasing may publish its event again (<i>Retry stock</i>).
/// </summary>
/// <param name="SourceModule">Module of the source document.</param>
/// <param name="SourceDocumentType"><c>MetalIssue</c>, <c>MetalReturn</c> or <c>JobReceipt</c>.</param>
/// <param name="SourceDocumentId">The source document.</param>
/// <param name="ReasonCode">Rule code (e.g. <c>stock.lot_insufficient</c>).</param>
/// <param name="Message">Readable reason.</param>
public sealed record JobWorkStockRefusedV1(string SourceModule, string SourceDocumentType, Guid SourceDocumentId, string ReasonCode, string Message) : IntegrationEvent;

/// <summary>The cost Inventory issued for one line of a sales invoice (<see cref="StockSaleRecordedV1"/>).</summary>
/// <param name="SourceLineId">The invoice line.</param>
/// <param name="CostValue">The piece's cost (2 decimals); shown only with <c>inventory.cost.view</c>.</param>
public sealed record StockSaleLine(Guid SourceLineId, decimal CostValue);

/// <summary>
/// Published by Inventory when the pieces of a posted sales invoice were issued (SalesInvoices.md §3): the <c>Sale</c> stock document and the
/// cost per invoice line. Published again for a repeated source event.
/// </summary>
/// <param name="SourceModule"><c>Sales</c>.</param>
/// <param name="SourceDocumentId">The sales invoice.</param>
/// <param name="StockDocumentId">The posted stock document.</param>
/// <param name="StockDocumentNumber">Its number (<c>SL/…</c>).</param>
/// <param name="Lines">Cost per invoice line.</param>
public sealed record StockSaleRecordedV1(string SourceModule, Guid SourceDocumentId, Guid StockDocumentId, string StockDocumentNumber, IReadOnlyList<StockSaleLine> Lines) : IntegrationEvent;

/// <summary>
/// Published by Inventory when the pieces of a posted sales invoice cannot be issued (a piece not reserved for the invoice, sold or moved).
/// Nothing was created; Sales shows the reason and may publish its event again (<i>Retry stock</i>).
/// </summary>
/// <param name="SourceModule"><c>Sales</c>.</param>
/// <param name="SourceDocumentId">The sales invoice.</param>
/// <param name="ReasonCode">Rule code (e.g. <c>stock.piece_reserved</c>).</param>
/// <param name="Message">Readable reason.</param>
public sealed record StockSaleRefusedV1(string SourceModule, Guid SourceDocumentId, string ReasonCode, string Message) : IntegrationEvent;

/// <summary>The cost Inventory took back for one line of a sales return (<see cref="StockSaleReturnRecordedV1"/>).</summary>
/// <param name="SourceLineId">The return line.</param>
/// <param name="CostValue">The piece's cost at its sale issue (2 decimals); shown only with <c>inventory.cost.view</c>.</param>
public sealed record StockSaleReturnLine(Guid SourceLineId, decimal CostValue);

/// <summary>
/// Published by Inventory when the pieces of a posted sales return came back into stock (SalesReturnsAndReceipts.md §5.3): the <c>SaleReturn</c>
/// stock document and the cost per return line. Published again for a repeated source event.
/// </summary>
/// <param name="SourceModule"><c>Sales</c>.</param>
/// <param name="SourceDocumentId">The sales return.</param>
/// <param name="StockDocumentId">The posted stock document.</param>
/// <param name="StockDocumentNumber">Its number (<c>SRN/…</c>).</param>
/// <param name="Lines">Cost per return line.</param>
public sealed record StockSaleReturnRecordedV1(
    string SourceModule, Guid SourceDocumentId, Guid StockDocumentId, string StockDocumentNumber, IReadOnlyList<StockSaleReturnLine> Lines) : IntegrationEvent;

/// <summary>
/// Published by Inventory when the pieces of a posted sales return cannot be taken back (a piece no longer <c>Sold</c> on that invoice).
/// Nothing was created; Sales shows the reason and may publish its event again (<i>Retry stock</i>).
/// </summary>
/// <param name="SourceModule"><c>Sales</c>.</param>
/// <param name="SourceDocumentId">The sales return.</param>
/// <param name="ReasonCode">Rule code (e.g. <c>stock.piece_not_sold</c>).</param>
/// <param name="Message">Readable reason.</param>
public sealed record StockSaleReturnRefusedV1(string SourceModule, Guid SourceDocumentId, string ReasonCode, string Message) : IntegrationEvent;

/// <summary>
/// Published by Inventory when it received the gold of a posted old-gold receipt (C14a, OldGoldExchange.md §1.3): stock document
/// <c>OldGoldReceipt</c> (<c>OGS/…</c>) with one metal lot per receipt line. Sent again for a repeated <c>OldGoldReceivedV1</c>.
/// </summary>
/// <param name="ReceiptId">The Sales old-gold receipt.</param>
/// <param name="StockDocumentId">The stock document.</param>
/// <param name="StockDocumentNumber">Its number.</param>
/// <param name="Lots">The lot created for each receipt line.</param>
public sealed record OldGoldStockRecordedV1(Guid ReceiptId, Guid StockDocumentId, string StockDocumentNumber, IReadOnlyList<StockReceiptLot> Lots) : IntegrationEvent;

/// <summary>
/// Published by Inventory when the gold of a posted old-gold receipt could not be received (category, purity or location no longer
/// qualifies). Nothing was created; Sales shows the reason and offers <i>Retry stock</i>.
/// </summary>
/// <param name="ReceiptId">The Sales old-gold receipt.</param>
/// <param name="ReasonCode">Rule code (e.g. <c>stock.location_invalid</c>).</param>
/// <param name="Message">Readable reason.</param>
public sealed record OldGoldStockRefusedV1(Guid ReceiptId, string ReasonCode, string Message) : IntegrationEvent;

/// <summary>
/// Published by Inventory when it issued the lots of a posted gold balance return (C14b, OldGoldExchange.md §3.2): stock document
/// <c>CustomerMetalIssue</c> (<c>CMI/…</c>), the inventory cost per return line. Sent again for a repeated <c>OldGoldReturnIssuedV1</c>.
/// </summary>
/// <param name="ReturnId">The Sales old-gold balance return.</param>
/// <param name="StockDocumentId">The stock document.</param>
/// <param name="StockDocumentNumber">Its number.</param>
/// <param name="Lines">The cost of each return line.</param>
public sealed record OldGoldReturnStockRecordedV1(Guid ReturnId, Guid StockDocumentId, string StockDocumentNumber, IReadOnlyList<StockSaleLine> Lines) : IntegrationEvent;

/// <summary>
/// Published by Inventory when the lots of a posted gold balance return could not be issued (lot closed, too light, held, wrong metal or
/// location). Nothing was created; Sales shows the reason and offers <i>Retry stock</i>.
/// </summary>
/// <param name="ReturnId">The Sales old-gold balance return.</param>
/// <param name="ReasonCode">Rule code (e.g. <c>stock.lot_insufficient</c>).</param>
/// <param name="Message">Readable reason.</param>
public sealed record OldGoldReturnStockRefusedV1(Guid ReturnId, string ReasonCode, string Message) : IntegrationEvent;
