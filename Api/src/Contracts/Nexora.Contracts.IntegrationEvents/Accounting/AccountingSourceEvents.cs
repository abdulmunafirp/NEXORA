namespace Nexora.Contracts.IntegrationEvents.Accounting;

/// <summary>
/// The source document of an accounting event (AccountingEventMapping.md §1.4): which module and document caused it and
/// the dimensions the mapping may use. <c>OrganizationId</c> of the event is the company.
/// </summary>
/// <param name="OrganizationUnitId">Branch of the document (or the company id).</param>
/// <param name="SourceModule">Publishing module, e.g. <c>Sales</c>.</param>
/// <param name="SourceDocumentType">Document type, e.g. <c>SalesInvoice</c>.</param>
/// <param name="SourceDocumentId">Id of the document in the module.</param>
/// <param name="DocumentNumber">Number shown to users (document reference of the open item).</param>
/// <param name="DocumentDate">Accounting date.</param>
/// <param name="Narration">Journal narration.</param>
/// <param name="PartyId">Customer / supplier (Engine party id).</param>
/// <param name="BankAccountId">Bank / cash account (advances).</param>
/// <param name="PaymentMethod">Payment method code (mapping dimension).</param>
/// <param name="DueDate">Due date of an invoice.</param>
public sealed record AccountingSourceDocument(
    Guid OrganizationUnitId,
    string SourceModule,
    string SourceDocumentType,
    string SourceDocumentId,
    string DocumentNumber,
    DateOnly DocumentDate,
    string? Narration,
    Guid? PartyId,
    Guid? BankAccountId,
    string? PaymentMethod,
    DateOnly? DueDate);

/// <summary>A customer paid in advance (event <c>CUSTOMER_ADVANCE_RECEIVED</c>).</summary>
public sealed record CustomerAdvanceReceivedV1(AccountingSourceDocument Document, decimal Amount) : IntegrationEvent;

/// <summary>A supplier was paid in advance (event <c>SUPPLIER_ADVANCE_PAID</c>).</summary>
public sealed record SupplierAdvancePaidV1(AccountingSourceDocument Document, decimal Amount) : IntegrationEvent;

/// <summary>A sales invoice was posted (event <c>SALES_INVOICE_POSTED</c>); Gross = Net + Tax, Net after discount.</summary>
public sealed record SalesInvoicePostedV1(AccountingSourceDocument Document, decimal GrossAmount, decimal NetAmount, decimal TaxAmount, decimal DiscountAmount) : IntegrationEvent;

/// <summary>A purchase invoice was posted (event <c>PURCHASE_INVOICE_POSTED</c>).</summary>
public sealed record PurchaseInvoicePostedV1(AccountingSourceDocument Document, decimal GrossAmount, decimal NetAmount, decimal TaxAmount, decimal DiscountAmount) : IntegrationEvent;

/// <summary>
/// One amount of an event component for an item category (StockManagement.md §1.12, W2): the mapping may pick an account per
/// category. An event may carry several lines of the same component.
/// </summary>
/// <param name="Component">Component code of the event definition, e.g. <c>Increase</c>.</param>
/// <param name="Amount">Positive amount, 2 decimals.</param>
/// <param name="ItemCategory">Item category code (mapping condition); null = none.</param>
/// <param name="BankAccountId">Bank / cash account of this line for the role <c>BankAccount</c> (C9, E-C9-1: a split payment names one account
/// per tender line); null = the document's <see cref="AccountingSourceDocument.BankAccountId"/>. Older payloads have none.</param>
public sealed record AccountingComponentLine(string Component, decimal Amount, string? ItemCategory, Guid? BankAccountId = null);

/// <summary>A stock adjustment was posted (event <c>STOCK_ADJUSTMENT_POSTED</c>): <c>Increase</c> / <c>Decrease</c> lines per item category.</summary>
public sealed record StockAdjustmentPostedV1(AccountingSourceDocument Document, IReadOnlyList<AccountingComponentLine> Lines) : IntegrationEvent;

/// <summary>A melt was posted (event <c>METAL_LOSS_POSTED</c>): <c>InputCost</c> / <c>OutputCost</c> lines per item category and the <c>MeltLoss</c>.</summary>
public sealed record MetalLossPostedV1(AccountingSourceDocument Document, IReadOnlyList<AccountingComponentLine> Lines) : IntegrationEvent;

