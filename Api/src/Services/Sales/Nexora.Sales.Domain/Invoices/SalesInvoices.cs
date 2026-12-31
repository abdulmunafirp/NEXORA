using Nexora.BuildingBlocks.Domain;
using Nexora.Sales.Domain.Orders;

namespace Nexora.Sales.Domain.Invoices;

/// <summary>Status of a sales invoice (SalesInvoices.md §2.2).</summary>
public static class SalesInvoiceStatuses
{
    public const string Draft = "Draft";
    public const string PendingApproval = "PendingApproval";
    public const string Posted = "Posted";
    public const string Cancelled = "Cancelled";

    public static IReadOnlyList<string> All { get; } = [Draft, PendingApproval, Posted, Cancelled];
}

/// <summary>Stock issue of a posted invoice (Inventory's answer to <c>SalesTaxInvoicePostedV1</c>).</summary>
public static class SalesStockStatuses
{
    public const string None = "None";
    public const string Pending = "Pending";
    public const string Issued = "Issued";
    public const string Failed = "Failed";

    public static IReadOnlyList<string> All { get; } = [None, Pending, Issued, Failed];
}

/// <summary>Kinds of invoice lines: a tagged piece (C9a); a piece of an order (made piece or reserved piece) and a repair service line (C9b).</summary>
public static class InvoiceLineKinds
{
    public const string Piece = "Piece";
    public const string OrderPiece = "OrderPiece";
    public const string Service = "Service";
}

/// <summary>Where a line's gold rate comes from (SalesInvoices.md §1.1).</summary>
public static class RateSources
{
    public const string Board = "Board";
    public const string Override = "Override";
    public const string Locked = "Locked";
}

/// <summary>
/// How the customer pays (SI-R5): the money modes (each names a bank or cash account, C9a); <c>Advance</c> adjusts an open AR advance of the
/// customer and <c>Credit</c> leaves the amount open on the customer with a due date (C9b, SI-R11 / SI-R12). C14b: <c>OldGold</c> applies
/// the customer's old-gold metal balance (OldGoldExchange.md §2); the server builds it from the fine weight applied, a client never sends it.
/// </summary>
public static class TenderModes
{
    public const string Cash = AdvanceModes.Cash;
    public const string Card = AdvanceModes.Card;
    public const string Upi = AdvanceModes.Upi;
    public const string BankTransfer = AdvanceModes.BankTransfer;
    public const string Cheque = AdvanceModes.Cheque;
    public const string Advance = "Advance";
    public const string Credit = "Credit";
    public const string OldGold = "OldGold";

    /// <summary>The money modes (a bank or cash account each).</summary>
    public static IReadOnlyList<string> Money { get; } = AdvanceModes.All;

    /// <summary>The modes a client enters (every mode but <c>OldGold</c>, which the server computes – OGI-R3).</summary>
    public static IReadOnlyList<string> Entered { get; } = [.. AdvanceModes.All, Advance, Credit];

    public static IReadOnlyList<string> All { get; } = [.. Entered, OldGold];

    public static bool IsMoney(string? mode) => mode is not null && Money.Contains(mode);
}

/// <summary>Approval reasons of an invoice (data from settings, never coded thresholds; SalesInvoices.md §1.1).</summary>
public static class InvoiceApprovalReasons
{
    public const string Discount = "Discount";
    public const string RateOverride = "RateOverride";

    /// <summary>C10a: the invoice puts the customer above the credit limit under the <i>Approve</i> action (CR-R7).</summary>
    public const string CreditLimit = "CreditLimit";
}

/// <summary>Error codes of sales invoices (SalesInvoices.md §1.6, §2.3).</summary>
public static class InvoiceErrors
{
    public const string CustomerInvalid = "sales.invoice.customer_invalid";
    public const string LineInvalid = "sales.invoice.line_invalid";
    public const string DiscountInvalid = Pricing.PriceEngine.DiscountInvalid;
    public const string TenderMismatch = "sales.invoice.tender_mismatch";
    public const string AccountInvalid = "sales.invoice.account_invalid";
    public const string HuidMissing = "piece.huid_missing";
    public const string TaxChanged = "tax.changed";
    public const string StockNotFailed = "sales.invoice.stock_not_failed";
    public const string OverrideDenied = "sales.invoice.override_denied";
    public const string OrderInvalid = "sales.invoice.order_invalid";
    public const string OrderLineMismatch = "sales.invoice.order_line_mismatch";
    public const string OrderLineInvoiced = SalesErrors.OrderLineInvoiced;
    public const string AdvanceInvalid = "sales.invoice.advance_invalid";
    public const string CreditInvalid = "sales.invoice.credit_invalid";
    public const string CreditDenied = "sales.invoice.credit_denied";

