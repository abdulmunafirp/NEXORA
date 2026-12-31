using Nexora.BuildingBlocks.Domain;
using Nexora.Sales.Domain.Invoices;
using Nexora.Sales.Domain.Orders;
using Nexora.Sales.Domain.Pricing;

namespace Nexora.Sales.Domain.OldGold;

/// <summary>Status of an old-gold receipt (OldGoldExchange.md §1.3).</summary>
public static class OldGoldStatuses
{
    public const string Draft = "Draft";
    public const string Submitted = "Submitted";
    public const string Posted = "Posted";
    public const string Cancelled = "Cancelled";

    public static IReadOnlyList<string> All { get; } = [Draft, Submitted, Posted, Cancelled];
}

/// <summary>Inventory's receipt of the old gold: <c>Pending</c> after posting, <c>Received</c> (lots created) or <c>Failed</c> (<i>Retry stock</i>).</summary>
public static class OldGoldStockStatuses
{
    public const string None = "None";
    public const string Pending = "Pending";
    public const string Received = "Received";
    public const string Failed = "Failed";

    public static IReadOnlyList<string> All { get; } = [None, Pending, Received, Failed];
}

/// <summary>How the customer is settled (V3): bought for money now, or the credited fine weight held for the customer for an exchange.</summary>
public static class OldGoldSettlements
{
    public const string PayOut = "PayOut";
    public const string MetalCredit = "MetalCredit";

    public static IReadOnlyList<string> All { get; } = [PayOut, MetalCredit];
}

/// <summary>Customer registration types that may sell old gold (V4, OG-R1): consumers and unregistered persons; registered dealers issue a bill.</summary>
public static class OldGoldSellers
{
    public static IReadOnlyList<string> RegistrationTypes { get; } = ["Consumer", "Unregistered"];
}

/// <summary>Error codes of old-gold receipts (OldGoldExchange.md §1.4).</summary>
public static class OldGoldErrors
{
    public const string CustomerInvalid = "sales.old_gold.customer_invalid";
    public const string WalkInCredit = "sales.old_gold.walk_in_credit";
    public const string WalkInDetails = "sales.old_gold.walk_in_details";
    public const string SettlementInvalid = "sales.old_gold.settlement_invalid";
    public const string LineInvalid = "sales.old_gold.line_invalid";
    public const string MetalMixed = "sales.old_gold.metal_mixed";
    public const string DeductionDenied = "sales.old_gold.deduction_denied";
    public const string AccountInvalid = "sales.old_gold.account_invalid";
    public const string OrderInvalid = "sales.old_gold.order_invalid";
    public const string LocationInvalid = "sales.old_gold.location_invalid";
    public const string CashLimit = "sales.old_gold.cash_limit";
    public const string FiguresChanged = "sales.old_gold.figures_changed";
    public const string StockNotFailed = "sales.old_gold.stock_not_failed";
    public const string BasisMissing = "sales.old_gold.basis_missing";

    /// <summary>C14b (OGI-R2, OGR-R1): the fine weight to apply or return is above the customer's open balance (409).</summary>
    public const string BalanceInsufficient = "sales.old_gold.balance_insufficient";
}

/// <summary>
/// The weight and value rules of old gold (OldGoldExchange.md §1.1, V6–V8), pure: net = gross − less; fine = net × tested purity ÷ 100;
/// credited fine = fine × (100 − deduction %) ÷ 100 (weights 3 decimals); fine rate = basis-purity board rate × 100 ÷ basis purity %; value =
/// credited fine × fine rate (money 2 decimals) – all away from zero.
/// </summary>
public static class OldGoldPricing
{
    public const decimal MaxDeductionPercent = 30m;

    public static decimal Net(decimal gross, decimal less) => PriceEngine.Weight(gross - less);

    public static decimal Fine(decimal net, decimal purityPercent) => PriceEngine.Weight(net * purityPercent / 100m);

    public static decimal Credited(decimal fine, decimal deductionPercent) => PriceEngine.Weight(fine * (100m - deductionPercent) / 100m);

    public static decimal FineRate(decimal basisRate, decimal basisPurityPercent) =>
        basisPurityPercent <= 0m ? 0m : PriceEngine.Money(basisRate * 100m / basisPurityPercent);

    public static decimal Value(decimal creditedFine, decimal fineRate) => PriceEngine.Money(creditedFine * fineRate);

