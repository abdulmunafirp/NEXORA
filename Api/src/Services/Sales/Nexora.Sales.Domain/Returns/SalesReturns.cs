using Nexora.BuildingBlocks.Domain;
using Nexora.Sales.Domain.Invoices;
using Nexora.Sales.Domain.Orders;

namespace Nexora.Sales.Domain.Returns;

/// <summary>Status of a sales return / credit note (SalesReturnsAndReceipts.md §5.3).</summary>
public static class SalesReturnStatuses
{
    public const string Draft = "Draft";
    public const string Submitted = "Submitted";
    public const string Posted = "Posted";
    public const string Rejected = "Rejected";
    public const string Cancelled = "Cancelled";

    public static IReadOnlyList<string> All { get; } = [Draft, Submitted, Posted, Rejected, Cancelled];
}

/// <summary>Inventory's sale return of the pieces (§5.3): <c>Pending</c> after posting, <c>Returned</c> or <c>Failed</c> (<i>Retry stock</i>).</summary>
public static class SalesReturnStockStatuses
{
    public const string None = "None";
    public const string Pending = "Pending";
    public const string Returned = "Returned";
    public const string Failed = "Failed";

    public static IReadOnlyList<string> All { get; } = [None, Pending, Returned, Failed];
}

/// <summary>How a credit note is settled (SR-R4, SR-R5): a refund in money (with its bank / cash account) or <c>Credit</c> left open.</summary>
public static class ReturnTenderModes
{
    public const string Credit = "Credit";

    public static IReadOnlyList<string> All { get; } = [.. AdvanceModes.All, Credit];
}

/// <summary>Error codes of sales returns (SalesReturnsAndReceipts.md §5.2).</summary>
public static class SalesReturnErrors
{
    public const string InvoiceInvalid = "sales.return.invoice_invalid";
    public const string InvoiceNotIssued = "sales.return.invoice_not_issued";
    public const string InvoicePending = "sales.return.invoice_pending";
    public const string FiguresChanged = "sales.return.figures_changed";
    public const string WindowClosed = "sales.return.window_closed";
    public const string LineReturned = "sales.return.line_returned";
    public const string LineInvalid = "sales.return.line_invalid";
    public const string TenderMismatch = "sales.return.tender_mismatch";
    public const string AccountInvalid = "sales.return.account_invalid";
    public const string RefundExceeds = "sales.return.refund_exceeds";
    public const string CreditInvalid = "sales.return.credit_invalid";
    public const string CashRefundExceeds = "sales.return.cash_refund_exceeds";
    public const string ReasonRequired = "sales.return.reason_required";
    public const string StockNotFailed = "sales.return.stock_not_failed";
}

/// <summary>The credit note's figures (SR-R3): components copied from the returned invoice lines, tax per component (N18), round-off.</summary>
public sealed record ReturnTotals(
    decimal MetalValue, decimal ValueAddition, decimal Making, decimal Discount, decimal Stones, decimal Hallmarking, decimal Taxable, decimal Cgst, decimal Sgst,
    decimal Utgst, decimal Igst, decimal Cess, decimal RoundOff, decimal Total)
{
    public decimal Tax => Cgst + Sgst + Utgst + Igst + Cess;
}

/// <summary>A settlement of the credit note as entered: mode, amount, the bank / cash account (money modes) and a reference.</summary>
public sealed record ReturnTenderValues(string Mode, decimal Amount, BankAccountRef? Account, string? Reference);

/// <summary>
/// The limits of a return checked against the invoice (SR-R4, SR-R6): the invoice's open amount in the Engine now and the cash still refundable
/// (the invoice's cash tenders less the cash refunded by its other returns).
/// </summary>
public sealed record ReturnLimits(decimal InvoiceOpen, decimal CashRefundable);