    /// <summary>C14b (OGI-R1 / OGI-R2): old gold applied on a walk-in invoice, a second application or an invalid fine weight.</summary>
    public const string OldGoldInvalid = "sales.invoice.old_gold_invalid";

    /// <summary>C14b (OGI-R2): the fine weight applied is above the fine weight of the invoice's lines of the metal.</summary>
    public const string OldGoldExceedsMetal = "sales.invoice.old_gold_exceeds_metal";
}

/// <summary>The order an invoice sells (C9b): lines of one order per invoice, besides pieces from stock.</summary>
public sealed record SalesInvoiceOrderRef(Guid Id, string Number, string OrderType);

/// <summary>The customer of an invoice: a named customer, or the branch's walk-in customer with the buyer's name and optional mobile (SI-R1).</summary>
public sealed record InvoiceCustomer(CustomerSnapshot Customer, bool IsWalkIn, string? WalkInName, string? WalkInMobile);

/// <summary>The header of an invoice as saved (<c>Order</c>: C9b order invoicing).</summary>
public sealed record SalesInvoiceHeader(Guid UnitId, InvoiceCustomer Customer, DateOnly InvoiceDate, Guid YearId, SalesInvoiceOrderRef? Order = null);

/// <summary>
/// A line as priced by the save: the piece's facts, the rate used and the price components (money 2 decimals). C9b: <c>OrderLineId</c> of an
/// order's line; <c>LockedRate</c> / <c>LockedWeight</c> = the part of the net weight at the order's locked rate (the rest at <c>Rate</c>).
/// C14b: <c>OldGoldCoveredNet</c> = the net weight covered by the customer's old gold (OldGoldExchange.md §2.1).
/// </summary>
public sealed record SalesInvoiceLineValues(
    string Kind, Guid? PieceId, string? TagNo, string? Huid, string Description, Guid CategoryId, string CategoryCode, Guid? PurityId, string? PurityCode,
    decimal? PurityPercent, decimal GrossWeight, decimal StoneWeight, decimal NetWeight, decimal FineWeight, string RateSource, decimal? BoardRate, decimal? Rate,
    decimal WastagePercent, string MakingBasis, decimal MakingValue, decimal MetalValue, decimal ValueAddition, decimal Making, decimal Discount, decimal Stones,
    decimal Hallmarking, decimal ServiceCharge, decimal Taxable, decimal Tax, Guid? TaxCodeId, string? TaxCode, decimal TaxRatePercent, string? HsnCode,
    Guid? OrderLineId = null, decimal? LockedRate = null, decimal LockedWeight = 0m, decimal OldGoldCoveredNet = 0m);

/// <summary>
/// A tender as entered: mode, amount, the bank / cash account (money modes) and an optional reference. C9b: <c>Advance</c> names the AR
/// number (and the Sales advance behind it, if any); <c>Credit</c> carries the due date. C14b: <c>OldGold</c> carries the metal and the fine
/// weight applied (the amount = Σ covered value of the lines, computed by the server).
/// </summary>
public sealed record SalesInvoiceTenderValues(
    string Mode, decimal Amount, BankAccountRef? Account, string? Reference, string? AdvanceNumber = null, Guid? AdvanceId = null, DateOnly? DueDate = null,
    Guid? OldGoldMetalId = null, string? OldGoldMetalCode = null, decimal? OldGoldFine = null);

/// <summary>The totals of the priced invoice (taxable value after discount; tax per component as resolved).</summary>
public sealed record InvoiceTotals(
    decimal MetalValue, decimal ValueAddition, decimal Making, decimal Discount, decimal Stones, decimal Hallmarking, decimal ServiceCharges, decimal Taxable, decimal Cgst,
    decimal Sgst, decimal Utgst, decimal Igst, decimal Cess, decimal RoundOff, decimal Total, bool InterState, IReadOnlyList<Guid> RateVersionIds)
{
    public decimal Tax => Cgst + Sgst + Utgst + Igst + Cess;
}

