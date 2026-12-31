using Nexora.BuildingBlocks.Domain;

namespace Nexora.Sales.Domain.Orders;

/// <summary>State of the job order Purchasing makes for a custom order with a karigar (SalesOrders.md §3).</summary>
public static class SalesJobOrderStatuses
{
    public const string NotRequired = "NotRequired";
    public const string Pending = "Pending";
    public const string Created = "Created";
    public const string Open = "Open";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";
    public const string Failed = "Failed";

    public static IReadOnlyList<string> All { get; } = [NotRequired, Pending, Created, Open, Completed, Cancelled, Failed];

    /// <summary>Answers only move the state forwards (a redelivered or late answer never moves it back).</summary>
    public static int Rank(string status) => status switch
    {
        Pending or Failed => 1,
        Created => 2,
        Open => 3,
        Completed => 4,
        Cancelled => 5,
        _ => 0,
    };
}

/// <summary>Accounting state of an advance receipt or of a cancellation (Accounting Engine answers).</summary>
public static class SalesAccountingStatuses
{
    public const string NotRequired = "NotRequired";
    public const string Pending = "Pending";
    public const string Posted = "Posted";
    public const string Failed = "Failed";
}

/// <summary>How an advance is received or refunded (SO-R11).</summary>
public static class AdvanceModes
{
    public const string Cash = "Cash";
    public const string Card = "Card";
    public const string Upi = "Upi";
    public const string BankTransfer = "BankTransfer";
    public const string Cheque = "Cheque";

    public static IReadOnlyList<string> All { get; } = [Cash, Card, Upi, BankTransfer, Cheque];
}

/// <summary>A document whose accounting event the Engine answers (posted with a journal, or failed with a reason).</summary>
public interface IAccountingAnswered
{
    void AccountingCompleted(Guid journalId, string journalNumber);

    void AccountingFailed(string reasonCode, string message);
}

/// <summary>The bank or cash account an advance is received into or refunded from (Engine bank accounts).</summary>
public sealed record BankAccountRef(Guid Id, string Name, string Kind);

/// <summary>
/// A booking advance received on a confirmed order (SalesOrders.md §2.2 step 5): numbered <c>AR/…</c> and posted at once through
/// <c>CUSTOMER_ADVANCE_RECEIVED</c>; the Engine's advance open item has the AR number as its reference. Insert-only apart from the
/// accounting answer (DB guard).
/// </summary>
public sealed class SalesOrderAdvance : IAccountingAnswered
{
    public const int ReferenceMaxLength = 60;
    public const int MessageMaxLength = 500;

    private SalesOrderAdvance()
    {
    }

    public Guid Id { get; private set; }

    public Guid OrderId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid OrganizationUnitId { get; private set; }

    public string Number { get; private set; } = string.Empty;

    public DateOnly AdvanceDate { get; private set; }

    public Guid YearId { get; private set; }

    public string Mode { get; private set; } = AdvanceModes.Cash;

    public Guid BankAccountId { get; private set; }

    public string BankAccountName { get; private set; } = string.Empty;

    public string BankAccountKind { get; private set; } = string.Empty;

    public decimal Amount { get; private set; }

    public string? Reference { get; private set; }

    public string AccountingStatus { get; private set; } = SalesAccountingStatuses.Pending;

    public Guid? JournalId { get; private set; }

    public string? JournalNumber { get; private set; }