/// <summary>
/// A sales return / GST credit note against one posted invoice (SalesReturnsAndReceipts.md §5): whole piece lines at the invoice's figures (no
/// re-pricing), refunded and / or left as credit; <i>Post</i> submits to Workflow <c>sales.return</c>; the approval posts it
/// (<c>CN/{BRANCH}/…</c>, frozen with lines and tenders – repository + DB guard). Inventory's and the Engine's answers are the only later changes.
/// </summary>
public sealed class SalesReturn : AuditableAggregateRoot<Guid>, IUnitScoped, IAccountingAnswered
{
    public const int MaxLines = 50;
    public const int MaxTenders = 10;
    public const int ReasonMinLength = 3;
    public const int ReasonMaxLength = 500;
    public const int MessageMaxLength = 500;

    private readonly List<SalesReturnLine> lines = [];
    private readonly List<SalesReturnTender> tenders = [];

    private SalesReturn()
    {
    }

    public Guid OrganizationId { get; private set; }

    public Guid OrganizationUnitId { get; private set; }

    public Guid InvoiceId { get; private set; }

    public string InvoiceNumber { get; private set; } = string.Empty;

    public DateOnly InvoiceDate { get; private set; }

    public Guid CustomerId { get; private set; }

    public string CustomerName { get; private set; } = string.Empty;

    public string CustomerCode { get; private set; } = string.Empty;

    public bool IsWalkIn { get; private set; }

    public string? WalkInName { get; private set; }

    public string? WalkInMobile { get; private set; }

    public string? CustomerGstin { get; private set; }

    public string? CustomerStateCode { get; private set; }

    public DateOnly ReturnDate { get; private set; }

    public Guid YearId { get; private set; }

    public string? Number { get; private set; }

    public string DraftRef { get; private set; } = string.Empty;

    public string Status { get; private set; } = SalesReturnStatuses.Draft;

    public string Reason { get; private set; } = string.Empty;

    public decimal MetalValue { get; private set; }

    public decimal ValueAddition { get; private set; }

    public decimal Making { get; private set; }

    public decimal Discount { get; private set; }

    public decimal Stones { get; private set; }

    public decimal Hallmarking { get; private set; }

    public decimal Taxable { get; private set; }

    public decimal Cgst { get; private set; }

    public decimal Sgst { get; private set; }

    public decimal Utgst { get; private set; }

    public decimal Igst { get; private set; }

    public decimal Cess { get; private set; }

    public decimal RoundOff { get; private set; }

    public decimal Total { get; private set; }

    public decimal Refunded { get; private set; }

    public decimal Credit { get; private set; }

    /// <summary>The invoice's open amount in the Engine when the return was last checked (at posting: the figure the credit note settles first).</summary>
    public decimal InvoiceOpen { get; private set; }

    public Guid? ApprovalSubmissionId { get; private set; }

    public string? RejectionReason { get; private set; }

    public DateTimeOffset? SubmittedAt { get; private set; }

    public string? SubmittedBy { get; private set; }

    public DateTimeOffset? PostedAt { get; private set; }

    public string? PostedBy { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    public string? CancelledBy { get; private set; }

    public string StockStatus { get; private set; } = SalesReturnStockStatuses.None;

    public string? StockDocumentNumber { get; private set; }

    public string? StockMessage { get; private set; }

    public string AccountingStatus { get; private set; } = SalesAccountingStatuses.NotRequired;

    public Guid? JournalId { get; private set; }

    public string? JournalNumber { get; private set; }

    public string? AccountingMessage { get; private set; }

    public uint RowVersion { get; private set; }

    public IReadOnlyList<SalesReturnLine> Lines => lines;

    public IReadOnlyList<SalesReturnTender> Tenders => tenders;

    /// <summary>A new draft against <paramref name="invoice"/> (branch and customer snapshot copied from it).</summary>
    public static SalesReturn Draft(
        Guid organizationId, SalesInvoice invoice, DateOnly returnDate, Guid yearId, string reason, IReadOnlyList<SalesInvoiceLine> returned, ReturnTotals totals,
        IReadOnlyList<ReturnTenderValues> payments, ReturnLimits limits)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        var id = Guid.CreateVersion7();
        var document = new SalesReturn
        {
            Id = id,
            OrganizationId = organizationId,
            DraftRef = "RET-" + id.ToString("N")[^8..].ToUpperInvariant(),
        };
        document.Snapshot(invoice);
        document.Apply(returnDate, yearId, reason, returned, totals, payments, limits);
        return document;
    }