/// <summary>
/// A sales invoice (SalesInvoices.md §2): a draft owns the counter reservations of its pieces and is replaced freely; posting numbers it
/// (<c>SI/…</c>), snapshots the customer and freezes it with its lines and tenders (repository + DB guard). Stock and accounting answers are
/// the only later changes. Approval (Workflow <c>sales.invoice</c>) only when a discount or rate override exceeds the company's limits.
/// </summary>
public sealed class SalesInvoice : AuditableAggregateRoot<Guid>, IUnitScoped, IAccountingAnswered
{
    public const int MaxLines = 50;
    public const int MaxTenders = 10;
    public const int NameMaxLength = 200;
    public const int MobileMaxLength = 20;
    public const int StateCodeLength = 2;
    public const int ReasonsMaxLength = 300;
    public const int ReasonMaxLength = 500;
    public const int MessageMaxLength = 500;

    private readonly List<SalesInvoiceLine> lines = [];
    private readonly List<SalesInvoiceTender> tenders = [];

    private SalesInvoice()
    {
    }

    public Guid OrganizationId { get; private set; }

    public Guid OrganizationUnitId { get; private set; }

    public Guid CustomerId { get; private set; }

    public string CustomerName { get; private set; } = string.Empty;

    public string CustomerCode { get; private set; } = string.Empty;

    public bool IsWalkIn { get; private set; }

    public string? WalkInName { get; private set; }

    public string? WalkInMobile { get; private set; }

    public string? CustomerGstin { get; private set; }

    public string? CustomerStateCode { get; private set; }

    public string? CustomerRegistrationType { get; private set; }

    /// <summary>
    /// C12a (R22): place of supply recorded at posting – the customer's state, or the branch's own GST registration state when the customer
    /// has none (walk-in); null before posting, or when neither is known. Read by the Reporting snapshot (GST summary by state).
    /// </summary>
    public string? PlaceOfSupply { get; private set; }

    public DateOnly InvoiceDate { get; private set; }

    public Guid YearId { get; private set; }

    public string? Number { get; private set; }

    public string DraftRef { get; private set; } = string.Empty;

    public string Status { get; private set; } = SalesInvoiceStatuses.Draft;

    public bool InterState { get; private set; }

    public decimal MetalValue { get; private set; }

    public decimal ValueAddition { get; private set; }

    public decimal Making { get; private set; }

    public decimal Discount { get; private set; }

    public decimal Stones { get; private set; }

    public decimal Hallmarking { get; private set; }

    public decimal ServiceCharges { get; private set; }

    public decimal Taxable { get; private set; }

    public decimal Cgst { get; private set; }

    public decimal Sgst { get; private set; }

    public decimal Utgst { get; private set; }

    public decimal Igst { get; private set; }

    public decimal Cess { get; private set; }

    public decimal RoundOff { get; private set; }

    public decimal Total { get; private set; }

    public Guid[] RateVersionIds { get; private set; } = [];

    public string? ApprovalReasons { get; private set; }

    /// <summary>C10a: the credit-limit warning stored at posting under the <i>Warn</i> action (CR-R7), else none.</summary>
    public string? CreditWarning { get; private set; }

    public Guid? ApprovalSubmissionId { get; private set; }

    public string? RejectionReason { get; private set; }

    public DateTimeOffset? SubmittedAt { get; private set; }

    public string? SubmittedBy { get; private set; }

    public DateTimeOffset? PostedAt { get; private set; }

