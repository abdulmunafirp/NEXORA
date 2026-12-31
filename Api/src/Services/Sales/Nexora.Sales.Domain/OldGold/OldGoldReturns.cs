using Nexora.BuildingBlocks.Domain;
using Nexora.Sales.Domain.Invoices;
using Nexora.Sales.Domain.Orders;
using Nexora.Sales.Domain.Pricing;

namespace Nexora.Sales.Domain.OldGold;

/// <summary>How a customer's old-gold balance is returned (OldGoldExchange.md §3.1): paid in cash, paid from a bank account, or in gold.</summary>
public static class OldGoldReturnModes
{
    public const string Cash = "Cash";
    public const string Bank = "Bank";
    public const string Gold = "Gold";

    public static IReadOnlyList<string> All { get; } = [Cash, Bank, Gold];

    /// <summary>The payment modes of a <c>Bank</c> return (every money mode but cash).</summary>
    public static IReadOnlyList<string> BankPaymentModes { get; } = AdvanceModes.All.Where(m => m != AdvanceModes.Cash).ToList();
}

/// <summary>Error codes of old-gold balance returns (OldGoldExchange.md §3.3).</summary>
public static class OldGoldReturnErrors
{
    public const string ModeInvalid = "sales.old_gold.return_mode_invalid";
    public const string WeightMismatch = "sales.old_gold.return_weight_mismatch";
    public const string LotInvalid = "sales.old_gold.return_lot_invalid";
    public const string FineInvalid = "sales.old_gold.return_fine_invalid";
}

/// <summary>A customer balance being returned: the balance key with the customer snapshot.</summary>
public sealed record OldGoldReturnCustomer(Guid Id, string Name, string Code);

/// <summary>A lot of bullion / old gold given back (Gold mode) as checked at the save: the lot, its category and purity, and the gross weight issued.</summary>
public sealed record OldGoldReturnLineValues(
    Guid LotId, string LotNumber, Guid CategoryId, string CategoryCode, Guid? PurityId, string? PurityCode, decimal PurityPercent, decimal GrossWeight);

/// <summary>
/// An old-gold balance return (OldGoldExchange.md §3, C14b): the customer's credited fine weight of a branch and metal given back, partly or
/// wholly – <c>Cash</c> / <c>Bank</c> at the fine rate of the date (fine × fine rate, 2 dp) or <c>Gold</c> as lots of the metal at the branch (Σ
/// lot fine = the fine returned ± 0.001 g). Drafts are replaced freely and cancelled; <i>Post</i> submits to Workflow <c>sales.old-gold</c>
/// (kind Return); the approval numbers it (<c>OGR/…</c>), debits the balance under its row lock (carried value released, OGR-R5) and freezes it
/// with its lines (repository + DB guard). Cash / Bank publish <c>OLD_GOLD_BALANCE_RETURNED</c> at once; Gold after Inventory's issue answer.
/// </summary>
public sealed class OldGoldReturn : AuditableAggregateRoot<Guid>, IUnitScoped, IAccountingAnswered
{
    public const int MaxLines = 20;
    public const int NoteMaxLength = 500;
    public const int MessageMaxLength = 500;
    public const int ReferenceMaxLength = 60;

    /// <summary>The tolerance between Σ lot fine and the fine returned (OldGoldExchange.md §3.1 step 4).</summary>
    public const decimal FineTolerance = 0.001m;

    private readonly List<OldGoldReturnLine> lines = [];

    private OldGoldReturn()
    {
    }

    public Guid OrganizationId { get; private set; }

    public Guid OrganizationUnitId { get; private set; }

    public Guid CustomerId { get; private set; }

    public string CustomerName { get; private set; } = string.Empty;

    public string CustomerCode { get; private set; } = string.Empty;

    public Guid MetalId { get; private set; }

    public string MetalCode { get; private set; } = string.Empty;

    public DateOnly ReturnDate { get; private set; }

    public Guid YearId { get; private set; }

    public string? Number { get; private set; }

    public string DraftRef { get; private set; } = string.Empty;

    public string Status { get; private set; } = OldGoldStatuses.Draft;

    public string Mode { get; private set; } = OldGoldReturnModes.Cash;

    public string? PaymentMode { get; private set; }

    public Guid? BankAccountId { get; private set; }

    public string? BankAccountName { get; private set; }

    public string? BankAccountKind { get; private set; }

    public string? PaymentReference { get; private set; }

    /// <summary>The fine weight returned (3 dp).</summary>
    public decimal FineWeight { get; private set; }

    /// <summary>Cash / Bank: the fine rate of the date and the amount paid (fine × fine rate, 2 dp); Gold: 0.</summary>
    public decimal FineRate { get; private set; }

    public decimal Amount { get; private set; }