    /// <summary>
    /// Replaces the draft's lines, figures and tenders (SR-R2..SR-R6): reason 3–500 characters; 1–50 whole <c>Piece</c> / <c>OrderPiece</c>
    /// lines of the invoice, each once; Σ tenders = total; <c>Credit</c> only for a named customer; refunds within total − invoice open; cash
    /// refunds within the invoice's refundable cash.
    /// </summary>
    public void Apply(
        DateOnly returnDate, Guid yearId, string reason, IReadOnlyList<SalesInvoiceLine> returned, ReturnTotals totals, IReadOnlyList<ReturnTenderValues> payments,
        ReturnLimits limits)
    {
        ArgumentNullException.ThrowIfNull(returned);
        ArgumentNullException.ThrowIfNull(totals);
        ArgumentNullException.ThrowIfNull(payments);
        ArgumentNullException.ThrowIfNull(limits);
        EnsureStatus(SalesReturnStatuses.Draft);
        var text = reason?.Trim() ?? string.Empty;
        if (text.Length is < ReasonMinLength or > ReasonMaxLength)
        {
            throw new DomainException(SalesReturnErrors.ReasonRequired, $"Enter the reason for the return ({ReasonMinLength} to {ReasonMaxLength} characters).");
        }

        RequireLines(returned);
        RequireTenders(totals.Total, payments, limits);
        ReturnDate = returnDate;
        YearId = yearId;
        Reason = text;
        SetTotals(totals);
        InvoiceOpen = limits.InvoiceOpen;
        lines.Clear();
        var no = 1;
        foreach (var line in returned)
        {
            lines.Add(SalesReturnLine.Create(Id, no++, line));
        }

        tenders.Clear();
        no = 1;
        foreach (var payment in payments)
        {
            tenders.Add(SalesReturnTender.Create(Id, no++, payment));
        }

        Refunded = payments.Where(p => p.Mode != ReturnTenderModes.Credit).Sum(p => p.Amount);
        Credit = payments.Where(p => p.Mode == ReturnTenderModes.Credit).Sum(p => p.Amount);
    }

    /// <summary>The re-check at <i>Post</i> and at the approval: the stored tenders against the invoice's limits now (SR-R4, SR-R6).</summary>
    public void Recheck(ReturnLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        RequireTenders(Total, tenders.Select(t => new ReturnTenderValues(t.Mode, t.Amount, null, t.Reference)).ToList(), limits, accountsChecked: true);
        InvoiceOpen = limits.InvoiceOpen;
    }

    /// <summary>Submitted to Workflow (no rule → approved at once by Workflow), dated the day of <i>Post</i> (SR-R1: re-checked against that day).</summary>
    public void Submit(Guid submissionId, DateOnly returnDate, Guid yearId, string by, DateTimeOffset at)
    {
        EnsureStatus(SalesReturnStatuses.Draft);
        Redate(returnDate, yearId);
        Status = SalesReturnStatuses.Submitted;
        ApprovalSubmissionId = submissionId;
        RejectionReason = null;
        SubmittedAt = at;
        SubmittedBy = by;
    }

    /// <summary>
    /// Numbered and posted after the approval, dated the posting day (SR-R1: the credit note date is the day it is issued, re-checked against the
    /// window and the open period); lines and tenders freeze; stock and accounting answers follow.
    /// </summary>
    public void Post(string number, DateOnly returnDate, Guid yearId, decimal invoiceOpen, string by, DateTimeOffset at)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        EnsureStatus(SalesReturnStatuses.Submitted);
        Redate(returnDate, yearId);
        Number = number;
        Status = SalesReturnStatuses.Posted;
        InvoiceOpen = invoiceOpen;
        PostedAt = at;
        PostedBy = by;
        StockStatus = SalesReturnStockStatuses.Pending;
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