    public string? PostedBy { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    public string? CancelledBy { get; private set; }

    public string StockStatus { get; private set; } = SalesStockStatuses.None;

    public string? StockDocumentNumber { get; private set; }

    public string? StockMessage { get; private set; }

    public string AccountingStatus { get; private set; } = SalesAccountingStatuses.NotRequired;

    public Guid? JournalId { get; private set; }

    public string? JournalNumber { get; private set; }

    public string? AccountingMessage { get; private set; }

    /// <summary>C9b: the order whose lines are sold on this invoice.</summary>
    public Guid? OrderId { get; private set; }

    public string? OrderNumber { get; private set; }

    public uint RowVersion { get; private set; }

    public IReadOnlyList<SalesInvoiceLine> Lines => lines;

    /// <summary>C9b: the due date of the amount left on credit (a <c>Credit</c> tender), else none.</summary>
    public DateOnly? DueDate => tenders.Where(t => t.Mode == TenderModes.Credit).Select(t => t.DueDate).FirstOrDefault();

    public IReadOnlyList<SalesInvoiceTender> Tenders => tenders;

    public bool IsEditable => Status == SalesInvoiceStatuses.Draft;

    /// <summary>A new draft; <paramref name="id"/> is chosen first because it owns the pieces' reservations made before the save.</summary>
    public static SalesInvoice Draft(Guid id, Guid organizationId, SalesInvoiceHeader header, IReadOnlyList<SalesInvoiceLineValues> values,
        IReadOnlyList<SalesInvoiceTenderValues> payments, InvoiceTotals totals)
    {
        var invoice = new SalesInvoice { Id = id, OrganizationId = organizationId, DraftRef = "DRAFT-" + id.ToString("N")[^8..].ToUpperInvariant() };
        invoice.Apply(header, values, payments, totals);
        return invoice;
    }

    /// <summary>Replaces header, lines, tenders and totals of a draft (the lines and tenders of a draft are rewritten on every save).</summary>
    public void Apply(SalesInvoiceHeader header, IReadOnlyList<SalesInvoiceLineValues> values, IReadOnlyList<SalesInvoiceTenderValues> payments, InvoiceTotals totals)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(payments);
        ArgumentNullException.ThrowIfNull(totals);
        EnsureStatus(SalesInvoiceStatuses.Draft);
        if (values.Count is 0 or > MaxLines)
        {
            throw new DomainException(InvoiceErrors.LineInvalid, $"An invoice has 1 to {MaxLines} lines.");
        }

        if (payments.Count > MaxTenders)
        {
            throw new DomainException(InvoiceErrors.TenderMismatch, $"An invoice has at most {MaxTenders} tenders.");
        }

        var pieceIds = values.Where(v => v.PieceId is not null).Select(v => v.PieceId!.Value).ToList();
        if (pieceIds.Count != pieceIds.Distinct().Count())
        {
            throw new DomainException(InvoiceErrors.LineInvalid, "A piece is on the invoice once.");
        }

        if (header.Customer.IsWalkIn && string.IsNullOrWhiteSpace(header.Customer.WalkInName))
        {
            throw new DomainException(InvoiceErrors.CustomerInvalid, "Enter the walk-in customer's name.");
        }

        var orderLineIds = values.Where(v => v.OrderLineId is not null).Select(v => v.OrderLineId!.Value).ToList();
        if (orderLineIds.Count != orderLineIds.Distinct().Count() || (orderLineIds.Count > 0 && header.Order is null))
        {
            throw new DomainException(InvoiceErrors.OrderLineMismatch, "A line of the order is on the invoice once, and only with its order.");
        }

        if (payments.Count(p => p.Mode == TenderModes.Credit) > 1)
        {
            throw new DomainException(InvoiceErrors.CreditInvalid, "An invoice has one credit tender at most.");
        }

        if (payments.Count(p => p.Mode == TenderModes.OldGold) > 1 || (header.Customer.IsWalkIn && payments.Any(p => p.Mode == TenderModes.OldGold)))
        {
            throw new DomainException(InvoiceErrors.OldGoldInvalid, "Old gold is applied once per invoice, and only for a named customer.");
        }

        lines.Clear();
        var no = 1;
        foreach (var value in values)
        {
            lines.Add(SalesInvoiceLine.Create(Id, no++, value));
        }

        tenders.Clear();
        no = 1;
        foreach (var payment in payments)
        {
            tenders.Add(SalesInvoiceTender.Create(Id, no++, payment));
        }

        OrganizationUnitId = header.UnitId;
        OrderId = header.Order?.Id;
        OrderNumber = header.Order?.Number;
        SetCustomer(header.Customer);
        InvoiceDate = header.InvoiceDate;
        YearId = header.YearId;
        SetTotals(totals);
    }

    /// <summary>
    /// C14b (OGI-R4): the carried value released from the customer's old-gold balance by the posting (set in the posting transaction, before
    /// <see cref="Post"/> freezes the tender).
    /// </summary>
    public void OldGoldReleased(decimal carried)
    {
        EnsureStatus(SalesInvoiceStatuses.Draft, SalesInvoiceStatuses.PendingApproval);
        var tender = tenders.SingleOrDefault(t => t.Mode == TenderModes.OldGold)
            ?? throw new DomainException(InvoiceErrors.OldGoldInvalid, "The invoice applies no old gold.");
        tender.SetCarried(carried);
    }

