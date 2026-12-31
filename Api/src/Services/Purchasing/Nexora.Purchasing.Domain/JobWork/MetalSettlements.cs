using Nexora.BuildingBlocks.Domain;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.Returns;

namespace Nexora.Purchasing.Domain.JobWork;

/// <summary>Error codes of fine-gold settlements (KarigarJobWork.md §2.1).</summary>
public static class SettlementErrors
{
    /// <summary>The karigar is owed no metal of the branch and metal (409).</summary>
    public const string NothingOwed = "metal.nothing_owed";

    /// <summary>The settled fine weight is above the owed fine weight (409; over-settlement is not offered, J20).</summary>
    public const string ExceedsOwed = "metal.settlement_exceeds_owed";
}

/// <summary>Status of fine-gold settlements: submitted through Workflow like bills (J19).</summary>
public static class MetalSettlementStatuses
{
    public const string Draft = BillStatuses.Draft;
    public const string Submitted = BillStatuses.Submitted;
    public const string Posted = BillStatuses.Posted;
    public const string Rejected = BillStatuses.Rejected;
    public const string Cancelled = BillStatuses.Cancelled;

    public static IReadOnlyList<string> All { get; } = [Draft, Submitted, Posted, Rejected, Cancelled];
}

/// <summary>A settlement line as computed by the save: weight of an open metal lot of the branch.</summary>
public sealed record SettlementLineValues(Guid LotId, string LotNumber, Guid CategoryId, string CategoryCode, decimal PurityPercent, decimal GrossWeight, decimal FineWeight);

/// <summary>
/// Metal owed to a karigar settled with bullion (<c>MS/…</c>, KarigarJobWork.md §2.1, J18): submitted through Workflow (type
/// <c>purchasing.metal-settlement</c>); the approval answer posts it (karigar ledger Dr, owed fine and value reduced by the payable relieved);
/// Inventory then gives the lot weight out of the company and answers with its cost, after which Purchasing publishes
/// <c>METAL_SETTLEMENT_POSTED</c> with the gain or loss (payable relieved − inventory cost).
/// </summary>
public sealed class MetalSettlement : AuditableAggregateRoot<Guid>, IUnitScoped, IAccountingAnswered
{
    public const int MaxLines = 20;
    public const int NoteMaxLength = 500;

    private readonly List<MetalSettlementLine> lines = [];

    private MetalSettlement()
    {
    }

    public Guid OrganizationId { get; private set; }

    public Guid OrganizationUnitId { get; private set; }

    public Guid PartyId { get; private set; }

    public string PartyName { get; private set; } = string.Empty;

    public string PartyCode { get; private set; } = string.Empty;

    public Guid MetalId { get; private set; }

    public DateOnly SettlementDate { get; private set; }

    public Guid YearId { get; private set; }

    public string? Number { get; private set; }

    public string DraftRef { get; private set; } = string.Empty;

    public string Status { get; private set; } = MetalSettlementStatuses.Draft;

    public decimal TotalFineWeight { get; private set; }

    /// <summary>The share of the owed value taken off <i>Metal payable</i> (set at posting, J17).</summary>
    public decimal? PayableRelieved { get; private set; }

    /// <summary>Inventory's cost of the lot weight given (set by the stock answer).</summary>
    public decimal? InventoryCost { get; private set; }

    /// <summary>Payable relieved − inventory cost: positive is a gain, negative a loss.</summary>
    public decimal? GainLoss { get; private set; }

    public Guid? ApprovalSubmissionId { get; private set; }

    public string? ApprovedBy { get; private set; }

    public DateTimeOffset? ApprovedAt { get; private set; }

    public string? RejectionReason { get; private set; }

    public string StockStatus { get; private set; } = ReturnStockStatuses.NotRequired;

    public Guid? StockDocumentId { get; private set; }

    public string? StockDocumentNumber { get; private set; }

    public string? StockMessage { get; private set; }

    public string AccountingStatus { get; private set; } = BillAccountingStatuses.NotRequired;

    public Guid? JournalId { get; private set; }

    public string? JournalNumber { get; private set; }

    public string? AccountingMessage { get; private set; }

    public DateTimeOffset? PostedAt { get; private set; }