/// <summary>
/// A supplier bill was posted (event <c>PURCHASE_BILL_POSTED</c>, SupplierBills.md §1.10): <c>MetalValue</c>, <c>JewelleryValue</c>,
/// <c>StoneValue</c>, <c>ServiceCharges</c> lines per item category; <c>CGST</c>, <c>SGST</c>, <c>UTGST</c>, <c>IGST</c>, <c>Cess</c>,
/// <c>RoundOffDebit</c> / <c>RoundOffCredit</c> and <c>Gross</c> (the supplier's payable) without a category. Σ debits = Gross.
/// </summary>
public sealed record PurchaseBillAccountingPostedV1(AccountingSourceDocument Document, IReadOnlyList<AccountingComponentLine> Lines) : IntegrationEvent;

/// <summary>
/// An amount of the event's party lines to settle against the party's open item with this document reference (SupplierPayments.md
/// §1.5): the Engine applies it in the posting transaction.
/// </summary>
/// <param name="DocumentRef">Document reference of the open item to settle, e.g. the supplier bill number <c>PB/26-27/0076</c>.</param>
/// <param name="Amount">Positive amount, 2 decimals.</param>
public sealed record AccountingAllocation(string DocumentRef, decimal Amount);

/// <summary>
/// A supplier payment was posted (event <c>SUPPLIER_PAYMENT_MADE</c>, SupplierPayments.md §1.4): <c>Paid</c> (party / bank) and
/// <c>EarlyDiscount</c> (party / discount received) lines without a category, and the allocations by document ref, applied exactly
/// (a missing or short open item is a posting exception). The unallocated rest stays an advance.
/// </summary>
public sealed record SupplierPaymentAccountingPostedV1(AccountingSourceDocument Document, IReadOnlyList<AccountingComponentLine> Lines, IReadOnlyList<AccountingAllocation> Allocations)
    : IntegrationEvent;

/// <summary>
/// A purchase return (debit note) was posted and its stock issued (event <c>PURCHASE_RETURN_POSTED</c>, SupplierBills.md §2.4):
/// <c>Gross</c> (Dr the supplier's payable), <c>MetalValue</c> / <c>JewelleryValue</c> at Inventory's stock value and <c>StoneValue</c> /
/// <c>ServiceCharges</c> at the returned amount per item category (Cr), <c>PriceVarianceDebit</c> / <c>PriceVarianceCredit</c>, the input
/// taxes <c>CGST</c> / <c>SGST</c> / <c>UTGST</c> / <c>IGST</c> / <c>Cess</c> (Cr) and <c>RoundOffDebit</c> / <c>RoundOffCredit</c>. The party line
/// becomes a <c>CreditNote</c> open item; the allocations (the bill number) are applied as far as the bill is still open.
/// </summary>
public sealed record PurchaseReturnAccountingPostedV1(AccountingSourceDocument Document, IReadOnlyList<AccountingComponentLine> Lines, IReadOnlyList<AccountingAllocation> Allocations)
    : IntegrationEvent;

/// <summary>
/// A karigar metal issue or return was posted in stock (event <c>JOBWORK_METAL_ISSUED</c>, KarigarJobWork.md §1.6): <c>MetalIssued</c> lines
/// (Dr stock with job workers / Cr inventory) or <c>MetalReturned</c> lines (Dr inventory / Cr stock with job workers) per item category at
/// Inventory's value. No party line.
/// </summary>
public sealed record JobWorkMetalAccountingPostedV1(AccountingSourceDocument Document, IReadOnlyList<AccountingComponentLine> Lines) : IntegrationEvent;

/// <summary>
/// A job-work receipt was posted in stock (event <c>JOBWORK_METAL_RECEIVED</c>, KarigarJobWork.md §1.6): <c>PieceValue</c> (Dr) per item category
/// of the pieces; <c>MetalConsumed</c> (Cr) per item category of the consumed karigar lots; <c>MetalOwed</c> (Cr, metal payable at the board
/// rate) and <c>JobWorkCharges</c> (Cr, accrued making / stones / hallmarking) without a category. No party line.
/// </summary>
public sealed record JobWorkReceiptAccountingPostedV1(AccountingSourceDocument Document, IReadOnlyList<AccountingComponentLine> Lines) : IntegrationEvent;