    /// <summary>The tender applying old gold, if any.</summary>
    public SalesInvoiceTender? OldGoldTender => tenders.SingleOrDefault(t => t.Mode == TenderModes.OldGold);

    /// <summary>The totals of the last pricing.</summary>
    public void SetTotals(InvoiceTotals totals)
    {
        ArgumentNullException.ThrowIfNull(totals);
        MetalValue = totals.MetalValue;
        ValueAddition = totals.ValueAddition;
        Making = totals.Making;
        Discount = totals.Discount;
        Stones = totals.Stones;
        Hallmarking = totals.Hallmarking;
        ServiceCharges = totals.ServiceCharges;
        Taxable = totals.Taxable;
        Cgst = totals.Cgst;
        Sgst = totals.Sgst;
        Utgst = totals.Utgst;
        Igst = totals.Igst;
        Cess = totals.Cess;
        RoundOff = totals.RoundOff;
        Total = totals.Total;
        InterState = totals.InterState;
        RateVersionIds = totals.RateVersionIds.Distinct().ToArray();
    }

    /// <summary>
    /// <i>Post invoice</i> with approval reasons (discount / rate override above the company's limits): the invoice waits in
    /// <c>PendingApproval</c> for Workflow <c>sales.invoice</c> (SI-R6). Tenders must already cover the total.
    /// </summary>
    public void Submit(string reasons, Guid submissionId, string by, DateTimeOffset at)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reasons);
        EnsureStatus(SalesInvoiceStatuses.Draft);
        RequireTenders();
        Status = SalesInvoiceStatuses.PendingApproval;
        ApprovalReasons = Cut(reasons, ReasonsMaxLength);
        ApprovalSubmissionId = submissionId;
        RejectionReason = null;
        SubmittedAt = at;
        SubmittedBy = by;
    }

    /// <summary>Numbered and posted: the customer is snapshotted again; lines and tenders freeze; stock and accounting wait for their answers.</summary>
    public void Post(string number, InvoiceCustomer customer, string? sellerStateCode, string by, DateTimeOffset at, string? creditWarning = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        ArgumentNullException.ThrowIfNull(customer);
        EnsureStatus(SalesInvoiceStatuses.Draft, SalesInvoiceStatuses.PendingApproval);
        RequireTenders();
        SetCustomer(customer);
        PlaceOfSupply = !string.IsNullOrWhiteSpace(CustomerStateCode) ? CustomerStateCode
            : string.IsNullOrWhiteSpace(sellerStateCode) ? null : sellerStateCode.Trim();
        Number = number;
        Status = SalesInvoiceStatuses.Posted;
        CreditWarning = Cut(creditWarning, ReasonsMaxLength);
        PostedAt = at;
        PostedBy = by;
        SubmittedAt ??= at;
        SubmittedBy ??= by;
        // C9b: an invoice of repairs only issues no stock.
        StockStatus = lines.Any(l => l.PieceId is not null) ? SalesStockStatuses.Pending : SalesStockStatuses.None;
        AccountingStatus = SalesAccountingStatuses.Pending;
        foreach (var line in lines)
        {
            line.MarkPosted();
        }

        foreach (var tender in tenders)
        {
            tender.MarkPosted();
        }
    }

    /// <summary>Workflow rejected the invoice, or its posting after approval was refused: back to <c>Draft</c> with the reason shown.</summary>
    public void ReturnToDraft(string reason)
    {
        EnsureStatus(SalesInvoiceStatuses.PendingApproval);
        Status = SalesInvoiceStatuses.Draft;
        RejectionReason = Cut(reason, ReasonMaxLength) ?? "Rejected in the approval workflow.";
        ApprovalSubmissionId = null;
    }

    /// <summary>Cancels a draft (SI-R8); the caller releases its reservations.</summary>
    public void Cancel(string by, DateTimeOffset at)
    {
        EnsureStatus(SalesInvoiceStatuses.Draft);
        Status = SalesInvoiceStatuses.Cancelled;
        CancelledAt = at;
        CancelledBy = by;
    }

    /// <summary>Inventory issued the pieces (<c>StockSaleRecordedV1</c>): stock document number and the cost per line (set once).</summary>
    public bool StockIssued(string documentNumber, IReadOnlyDictionary<Guid, decimal> costs)
    {
        ArgumentNullException.ThrowIfNull(costs);
        if (Status != SalesInvoiceStatuses.Posted || StockStatus == SalesStockStatuses.Issued)
        {
            return false;
        }

        StockStatus = SalesStockStatuses.Issued;
        StockDocumentNumber = Cut(documentNumber, 40);
        StockMessage = null;
        foreach (var line in lines)
        {
            if (costs.TryGetValue(line.Id, out var cost))
            {
                line.SetCost(cost);
            }
        }

        return true;
    }

    /// <summary>Inventory refused the issue (<c>StockSaleRefusedV1</c>): <i>Retry stock</i> (M27).</summary>
    public bool StockRefused(string reasonCode, string message)
    {
        if (Status != SalesInvoiceStatuses.Posted || StockStatus == SalesStockStatuses.Issued)
        {
            return false;
        }

        StockStatus = SalesStockStatuses.Failed;
        StockMessage = Cut($"{reasonCode}: {message}", MessageMaxLength);
        return true;
    }

    /// <summary><i>Retry stock</i> after a refusal.</summary>
    public void RetryStock()
    {
        if (Status != SalesInvoiceStatuses.Posted || StockStatus != SalesStockStatuses.Failed)
        {
            throw new DomainException(InvoiceErrors.StockNotFailed, $"The stock issue is {StockStatus}; only a failed one is retried.");
        }

        StockStatus = SalesStockStatuses.Pending;
        StockMessage = null;
    }

    public void AccountingCompleted(Guid journalId, string journalNumber)
    {
        AccountingStatus = SalesAccountingStatuses.Posted;
        JournalId = journalId;
        JournalNumber = journalNumber;
        AccountingMessage = null;
    }

    public void AccountingFailed(string reasonCode, string message)
    {
        if (AccountingStatus == SalesAccountingStatuses.Posted)
        {
            return;
        }

        AccountingStatus = SalesAccountingStatuses.Failed;
        AccountingMessage = Cut($"{reasonCode}: {message}", MessageMaxLength);
    }

    public void EnsureStatus(params string[] statuses)
    {
        if (!statuses.Contains(Status))
        {
            throw new DomainException(SalesErrors.StatusInvalid, $"The invoice is {Status}; this needs {string.Join(" or ", statuses)}.");
        }
    }

    /// <summary>One tender at least and Σ tenders = the invoice total (SI-R5, 400 <c>sales.invoice.tender_mismatch</c>).</summary>
    public void RequireTenders()
    {
        var paid = tenders.Sum(t => t.Amount);
        if (tenders.Count == 0 || paid != Total)
        {
            throw new DomainException(InvoiceErrors.TenderMismatch,
                $"The tenders ({paid:0.00}) must add up to the invoice total ({Total:0.00}).");
        }
    }

    internal static string? Cut(string? value, int max)
    {
        var text = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        return text is null || text.Length <= max ? text : text[..max];
    }

    private void SetCustomer(InvoiceCustomer customer)
    {
        CustomerId = customer.Customer.Id;
        CustomerName = customer.Customer.Name;
        CustomerCode = customer.Customer.Code;
        CustomerGstin = customer.Customer.Gstin;
        CustomerStateCode = customer.Customer.StateCode;
        CustomerRegistrationType = customer.Customer.RegistrationType;
        IsWalkIn = customer.IsWalkIn;
        WalkInName = customer.IsWalkIn ? Cut(customer.WalkInName, NameMaxLength) : null;
        WalkInMobile = customer.IsWalkIn ? Cut(customer.WalkInMobile, MobileMaxLength) : null;
    }
}