    /// <summary>The carried value released by the posting (OGR-R5); never returned without <c>inventory.cost.view</c>.</summary>
    public decimal? CarriedReleased { get; private set; }

    /// <summary>Gold: Σ cost of the lots issued (Inventory's answer); never returned without <c>inventory.cost.view</c>.</summary>
    public decimal? Cost { get; private set; }

    public string? Note { get; private set; }

    public Guid? ApprovalSubmissionId { get; private set; }

    public string? RejectionReason { get; private set; }

    public DateTimeOffset? SubmittedAt { get; private set; }

    public string? SubmittedBy { get; private set; }

    public DateTimeOffset? PostedAt { get; private set; }

    public string? PostedBy { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    public string? CancelledBy { get; private set; }

    public string StockStatus { get; private set; } = SalesStockStatuses.None;

    public Guid? StockDocumentId { get; private set; }

    public string? StockDocumentNumber { get; private set; }

    public string? StockMessage { get; private set; }

    public string AccountingStatus { get; private set; } = SalesAccountingStatuses.NotRequired;

    public Guid? JournalId { get; private set; }

    public string? JournalNumber { get; private set; }

    public string? AccountingMessage { get; private set; }

    public uint RowVersion { get; private set; }

    public IReadOnlyList<OldGoldReturnLine> Lines => lines;

    /// <summary>The value given back: the amount paid (Cash / Bank) or the cost of the lots issued (Gold, once Inventory answered).</summary>
    public decimal? ValueGiven => Mode == OldGoldReturnModes.Gold ? Cost : Amount;

    /// <summary>Carried value released − value given (+ gain, − loss); null until both are known.</summary>
    public decimal? GainLoss => CarriedReleased is { } carried && ValueGiven is { } given ? PriceEngine.Money(carried - given) : null;

    public static OldGoldReturn Draft(
        Guid organizationId, Guid unitId, DateOnly date, Guid yearId, OldGoldReturnCustomer customer, Guid metalId, string metalCode, string mode, OldGoldPayment? payment,
        decimal fine, decimal fineRate, string? note, IReadOnlyList<OldGoldReturnLineValues> values)
    {
        var id = Guid.CreateVersion7();
        var document = new OldGoldReturn
        {
            Id = id,
            OrganizationId = organizationId,
            OrganizationUnitId = unitId,
            DraftRef = "OGRD-" + id.ToString("N")[^8..].ToUpperInvariant(),
        };
        document.Apply(date, yearId, customer, metalId, metalCode, mode, payment, fine, fineRate, note, values);
        return document;
    }

    /// <summary>
    /// Replaces the draft (OGR-R1, §3.1): a fine weight above zero (3 dp); Cash / Bank with a payment from a matching account (cash ↔ cash
    /// account) and no lots; Gold with 1–20 lots whose Σ fine equals the fine returned (± 0.001 g, 400 <c>sales.old_gold.return_weight_mismatch</c>).
    /// </summary>
    public void Apply(
        DateOnly date, Guid yearId, OldGoldReturnCustomer customer, Guid metalId, string metalCode, string mode, OldGoldPayment? payment, decimal fine, decimal fineRate,
        string? note, IReadOnlyList<OldGoldReturnLineValues> values)
    {
        ArgumentNullException.ThrowIfNull(customer);
        ArgumentNullException.ThrowIfNull(values);
        EnsureStatus(OldGoldStatuses.Draft);
        if (fine <= 0m || PriceEngine.Weight(fine) != fine)
        {
            throw new DomainException(OldGoldReturnErrors.FineInvalid, "The fine weight to return is above zero, 3 decimals.");
        }

        RequireMode(mode, payment, values, fine);
        ReturnDate = date;
        YearId = yearId;
        CustomerId = customer.Id;
        CustomerName = OldGoldReceipt.Cut(customer.Name, 200) ?? string.Empty;
        CustomerCode = OldGoldReceipt.Cut(customer.Code, 30) ?? string.Empty;
        MetalId = metalId;
        MetalCode = metalCode;
        Mode = mode;
        PaymentMode = payment?.Mode;
        BankAccountId = payment?.Account.Id;
        BankAccountName = OldGoldReceipt.Cut(payment?.Account.Name, 200);
        BankAccountKind = payment?.Account.Kind;
        PaymentReference = OldGoldReceipt.Cut(payment?.Reference, ReferenceMaxLength);
        FineWeight = fine;
        FineRate = mode == OldGoldReturnModes.Gold ? 0m : fineRate;
        Amount = mode == OldGoldReturnModes.Gold ? 0m : OldGoldPricing.Value(fine, fineRate);
        Note = OldGoldReceipt.Cut(note, NoteMaxLength);
        lines.Clear();
        var no = 1;
        foreach (var value in values)
        {
            lines.Add(OldGoldReturnLine.Create(Id, no++, value));
        }
    }

    /// <summary>
    /// <i>Post</i>: submitted to Workflow dated <paramref name="date"/>; a Cash / Bank return re-priced at that day's fine rate must equal the
    /// saved amount (409 <c>sales.old_gold.figures_changed</c> otherwise).
    /// </summary>
    public void Submit(Guid submissionId, DateOnly date, Guid yearId, decimal fineRate, string by, DateTimeOffset at)
    {
        EnsureStatus(OldGoldStatuses.Draft);
        if (Mode != OldGoldReturnModes.Gold && fineRate != FineRate)
        {
            throw new DomainException(OldGoldErrors.FiguresChanged,
                $"The fine rate of {date:yyyy-MM-dd} differs from the one this draft was saved with; open the draft and save it again to take today's rate.");
        }

        ReturnDate = date;
        YearId = yearId;
        Status = OldGoldStatuses.Submitted;
        ApprovalSubmissionId = submissionId;
        RejectionReason = null;
        SubmittedAt = at;
        SubmittedBy = by;
    }

    /// <summary>
    /// Numbered and posted after the approval with the carried value released by the balance debit (OGR-R5); lines freeze; Gold: stock
    /// <c>Pending</c> (Inventory issues the lots); accounting <c>Pending</c>.
    /// </summary>
    public void Post(string number, decimal carriedReleased, string by, DateTimeOffset at)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        EnsureStatus(OldGoldStatuses.Submitted);
        if (carriedReleased < 0m || PriceEngine.Money(carriedReleased) != carriedReleased)
        {
            throw new DomainException(OldGoldReturnErrors.FineInvalid, "The carried value released is zero or above, 2 decimals.");
        }

        Number = number;
        CarriedReleased = carriedReleased;
        Status = OldGoldStatuses.Posted;
        PostedAt = at;
        PostedBy = by;
        StockStatus = Mode == OldGoldReturnModes.Gold ? SalesStockStatuses.Pending : SalesStockStatuses.None;
        AccountingStatus = SalesAccountingStatuses.Pending;
        foreach (var line in lines)
        {
            line.MarkPosted();
        }
    }