    private void Redate(DateOnly returnDate, Guid yearId)
    {
        ReturnDate = returnDate;
        YearId = yearId;
    }

    /// <summary>Workflow rejected it or the re-check at the approval failed: <c>Rejected</c> (final); its lines are free for another return.</summary>
    public void Reject(string reason)
    {
        EnsureStatus(SalesReturnStatuses.Submitted);
        Status = SalesReturnStatuses.Rejected;
        RejectionReason = Cut(reason, ReasonMaxLength) ?? "Rejected in the approval workflow.";
        Release();
    }

    public void Cancel(string by, DateTimeOffset at)
    {
        EnsureStatus(SalesReturnStatuses.Draft);
        Status = SalesReturnStatuses.Cancelled;
        CancelledAt = at;
        CancelledBy = by;
        Release();
    }

    /// <summary>Inventory took the pieces back (<c>StockSaleReturnRecordedV1</c>): stock document number and the cost per line (set once).</summary>
    public bool StockReturned(string documentNumber, IReadOnlyDictionary<Guid, decimal> costs)
    {
        ArgumentNullException.ThrowIfNull(costs);
        if (Status != SalesReturnStatuses.Posted || StockStatus == SalesReturnStockStatuses.Returned)
        {
            return false;
        }

        StockStatus = SalesReturnStockStatuses.Returned;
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

    /// <summary>Inventory refused the sale return (<c>StockSaleReturnRefusedV1</c>): <i>Retry stock</i>.</summary>
    public bool StockRefused(string reasonCode, string message)
    {
        if (Status != SalesReturnStatuses.Posted || StockStatus == SalesReturnStockStatuses.Returned)
        {
            return false;
        }

        StockStatus = SalesReturnStockStatuses.Failed;
        StockMessage = Cut($"{reasonCode}: {message}", MessageMaxLength);
        return true;
    }

    /// <summary><i>Retry stock</i> after a refusal.</summary>
    public void RetryStock()
    {
        if (Status != SalesReturnStatuses.Posted || StockStatus != SalesReturnStockStatuses.Failed)
        {
            throw new DomainException(SalesReturnErrors.StockNotFailed, $"The stock return is {StockStatus}; only a failed one is retried.");
        }

        StockStatus = SalesReturnStockStatuses.Pending;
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
            throw new DomainException(SalesErrors.StatusInvalid, $"The sales return is {Status}; this needs {string.Join(" or ", statuses)}.");
        }
    }

    internal static string? Cut(string? value, int max)
    {
        var text = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        return text is null || text.Length <= max ? text : text[..max];
    }

    private static void RequireLines(IReadOnlyList<SalesInvoiceLine> returned)
    {
        if (returned.Count is 0 or > MaxLines || returned.Select(l => l.Id).Distinct().Count() != returned.Count)
        {
            throw new DomainException(SalesReturnErrors.LineInvalid, $"A return takes back 1 to {MaxLines} lines of the invoice, each once.");
        }

        if (returned.FirstOrDefault(l => l.Kind is not (InvoiceLineKinds.Piece or InvoiceLineKinds.OrderPiece) || l.PieceId is null) is { } service)
        {
            throw new DomainException(SalesReturnErrors.LineInvalid, $"Line {service.LineNo} ({service.Description}) is a service line; only pieces are returned.");
        }
    }