/// <summary>A line of a sales invoice: the piece sold, its weights, the rate used and the price components; frozen once posted.</summary>
public sealed class SalesInvoiceLine
{
    private SalesInvoiceLine()
    {
    }

    public Guid Id { get; private set; }

    public Guid InvoiceId { get; private set; }

    public int LineNo { get; private set; }

    public string Kind { get; private set; } = InvoiceLineKinds.Piece;

    public Guid? PieceId { get; private set; }

    public string? TagNo { get; private set; }

    public string? Huid { get; private set; }

    public string Description { get; private set; } = string.Empty;

    public Guid CategoryId { get; private set; }

    public string CategoryCode { get; private set; } = string.Empty;

    public Guid? PurityId { get; private set; }

    public string? PurityCode { get; private set; }

    public decimal? PurityPercent { get; private set; }

    public decimal GrossWeight { get; private set; }

    public decimal StoneWeight { get; private set; }

    public decimal NetWeight { get; private set; }

    public decimal FineWeight { get; private set; }

    public string RateSource { get; private set; } = RateSources.Board;

    public decimal? BoardRate { get; private set; }

    public decimal? Rate { get; private set; }

    public decimal WastagePercent { get; private set; }

    public string MakingBasis { get; private set; } = string.Empty;

    public decimal MakingValue { get; private set; }