    /// <summary>Workflow rejected it, or the posting after the approval failed (balance used meanwhile, period closed): back to <c>Draft</c> with the reason.</summary>
    public void ReturnToDraft(string reason)
    {
        EnsureStatus(OldGoldStatuses.Submitted);
        Status = OldGoldStatuses.Draft;
        RejectionReason = OldGoldReceipt.Cut(reason, NoteMaxLength) ?? "Rejected in the approval workflow.";
        ApprovalSubmissionId = null;
        SubmittedAt = null;
        SubmittedBy = null;
    }

    public void Cancel(string by, DateTimeOffset at)
    {
        EnsureStatus(OldGoldStatuses.Draft);
        Status = OldGoldStatuses.Cancelled;
        CancelledAt = at;
        CancelledBy = by;
    }

    /// <summary>Inventory issued the lots (<c>OldGoldReturnStockRecordedV1</c>): stock document and the cost of each line (set once).</summary>
    public bool StockIssued(Guid documentId, string documentNumber, IReadOnlyDictionary<Guid, decimal> costs)
    {
        ArgumentNullException.ThrowIfNull(costs);
        if (Status != OldGoldStatuses.Posted || Mode != OldGoldReturnModes.Gold || StockStatus == SalesStockStatuses.Issued)
        {
            return false;
        }

        StockStatus = SalesStockStatuses.Issued;
        StockDocumentId = documentId;
        StockDocumentNumber = OldGoldReceipt.Cut(documentNumber, 40);
        StockMessage = null;
        foreach (var line in lines)
        {
            line.SetCost(PriceEngine.Money(costs.GetValueOrDefault(line.Id)));
        }

        Cost = lines.Sum(l => l.Cost ?? 0m);
        return true;
    }

    /// <summary>Inventory refused the issue (<c>OldGoldReturnStockRefusedV1</c>): <i>Retry stock</i>.</summary>
    public bool StockRefused(string reasonCode, string message)
    {
        if (Status != OldGoldStatuses.Posted || Mode != OldGoldReturnModes.Gold || StockStatus == SalesStockStatuses.Issued)
        {
            return false;
        }

        StockStatus = SalesStockStatuses.Failed;
        StockMessage = OldGoldReceipt.Cut($"{reasonCode}: {message}", MessageMaxLength);
        return true;
    }