    private void RequireTenders(decimal total, IReadOnlyList<ReturnTenderValues> payments, ReturnLimits limits, bool accountsChecked = false)
    {
        if (payments.Count is 0 or > MaxTenders || payments.Any(p => p.Amount <= 0m || decimal.Round(p.Amount, 2) != p.Amount || !ReturnTenderModes.All.Contains(p.Mode)))
        {
            throw new DomainException(SalesReturnErrors.TenderMismatch, $"Settle the credit note with 1 to {MaxTenders} refunds or credit, each above zero (2 decimals).");
        }

        var settled = payments.Sum(p => p.Amount);
        if (settled != total)
        {
            throw new DomainException(SalesReturnErrors.TenderMismatch, $"The refunds and credit ({settled:0.00}) must add up to the credit note total ({total:0.00}).");
        }

        if (IsWalkIn && payments.Any(p => p.Mode == ReturnTenderModes.Credit))
        {
            throw new DomainException(SalesReturnErrors.CreditInvalid, "A walk-in customer's return is refunded in full; credit is left only for named customers.");
        }

        if (!accountsChecked)
        {
            RequireAccounts(payments);
        }

        var refunds = payments.Where(p => p.Mode != ReturnTenderModes.Credit).Sum(p => p.Amount);
        var refundable = Math.Max(0m, total - limits.InvoiceOpen);
        if (refunds > refundable)
        {
            throw new DomainException(SalesReturnErrors.RefundExceeds,
                $"The invoice still has {limits.InvoiceOpen:0.00} open; the credit note settles it first, so at most {refundable:0.00} can be refunded.");
        }

        var cash = payments.Where(p => p.Mode == AdvanceModes.Cash).Sum(p => p.Amount);
        if (cash > limits.CashRefundable)
        {
            throw new DomainException(SalesReturnErrors.CashRefundExceeds,
                $"At most {limits.CashRefundable:0.00} can be refunded in cash (the cash paid on the invoice, less earlier cash refunds).");
        }
    }

    private static void RequireAccounts(IReadOnlyList<ReturnTenderValues> payments)
    {
        foreach (var p in payments.Where(p => p.Mode != ReturnTenderModes.Credit))
        {
            var account = p.Account ?? throw new DomainException(SalesReturnErrors.AccountInvalid, $"{p.Mode} refund: choose the bank or cash account.");
            if (string.Equals(account.Kind, "Cash", StringComparison.Ordinal) != (p.Mode == AdvanceModes.Cash))
            {
                throw new DomainException(SalesReturnErrors.AccountInvalid, p.Mode == AdvanceModes.Cash ? "Cash is refunded from a cash account." : $"{p.Mode} is refunded from a bank account.");
            }
        }
    }

    private void Snapshot(SalesInvoice invoice)
    {
        OrganizationUnitId = invoice.OrganizationUnitId;
        InvoiceId = invoice.Id;
        InvoiceNumber = invoice.Number ?? throw new DomainException(SalesReturnErrors.InvoiceInvalid, "Only a posted invoice is returned.");
        InvoiceDate = invoice.InvoiceDate;
        CustomerId = invoice.CustomerId;
        CustomerName = invoice.CustomerName;
        CustomerCode = invoice.CustomerCode;
        IsWalkIn = invoice.IsWalkIn;
        WalkInName = invoice.WalkInName;
        WalkInMobile = invoice.WalkInMobile;
        CustomerGstin = invoice.CustomerGstin;
        CustomerStateCode = invoice.CustomerStateCode;
    }

    private void SetTotals(ReturnTotals totals)
    {
        MetalValue = totals.MetalValue;
        ValueAddition = totals.ValueAddition;
        Making = totals.Making;
        Discount = totals.Discount;
        Stones = totals.Stones;
        Hallmarking = totals.Hallmarking;
        Taxable = totals.Taxable;
        Cgst = totals.Cgst;
        Sgst = totals.Sgst;
        Utgst = totals.Utgst;
        Igst = totals.Igst;
        Cess = totals.Cess;
        RoundOff = totals.RoundOff;
        Total = totals.Total;
    }

    private void Release()
    {
        foreach (var line in lines)
        {
            line.Release();
        }
    }
}

/// <summary>A returned invoice line: the piece and the invoice line's figures (copied, never re-priced); frozen once posted except its cost (set once).</summary>
public sealed class SalesReturnLine
{
    private SalesReturnLine()
    {
    }