    public string? AccountingMessage { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public string? CreatedBy { get; private set; }

    /// <summary>C9b (SI-12): the part adjusted on posted sales invoices (only increases, never above the amount; DB guard).</summary>
    public decimal AdjustedAmount { get; private set; }

    internal void Adjust(decimal amount)
    {
        if (amount <= 0m || decimal.Round(amount, 2) != amount || amount > Remaining)
        {
            throw new DomainException(SalesErrors.AdvanceInvalid, $"Advance {Number}: {Amount - AdjustedAmount:0.00} can still be adjusted.");
        }

        AdjustedAmount += amount;
    }

    /// <summary>C10a (RF-R4): the part paid back to the customer by customer refunds (only increases; adjusted + refunded never above the amount; DB guard).</summary>
    public decimal RefundedAmount { get; private set; }

    /// <summary>What is still held: the amount less the parts adjusted on invoices and refunded.</summary>
    public decimal Remaining => Amount - AdjustedAmount - RefundedAmount;

    internal void Refund(decimal amount)
    {
        if (amount <= 0m || decimal.Round(amount, 2) != amount || amount > Remaining)
        {
            throw new DomainException(SalesErrors.AdvanceInvalid, $"Advance {Number}: {Remaining:0.00} can still be refunded.");
        }

        RefundedAmount += amount;
    }

    internal static SalesOrderAdvance Create(
        SalesOrder order, string number, DateOnly date, Guid yearId, string mode, BankAccountRef account, decimal amount, string? reference, string by, DateTimeOffset at)
    {
        if (amount <= 0m || decimal.Round(amount, 2) != amount)
        {
            throw new DomainException(SalesErrors.AdvanceInvalid, "The advance is above zero, 2 decimals.");
        }

        if (!AdvanceModes.All.Contains(mode))
        {
            throw new DomainException(SalesErrors.AdvanceInvalid, "The mode is Cash, Card, Upi, BankTransfer or Cheque.");
        }

        RequireAccount(mode, account);
        return new SalesOrderAdvance
        {
            Id = Guid.CreateVersion7(),
            OrderId = order.Id,
            OrganizationId = order.OrganizationId,
            OrganizationUnitId = order.OrganizationUnitId,
            Number = number,
            AdvanceDate = date,
            YearId = yearId,
            Mode = mode,
            BankAccountId = account.Id,
            BankAccountName = account.Name,
            BankAccountKind = account.Kind,
            Amount = amount,
            Reference = SalesOrder.Cut(reference, ReferenceMaxLength),
            CreatedAt = at,
            CreatedBy = by,
        };
    }

    /// <summary>A Cash mode needs a cash account, the others a bank account (SO-R11, 400 <c>sales.advance.account_invalid</c>).</summary>
    public static void RequireAccount(string mode, BankAccountRef account)
    {
        ArgumentNullException.ThrowIfNull(account);
        var cash = string.Equals(account.Kind, "Cash", StringComparison.Ordinal);
        if (cash != (mode == AdvanceModes.Cash))
        {
            throw new DomainException(SalesErrors.AdvanceAccountInvalid, mode == AdvanceModes.Cash ? "Cash goes to a cash account." : $"{mode} goes to a bank account.");
        }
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
        AccountingMessage = SalesOrder.Cut($"{reasonCode}: {message}", MessageMaxLength);
    }
}

/// <summary>
/// An accounting event Sales published (an advance's <c>CUSTOMER_ADVANCE_RECEIVED</c> or an order's <c>SALES_ORDER_CANCELLED</c>): the
/// Engine answers by <c>SourceEventId</c> = <see cref="EventId"/>.
/// </summary>
public sealed class SalesAccountingEvent : IOrganizationScoped
{
    public const string AdvanceEventCode = "CUSTOMER_ADVANCE_RECEIVED";
    public const string CancellationEventCode = "SALES_ORDER_CANCELLED";
    public const string InvoiceEventCode = "SALES_TAX_INVOICE_POSTED";
    public const string ReceiptEventCode = "CUSTOMER_RECEIPT_RECEIVED";
    public const string RefundEventCode = "CUSTOMER_REFUND_PAID";
    public const string ReturnEventCode = "SALES_RETURN_POSTED";
    public const string OldGoldEventCode = "OLD_GOLD_RECEIVED";
    public const string OldGoldReturnEventCode = "OLD_GOLD_BALANCE_RETURNED";

    private SalesAccountingEvent()
    {
    }

    public Guid EventId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid? AdvanceId { get; private set; }

    public Guid? OrderId { get; private set; }

    /// <summary>C9: the posted sales invoice of a <c>SALES_TAX_INVOICE_POSTED</c> event.</summary>
    public Guid? InvoiceId { get; private set; }

    /// <summary>C10a: the posted customer receipt of a <c>CUSTOMER_RECEIPT_RECEIVED</c> event.</summary>
    public Guid? ReceiptId { get; private set; }

    /// <summary>C10a: the posted customer refund of a <c>CUSTOMER_REFUND_PAID</c> event.</summary>
    public Guid? RefundId { get; private set; }