    /// <summary>
    /// C14b (OldGoldExchange.md §2.1): allocates the fine weight applied to the invoice lines of the metal in line order –
    /// <c>covered_net = min(net, remaining_fine ÷ purity % × 100)</c> (3 dp), the remaining fine reduced by <c>covered_net × purity % ÷ 100</c>.
    /// Lines of another metal or without a purity are given as <c>(0, 0)</c> and get 0.
    /// </summary>
    public static IReadOnlyList<decimal> Allocate(IReadOnlyList<(decimal NetWeight, decimal PurityPercent)> lines, decimal appliedFine)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var remaining = appliedFine;
        var result = new List<decimal>(lines.Count);
        foreach (var (net, purity) in lines)
        {
            if (remaining <= 0m || net <= 0m || purity <= 0m)
            {
                result.Add(0m);
                continue;
            }

            var covered = PriceEngine.Weight(Math.Min(net, remaining * 100m / purity));
            remaining -= covered * purity / 100m;
            result.Add(covered);
        }

        return result;
    }

    /// <summary>C14b: the value of the covered weight at the line's own rate – <c>metal_value × covered_net ÷ net</c> (2 dp).</summary>
    public static decimal CoveredValue(decimal metalValue, decimal coveredNet, decimal netWeight) =>
        netWeight <= 0m || coveredNet <= 0m ? 0m : coveredNet >= netWeight ? PriceEngine.Money(metalValue) : PriceEngine.Money(metalValue * coveredNet / netWeight);
}

/// <summary>The customer of an old-gold receipt at the last save: a named customer or the branch's walk-in customer with the name and mobile typed.</summary>
public sealed record OldGoldCustomer(Guid Id, string Name, string Code, bool IsWalkIn, string? WalkInName, string? WalkInMobile, string? RegistrationType);

/// <summary>A line as checked by the application: category and purity facts, the weights typed, the deduction and the fine rate of the date.</summary>
public sealed record OldGoldLineValues(
    Guid CategoryId, string CategoryCode, Guid MetalId, string MetalCode, Guid PurityId, string PurityCode, string? Description, int Pieces, decimal GrossWeight,
    decimal LessWeight, decimal TestedPurityPercent, decimal DeductionPercent, decimal FineRate);

/// <summary>The payment of a PayOut receipt: mode and the bank / cash account of the branch (masked number in the name).</summary>
public sealed record OldGoldPayment(string Mode, BankAccountRef Account, string? Reference);

/// <summary>The receiving location of the branch (Inventory) as checked at the save.</summary>
public sealed record OldGoldLocation(Guid Id, string Name);

/// <summary>A Custom sales order of the customer the credit is linked to (information and invoice prefill, V21).</summary>
public sealed record OldGoldOrderRef(Guid Id, string Number);

/// <summary>
/// An old-gold receipt (OldGoldExchange.md §1, C14a): used gold bought from a consumer. Drafts are replaced freely and cancelled; <i>Post</i>
/// submits to Workflow <c>sales.old-gold</c> (no rule → approved at once) dated the day of <i>Post</i>; a rejection returns it to the draft; the
/// approval numbers it (<c>OG/…</c>) and posts it – frozen with its lines (repository + DB guard). Inventory's lots and the Engine's journal are the only later
/// changes. <c>MetalCredit</c> receipts credit the customer's metal balance at posting.
/// </summary>
public sealed class OldGoldReceipt : AuditableAggregateRoot<Guid>, IUnitScoped, IAccountingAnswered
{
    public const int MaxLines = 50;
    public const int NoteMaxLength = 500;
    public const int MessageMaxLength = 500;
    public const int ReferenceMaxLength = 60;
    public const int DescriptionMaxLength = 200;

    private readonly List<OldGoldReceiptLine> lines = [];

    private OldGoldReceipt()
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

    public string? CustomerRegistrationType { get; private set; }

    public DateOnly ReceiptDate { get; private set; }

    public Guid YearId { get; private set; }

    public string? Number { get; private set; }

    public string DraftRef { get; private set; } = string.Empty;

    public string Status { get; private set; } = OldGoldStatuses.Draft;

    public string Settlement { get; private set; } = OldGoldSettlements.PayOut;

    public Guid? OrderId { get; private set; }