    public string? PostedBy { get; private set; }

    public string? Note { get; private set; }

    public uint RowVersion { get; private set; }

    public IReadOnlyList<MetalSettlementLine> Lines => lines;

    public static MetalSettlement Draft(
        Guid organizationId, Guid unitId, KarigarSnapshot karigar, Guid metalId, DateOnly date, Guid yearId, string? note, IReadOnlyList<SettlementLineValues> values)
    {
        var id = Guid.CreateVersion7();
        var settlement = new MetalSettlement { Id = id, OrganizationId = organizationId, DraftRef = "DRAFT-" + id.ToString("N")[^8..].ToUpperInvariant() };
        settlement.Apply(unitId, karigar, metalId, date, yearId, note, values);
        return settlement;
    }

    public void Apply(Guid unitId, KarigarSnapshot karigar, Guid metalId, DateOnly date, Guid yearId, string? note, IReadOnlyList<SettlementLineValues> values)
    {
        ArgumentNullException.ThrowIfNull(karigar);
        ArgumentNullException.ThrowIfNull(values);
        EnsureStatus(MetalSettlementStatuses.Draft);
        if (values.Count is 0 or > MaxLines)
        {
            throw new DomainException(JobWorkErrors.LineInvalid, $"A settlement has 1 to {MaxLines} lot lines.");
        }

        var created = new List<MetalSettlementLine>();
        var no = 1;
        foreach (var value in values)
        {
            created.Add(MetalSettlementLine.Create(Id, no++, value));
        }

        OrganizationUnitId = unitId;
        PartyId = karigar.PartyId;
        PartyName = karigar.PartyName;
        PartyCode = karigar.PartyCode;
        MetalId = metalId;
        SettlementDate = date;
        YearId = yearId;
        Note = JobWorkMath.Cut(string.IsNullOrWhiteSpace(note) ? null : note.Trim(), NoteMaxLength);
        lines.Clear();
        lines.AddRange(created);
        TotalFineWeight = created.Sum(l => l.FineWeight);
    }

    public void EnsureStatus(params string[] statuses)
    {
        if (!statuses.Contains(Status))
        {
            throw new DomainException(BillErrors.StatusInvalid, $"The settlement is {Status}; this needs {string.Join(" or ", statuses)}.");
        }
    }

    public void Cancel()
    {
        EnsureStatus(MetalSettlementStatuses.Draft);
        Status = MetalSettlementStatuses.Cancelled;
    }

    public void Submit(Guid submissionId)
    {
        EnsureStatus(MetalSettlementStatuses.Draft);
        Status = MetalSettlementStatuses.Submitted;
        ApprovalSubmissionId = submissionId;
    }

    public void Approve(string? by, DateTimeOffset at)
    {
        EnsureStatus(MetalSettlementStatuses.Submitted);
        ApprovedBy = by;
        ApprovedAt = at;
    }

    public void Reject(string reason, string? by, DateTimeOffset at)
    {
        EnsureStatus(MetalSettlementStatuses.Submitted);
        Status = MetalSettlementStatuses.Rejected;
        RejectionReason = JobWorkMath.Cut(reason, PurchaseBill.TextMaxLength);
        ApprovedBy = by;
        ApprovedAt = at;
    }

    /// <summary>Posted under its number with the payable relieved: stock Pending (Inventory gives the metal), accounting Pending (after the stock answer).</summary>
    public void Post(string number, decimal payableRelieved, string by, DateTimeOffset at)
    {
        EnsureStatus(MetalSettlementStatuses.Submitted);
        if (payableRelieved <= 0)
        {
            throw new DomainException(SettlementErrors.NothingOwed, "The settlement relieves no metal payable.");
        }

        Number = number;
        PayableRelieved = JobWorkMath.Money(payableRelieved);
        Status = MetalSettlementStatuses.Posted;
        PostedBy = by;
        PostedAt = at;
        StockStatus = ReturnStockStatuses.Pending;
        AccountingStatus = BillAccountingStatuses.Pending;
    }

