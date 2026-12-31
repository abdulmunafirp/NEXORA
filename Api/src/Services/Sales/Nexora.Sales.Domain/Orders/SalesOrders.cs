using Nexora.BuildingBlocks.Domain;
using Nexora.Sales.Domain.Pricing;

namespace Nexora.Sales.Domain.Orders;

/// <summary>Status of a sales order (SalesOrders.md §2.2). C9 adds <c>Invoiced</c> and <c>Closed</c>.</summary>
public static class SalesOrderStatuses
{
    public const string Draft = "Draft";
    public const string Confirmed = "Confirmed";
    public const string InProduction = "InProduction";
    public const string Ready = "Ready";
    public const string CancelPending = "CancelPending";
    public const string Cancelled = "Cancelled";

    /// <summary>C9b (M17): some lines invoiced; <see cref="Invoiced"/> once all are – an invoiced order is final (no <c>Closed</c>).</summary>
    public const string PartlyInvoiced = "PartlyInvoiced";

    public const string Invoiced = "Invoiced";

    public static IReadOnlyList<string> All { get; } = [Draft, Confirmed, InProduction, Ready, CancelPending, Cancelled, PartlyInvoiced, Invoiced];
}

/// <summary>Order types (P4-Q10, L3): Custom and Repair in C8a, Stock Reservation in C8b.</summary>
public static class SalesOrderTypes
{
    public const string Custom = "Custom";
    public const string StockReservation = "StockReservation";
    public const string Repair = "Repair";

    public static IReadOnlyList<string> All { get; } = [Custom, StockReservation, Repair];
}

/// <summary>Gold rate option of an order (client screen: Rate-Fixed / Unfixed; repairs have none).</summary>
public static class RateOptions
{
    public const string Fixed = "Fixed";
    public const string Unfixed = "Unfixed";
    public const string NotApplicable = "NotApplicable";

    public static IReadOnlyList<string> All { get; } = [Fixed, Unfixed, NotApplicable];
}

/// <summary>Error codes of sales orders and the price engine (SalesOrders.md §1.4, §2.3).</summary>
public static class SalesErrors
{
    public const string UnitInvalid = "sales.unit_invalid";
    public const string CustomerInvalid = "sales.customer_invalid";
    public const string KarigarInvalid = "sales.karigar_invalid";
    public const string DatesInvalid = "sales.order.dates_invalid";
    public const string LockDate = "sales.order.lock_date";
    public const string TypeInvalid = "sales.order.type_invalid";
    public const string LineInvalid = "sales.order.line_invalid";
    public const string LineHasPhotos = "sales.order.line_has_photos";
    public const string PricingOverrideDenied = "sales.pricing_override_denied";
    public const string StatusInvalid = "sales.status_invalid";
    public const string RateMissing = "rate.missing";
    public const string TaxCodeMissing = "tax.code_missing";
    public const string PeriodNotFound = "period.not_found";
    public const string PeriodNotOpen = "period.not_open";
    public const string PartyInactive = "party.inactive";
    public const string AdvanceInvalid = "sales.advance.invalid";
    public const string AdvanceAccountInvalid = "sales.advance.account_invalid";
    public const string CancelSplitInvalid = "sales.order.cancel_split_invalid";
    public const string PieceReserved = "stock.piece_reserved";
    public const string JobOrderNotFailed = "sales.order.job_order_not_failed";
    public const string OrderLineInvoiced = "sales.invoice.order_line_invoiced";
}

/// <summary>Category kinds the order lines use (Inventory master values).</summary>
public static class CategoryKinds
{
    public const string Jewellery = "Jewellery";
    public const string Metal = "Metal";
    public const string Service = "Service";
}

/// <summary>The customer of an order at the last save (Party service).</summary>
public sealed record CustomerSnapshot(Guid Id, string Name, string Code, string? Gstin, string? StateCode, string? RegistrationType);

/// <summary>The karigar assigned to a custom order (Party supplier of type JobWorker).</summary>
public sealed record KarigarRef(Guid Id, string Name, string Code);

/// <summary>The header of an order as saved.</summary>
public sealed record SalesOrderHeader(
    Guid UnitId, CustomerSnapshot Customer, string OrderType, DateOnly BookingDate, DateOnly PromisedDate, Guid YearId, KarigarRef? Karigar, string RateOption, string? Note);

/// <summary>A line as computed by the save: category facts from Inventory, the pricing values and their defaults.</summary>
public sealed record SalesOrderLineValues(
    Guid? Id, string Description, Guid CategoryId, string CategoryCode, string CategoryKind, Guid? MetalId, Guid? PurityId, string? PurityCode, decimal? PurityPercent,
    decimal? EstGrossWeight, decimal? EstNetWeight, int Pieces, string? MakingBasis, decimal? MakingValue, decimal? DefaultMakingValue, decimal? WastagePercent,
    decimal? DefaultWastagePercent, decimal HallmarkCharge, string? StoneDetails, decimal EstStoneValue, decimal? ServiceCharge, string? CustomerPiece, string? DesignRef,
    string? HsnCode, Guid? TaxCodeId, Guid? PieceId = null, string? TagNo = null)
{
    public bool IsService => CategoryKind == CategoryKinds.Service;

    public bool PricingOverridden => MakingValue != DefaultMakingValue || WastagePercent != DefaultWastagePercent;
}