    public string? OrderNumber { get; private set; }

    public Guid LocationId { get; private set; }

    public string LocationName { get; private set; } = string.Empty;

    public string? PaymentMode { get; private set; }

    public Guid? BankAccountId { get; private set; }

    public string? BankAccountName { get; private set; }

    public string? BankAccountKind { get; private set; }

    public string? PaymentReference { get; private set; }

    public Guid MetalId { get; private set; }

    public string MetalCode { get; private set; } = string.Empty;

    public decimal FineWeight { get; private set; }

    public decimal CreditedFineWeight { get; private set; }

    public decimal TotalValue { get; private set; }

    public string? Note { get; private set; }

    public Guid? ApprovalSubmissionId { get; private set; }

    public string? RejectionReason { get; private set; }

    public DateTimeOffset? SubmittedAt { get; private set; }

    public string? SubmittedBy { get; private set; }

    public DateTimeOffset? PostedAt { get; private set; }

    public string? PostedBy { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    public string? CancelledBy { get; private set; }

    public string StockStatus { get; private set; } = OldGoldStockStatuses.None;

    public Guid? StockDocumentId { get; private set; }

    public string? StockDocumentNumber { get; private set; }

    public string? StockMessage { get; private set; }

    public string AccountingStatus { get; private set; } = SalesAccountingStatuses.NotRequired;

    public Guid? JournalId { get; private set; }

    public string? JournalNumber { get; private set; }

    public string? AccountingMessage { get; private set; }

    public uint RowVersion { get; private set; }

    public IReadOnlyList<OldGoldReceiptLine> Lines => lines;

    /// <summary>A new draft of the branch (<paramref name="unitId"/>) dated <paramref name="date"/>.</summary>
    public static OldGoldReceipt Draft(
        Guid organizationId, Guid unitId, DateOnly date, Guid yearId, OldGoldCustomer customer, string settlement, OldGoldOrderRef? order, OldGoldLocation location,
        OldGoldPayment? payment, string? note, IReadOnlyList<OldGoldLineValues> values)
    {
        var id = Guid.CreateVersion7();
        var receipt = new OldGoldReceipt
        {
            Id = id,
            OrganizationId = organizationId,
            OrganizationUnitId = unitId,
            DraftRef = "OGD-" + id.ToString("N")[^8..].ToUpperInvariant(),
        };
        receipt.Apply(date, yearId, customer, settlement, order, location, payment, note, values);
        return receipt;
    }

    /// <summary>
    /// Replaces the draft (OG-R1, OG-R2, OG-R7, OG-R8): a walk-in only for <c>PayOut</c> with name and mobile; 1–50 lines of one metal; PayOut
    /// needs a payment mode with a matching account (cash ↔ cash account); MetalCredit has none; the order link only for MetalCredit.
    /// </summary>
    public void Apply(
        DateOnly date, Guid yearId, OldGoldCustomer customer, string settlement, OldGoldOrderRef? order, OldGoldLocation location, OldGoldPayment? payment, string? note,
        IReadOnlyList<OldGoldLineValues> values)
    {
        ArgumentNullException.ThrowIfNull(customer);
        ArgumentNullException.ThrowIfNull(location);
        ArgumentNullException.ThrowIfNull(values);
        EnsureStatus(OldGoldStatuses.Draft);
        RequireSettlement(customer, settlement, order, payment);
        RequireLines(values);
        ReceiptDate = date;
        YearId = yearId;
        CustomerId = customer.Id;
        CustomerName = Cut(customer.Name, 200) ?? string.Empty;
        CustomerCode = Cut(customer.Code, 30) ?? string.Empty;
        IsWalkIn = customer.IsWalkIn;
        WalkInName = customer.IsWalkIn ? Cut(customer.WalkInName, SalesInvoice.NameMaxLength) : null;
        WalkInMobile = customer.IsWalkIn ? Cut(customer.WalkInMobile, SalesInvoice.MobileMaxLength) : null;
        CustomerRegistrationType = customer.RegistrationType;
        Settlement = settlement;
        OrderId = order?.Id;
        OrderNumber = order?.Number;
        LocationId = location.Id;
        LocationName = Cut(location.Name, 200) ?? string.Empty;
        PaymentMode = payment?.Mode;
        BankAccountId = payment?.Account.Id;
        BankAccountName = Cut(payment?.Account.Name, 200);
        BankAccountKind = payment?.Account.Kind;
        PaymentReference = Cut(payment?.Reference, ReferenceMaxLength);
        Note = Cut(note, NoteMaxLength);
        MetalId = values[0].MetalId;
        MetalCode = values[0].MetalCode;
        lines.Clear();
        var no = 1;
        foreach (var value in values)
        {
            lines.Add(OldGoldReceiptLine.Create(Id, no++, value));
        }

        FineWeight = lines.Sum(l => l.FineWeight);
        CreditedFineWeight = lines.Sum(l => l.CreditedFineWeight);
        TotalValue = lines.Sum(l => l.Value);
    }

    /// <summary>
    /// <i>Post</i>: submitted to Workflow dated <paramref name="date"/> – the figures re-priced at that day's fine rate must equal the saved
    /// ones (409 <c>sales.old_gold.figures_changed</c> otherwise: the rate changed since the draft was saved, save it again).
    /// </summary>
    public void Submit(Guid submissionId, DateOnly date, Guid yearId, IReadOnlyList<decimal> fineRates, string by, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(fineRates);
        EnsureStatus(OldGoldStatuses.Draft);
        if (fineRates.Count != lines.Count || lines.OrderBy(l => l.LineNo).Select((l, i) => l.FineRate != fineRates[i]).Any(changed => changed))
        {
            throw new DomainException(OldGoldErrors.FiguresChanged,
                $"The fine rate of {date:yyyy-MM-dd} differs from the one this draft was saved with; open the draft and save it again to take today's rate.");
        }

        ReceiptDate = date;
        YearId = yearId;
        Status = OldGoldStatuses.Submitted;
        ApprovalSubmissionId = submissionId;
        RejectionReason = null;
        SubmittedAt = at;
        SubmittedBy = by;
    }

    /// <summary>Numbered and posted after the approval (date of <i>Post</i>); lines freeze; stock and accounting answers follow.</summary>
    public void Post(string number, string by, DateTimeOffset at)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        EnsureStatus(OldGoldStatuses.Submitted);
        Number = number;
        Status = OldGoldStatuses.Posted;
        PostedAt = at;
        PostedBy = by;
        StockStatus = OldGoldStockStatuses.Pending;
        AccountingStatus = SalesAccountingStatuses.Pending;
        foreach (var line in lines)
        {
            line.MarkPosted();
        }
    }