    /// <summary><i>Retry stock</i> after a refusal.</summary>
    public void RetryStock()
    {
        if (Status != OldGoldStatuses.Posted || StockStatus != SalesStockStatuses.Failed)
        {
            throw new DomainException(OldGoldErrors.StockNotFailed, $"The stock issue is {StockStatus}; only a failed one is retried.");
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
        AccountingMessage = OldGoldReceipt.Cut($"{reasonCode}: {message}", MessageMaxLength);
    }

    public void EnsureStatus(params string[] statuses)
    {
        if (!statuses.Contains(Status))
        {
            throw new DomainException(SalesErrors.StatusInvalid, $"The old-gold return is {Status}; this needs {string.Join(" or ", statuses)}.");
        }
    }

    private static void RequireMode(string mode, OldGoldPayment? payment, IReadOnlyList<OldGoldReturnLineValues> values, decimal fine)
    {
        if (!OldGoldReturnModes.All.Contains(mode))
        {
            throw new DomainException(OldGoldReturnErrors.ModeInvalid, "The return is paid in Cash, from a Bank account, or given back in Gold.");
        }

        if (mode == OldGoldReturnModes.Gold)
        {
            RequireLots(payment, values, fine);
            return;
        }

        if (values.Count > 0)
        {
            throw new DomainException(OldGoldReturnErrors.LotInvalid, "A cash or bank return gives back no lots.");
        }

        var cash = mode == OldGoldReturnModes.Cash;
        if (payment is null || (payment.Mode == AdvanceModes.Cash) != cash || string.Equals(payment.Account.Kind, "Cash", StringComparison.Ordinal) != cash)
        {
            throw new DomainException(OldGoldErrors.AccountInvalid, cash ? "A cash return is paid from a cash account." : "A bank return is paid from a bank account.");
        }
    }

    private static void RequireLots(OldGoldPayment? payment, IReadOnlyList<OldGoldReturnLineValues> values, decimal fine)
    {
        if (payment is not null)
        {
            throw new DomainException(OldGoldErrors.AccountInvalid, "Gold given back is not paid; leave the payment empty.");
        }

        if (values.Count is 0 or > MaxLines || values.Select(v => v.LotId).Distinct().Count() != values.Count)
        {
            throw new DomainException(OldGoldReturnErrors.LotInvalid, $"A gold return gives back 1 to {MaxLines} different lots.");
        }

        if (values.Any(v => v.GrossWeight <= 0m || PriceEngine.Weight(v.GrossWeight) != v.GrossWeight || v.PurityPercent is <= 0m or > 100m))
        {
            throw new DomainException(OldGoldReturnErrors.LotInvalid, "Each lot gives a weight above zero (3 decimals) at its purity.");
        }

        var lotFine = values.Sum(v => OldGoldPricing.Fine(v.GrossWeight, v.PurityPercent));
        if (Math.Abs(lotFine - fine) > FineTolerance)
        {
            throw new DomainException(OldGoldReturnErrors.WeightMismatch,
                $"The lots give {lotFine:0.000} g fine; the return is {fine:0.000} g fine (± {FineTolerance:0.000} g).");
        }
    }
}

/// <summary>A lot given back by a gold return: the lot, its purity, the gross weight issued, its fine weight and (Inventory's answer) its cost.</summary>
public sealed class OldGoldReturnLine
{
    private OldGoldReturnLine()
    {
    }

    public Guid Id { get; private set; }

    public Guid ReturnId { get; private set; }

    public int LineNo { get; private set; }

    public Guid LotId { get; private set; }

    public string LotNumber { get; private set; } = string.Empty;

    public Guid CategoryId { get; private set; }

    public string CategoryCode { get; private set; } = string.Empty;

    public Guid? PurityId { get; private set; }

    public string? PurityCode { get; private set; }

    public decimal PurityPercent { get; private set; }

    public decimal GrossWeight { get; private set; }

    public decimal FineWeight { get; private set; }

    /// <summary>The cost Inventory issued the lot weight at (average pool cost); never returned without <c>inventory.cost.view</c>.</summary>
    public decimal? Cost { get; private set; }

    public bool IsPosted { get; private set; }

    internal static OldGoldReturnLine Create(Guid returnId, int lineNo, OldGoldReturnLineValues v) => new()
    {
        Id = Guid.CreateVersion7(),
        ReturnId = returnId,
        LineNo = lineNo,
        LotId = v.LotId,
        LotNumber = OldGoldReceipt.Cut(v.LotNumber, 40) ?? string.Empty,
        CategoryId = v.CategoryId,
        CategoryCode = OldGoldReceipt.Cut(v.CategoryCode, 30) ?? string.Empty,
        PurityId = v.PurityId,
        PurityCode = OldGoldReceipt.Cut(v.PurityCode, 20),
        PurityPercent = v.PurityPercent,
        GrossWeight = v.GrossWeight,
        FineWeight = OldGoldPricing.Fine(v.GrossWeight, v.PurityPercent),
    };

    internal void MarkPosted() => IsPosted = true;

    internal void SetCost(decimal cost) => Cost ??= cost;
}