/// <summary>The estimate of one line: the rate used, the price components and the line's tax.</summary>
public sealed record LineEstimate(int LineNo, decimal? RatePerGram, PriceLineResult Price, Guid? TaxCodeId, string? TaxCode, decimal Tax);

/// <summary>The estimate of the order (price engine + tax).</summary>
public sealed record OrderEstimate(
    decimal Taxable, decimal Tax, decimal Total, decimal SuggestedAdvance, bool InterState, IReadOnlyList<Guid> RateVersionIds, IReadOnlyList<LineEstimate> Lines);

/// <summary>A rate locked in Inventory for one purity of the order (P4-Q9).</summary>
public sealed record RateLockValues(
    Guid PurityId, Guid MetalId, Guid LockId, Guid RateId, decimal RatePerGram, DateTimeOffset LockedAt, decimal EstNetWeight, decimal TolerancePercent);

/// <summary>
/// A sales order (SalesOrders.md §2): a draft is changed freely; confirming numbers it (<c>SO/…</c>), records the rate locks of a rate-fixed
/// order and freezes lines, customer, type and rate option. Promised delivery, notes and design photos stay editable; <c>Ready</c> by hand
/// for orders without a job order. Line ids are stable across draft saves because design photos are attached to lines (L15).
/// </summary>
public sealed class SalesOrder : AuditableAggregateRoot<Guid>, IUnitScoped, IAccountingAnswered
{
    public const int MaxLines = 50;
    public const int NoteMaxLength = 500;
    public const int DescriptionMaxLength = 200;
    public const int StoneDetailsMaxLength = 300;
    public const int CustomerPieceMaxLength = 300;
    public const int DesignRefMaxLength = 40;
    public const int ReasonMaxLength = 300;

    private readonly List<SalesOrderLine> lines = [];
    private readonly List<SalesOrderRateLock> rateLocks = [];
    private readonly List<SalesOrderAdvance> advances = [];

    private SalesOrder()
    {
    }

    public Guid OrganizationId { get; private set; }

    public Guid OrganizationUnitId { get; private set; }

    public Guid CustomerId { get; private set; }

    public string CustomerName { get; private set; } = string.Empty;

    public string CustomerCode { get; private set; } = string.Empty;

    public string? CustomerGstin { get; private set; }

    public string? CustomerStateCode { get; private set; }

    public string? CustomerRegistrationType { get; private set; }

    public string OrderType { get; private set; } = SalesOrderTypes.Custom;

    public DateOnly BookingDate { get; private set; }

    public DateOnly PromisedDate { get; private set; }

    public Guid YearId { get; private set; }

    public Guid? KarigarId { get; private set; }

    public string? KarigarName { get; private set; }

    public string? KarigarCode { get; private set; }

    public string RateOption { get; private set; } = RateOptions.Unfixed;

    public string? Number { get; private set; }

    public string DraftRef { get; private set; } = string.Empty;

    public string Status { get; private set; } = SalesOrderStatuses.Draft;

    public decimal EstTaxable { get; private set; }

    public decimal EstTax { get; private set; }

    public decimal EstTotal { get; private set; }

    public decimal SuggestedAdvance { get; private set; }

    public bool InterState { get; private set; }

    public Guid[] RateVersionIds { get; private set; } = [];

    public string? Note { get; private set; }

    public DateTimeOffset? ConfirmedAt { get; private set; }

    public string? ConfirmedBy { get; private set; }

    public DateTimeOffset? ReadyAt { get; private set; }