    /// <summary>C10b: the posted sales return (credit note) of a <c>SALES_RETURN_POSTED</c> event.</summary>
    public Guid? ReturnId { get; private set; }

    /// <summary>C14a: the posted old-gold receipt of an <c>OLD_GOLD_RECEIVED</c> event.</summary>
    public Guid? OldGoldReceiptId { get; private set; }

    /// <summary>C14b: the posted old-gold balance return of an <c>OLD_GOLD_BALANCE_RETURNED</c> event.</summary>
    public Guid? OldGoldReturnId { get; private set; }

    public string EventCode { get; private set; } = string.Empty;

    public string Status { get; private set; } = SalesAccountingStatuses.Pending;

    public Guid? JournalId { get; private set; }

    public string? JournalNumber { get; private set; }

    public string? ReasonCode { get; private set; }

    public string? Message { get; private set; }

    public DateTimeOffset PublishedAt { get; private set; }

    public DateTimeOffset? AnsweredAt { get; private set; }

    public static SalesAccountingEvent ForAdvance(Guid eventId, SalesOrderAdvance advance, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(advance);
        return new SalesAccountingEvent { EventId = eventId, OrganizationId = advance.OrganizationId, AdvanceId = advance.Id, EventCode = AdvanceEventCode, PublishedAt = at };
    }

    public static SalesAccountingEvent ForCancellation(Guid eventId, SalesOrder order, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(order);
        return new SalesAccountingEvent { EventId = eventId, OrganizationId = order.OrganizationId, OrderId = order.Id, EventCode = CancellationEventCode, PublishedAt = at };
    }

    public static SalesAccountingEvent ForInvoice(Guid eventId, Guid organizationId, Guid invoiceId, DateTimeOffset at) =>
        new() { EventId = eventId, OrganizationId = organizationId, InvoiceId = invoiceId, EventCode = InvoiceEventCode, PublishedAt = at };

    public static SalesAccountingEvent ForReceipt(Guid eventId, Guid organizationId, Guid receiptId, DateTimeOffset at) =>
        new() { EventId = eventId, OrganizationId = organizationId, ReceiptId = receiptId, EventCode = ReceiptEventCode, PublishedAt = at };

    public static SalesAccountingEvent ForRefund(Guid eventId, Guid organizationId, Guid refundId, DateTimeOffset at) =>
        new() { EventId = eventId, OrganizationId = organizationId, RefundId = refundId, EventCode = RefundEventCode, PublishedAt = at };

    public static SalesAccountingEvent ForReturn(Guid eventId, Guid organizationId, Guid returnId, DateTimeOffset at) =>
        new() { EventId = eventId, OrganizationId = organizationId, ReturnId = returnId, EventCode = ReturnEventCode, PublishedAt = at };

    public static SalesAccountingEvent ForOldGold(Guid eventId, Guid organizationId, Guid receiptId, DateTimeOffset at) =>
        new() { EventId = eventId, OrganizationId = organizationId, OldGoldReceiptId = receiptId, EventCode = OldGoldEventCode, PublishedAt = at };

    public static SalesAccountingEvent ForOldGoldReturn(Guid eventId, Guid organizationId, Guid returnId, DateTimeOffset at) =>
        new() { EventId = eventId, OrganizationId = organizationId, OldGoldReturnId = returnId, EventCode = OldGoldReturnEventCode, PublishedAt = at };

    public void Completed(Guid journalId, string journalNumber, DateTimeOffset at)
    {
        Status = SalesAccountingStatuses.Posted;
        JournalId = journalId;
        JournalNumber = journalNumber;
        ReasonCode = null;
        Message = null;
        AnsweredAt = at;
    }

    public void Failed(string reasonCode, string message, DateTimeOffset at)
    {
        if (Status == SalesAccountingStatuses.Posted)
        {
            return;
        }

        ArgumentNullException.ThrowIfNull(reasonCode);
        Status = SalesAccountingStatuses.Failed;
        ReasonCode = reasonCode.Length <= 60 ? reasonCode : reasonCode[..60];
        Message = SalesOrder.Cut(message, SalesOrderAdvance.MessageMaxLength);
        AnsweredAt = at;
    }
}