/// <summary>
/// A fine-gold settlement was posted in stock (event <c>METAL_SETTLEMENT_POSTED</c>, KarigarJobWork.md §2.2): <c>PayableSettled</c> (Dr, the
/// metal payable relieved), <c>InventoryIssued</c> (Cr) per item category of the lots at Inventory's cost, and <c>SettlementGain</c> (Cr) or
/// <c>SettlementLoss</c> (Dr) for the difference. No party line.
/// </summary>
public sealed record MetalSettlementAccountingPostedV1(AccountingSourceDocument Document, IReadOnlyList<AccountingComponentLine> Lines) : IntegrationEvent;

/// <summary>
/// A confirmed sales order holding booking advances was cancelled after approval (event <c>SALES_ORDER_CANCELLED</c>, SalesOrders.md §4.2):
/// <c>AdvanceRefunded</c> (party / refund account) and <c>AdvanceForfeited</c> (party / forfeited advances) lines without a category, and the
/// allocations by document ref (each advance receipt <c>AR/…</c> with its amount), applied exactly in the posting transaction.
/// </summary>
public sealed record SalesOrderCancellationAccountingPostedV1(AccountingSourceDocument Document, IReadOnlyList<AccountingComponentLine> Lines, IReadOnlyList<AccountingAllocation> Allocations)
    : IntegrationEvent;

/// <summary>
/// A sales tax invoice was posted (event <c>SALES_TAX_INVOICE_POSTED</c>, SalesInvoices.md §4.1): <c>MetalValue</c>, <c>ValueAddition</c>,
/// <c>MakingCharges</c>, <c>StoneValue</c>, <c>HallmarkCharges</c>, <c>ServiceCharges</c> (Cr) and <c>Discount</c> (Dr) per item category; output taxes
/// <c>CGST</c> / <c>SGST</c> / <c>UTGST</c> / <c>IGST</c> / <c>Cess</c> (Cr), <c>RoundOffDebit</c> / <c>RoundOffCredit</c>, <c>Gross</c> (Dr the customer) and
/// one <c>Tendered</c> line per money tender with its own <see cref="AccountingComponentLine.BankAccountId"/> (Dr bank / cash, Cr the customer).
/// The Engine settles the invoice's open item with the journal's own tender items, then applies the allocations (advance receipts
/// <c>AR/…</c>, C9b) exactly. C14b (event version 2, OldGoldExchange.md §4.2): an old-gold tender adds <c>OldGoldTendered</c> (Cr the customer,
/// the tender amount), <c>OldGoldApplied</c> (Dr, the carried value released) and <c>OldGoldGain</c> (Cr) / <c>OldGoldLoss</c> (Dr).
/// </summary>
public sealed record SalesTaxInvoiceAccountingPostedV1(AccountingSourceDocument Document, IReadOnlyList<AccountingComponentLine> Lines, IReadOnlyList<AccountingAllocation> Allocations)
    : IntegrationEvent;

/// <summary>
/// The pieces of a sales invoice were issued from stock (event <c>STOCK_ISSUED_FOR_SALE</c>, SalesInvoices.md §4.2): <c>CostOfSales</c> (Dr) and
/// <c>InventoryIssued</c> (Cr) per item category at Inventory's cost. No party line.
/// </summary>
public sealed record StockIssuedForSaleV1(AccountingSourceDocument Document, IReadOnlyList<AccountingComponentLine> Lines) : IntegrationEvent;

/// <summary>
/// A customer receipt was posted (event <c>CUSTOMER_RECEIPT_RECEIVED</c>, SalesReturnsAndReceipts.md §2.4): <c>Received</c> (bank / customer) and
/// <c>Discount</c> (discount allowed / customer) lines without a category, and the allocations by document ref (invoice or opening item, the
/// allocated amount plus its discount), applied exactly. The unallocated rest of <c>Received</c> stays an advance with the receipt number.
/// </summary>
public sealed record CustomerReceiptAccountingPostedV1(AccountingSourceDocument Document, IReadOnlyList<AccountingComponentLine> Lines, IReadOnlyList<AccountingAllocation> Allocations)
    : IntegrationEvent;