    public string? ReadyBy { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    public string? CancelledBy { get; private set; }

    public string? CancelReason { get; private set; }

    /// <summary>Σ posted advances − what a cancellation settled (C8b).</summary>
    public decimal AdvanceHeld { get; private set; }

    public string JobOrderStatus { get; private set; } = SalesJobOrderStatuses.NotRequired;

    public Guid? JobOrderId { get; private set; }

    public string? JobOrderNumber { get; private set; }

    public string? JobOrderMessage { get; private set; }

    public decimal RefundAmount { get; private set; }

    public decimal ForfeitAmount { get; private set; }

    public string? RefundMode { get; private set; }

    public Guid? RefundBankAccountId { get; private set; }

    public string? RefundBankAccountName { get; private set; }

    public string? PreviousStatus { get; private set; }

    public Guid? ApprovalSubmissionId { get; private set; }

    public string? RejectionReason { get; private set; }

    /// <summary>Accounting of the cancellation (<c>SALES_ORDER_CANCELLED</c>); <c>NotRequired</c> without advance.</summary>
    public string AccountingStatus { get; private set; } = SalesAccountingStatuses.NotRequired;

    public Guid? JournalId { get; private set; }

    public string? JournalNumber { get; private set; }

    public string? AccountingMessage { get; private set; }

    public uint RowVersion { get; private set; }

    /// <summary>
    /// C12a (OperationalReports.md §1.3, R9): change counter of a confirmed order, raised by every change that the Reporting order book shows;
    /// the projection keeps the highest version of <c>SalesOrderSnapshotV1</c>.
    /// </summary>
    public long SnapshotVersion { get; private set; }

    public IReadOnlyList<SalesOrderLine> Lines => lines;

    public IReadOnlyList<SalesOrderRateLock> RateLocks => rateLocks;

    public IReadOnlyList<SalesOrderAdvance> Advances => advances;

    /// <summary>A custom order with a karigar gets a job order from Purchasing (L20).</summary>
    public bool NeedsJobOrder => OrderType == SalesOrderTypes.Custom && KarigarId is not null;

    /// <summary>Confirmed, not yet invoiced or cancelled: advances, schedule and cancellation apply.</summary>
    public bool IsOpenConfirmed => Status is SalesOrderStatuses.Confirmed or SalesOrderStatuses.InProduction or SalesOrderStatuses.Ready;

    public bool IsDraft => Status == SalesOrderStatuses.Draft;

    /// <summary>C9b (SI-R10): lines of an order in production, ready or partly invoiced are invoiced; cancelled or pending orders are not.</summary>
    public bool IsInvoiceable => Status is SalesOrderStatuses.InProduction or SalesOrderStatuses.Ready or SalesOrderStatuses.PartlyInvoiced;

    public static SalesOrder Draft(Guid organizationId, SalesOrderHeader header, IReadOnlyList<SalesOrderLineValues> values)
    {
        var id = Guid.CreateVersion7();
        var order = new SalesOrder { Id = id, OrganizationId = organizationId, DraftRef = "DRAFT-" + id.ToString("N")[^8..].ToUpperInvariant() };
        order.Apply(header, values);
        return order;
    }

    /// <summary>
    /// Replaces header and lines of a draft. A value with the id of an existing line changes that line (its photos stay); other values become
    /// new lines; lines not sent are removed, unless they carry design photos (409 <c>sales.order.line_has_photos</c>).
    /// </summary>
    public void Apply(SalesOrderHeader header, IReadOnlyList<SalesOrderLineValues> values)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(values);
        EnsureStatus(SalesOrderStatuses.Draft);
        CheckHeader(header);
        if (values.Count is 0 or > MaxLines)
        {
            throw new DomainException(SalesErrors.LineInvalid, $"An order has 1 to {MaxLines} lines.");
        }

        var kept = values.Where(v => v.Id is not null).Select(v => v.Id!.Value).ToHashSet();
        var removed = lines.Where(l => !kept.Contains(l.Id)).ToList();
        if (removed.FirstOrDefault(l => l.PhotoCount > 0) is { } withPhotos)
        {
            throw new DomainException(SalesErrors.LineHasPhotos, $"Line {withPhotos.LineNo} ({withPhotos.Description}) has design photos; remove the photos first.");
        }

        var byId = lines.ToDictionary(l => l.Id);
        var next = new List<SalesOrderLine>();
        var no = 1;
        foreach (var value in values)
        {
            SalesOrderLine.Check(no, value, header.OrderType);
            if (value.Id is { } lineId && byId.TryGetValue(lineId, out var existing))
            {
                existing.Set(no, value);
                next.Add(existing);
            }
            else
            {
                next.Add(SalesOrderLine.Create(Id, no, value));
            }

            no++;
        }

        foreach (var line in removed)
        {
            lines.Remove(line);
        }

        foreach (var line in next.Where(n => !lines.Contains(n)))
        {
            lines.Add(line);
        }

        OrganizationUnitId = header.UnitId;
        SetCustomer(header.Customer);
        OrderType = header.OrderType;
        BookingDate = header.BookingDate;
        PromisedDate = header.PromisedDate;
        YearId = header.YearId;
        KarigarId = header.Karigar?.Id;
        KarigarName = header.Karigar?.Name;
        KarigarCode = header.Karigar?.Code;
        RateOption = header.RateOption;
        Note = Cut(header.Note, NoteMaxLength);
    }

    /// <summary>The estimate of the last save (or of the confirmation at the locked rates).</summary>
    public void SetEstimate(OrderEstimate estimate)
    {
        ArgumentNullException.ThrowIfNull(estimate);
        if (Status == SalesOrderStatuses.Cancelled)
        {
            throw new DomainException(SalesErrors.StatusInvalid, "A cancelled order keeps its estimate.");
        }

        EstTaxable = estimate.Taxable;
        EstTax = estimate.Tax;
        EstTotal = estimate.Total;
        SuggestedAdvance = estimate.SuggestedAdvance;
        InterState = estimate.InterState;
        RateVersionIds = estimate.RateVersionIds.Distinct().ToArray();
        var byNo = estimate.Lines.ToDictionary(l => l.LineNo);
        foreach (var line in lines)
        {
            line.SetEstimate(byNo.GetValueOrDefault(line.LineNo));
        }
    }