    /// <summary>
    /// Workflow rejected it, or the posting after the approval failed (period closed): back to <c>Draft</c> with the reason (OG-05, as
    /// invoices) – it can be changed, posted again or cancelled.
    /// </summary>
    public void ReturnToDraft(string reason)
    {
        EnsureStatus(OldGoldStatuses.Submitted);
        Status = OldGoldStatuses.Draft;
        RejectionReason = Cut(reason, NoteMaxLength) ?? "Rejected in the approval workflow.";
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

    /// <summary>Inventory received the gold (<c>OldGoldStockRecordedV1</c>): stock document and the lot of each line (set once).</summary>
    public bool StockReceived(Guid documentId, string documentNumber, IReadOnlyDictionary<Guid, (Guid LotId, string LotNumber)> lots)
    {
        ArgumentNullException.ThrowIfNull(lots);
        if (Status != OldGoldStatuses.Posted || StockStatus == OldGoldStockStatuses.Received)
        {
            return false;
        }

        StockStatus = OldGoldStockStatuses.Received;
        StockDocumentId = documentId;
        StockDocumentNumber = Cut(documentNumber, 40);
        StockMessage = null;
        foreach (var line in lines)
        {
            if (lots.TryGetValue(line.Id, out var lot))
            {
                line.SetLot(lot.LotId, lot.LotNumber);
            }
        }

        return true;
    }

    /// <summary>Inventory refused the receipt (<c>OldGoldStockRefusedV1</c>): <i>Retry stock</i>.</summary>
    public bool StockRefused(string reasonCode, string message)
    {
        if (Status != OldGoldStatuses.Posted || StockStatus == OldGoldStockStatuses.Received)
        {
            return false;
        }

        StockStatus = OldGoldStockStatuses.Failed;
        StockMessage = Cut($"{reasonCode}: {message}", MessageMaxLength);
        return true;
    }

    /// <summary><i>Retry stock</i> after a refusal.</summary>
    public void RetryStock()
    {
        if (Status != OldGoldStatuses.Posted || StockStatus != OldGoldStockStatuses.Failed)
        {
            throw new DomainException(OldGoldErrors.StockNotFailed, $"The stock receipt is {StockStatus}; only a failed one is retried.");
        }

        StockStatus = OldGoldStockStatuses.Pending;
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
            throw new DomainException(SalesErrors.StatusInvalid, $"The old-gold receipt is {Status}; this needs {string.Join(" or ", statuses)}.");
        }
    }