/// <summary>
/// A customer refund was posted (event <c>CUSTOMER_REFUND_PAID</c>, SalesReturnsAndReceipts.md §3): <c>Refunded</c> (customer / bank) without a
/// category, and the allocations by document ref (advance receipts <c>AR/…</c>, receipts on account <c>CR/…</c>, credit notes), applied exactly.
/// </summary>
public sealed record CustomerRefundAccountingPostedV1(AccountingSourceDocument Document, IReadOnlyList<AccountingComponentLine> Lines, IReadOnlyList<AccountingAllocation> Allocations)
    : IntegrationEvent;

/// <summary>
/// A sales return / GST credit note was posted (event <c>SALES_RETURN_POSTED</c>, SalesReturnsAndReceipts.md §5.4): the returned lines' components
/// <c>MetalValue</c>, <c>ValueAddition</c>, <c>MakingCharges</c>, <c>StoneValue</c>, <c>HallmarkCharges</c> (Dr) and <c>Discount</c> (Cr) per item category;
/// output taxes <c>CGST</c> / <c>SGST</c> / <c>UTGST</c> / <c>IGST</c> / <c>Cess</c> (Dr), <c>RoundOffDebit</c> / <c>RoundOffCredit</c>, <c>Gross</c> (Cr the
/// customer, a credit-note item with the <c>CN/…</c> number) and one <c>Refunded</c> line per money tender with its own
/// <see cref="AccountingComponentLine.BankAccountId"/> (Dr the customer, Cr bank / cash). The Engine settles the credit-note item with the journal's
/// refund items, then applies the allocation (the invoice number, Gross − refunds) up to the invoice's open amount; any rest stays a credit note.
/// </summary>
public sealed record SalesReturnAccountingPostedV1(AccountingSourceDocument Document, IReadOnlyList<AccountingComponentLine> Lines, IReadOnlyList<AccountingAllocation> Allocations)
    : IntegrationEvent;

/// <summary>
/// The pieces of a sales return came back into stock (event <c>STOCK_RETURNED_FROM_SALE</c>, SalesReturnsAndReceipts.md §5.4):
/// <c>InventoryReturned</c> (Dr) and <c>CostOfSalesReversed</c> (Cr) per item category at the cost of the pieces' sale issue. No party line.
/// </summary>
public sealed record StockReturnedFromSaleV1(AccountingSourceDocument Document, IReadOnlyList<AccountingComponentLine> Lines) : IntegrationEvent;

/// <summary>
/// An old-gold receipt was posted (event <c>OLD_GOLD_RECEIVED</c>, OldGoldExchange.md §4.1, C14a): <c>MetalReceived</c> (Dr) per item category
/// at the receipt value; <c>PaidOut</c> (Cr) with the payment's <see cref="AccountingComponentLine.BankAccountId"/> when the gold is bought for
/// money now, or <c>CustomerMetalPayable</c> (Cr) when the credited fine weight is held for the customer. No party line.
/// </summary>
public sealed record OldGoldReceivedAccountingPostedV1(AccountingSourceDocument Document, IReadOnlyList<AccountingComponentLine> Lines) : IntegrationEvent;

/// <summary>
/// An old-gold balance was returned (event <c>OLD_GOLD_BALANCE_RETURNED</c>, OldGoldExchange.md §4.3, C14b): <c>PayableSettled</c> (Dr) = the
/// carried value released; <c>PaidOut</c> (Cr, with the payment's <see cref="AccountingComponentLine.BankAccountId"/>) for a cash or bank return,
/// or <c>InventoryIssued</c> (Cr) per item category at Inventory's cost for a gold return; <c>ReturnGain</c> (Cr) / <c>ReturnLoss</c> (Dr) for
/// the difference. No party line.
/// </summary>
public sealed record OldGoldBalanceReturnedAccountingPostedV1(AccountingSourceDocument Document, IReadOnlyList<AccountingComponentLine> Lines) : IntegrationEvent;

/// <summary>Published by the Accounting Engine when an accounting event was posted (also after a reprocess).</summary>
public sealed record AccountingPostingCompletedV1(Guid SourceEventId, string SourceDocumentId, Guid JournalId, string JournalNumber) : IntegrationEvent;

/// <summary>Published by the Accounting Engine when an accounting event became a posting exception or was discarded (<c>discarded</c>).</summary>
public sealed record AccountingPostingFailedV1(Guid SourceEventId, string SourceDocumentId, string ReasonCode, string Message) : IntegrationEvent;