    /// <summary>Numbered and confirmed: the customer is snapshotted again, the locks recorded, lines, type and rate option frozen.</summary>
    public void Confirm(string number, CustomerSnapshot customer, IReadOnlyList<RateLockValues> locks, string by, DateTimeOffset at)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        ArgumentNullException.ThrowIfNull(customer);
        ArgumentNullException.ThrowIfNull(locks);
        EnsureStatus(SalesOrderStatuses.Draft);
        if (RateOption == RateOptions.Fixed)
        {
            var needed = lines.Where(l => l.PurityId is not null).Select(l => l.PurityId!.Value).Distinct().Order().ToList();
            if (!needed.SequenceEqual(locks.Select(l => l.PurityId).Distinct().Order()))
            {
                throw new DomainException(SalesErrors.StatusInvalid, "A rate-fixed order needs one rate lock per karat of its lines.");
            }

            foreach (var value in locks)
            {
                var net = lines.Where(l => l.PurityId == value.PurityId).Sum(l => l.EstNetWeight ?? 0m);
                rateLocks.Add(SalesOrderRateLock.Create(Id, value with { EstNetWeight = net }));
            }
        }

        SetCustomer(customer);
        Number = number;
        Status = SalesOrderStatuses.Confirmed;
        JobOrderStatus = NeedsJobOrder ? SalesJobOrderStatuses.Pending : SalesJobOrderStatuses.NotRequired;
        ConfirmedAt = at;
        ConfirmedBy = by;
    }

    /// <summary>Promised delivery and notes of a confirmed order (SO-R8).</summary>
    public void Reschedule(DateOnly promisedDate, string? note)
    {
        EnsureStatus(SalesOrderStatuses.Confirmed, SalesOrderStatuses.InProduction, SalesOrderStatuses.Ready);
        if (promisedDate < BookingDate)
        {
            throw new DomainException(SalesErrors.DatesInvalid, "The promised delivery is on or after the booking date.");
        }

        PromisedDate = promisedDate;
        Note = Cut(note, NoteMaxLength);
    }

    /// <summary>Ready for delivery by hand (orders without a job order, L21).</summary>
    public void MarkReady(string by, DateTimeOffset at)
    {
        EnsureStatus(SalesOrderStatuses.Confirmed, SalesOrderStatuses.InProduction);
        Status = SalesOrderStatuses.Ready;
        ReadyAt = at;
        ReadyBy = by;
    }

    /// <summary>Cancels a draft (C8a; confirmed orders are cancelled with C8b).</summary>
    public void CancelDraft(string reason, string by, DateTimeOffset at)
    {
        EnsureStatus(SalesOrderStatuses.Draft);
        Status = SalesOrderStatuses.Cancelled;
        CancelReason = Cut(reason, ReasonMaxLength);
        CancelledAt = at;
        CancelledBy = by;
    }

    /// <summary>A design photo was attached to a line (Document service event; any status).</summary>
    public bool PhotoAdded(Guid lineId) => lines.FirstOrDefault(l => l.Id == lineId)?.AddPhoto() ?? false;

    public bool PhotoRemoved(Guid lineId) => lines.FirstOrDefault(l => l.Id == lineId)?.RemovePhoto() ?? false;

    /// <summary>A booking advance (C8b, SO-R11) on a confirmed, in-production or ready order; the amount is held until invoice or cancellation.</summary>
    public SalesOrderAdvance ReceiveAdvance(
        string number, DateOnly date, Guid yearId, string mode, BankAccountRef account, decimal amount, string? reference, string by, DateTimeOffset at)
    {
        EnsureStatus(SalesOrderStatuses.Confirmed, SalesOrderStatuses.InProduction, SalesOrderStatuses.Ready);
        var advance = SalesOrderAdvance.Create(this, number, date, yearId, mode, account, amount, reference, by, at);
        advances.Add(advance);
        AdvanceHeld += amount;
        return advance;
    }

    /// <summary>
    /// C9b: lines of the order invoiced on a posted invoice (each once, SI-R10); the rate locks consumed by the locked weight of each karat; the
    /// order becomes <c>PartlyInvoiced</c>, or <c>Invoiced</c> when every line is.
    /// </summary>
    public void Invoiced(IReadOnlyCollection<Guid> lineIds, IReadOnlyDictionary<Guid, decimal> lockedWeights, Guid invoiceId, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(lineIds);
        ArgumentNullException.ThrowIfNull(lockedWeights);
        if (!IsInvoiceable)
        {
            throw new DomainException(SalesErrors.StatusInvalid, $"The order is {Status}; only orders in production, ready or partly invoiced are invoiced.");
        }

        foreach (var id in lineIds)
        {
            var line = lines.FirstOrDefault(l => l.Id == id) ?? throw new DomainException(SalesErrors.LineInvalid, "The line is not on the order.");
            line.MarkInvoiced(invoiceId, at);
        }

        foreach (var (purityId, weight) in lockedWeights)
        {
            var rateLock = rateLocks.FirstOrDefault(l => l.PurityId == purityId) ?? throw new DomainException(SalesErrors.LineInvalid, "The karat has no rate lock on the order.");
            rateLock.Invoice(weight);
        }

        Status = lines.All(l => l.InvoicedInvoiceId is not null) ? SalesOrderStatuses.Invoiced : SalesOrderStatuses.PartlyInvoiced;
    }

    /// <summary>C9b (SI-12): an advance of this order adjusted on a posted invoice; the amount held goes down by it.</summary>
    public void AdvanceAdjusted(Guid advanceId, decimal amount)
    {
        var advance = advances.FirstOrDefault(a => a.Id == advanceId) ?? throw new DomainException(SalesErrors.AdvanceInvalid, "The advance is not of this order.");
        advance.Adjust(amount);
        AdvanceHeld = Math.Max(0m, AdvanceHeld - amount);
    }

    /// <summary>C10a (RF-R4): part of an advance of this order paid back by a customer refund; the advance held goes down by it.</summary>
    public void AdvanceRefunded(Guid advanceId, decimal amount)
    {
        var advance = advances.FirstOrDefault(a => a.Id == advanceId) ?? throw new DomainException(SalesErrors.AdvanceInvalid, "The advance is not of this order.");
        advance.Refund(amount);
        AdvanceHeld = Math.Max(0m, AdvanceHeld - amount);
    }

    /// <summary>Cancels a confirmed order without advance at once (C8b).</summary>
    public void Cancel(string reason, string by, DateTimeOffset at)
    {
        EnsureStatus(SalesOrderStatuses.Confirmed, SalesOrderStatuses.InProduction, SalesOrderStatuses.Ready);
        if (AdvanceHeld > 0m)
        {
            throw new DomainException(SalesErrors.CancelSplitInvalid, "The order holds an advance: split it into refund and forfeit.");
        }

        Status = SalesOrderStatuses.Cancelled;
        CancelReason = Cut(reason, ReasonMaxLength);
        CancelledAt = at;
        CancelledBy = by;
    }

    /// <summary>
    /// Asks for the cancellation of an order holding advances (SO-R12): refund + forfeit = advance held exactly; the order waits in
    /// <c>CancelPending</c> for Workflow <c>sales.order.cancel</c>.
    /// </summary>
    public void RequestCancel(string reason, decimal refund, decimal forfeit, string? refundMode, BankAccountRef? refundAccount, Guid submissionId)
    {
        EnsureStatus(SalesOrderStatuses.Confirmed, SalesOrderStatuses.InProduction, SalesOrderStatuses.Ready);
        if (AdvanceHeld <= 0m || refund < 0m || forfeit < 0m || refund + forfeit != AdvanceHeld || decimal.Round(refund, 2) != refund || decimal.Round(forfeit, 2) != forfeit)
        {
            throw new DomainException(SalesErrors.CancelSplitInvalid, $"Refund and forfeit add up to the advance held ({AdvanceHeld:0.00}).");
        }

        if (refund > 0m)
        {
            if (refundMode is null || !AdvanceModes.All.Contains(refundMode) || refundAccount is null)
            {
                throw new DomainException(SalesErrors.AdvanceAccountInvalid, "A refund needs its mode and account.");
            }

            SalesOrderAdvance.RequireAccount(refundMode, refundAccount);
        }

        PreviousStatus = Status;
        Status = SalesOrderStatuses.CancelPending;
        CancelReason = Cut(reason, ReasonMaxLength);
        RefundAmount = refund;
        ForfeitAmount = forfeit;
        RefundMode = refund > 0m ? refundMode : null;
        RefundBankAccountId = refund > 0m ? refundAccount!.Id : null;
        RefundBankAccountName = refund > 0m ? refundAccount!.Name : null;
        ApprovalSubmissionId = submissionId;
        RejectionReason = null;
    }

    /// <summary>Workflow approved the cancellation: Cancelled, the advance settled by refund and forfeit, accounting pending.</summary>
    public void ApproveCancel(string by, DateTimeOffset at)
    {
        EnsureStatus(SalesOrderStatuses.CancelPending);
        Status = SalesOrderStatuses.Cancelled;
        CancelledAt = at;
        CancelledBy = by;
        AdvanceHeld = 0m;
        AccountingStatus = SalesAccountingStatuses.Pending;
    }

    /// <summary>Workflow rejected the cancellation: the order keeps its previous status.</summary>
    public void RejectCancel(string reason)
    {
        EnsureStatus(SalesOrderStatuses.CancelPending);
        Status = PreviousStatus ?? SalesOrderStatuses.Confirmed;
        PreviousStatus = null;
        RejectionReason = Cut(reason, ReasonMaxLength);
        CancelReason = null;
        RefundAmount = 0m;
        ForfeitAmount = 0m;
        RefundMode = null;
        RefundBankAccountId = null;
        RefundBankAccountName = null;
    }

    /// <summary><i>Retry job order</i> after Purchasing refused it.</summary>
    public void RetryJobOrder()
    {
        if (JobOrderStatus != SalesJobOrderStatuses.Failed || !IsOpenConfirmed)
        {
            throw new DomainException(SalesErrors.JobOrderNotFailed, $"The job order is {JobOrderStatus}; only a failed one is retried.");
        }

        JobOrderStatus = SalesJobOrderStatuses.Pending;
        JobOrderMessage = null;
    }

    /// <summary>Purchasing created (or holds) the job order.</summary>
    public bool JobOrderCreated(Guid jobOrderId, string reference) =>
        JobOrderAnswer(jobOrderId, reference, SalesJobOrderStatuses.Created, null, null, DateTimeOffset.MinValue);

    /// <summary>Purchasing refused the job order (only a pending one becomes Failed).</summary>
    public bool JobOrderRefused(string reasonCode, string message)
    {
        if (JobOrderStatus != SalesJobOrderStatuses.Pending)
        {
            return false;
        }

        JobOrderStatus = SalesJobOrderStatuses.Failed;
        JobOrderMessage = Cut($"{reasonCode}: {message}", SalesOrderAdvance.MessageMaxLength);
        return true;
    }

    /// <summary>
    /// A linked job order changed (L21): <c>Open</c> → the order is in production, <c>Completed</c> → ready; <c>Cancelled</c> shows on the order.
    /// Forwards only; a message without a newer status (job order kept on a sales cancellation) is shown as it is.
    /// </summary>
    public bool JobOrderChanged(Guid jobOrderId, string reference, string status, string? message, string by, DateTimeOffset at) =>
        JobOrderAnswer(jobOrderId, reference, status switch
        {
            "Draft" => SalesJobOrderStatuses.Created,
            "Open" => SalesJobOrderStatuses.Open,
            "Completed" => SalesJobOrderStatuses.Completed,
            "Cancelled" => SalesJobOrderStatuses.Cancelled,
            _ => JobOrderStatus,
        }, message, by, at);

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
        AccountingMessage = Cut($"{reasonCode}: {message}", SalesOrderAdvance.MessageMaxLength);
    }

    /// <summary>C12a: raises <see cref="SnapshotVersion"/> before a snapshot of the order is published.</summary>
    public void NextSnapshotVersion() => SnapshotVersion++;

    public void EnsureStatus(params string[] statuses)
    {
        if (!statuses.Contains(Status))
        {
            throw new DomainException(SalesErrors.StatusInvalid, $"The order is {Status}; this needs {string.Join(" or ", statuses)}.");
        }
    }

    internal static string? Cut(string? value, int max)
    {
        var text = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        return text is null || text.Length <= max ? text : text[..max];
    }

    private static void CheckHeader(SalesOrderHeader header)
    {
        if (!SalesOrderTypes.All.Contains(header.OrderType))
        {
            throw new DomainException(SalesErrors.TypeInvalid, "The order type is Custom, StockReservation or Repair.");
        }

        if (header.PromisedDate < header.BookingDate)
        {
            throw new DomainException(SalesErrors.DatesInvalid, "The promised delivery is on or after the booking date.");
        }

        var expectedRate = header.OrderType == SalesOrderTypes.Repair ? header.RateOption == RateOptions.NotApplicable : header.RateOption is RateOptions.Fixed or RateOptions.Unfixed;
        if (!expectedRate)
        {
            throw new DomainException(SalesErrors.TypeInvalid, "Repair orders have no gold rate option; other orders are rate-fixed or unfixed.");
        }

        if (header.Karigar is not null && header.OrderType != SalesOrderTypes.Custom)
        {
            throw new DomainException(SalesErrors.KarigarInvalid, "Only custom orders are assigned to a karigar.");
        }
    }

    private bool JobOrderAnswer(Guid jobOrderId, string reference, string status, string? message, string? by, DateTimeOffset at)
    {
        if (JobOrderStatus == SalesJobOrderStatuses.NotRequired || (JobOrderId is { } known && known != jobOrderId))
        {
            return false;
        }

        var forwards = SalesJobOrderStatuses.Rank(status) > SalesJobOrderStatuses.Rank(JobOrderStatus);
        if (!forwards && message is null)
        {
            return false;
        }

        JobOrderId = jobOrderId;
        JobOrderNumber = Cut(reference, 40);
        JobOrderMessage = message is null ? null : Cut(message, SalesOrderAdvance.MessageMaxLength);
        if (!forwards)
        {
            return true;
        }

        JobOrderStatus = status;
        var target = status switch
        {
            SalesJobOrderStatuses.Open => SalesOrderStatuses.InProduction,
            SalesJobOrderStatuses.Completed => SalesOrderStatuses.Ready,
            _ => null,
        };
        if (target is not null)
        {
            Progress(target, by ?? "system:purchasing", at);
        }

        return true;
    }

    /// <summary>Moves a confirmed order forwards (a pending cancellation keeps the progress for a rejection; a cancelled order stays cancelled).</summary>
    private void Progress(string target, string by, DateTimeOffset at)
    {
        static int Order(string s) => s switch
        {
            SalesOrderStatuses.Confirmed => 1,
            SalesOrderStatuses.InProduction => 2,
            SalesOrderStatuses.Ready => 3,
            _ => 0,
        };

        if (Status == SalesOrderStatuses.CancelPending)
        {
            if (PreviousStatus is { } previous && Order(target) > Order(previous))
            {
                PreviousStatus = target;
            }

            return;
        }

        if (Order(Status) == 0 || Order(target) <= Order(Status))
        {
            return;
        }

        Status = target;
        if (target == SalesOrderStatuses.Ready)
        {
            ReadyAt = at;
            ReadyBy = by;
        }
    }

    private void SetCustomer(CustomerSnapshot customer)
    {
        CustomerId = customer.Id;
        CustomerName = customer.Name;
        CustomerCode = customer.Code;
        CustomerGstin = customer.Gstin;
        CustomerStateCode = customer.StateCode;
        CustomerRegistrationType = customer.RegistrationType;
    }
}