    internal static string? Cut(string? value, int max)
    {
        var text = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        return text is null || text.Length <= max ? text : text[..max];
    }

    private static void RequireSettlement(OldGoldCustomer customer, string settlement, OldGoldOrderRef? order, OldGoldPayment? payment)
    {
        if (!OldGoldSettlements.All.Contains(settlement))
        {
            throw new DomainException(OldGoldErrors.SettlementInvalid, "The settlement is PayOut (paid now) or MetalCredit (held for an exchange).");
        }

        if (customer.IsWalkIn && settlement == OldGoldSettlements.MetalCredit)
        {
            throw new DomainException(OldGoldErrors.WalkInCredit, "Old gold is held for a named customer only; a walk-in customer is paid now.");
        }

        if (customer.IsWalkIn && (string.IsNullOrWhiteSpace(customer.WalkInName) || string.IsNullOrWhiteSpace(customer.WalkInMobile)))
        {
            throw new DomainException(OldGoldErrors.WalkInDetails, "Enter the walk-in seller's name and mobile number.");
        }

        if (order is not null && settlement != OldGoldSettlements.MetalCredit)
        {
            throw new DomainException(OldGoldErrors.OrderInvalid, "Only old gold held for the customer (MetalCredit) is linked to a sales order.");
        }

        if (settlement == OldGoldSettlements.MetalCredit)
        {
            if (payment is not null)
            {
                throw new DomainException(OldGoldErrors.AccountInvalid, "Old gold held for the customer is not paid; leave the payment empty.");
            }

            return;
        }

        var p = payment ?? throw new DomainException(OldGoldErrors.AccountInvalid, "Choose how the old gold is paid and the bank or cash account.");
        if (!AdvanceModes.All.Contains(p.Mode))
        {
            throw new DomainException(OldGoldErrors.AccountInvalid, "The payment mode is Cash, Card, Upi, BankTransfer or Cheque.");
        }

        if (string.Equals(p.Account.Kind, "Cash", StringComparison.Ordinal) != (p.Mode == AdvanceModes.Cash))
        {
            throw new DomainException(OldGoldErrors.AccountInvalid, p.Mode == AdvanceModes.Cash ? "Cash is paid from a cash account." : $"{p.Mode} is paid from a bank account.");
        }
    }

    private static void RequireLines(IReadOnlyList<OldGoldLineValues> values)
    {
        if (values.Count is 0 or > MaxLines)
        {
            throw new DomainException(OldGoldErrors.LineInvalid, $"An old-gold receipt has 1 to {MaxLines} lines.");
        }

        if (values.Select(v => v.MetalId).Distinct().Count() > 1)
        {
            throw new DomainException(OldGoldErrors.MetalMixed, "One old-gold receipt holds one metal; enter the other metal on its own receipt.");
        }

        for (var n = 0; n < values.Count; n++)
        {
            var v = values[n];
            if (v.Pieces < 1 || v.GrossWeight <= 0m || PriceEngine.Weight(v.GrossWeight) != v.GrossWeight || v.LessWeight < 0m || PriceEngine.Weight(v.LessWeight) != v.LessWeight
                || v.LessWeight >= v.GrossWeight || v.TestedPurityPercent is <= 0m or > 100m || v.DeductionPercent < 0m || v.DeductionPercent > OldGoldPricing.MaxDeductionPercent
                || v.FineRate <= 0m)
            {
                throw new DomainException(OldGoldErrors.LineInvalid,
                    $"Line {n + 1}: pieces ≥ 1, gross above zero, less below gross (3 decimals), tested purity above 0 up to 100 %, deduction 0 to {OldGoldPricing.MaxDeductionPercent} %.");
            }

            if (OldGoldPricing.Credited(OldGoldPricing.Fine(OldGoldPricing.Net(v.GrossWeight, v.LessWeight), v.TestedPurityPercent), v.DeductionPercent) <= 0m)
            {
                throw new DomainException(OldGoldErrors.LineInvalid, $"Line {n + 1}: the credited fine weight is zero; check the weights and the purity.");
            }
        }
    }
}

