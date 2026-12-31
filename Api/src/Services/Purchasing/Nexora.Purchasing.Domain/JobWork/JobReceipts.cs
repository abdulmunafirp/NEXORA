using System.Text.RegularExpressions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.Returns;

namespace Nexora.Purchasing.Domain.JobWork;

/// <summary>A finished piece as computed by the save (weights, consumption and charges of its job order line).</summary>
public sealed record ReceiptPieceValues(
    Guid JobOrderLineId, Guid CategoryId, string CategoryCode, Guid? DesignId, Guid PurityId, decimal PurityPercent, string Description, string? StoneDetails,
    decimal GrossWeight, decimal StoneWeight, decimal NetWeight, decimal FineWeight, decimal AllowanceWeight, decimal WastagePercent, decimal MakingPerGram,
    string? Huid, decimal StoneValue, decimal HallmarkCharge, decimal MakingAmount, decimal OwedValue)
{
    public decimal Consumption => FineWeight + AllowanceWeight;
}

/// <summary>The metal side of a receipt (J8, J10): consumption, the part from the karigar's balance, owed metal and its value.</summary>
public sealed record ReceiptMetal(
    decimal NetFineWeight, decimal AllowanceWeight, decimal ConsumedWeight, decimal FromBalanceWeight, decimal OwedWeight, decimal? BoardRate, decimal? BasisPurityPercent,
    decimal OwedValue);

/// <summary>
/// Finished pieces delivered by a karigar against an open job order (KarigarJobWork.md §1.4), numbered <c>JR/…</c> and posted at once:
/// the karigar's metal is consumed (net fine + wastage allowance), the excess over the karigar's holding is owed metal at the board rate,
/// Inventory creates the tagged pieces and answers with their cost; Purchasing then publishes <c>JOBWORK_METAL_RECEIVED</c>.
/// </summary>
public sealed partial class JobReceipt : AuditableAggregateRoot<Guid>, IUnitScoped, IAccountingAnswered
{
    public const int MaxPieces = 100;
    public const int NoteMaxLength = 500;
    public const int KarigarRefMaxLength = 40;

    private readonly List<JobReceiptPiece> pieces = [];

    private JobReceipt()
    {
    }

    public Guid OrganizationId { get; private set; }

    public Guid OrganizationUnitId { get; private set; }

    public Guid PartyId { get; private set; }

    public string PartyName { get; private set; } = string.Empty;

    public string PartyCode { get; private set; } = string.Empty;

    public Guid JobOrderId { get; private set; }

    public string JobOrderNumber { get; private set; } = string.Empty;

    public DateOnly ReceiptDate { get; private set; }

    public Guid YearId { get; private set; }

    public string? Number { get; private set; }

    public string DraftRef { get; private set; } = string.Empty;

    public string Status { get; private set; } = JobWorkDocumentStatuses.Draft;

    public string? KarigarRef { get; private set; }

    public Guid LocationId { get; private set; }

    public Guid MetalId { get; private set; }

    public decimal NetFineWeight { get; private set; }

    public decimal AllowanceWeight { get; private set; }

    public decimal ConsumedWeight { get; private set; }

    public decimal FromBalanceWeight { get; private set; }

    public decimal OwedWeight { get; private set; }

    public decimal? BoardRate { get; private set; }

    public decimal? BasisPurityPercent { get; private set; }

    public decimal OwedValue { get; private set; }

    public decimal MakingAmount { get; private set; }

    public decimal StoneAmount { get; private set; }

    public decimal HallmarkAmount { get; private set; }

    /// <summary>Value of the karigar's metal consumed (Inventory's answer).</summary>
    public decimal? ConsumedValue { get; private set; }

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

    public IReadOnlyList<JobReceiptPiece> Pieces => pieces;

    public decimal Charges => MakingAmount + StoneAmount + HallmarkAmount;

    public static bool IsHuid(string value) => HuidPattern().IsMatch(value);

    public static JobReceipt Draft(
        Guid organizationId, JobOrder order, DateOnly date, Guid yearId, Guid locationId, string? karigarRef, string? note, Guid metalId, ReceiptMetal metal,
        IReadOnlyList<ReceiptPieceValues> values)
    {
        ArgumentNullException.ThrowIfNull(order);
        var id = Guid.CreateVersion7();
        var receipt = new JobReceipt { Id = id, OrganizationId = organizationId, DraftRef = "DRAFT-" + id.ToString("N")[^8..].ToUpperInvariant() };
        receipt.Apply(order, date, yearId, locationId, karigarRef, note, metalId, metal, values);
        return receipt;
    }

    public void Apply(JobOrder order, DateOnly date, Guid yearId, Guid locationId, string? karigarRef, string? note, Guid metalId, ReceiptMetal metal,
        IReadOnlyList<ReceiptPieceValues> values)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(metal);
        ArgumentNullException.ThrowIfNull(values);
        EnsureStatus(JobWorkDocumentStatuses.Draft);
        if (JobOrderId != Guid.Empty && JobOrderId != order.Id)
        {
            throw new DomainException(JobWorkErrors.OrderInvalid, "The job order of a receipt does not change; cancel it and enter a new one.");
        }