/// <summary>A line of a sales order: what is made (or repaired), its karat, estimated weights, pricing values and the estimate.</summary>
public sealed class SalesOrderLine
{
    private SalesOrderLine()
    {
    }

    public Guid Id { get; private set; }

    public Guid OrderId { get; private set; }

    public int LineNo { get; private set; }

    public string Description { get; private set; } = string.Empty;

    public Guid CategoryId { get; private set; }

    public string CategoryCode { get; private set; } = string.Empty;

    public string CategoryKind { get; private set; } = string.Empty;

    public Guid? MetalId { get; private set; }

    public Guid? PurityId { get; private set; }

    public string? PurityCode { get; private set; }

    public decimal? PurityPercent { get; private set; }

    public decimal? EstGrossWeight { get; private set; }

    public decimal? EstNetWeight { get; private set; }

    public decimal? EstFineWeight { get; private set; }

    public int Pieces { get; private set; } = 1;

    public string? MakingBasis { get; private set; }

    public decimal? MakingValue { get; private set; }

    public decimal? DefaultMakingValue { get; private set; }

    public decimal? WastagePercent { get; private set; }

    public decimal? DefaultWastagePercent { get; private set; }

    public decimal HallmarkCharge { get; private set; }

    public string? StoneDetails { get; private set; }