/// <summary>A line of an old-gold receipt: weights, tested purity, fine and credited fine, the fine rate and the value; the lot once received.</summary>
public sealed class OldGoldReceiptLine
{
    private OldGoldReceiptLine()
    {
    }

    public Guid Id { get; private set; }

    public Guid ReceiptId { get; private set; }

    public int LineNo { get; private set; }

    public Guid CategoryId { get; private set; }

    public string CategoryCode { get; private set; } = string.Empty;

    public Guid PurityId { get; private set; }

    public string PurityCode { get; private set; } = string.Empty;

    public string? Description { get; private set; }

    public int Pieces { get; private set; }

    public decimal GrossWeight { get; private set; }

    public decimal LessWeight { get; private set; }

    public decimal NetWeight { get; private set; }

    public decimal TestedPurityPercent { get; private set; }

    public decimal FineWeight { get; private set; }

    public decimal DeductionPercent { get; private set; }

    public decimal CreditedFineWeight { get; private set; }

    public decimal FineRate { get; private set; }

    public decimal Value { get; private set; }

    public Guid? LotId { get; private set; }

    public string? LotNumber { get; private set; }

    public bool IsPosted { get; private set; }

    internal static OldGoldReceiptLine Create(Guid receiptId, int lineNo, OldGoldLineValues v)
    {
        var net = OldGoldPricing.Net(v.GrossWeight, v.LessWeight);
        var fine = OldGoldPricing.Fine(net, v.TestedPurityPercent);
        var credited = OldGoldPricing.Credited(fine, v.DeductionPercent);
        return new OldGoldReceiptLine
        {
            Id = Guid.CreateVersion7(),
            ReceiptId = receiptId,
            LineNo = lineNo,
            CategoryId = v.CategoryId,
            CategoryCode = v.CategoryCode,
            PurityId = v.PurityId,
            PurityCode = v.PurityCode,
            Description = OldGoldReceipt.Cut(v.Description, OldGoldReceipt.DescriptionMaxLength),
            Pieces = v.Pieces,
            GrossWeight = v.GrossWeight,
            LessWeight = v.LessWeight,
            NetWeight = net,
            TestedPurityPercent = v.TestedPurityPercent,
            FineWeight = fine,
            DeductionPercent = v.DeductionPercent,
            CreditedFineWeight = credited,
            FineRate = v.FineRate,
            Value = OldGoldPricing.Value(credited, v.FineRate),
        };
    }

    internal void MarkPosted() => IsPosted = true;

    internal void SetLot(Guid lotId, string lotNumber)
    {
        LotId ??= lotId;
        LotNumber ??= OldGoldReceipt.Cut(lotNumber, 40);
    }
}

/// <summary>Sources of customer metal ledger rows.</summary>
public static class CustomerMetalSources
{
    public const string OldGoldReceipt = "OldGoldReceipt";
    public const string SalesInvoice = "SalesInvoice";
    public const string OldGoldReturn = "OldGoldReturn";

    public static IReadOnlyList<string> All { get; } = [OldGoldReceipt, SalesInvoice, OldGoldReturn];
}