        if (values.Count is 0 or > MaxPieces)
        {
            throw new DomainException(JobWorkErrors.LineInvalid, $"A receipt has 1 to {MaxPieces} pieces.");
        }

        var duplicate = values.Where(v => v.Huid is not null).GroupBy(v => v.Huid!, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            throw new DomainException(JobWorkErrors.HuidDuplicate, $"HUID {duplicate.Key} appears more than once on the receipt.");
        }

        if (metal.FromBalanceWeight + metal.OwedWeight != metal.ConsumedWeight || (metal.OwedWeight > 0 && (metal.BoardRate is null || metal.BasisPurityPercent is null)))
        {
            throw new DomainException(JobWorkErrors.LineInvalid, "The receipt's metal does not add up.");
        }

        var created = new List<JobReceiptPiece>();
        var no = 1;
        foreach (var value in values)
        {
            created.Add(JobReceiptPiece.Create(Id, no++, value));
        }

        OrganizationUnitId = order.OrganizationUnitId;
        PartyId = order.PartyId;
        PartyName = order.PartyName;
        PartyCode = order.PartyCode;
        JobOrderId = order.Id;
        JobOrderNumber = order.Number ?? order.DraftRef;
        ReceiptDate = date;
        YearId = yearId;
        LocationId = locationId;
        KarigarRef = JobWorkMath.Cut(string.IsNullOrWhiteSpace(karigarRef) ? null : karigarRef.Trim(), KarigarRefMaxLength);
        Note = JobWorkMath.Cut(string.IsNullOrWhiteSpace(note) ? null : note.Trim(), NoteMaxLength);
        MetalId = metalId;
        NetFineWeight = metal.NetFineWeight;
        AllowanceWeight = metal.AllowanceWeight;
        ConsumedWeight = metal.ConsumedWeight;
        FromBalanceWeight = metal.FromBalanceWeight;
        OwedWeight = metal.OwedWeight;
        BoardRate = metal.OwedWeight > 0 ? metal.BoardRate : null;
        BasisPurityPercent = metal.OwedWeight > 0 ? metal.BasisPurityPercent : null;
        OwedValue = metal.OwedValue;
        pieces.Clear();
        pieces.AddRange(created);
        MakingAmount = created.Sum(p => p.MakingAmount);
        StoneAmount = created.Sum(p => p.StoneValue);
        HallmarkAmount = created.Sum(p => p.HallmarkCharge);
    }

    public void EnsureStatus(params string[] statuses)
    {
        if (!statuses.Contains(Status))
        {
            throw new DomainException(BillErrors.StatusInvalid, $"The receipt is {Status}; this needs {string.Join(" or ", statuses)}.");
        }
    }

    public void Cancel()
    {
        EnsureStatus(JobWorkDocumentStatuses.Draft);
        Status = JobWorkDocumentStatuses.Cancelled;
    }

    public void Post(string number, string by, DateTimeOffset at)
    {
        EnsureStatus(JobWorkDocumentStatuses.Draft);
        Number = number;
        Status = JobWorkDocumentStatuses.Posted;
        PostedBy = by;
        PostedAt = at;
        StockStatus = ReturnStockStatuses.Pending;
        AccountingStatus = BillAccountingStatuses.Pending;
    }

    /// <summary>
    /// Inventory created the pieces (<c>JobWorkStockRecordedV1</c>): piece, tag and cost per piece and the consumed value. False when the
    /// receipt was not waiting (a repeated answer changes nothing).
    /// </summary>
    public bool StockRecorded(Guid stockDocumentId, string stockDocumentNumber, IReadOnlyDictionary<Guid, (decimal Cost, Guid? PieceId, string? TagNo)> values, decimal consumedValue)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (Status != JobWorkDocumentStatuses.Posted || StockStatus is not (ReturnStockStatuses.Pending or ReturnStockStatuses.Failed))
        {
            return false;
        }

        foreach (var piece in pieces)
        {
            var (cost, pieceId, tagNo) = values.TryGetValue(piece.Id, out var v) ? v : (0m, null, null);
            piece.SetStock(cost, pieceId, tagNo);
        }

        StockStatus = ReturnStockStatuses.Issued;
        StockDocumentId = stockDocumentId;
        StockDocumentNumber = stockDocumentNumber;
        StockMessage = null;
        ConsumedValue = consumedValue;
        if (JobWorkMath.Money(pieces.Sum(p => p.CostValue ?? 0m)) == 0m)
        {
            AccountingStatus = BillAccountingStatuses.NotRequired;
        }

        return true;
    }

    public void StockRefused(string reasonCode, string message)
    {
        if (Status != JobWorkDocumentStatuses.Posted || StockStatus != ReturnStockStatuses.Pending)
        {
            return;
        }

        StockStatus = ReturnStockStatuses.Failed;
        StockMessage = JobWorkMath.Cut($"{reasonCode}: {message}", PurchaseReturn.MessageMaxLength);
    }

    public void RetryStock()
    {
        EnsureStatus(JobWorkDocumentStatuses.Posted);
        if (StockStatus != ReturnStockStatuses.Failed)
        {
            throw new DomainException(ReturnErrors.StockStatusInvalid, $"The stock of the receipt is {StockStatus}; only a failed stock posting is retried.");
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

    [GeneratedRegex("^[A-Z0-9]{6}$", RegexOptions.CultureInvariant)]
    private static partial Regex HuidPattern();
}

/// <summary>A finished piece of a receipt; Inventory's answer adds the piece, its tag and cost.</summary>
public sealed class JobReceiptPiece
{
    private JobReceiptPiece()
    {
    }

    public Guid Id { get; private set; }

    public Guid ReceiptId { get; private set; }

    public int LineNo { get; private set; }

    public Guid JobOrderLineId { get; private set; }

    public Guid CategoryId { get; private set; }

    public string CategoryCode { get; private set; } = string.Empty;

    public Guid? DesignId { get; private set; }

    public Guid PurityId { get; private set; }

    public decimal PurityPercent { get; private set; }

    public string Description { get; private set; } = string.Empty;

    public string? StoneDetails { get; private set; }

    public decimal GrossWeight { get; private set; }

    public decimal StoneWeight { get; private set; }

    public decimal NetWeight { get; private set; }

    public decimal FineWeight { get; private set; }

    public decimal AllowanceWeight { get; private set; }

    public decimal WastagePercent { get; private set; }

    public decimal MakingPerGram { get; private set; }

    public string? Huid { get; private set; }

    public decimal StoneValue { get; private set; }

    public decimal HallmarkCharge { get; private set; }

    public decimal MakingAmount { get; private set; }

    public decimal OwedValue { get; private set; }

    public Guid? PieceId { get; private set; }

    public string? TagNo { get; private set; }

    public decimal? CostValue { get; private set; }

    public decimal Consumption => FineWeight + AllowanceWeight;

    internal static JobReceiptPiece Create(Guid receiptId, int lineNo, ReceiptPieceValues v)
    {
        var description = v.Description?.Trim() ?? string.Empty;
        if (description.Length is 0 or > JobOrder.DescriptionMaxLength)
        {
            throw new DomainException(JobWorkErrors.LineInvalid, $"Piece {lineNo}: the description has 1 to {JobOrder.DescriptionMaxLength} characters.");
        }

        if (v.GrossWeight <= 0 || !BillMath.IsWeight(v.GrossWeight) || v.StoneWeight < 0 || !BillMath.IsWeight(v.StoneWeight) || v.NetWeight != v.GrossWeight - v.StoneWeight
            || v.NetWeight <= 0)
        {
            throw new DomainException(JobWorkErrors.LineInvalid, $"Piece {lineNo}: gross above 0, stone 0 or more and net (gross − stone) above 0 (grams, 3 decimals).");
        }

        if (v.StoneValue < 0 || !BillMath.IsMoney(v.StoneValue) || v.HallmarkCharge < 0 || !BillMath.IsMoney(v.HallmarkCharge))
        {
            throw new DomainException(JobWorkErrors.LineInvalid, $"Piece {lineNo}: stone value and hallmark charge are zero or more with at most 2 decimals.");
        }

        if (v.Huid is not null && !JobReceipt.IsHuid(v.Huid))
        {
            throw new DomainException(JobWorkErrors.LineInvalid, $"Piece {lineNo}: the HUID has 6 upper-case letters or digits.");
        }

        return new JobReceiptPiece
        {
            Id = Guid.CreateVersion7(),
            ReceiptId = receiptId,
            LineNo = lineNo,
            JobOrderLineId = v.JobOrderLineId,
            CategoryId = v.CategoryId,
            CategoryCode = v.CategoryCode,
            DesignId = v.DesignId,
            PurityId = v.PurityId,
            PurityPercent = v.PurityPercent,
            Description = description,
            StoneDetails = JobWorkMath.Cut(string.IsNullOrWhiteSpace(v.StoneDetails) ? null : v.StoneDetails.Trim(), JobOrder.StoneDetailsMaxLength),
            GrossWeight = v.GrossWeight,
            StoneWeight = v.StoneWeight,
            NetWeight = v.NetWeight,
            FineWeight = v.FineWeight,
            AllowanceWeight = v.AllowanceWeight,
            WastagePercent = v.WastagePercent,
            MakingPerGram = v.MakingPerGram,
            Huid = v.Huid,
            StoneValue = v.StoneValue,
            HallmarkCharge = v.HallmarkCharge,
            MakingAmount = v.MakingAmount,
            OwedValue = v.OwedValue,
        };
    }

    internal void SetStock(decimal cost, Guid? pieceId, string? tagNo)
    {
        CostValue = cost;
        PieceId = pieceId;
        TagNo = tagNo;
    }
}