    public decimal EstStoneValue { get; private set; }

    public decimal? ServiceCharge { get; private set; }

    public string? CustomerPiece { get; private set; }

    public string? DesignRef { get; private set; }

    public Guid? PieceId { get; private set; }

    public string? TagNo { get; private set; }

    public string? HsnCode { get; private set; }

    public Guid? TaxCodeId { get; private set; }

    public string? TaxCode { get; private set; }

    public decimal? RatePerGram { get; private set; }

    public decimal EstMetalValue { get; private set; }

    public decimal EstValueAddition { get; private set; }

    public decimal EstMaking { get; private set; }

    public decimal EstHallmarking { get; private set; }

    public decimal EstLineValue { get; private set; }

    public decimal EstTax { get; private set; }

    public bool PricingOverridden { get; private set; }

    public int PhotoCount { get; private set; }

    /// <summary>C9b: the posted invoice that sold this line, and when.</summary>
    public Guid? InvoicedInvoiceId { get; private set; }

    public DateTimeOffset? InvoicedAt { get; private set; }

    /// <summary>The rules of a line value of the given order type (400 <c>sales.order.line_invalid</c>).</summary>
    internal static void Check(int lineNo, SalesOrderLineValues v, string orderType)
    {
        var description = v.Description?.Trim() ?? string.Empty;
        if (description.Length is 0 or > SalesOrder.DescriptionMaxLength)
        {
            throw Invalid(lineNo, $"the description has 1 to {SalesOrder.DescriptionMaxLength} characters");
        }

        if (orderType == SalesOrderTypes.Repair)
        {
            if (!v.IsService || v.ServiceCharge is not > 0m || !PriceEngine.IsMoney(v.ServiceCharge.Value))
            {
                throw Invalid(lineNo, "a repair line has a service category and a charge above zero (2 decimals)");
            }

            return;
        }

        if (orderType == SalesOrderTypes.StockReservation && (v.PieceId is null || string.IsNullOrWhiteSpace(v.TagNo)))
        {
            throw Invalid(lineNo, "a stock reservation line names the tag of a piece in stock");
        }

        if (v.IsService || v.PurityId is null || v.PurityPercent is not > 0m || v.EstNetWeight is not > 0m)
        {
            throw Invalid(lineNo, "choose a jewellery category, its karat and the estimated net weight");
        }

        if (!PriceEngine.IsWeight(v.EstNetWeight.Value) || (v.EstGrossWeight is { } gross && (gross < v.EstNetWeight || !PriceEngine.IsWeight(gross))))
        {
            throw Invalid(lineNo, "weights are grams with at most 3 decimals and the net weight is not above the gross weight");
        }

        if (v.Pieces is < 1 or > 1000 || !MakingBases.IsKnown(v.MakingBasis) || v.MakingValue is not >= 0m || v.WastagePercent is not >= 0m
            || v.WastagePercent > PriceEngine.MaxWastagePercent || v.EstStoneValue < 0m || v.HallmarkCharge < 0m)
        {
            throw Invalid(lineNo, $"pieces 1 to 1000, making zero or more and wastage 0 to {PriceEngine.MaxWastagePercent} %");
        }
    }