/// <summary>
/// A customer's old-gold metal balance per company + branch + customer + metal (OldGoldExchange.md §1.1, V17): the credited fine weight we owe
/// the customer and the carried value (the receipt values, released at the average carried value per fine gram, OGI-R4). Changed only under a row
/// lock in a posting transaction, always together with a <see cref="CustomerMetalLedgerEntry"/>.
/// </summary>
public sealed class CustomerMetalBalance : IUnitScoped
{
    private CustomerMetalBalance()
    {
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid OrganizationUnitId { get; private set; }

    public Guid CustomerId { get; private set; }

    public string CustomerName { get; private set; } = string.Empty;

    public string CustomerCode { get; private set; } = string.Empty;

    public Guid MetalId { get; private set; }

    public string MetalCode { get; private set; } = string.Empty;

    public decimal FineWeight { get; private set; }

    public decimal CarriedValue { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public uint RowVersion { get; private set; }

    /// <summary>Credits the balance with a posted MetalCredit receipt and returns the ledger row.</summary>
    public CustomerMetalLedgerEntry Credit(OldGoldReceipt receipt, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        CustomerName = receipt.CustomerName;
        CustomerCode = receipt.CustomerCode;
        FineWeight += receipt.CreditedFineWeight;
        CarriedValue += receipt.TotalValue;
        UpdatedAt = at;
        return CustomerMetalLedgerEntry.Create(this, receipt.ReceiptDate, receipt.CreditedFineWeight, receipt.TotalValue, CustomerMetalSources.OldGoldReceipt, receipt.Id,
            receipt.Number!, at);
    }

    /// <summary>
    /// C14b (OGI-R4, OGR-R5): debits the balance by <paramref name="fine"/> (an invoice applying old gold or a balance return) and returns the
    /// ledger row (negative fine and carried value) with the carried value released – the average carried value per fine gram × fine (2 dp), the
    /// whole rest when the balance reaches zero. The caller holds the row lock; a fine above the balance is refused.
    /// </summary>
    public (CustomerMetalLedgerEntry Entry, decimal Carried) Debit(decimal fine, DateOnly date, string sourceType, Guid sourceId, string sourceNumber, DateTimeOffset at)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceNumber);
        if (fine <= 0m || PriceEngine.Weight(fine) != fine || !CustomerMetalSources.All.Contains(sourceType) || sourceType == CustomerMetalSources.OldGoldReceipt)
        {
            throw new DomainException(OldGoldErrors.LineInvalid, "A debit of the metal balance is a fine weight above zero, 3 decimals, of an invoice or a return.");
        }

        if (fine > FineWeight)
        {
            throw new DomainException(OldGoldErrors.BalanceInsufficient,
                $"{CustomerName} has {FineWeight:0.000} g fine {MetalCode} open at this branch; {fine:0.000} g cannot be used.");
        }

        var carried = fine == FineWeight ? CarriedValue : Math.Min(CarriedValue, PriceEngine.Money(CarriedValue * fine / FineWeight));
        FineWeight -= fine;
        CarriedValue -= carried;
        UpdatedAt = at;
        return (CustomerMetalLedgerEntry.Create(this, date, -fine, -carried, sourceType, sourceId, sourceNumber, at), carried);
    }

    /// <summary>The carried value a debit of <paramref name="fine"/> would release now (preview; same rule as <see cref="Debit"/>).</summary>
    public decimal CarriedFor(decimal fine) =>
        fine <= 0m || FineWeight <= 0m ? 0m : fine >= FineWeight ? CarriedValue : Math.Min(CarriedValue, PriceEngine.Money(CarriedValue * fine / FineWeight));
}

/// <summary>An append-only row of the customer metal ledger (credit +, debit −) with its source document (DB guard: no update, no delete).</summary>
public sealed class CustomerMetalLedgerEntry : IUnitScoped
{
    private CustomerMetalLedgerEntry()
    {
    }

    public Guid Id { get; private set; }

    public Guid BalanceId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid OrganizationUnitId { get; private set; }

    public Guid CustomerId { get; private set; }

    public Guid MetalId { get; private set; }

    public DateOnly EntryDate { get; private set; }

    public decimal FineWeight { get; private set; }

    public decimal CarriedValue { get; private set; }

    public decimal BalanceFineAfter { get; private set; }

    public string SourceType { get; private set; } = CustomerMetalSources.OldGoldReceipt;

    public Guid SourceId { get; private set; }

    public string SourceNumber { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    internal static CustomerMetalLedgerEntry Create(CustomerMetalBalance balance, DateOnly date, decimal fine, decimal value, string sourceType, Guid sourceId, string sourceNumber,
        DateTimeOffset at) => new()
    {
        Id = Guid.CreateVersion7(),
        BalanceId = balance.Id,
        OrganizationId = balance.OrganizationId,
        OrganizationUnitId = balance.OrganizationUnitId,
        CustomerId = balance.CustomerId,
        MetalId = balance.MetalId,
        EntryDate = date,
        FineWeight = fine,
        CarriedValue = value,
        BalanceFineAfter = balance.FineWeight,
        SourceType = sourceType,
        SourceId = sourceId,
        SourceNumber = sourceNumber,
        CreatedAt = at,
    };
}