    public decimal MetalValue { get; private set; }

    public decimal ValueAddition { get; private set; }

    public decimal Making { get; private set; }

    public decimal Discount { get; private set; }

    public decimal Stones { get; private set; }

    public decimal Hallmarking { get; private set; }

    public decimal ServiceCharge { get; private set; }

    /// <summary>The line's value before GST (making after discount): the <i>Line value</i> of the client screen.</summary>
    public decimal Taxable { get; private set; }

    public decimal Tax { get; private set; }

    /// <summary>Taxable value + GST of the line.</summary>
    public decimal LineValue { get; private set; }

    public Guid? TaxCodeId { get; private set; }

    public string? TaxCode { get; private set; }

    public decimal TaxRatePercent { get; private set; }

    public string? HsnCode { get; private set; }

    /// <summary>The pieces' cost from Inventory's answer; never returned without <c>inventory.cost.view</c>.</summary>
    public decimal? Cost { get; private set; }

    public bool IsPosted { get; private set; }

    /// <summary>C9b: the order line sold (made piece, reserved piece or repair).</summary>
    public Guid? OrderLineId { get; private set; }

    /// <summary>C9b: the order's locked rate and the net weight priced at it (the rest of the net weight at <see cref="Rate"/>).</summary>
    public decimal? LockedRate { get; private set; }

    public decimal LockedWeight { get; private set; }

    /// <summary>C14b: the net weight covered by the customer's old gold (0 = none; OldGoldExchange.md §2.1).</summary>
    public decimal OldGoldCoveredNet { get; private set; }

    internal static SalesInvoiceLine Create(Guid invoiceId, int lineNo, SalesInvoiceLineValues v) => new()
    {
        OldGoldCoveredNet = v.OldGoldCoveredNet,
        OrderLineId = v.OrderLineId,
        LockedRate = v.LockedRate,
        LockedWeight = v.LockedWeight,
        Id = Guid.CreateVersion7(),
        InvoiceId = invoiceId,
        LineNo = lineNo,
        Kind = v.Kind,
        PieceId = v.PieceId,
        TagNo = v.TagNo,
        Huid = v.Huid,
        Description = SalesInvoice.Cut(v.Description, SalesOrder.DescriptionMaxLength) ?? v.CategoryCode,
        CategoryId = v.CategoryId,
        CategoryCode = v.CategoryCode,
        PurityId = v.PurityId,
        PurityCode = v.PurityCode,
        PurityPercent = v.PurityPercent,
        GrossWeight = v.GrossWeight,
        StoneWeight = v.StoneWeight,
        NetWeight = v.NetWeight,
        FineWeight = v.FineWeight,
        RateSource = v.RateSource,
        BoardRate = v.BoardRate,
        Rate = v.Rate,
        WastagePercent = v.WastagePercent,
        MakingBasis = v.MakingBasis,
        MakingValue = v.MakingValue,
        MetalValue = v.MetalValue,
        ValueAddition = v.ValueAddition,
        Making = v.Making,
        Discount = v.Discount,
        Stones = v.Stones,
        Hallmarking = v.Hallmarking,
        ServiceCharge = v.ServiceCharge,
        Taxable = v.Taxable,
        Tax = v.Tax,
        LineValue = v.Taxable + v.Tax,
        TaxCodeId = v.TaxCodeId,
        TaxCode = v.TaxCode,
        TaxRatePercent = v.TaxRatePercent,
        HsnCode = v.HsnCode,
    };

    internal void MarkPosted() => IsPosted = true;

    internal void SetCost(decimal cost) => Cost ??= cost;
}

/// <summary>A tender of an invoice: mode, amount and the bank / cash account it is received into; frozen once posted.</summary>
public sealed class SalesInvoiceTender
{
    public const int ReferenceMaxLength = 60;

    private SalesInvoiceTender()
    {
    }

    public Guid Id { get; private set; }

    public Guid InvoiceId { get; private set; }

    public int LineNo { get; private set; }

    public string Mode { get; private set; } = TenderModes.Cash;