    internal static SalesOrderLine Create(Guid orderId, int lineNo, SalesOrderLineValues v)
    {
        var line = new SalesOrderLine { Id = Guid.CreateVersion7(), OrderId = orderId };
        line.Set(lineNo, v);
        return line;
    }

    internal void Set(int lineNo, SalesOrderLineValues v)
    {
        LineNo = lineNo;
        Description = v.Description.Trim();
        CategoryId = v.CategoryId;
        CategoryCode = v.CategoryCode;
        CategoryKind = v.CategoryKind;
        MetalId = v.MetalId;
        PurityId = v.PurityId;
        PurityCode = v.PurityCode;
        PurityPercent = v.PurityPercent;
        EstGrossWeight = v.EstGrossWeight;
        EstNetWeight = v.EstNetWeight;
        EstFineWeight = v.EstNetWeight is { } net && v.PurityPercent is { } purity ? PriceEngine.Weight(net * purity / 100m) : null;
        Pieces = v.Pieces;
        MakingBasis = v.IsService ? null : v.MakingBasis;
        MakingValue = v.IsService ? null : v.MakingValue;
        DefaultMakingValue = v.IsService ? null : v.DefaultMakingValue;
        WastagePercent = v.IsService ? null : v.WastagePercent;
        DefaultWastagePercent = v.IsService ? null : v.DefaultWastagePercent;
        HallmarkCharge = v.IsService ? 0m : v.HallmarkCharge;
        StoneDetails = SalesOrder.Cut(v.StoneDetails, SalesOrder.StoneDetailsMaxLength);
        EstStoneValue = v.IsService ? 0m : v.EstStoneValue;
        ServiceCharge = v.IsService ? v.ServiceCharge : null;
        CustomerPiece = SalesOrder.Cut(v.CustomerPiece, SalesOrder.CustomerPieceMaxLength);
        DesignRef = SalesOrder.Cut(v.DesignRef, SalesOrder.DesignRefMaxLength);
        HsnCode = v.HsnCode;
        TaxCodeId = v.TaxCodeId;
        PieceId = v.PieceId;
        TagNo = v.TagNo;
        PricingOverridden = !v.IsService && v.PricingOverridden;
    }