    public Guid Id { get; private set; }

    public Guid ReturnId { get; private set; }

    public int LineNo { get; private set; }

    public Guid InvoiceLineId { get; private set; }

    public int InvoiceLineNo { get; private set; }

    public Guid PieceId { get; private set; }

    public string TagNo { get; private set; } = string.Empty;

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

    public decimal MetalValue { get; private set; }

    public decimal ValueAddition { get; private set; }

    public decimal Making { get; private set; }

    public decimal Discount { get; private set; }

    public decimal Stones { get; private set; }

    public decimal Hallmarking { get; private set; }

    public decimal Taxable { get; private set; }

    public decimal Tax { get; private set; }

    public string? HsnCode { get; private set; }

    /// <summary>The piece's cost taken back by Inventory (shown only with <c>inventory.cost.view</c>).</summary>
    public decimal? Cost { get; private set; }

    /// <summary>The line holds its invoice line (unique among active lines) while the return is Draft / Submitted / Posted.</summary>
    public bool IsActive { get; private set; }

    public bool IsPosted { get; private set; }

    internal static SalesReturnLine Create(Guid returnId, int lineNo, SalesInvoiceLine l) => new()
    {
        Id = Guid.CreateVersion7(),
        ReturnId = returnId,
        LineNo = lineNo,
        InvoiceLineId = l.Id,
        InvoiceLineNo = l.LineNo,
        PieceId = l.PieceId!.Value,
        TagNo = l.TagNo ?? string.Empty,
        Huid = l.Huid,
        Description = l.Description,
        CategoryId = l.CategoryId,
        CategoryCode = l.CategoryCode,
        PurityId = l.PurityId,
        PurityCode = l.PurityCode,
        PurityPercent = l.PurityPercent,
        GrossWeight = l.GrossWeight,
        StoneWeight = l.StoneWeight,
        NetWeight = l.NetWeight,
        FineWeight = l.FineWeight,
        MetalValue = l.MetalValue,
        ValueAddition = l.ValueAddition,
        Making = l.Making,
        Discount = l.Discount,
        Stones = l.Stones,
        Hallmarking = l.Hallmarking,
        Taxable = l.Taxable,
        Tax = l.Tax,
        HsnCode = l.HsnCode,
        IsActive = true,
    };

    internal void MarkPosted() => IsPosted = true;

    internal void Release() => IsActive = false;

    internal void SetCost(decimal cost) => Cost ??= cost;
}

/// <summary>A settlement of a credit note: a refund (money mode with its account) or <c>Credit</c> left open; frozen once posted.</summary>
public sealed class SalesReturnTender
{
    public const int ReferenceMaxLength = 60;

    private SalesReturnTender()
    {
    }

    public Guid Id { get; private set; }

    public Guid ReturnId { get; private set; }

    public int LineNo { get; private set; }

    public string Mode { get; private set; } = ReturnTenderModes.Credit;

    public decimal Amount { get; private set; }

    public Guid? BankAccountId { get; private set; }

    public string? BankAccountName { get; private set; }

    public string? BankAccountKind { get; private set; }

    public string? Reference { get; private set; }

    public bool IsPosted { get; private set; }

    internal static SalesReturnTender Create(Guid returnId, int lineNo, ReturnTenderValues v) => new()
    {
        Id = Guid.CreateVersion7(),
        ReturnId = returnId,
        LineNo = lineNo,
        Mode = v.Mode,
        Amount = v.Amount,
        BankAccountId = v.Mode == ReturnTenderModes.Credit ? null : v.Account?.Id,
        BankAccountName = v.Mode == ReturnTenderModes.Credit ? null : SalesReturn.Cut(v.Account?.Name, 200),
        BankAccountKind = v.Mode == ReturnTenderModes.Credit ? null : v.Account?.Kind,
        Reference = SalesReturn.Cut(v.Reference, ReferenceMaxLength),
    };

    internal void MarkPosted() => IsPosted = true;
}