    /// <summary>
    /// Inventory gave the metal (<c>JobWorkStockRecordedV1</c>): the stock document, the cost per line, the inventory cost and the gain or
    /// loss. False when the settlement was not waiting (a repeated answer changes nothing).
    /// </summary>
    public bool StockRecorded(Guid stockDocumentId, string stockDocumentNumber, IReadOnlyDictionary<Guid, decimal> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (Status != MetalSettlementStatuses.Posted || StockStatus is not (ReturnStockStatuses.Pending or ReturnStockStatuses.Failed))
        {
            return false;
        }

        foreach (var line in lines)
        {
            line.SetStock(values.GetValueOrDefault(line.Id));
        }

        StockStatus = ReturnStockStatuses.Issued;
        StockDocumentId = stockDocumentId;
        StockDocumentNumber = stockDocumentNumber;
        StockMessage = null;
        InventoryCost = JobWorkMath.Money(lines.Sum(l => l.StockValue ?? 0m));
        GainLoss = (PayableRelieved ?? 0m) - InventoryCost;
        return true;
    }

    public void StockRefused(string reasonCode, string message)
    {
        if (Status != MetalSettlementStatuses.Posted || StockStatus != ReturnStockStatuses.Pending)
        {
            return;
        }

        StockStatus = ReturnStockStatuses.Failed;
        StockMessage = JobWorkMath.Cut($"{reasonCode}: {message}", PurchaseReturn.MessageMaxLength);
    }

    public void RetryStock()
    {
        EnsureStatus(MetalSettlementStatuses.Posted);
        if (StockStatus != ReturnStockStatuses.Failed)
        {
            throw new DomainException(ReturnErrors.StockStatusInvalid, $"The stock of the settlement is {StockStatus}; only a failed stock posting is retried.");
        }

        StockStatus = ReturnStockStatuses.Pending;
    }

    public void AccountingCompleted(Guid journalId, string journalNumber)
    {
        AccountingStatus = BillAccountingStatuses.Posted;
        JournalId = journalId;
        JournalNumber = journalNumber;
        AccountingMessage = null;
    }

    public void AccountingFailed(string reasonCode, string message)
    {
        if (AccountingStatus == BillAccountingStatuses.Posted)
        {
            return;
        }

        AccountingStatus = BillAccountingStatuses.Failed;
        AccountingMessage = JobWorkMath.Cut($"{reasonCode}: {message}", PurchaseReturn.MessageMaxLength);
    }
}

/// <summary>A lot line of a settlement: lot weight given, its fine weight and – after Inventory's answer – its cost.</summary>
public sealed class MetalSettlementLine
{
    private MetalSettlementLine()
    {
    }

    public Guid Id { get; private set; }

    public Guid SettlementId { get; private set; }

    public int LineNo { get; private set; }

    public Guid LotId { get; private set; }

    public string LotNumber { get; private set; } = string.Empty;

    public Guid CategoryId { get; private set; }

    public string CategoryCode { get; private set; } = string.Empty;

    public decimal PurityPercent { get; private set; }

    public decimal GrossWeight { get; private set; }

    public decimal FineWeight { get; private set; }

    public decimal? StockValue { get; private set; }

    internal static MetalSettlementLine Create(Guid settlementId, int lineNo, SettlementLineValues v)
    {
        if (v.GrossWeight <= 0 || !BillMath.IsWeight(v.GrossWeight) || v.FineWeight <= 0 || !BillMath.IsWeight(v.FineWeight))
        {
            throw new DomainException(JobWorkErrors.LineInvalid, $"Line {lineNo}: the gross weight is above 0 grams with at most 3 decimals.");
        }

        if (v.PurityPercent is <= 0 or > 100)
        {
            throw new DomainException(JobWorkErrors.LineInvalid, $"Line {lineNo}: the purity is above 0 and at most 100 %.");
        }

        return new MetalSettlementLine
        {
            Id = Guid.CreateVersion7(),
            SettlementId = settlementId,
            LineNo = lineNo,
            LotId = v.LotId,
            LotNumber = v.LotNumber,
            CategoryId = v.CategoryId,
            CategoryCode = v.CategoryCode,
            PurityPercent = v.PurityPercent,
            GrossWeight = v.GrossWeight,
            FineWeight = v.FineWeight,
        };
    }

    internal void SetStock(decimal value) => StockValue = value;
}