    internal void SetEstimate(LineEstimate? estimate)
    {
        RatePerGram = estimate?.RatePerGram;
        EstMetalValue = estimate?.Price.MetalValue ?? 0m;
        EstValueAddition = estimate?.Price.ValueAddition ?? 0m;
        EstMaking = estimate?.Price.Making ?? 0m;
        EstHallmarking = estimate?.Price.Hallmarking ?? 0m;
        EstLineValue = estimate?.Price.LineValue ?? 0m;
        EstTax = estimate?.Tax ?? 0m;
        TaxCode = estimate?.TaxCode;
        if (estimate?.TaxCodeId is { } taxCodeId)
        {
            TaxCodeId = taxCodeId;
        }
    }

    /// <summary>C9b: the invoice this line was sold on (set once, DB guard).</summary>
    internal void MarkInvoiced(Guid invoiceId, DateTimeOffset at)
    {
        if (InvoicedInvoiceId is not null)
        {
            throw new DomainException(SalesErrors.OrderLineInvoiced, $"Line {LineNo} of the order is already invoiced.");
        }

        InvoicedInvoiceId = invoiceId;
        InvoicedAt = at;
    }

    internal bool AddPhoto()
    {
        PhotoCount++;
        return true;
    }

    internal bool RemovePhoto()
    {
        if (PhotoCount == 0)
        {
            return false;
        }

        PhotoCount--;
        return true;
    }

    private static DomainException Invalid(int lineNo, string message) => new(SalesErrors.LineInvalid, $"Line {lineNo}: {message}.");
}

/// <summary>A rate locked in Inventory for one karat of a rate-fixed order, with the net weight it covers (insert-only).</summary>
public sealed class SalesOrderRateLock
{
    private SalesOrderRateLock()
    {
    }

    public Guid Id { get; private set; }

    public Guid OrderId { get; private set; }

    public Guid PurityId { get; private set; }

    public Guid MetalId { get; private set; }

    public Guid LockId { get; private set; }

    public Guid RateId { get; private set; }

    public decimal RatePerGram { get; private set; }

    public DateTimeOffset LockedAt { get; private set; }

    public decimal EstNetWeight { get; private set; }

    public decimal LockedNetWeight { get; private set; }

    public decimal TolerancePercent { get; private set; }

    /// <summary>C9b: net weight already invoiced at the locked rate (never above <see cref="LockedNetWeight"/>; only increases).</summary>
    public decimal InvoicedWeight { get; private set; }

    /// <summary>Net weight still covered by the lock (SI-3: the excess of a made piece is priced at the invoice date's board rate).</summary>
    public decimal RemainingWeight => Math.Max(0m, LockedNetWeight - InvoicedWeight);

    internal void Invoice(decimal weight)
    {
        if (weight < 0m || weight > RemainingWeight || PriceEngine.Weight(weight) != weight)
        {
            throw new DomainException(SalesErrors.LineInvalid, $"The rate lock covers {RemainingWeight:0.000} g more; {weight:0.000} g cannot be invoiced at it.");
        }

        InvoicedWeight += weight;
    }

    internal static SalesOrderRateLock Create(Guid orderId, RateLockValues v) => new()
    {
        Id = Guid.CreateVersion7(),
        OrderId = orderId,
        PurityId = v.PurityId,
        MetalId = v.MetalId,
        LockId = v.LockId,
        RateId = v.RateId,
        RatePerGram = v.RatePerGram,
        LockedAt = v.LockedAt,
        EstNetWeight = v.EstNetWeight,
        LockedNetWeight = PriceEngine.Covered(v.EstNetWeight, v.TolerancePercent),
        TolerancePercent = v.TolerancePercent,
    };
}