    public decimal Amount { get; private set; }

    public Guid? BankAccountId { get; private set; }

    public string? BankAccountName { get; private set; }

    public string? BankAccountKind { get; private set; }

    public string? Reference { get; private set; }

    public bool IsPosted { get; private set; }

    /// <summary>C9b, mode <c>Advance</c>: the AR number adjusted (Exact allocation in the Engine) and the Sales advance receipt behind it, if any.</summary>
    public string? AdvanceNumber { get; private set; }

    public Guid? AdvanceId { get; private set; }

    /// <summary>C9b, mode <c>Credit</c>: when the amount left open is due.</summary>
    public DateOnly? DueDate { get; private set; }

    /// <summary>C14b, mode <c>OldGold</c>: the metal and fine weight applied, and the carried value released at the posting (cost-view only).</summary>
    public Guid? OldGoldMetalId { get; private set; }

    public string? OldGoldMetalCode { get; private set; }

    public decimal? OldGoldFine { get; private set; }

    public decimal? OldGoldCarried { get; private set; }

    internal static SalesInvoiceTender Create(Guid invoiceId, int lineNo, SalesInvoiceTenderValues v)
    {
        if (v.Amount <= 0m || decimal.Round(v.Amount, 2) != v.Amount)
        {
            throw new DomainException(InvoiceErrors.TenderMismatch, $"Tender {lineNo}: the amount is above zero, 2 decimals.");
        }

        if (!TenderModes.All.Contains(v.Mode))
        {
            throw new DomainException(InvoiceErrors.TenderMismatch, $"Tender {lineNo}: the mode is Cash, Card, Upi, BankTransfer, Cheque, Advance, Credit or OldGold.");
        }

        var tender = new SalesInvoiceTender
        {
            Id = Guid.CreateVersion7(),
            InvoiceId = invoiceId,
            LineNo = lineNo,
            Mode = v.Mode,
            Amount = v.Amount,
            Reference = SalesInvoice.Cut(v.Reference, ReferenceMaxLength),
        };
        if (v.Mode == TenderModes.Advance)
        {
            tender.AdvanceNumber = SalesInvoice.Cut(v.AdvanceNumber, 40)
                ?? throw new DomainException(InvoiceErrors.AdvanceInvalid, $"Tender {lineNo}: choose the advance receipt to adjust.");
            tender.AdvanceId = v.AdvanceId;
            return tender;
        }

        if (v.Mode == TenderModes.Credit)
        {
            tender.DueDate = v.DueDate ?? throw new DomainException(InvoiceErrors.CreditInvalid, $"Tender {lineNo}: a credit tender has a due date.");
            return tender;
        }

        if (v.Mode == TenderModes.OldGold)
        {
            if (v.OldGoldMetalId is null || v.OldGoldFine is not > 0m || decimal.Round(v.OldGoldFine.Value, 3) != v.OldGoldFine.Value)
            {
                throw new DomainException(InvoiceErrors.OldGoldInvalid, $"Tender {lineNo}: old gold names the metal and a fine weight above zero, 3 decimals.");
            }

            tender.OldGoldMetalId = v.OldGoldMetalId;
            tender.OldGoldMetalCode = SalesInvoice.Cut(v.OldGoldMetalCode, 20);
            tender.OldGoldFine = v.OldGoldFine;
            return tender;
        }

        var account = v.Account ?? throw new DomainException(InvoiceErrors.AccountInvalid, $"Tender {lineNo}: choose the bank or cash account.");
        var cash = string.Equals(account.Kind, "Cash", StringComparison.Ordinal);
        if (cash != (v.Mode == TenderModes.Cash))
        {
            throw new DomainException(InvoiceErrors.AccountInvalid, v.Mode == TenderModes.Cash ? "Cash goes to a cash account." : $"{v.Mode} goes to a bank account.");
        }

        tender.BankAccountId = account.Id;
        tender.BankAccountName = SalesInvoice.Cut(account.Name, 200);
        tender.BankAccountKind = account.Kind;
        return tender;
    }

    internal void MarkPosted() => IsPosted = true;

    internal void SetCarried(decimal carried)
    {
        if (carried < 0m || decimal.Round(carried, 2) != carried)
        {
            throw new DomainException(InvoiceErrors.OldGoldInvalid, "The carried value released is zero or above, 2 decimals.");
        }

        OldGoldCarried = carried;
    }
}
