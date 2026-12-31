using Nexora.BuildingBlocks.Domain;
using Nexora.Purchasing.Domain.Bills;

namespace Nexora.Purchasing.Domain.Returns;

/// <summary>Stock status of a purchase return (Phase4_Database_Design.md §14.4).</summary>
public static class ReturnStockStatuses
{
    /// <summary>A value-only return (Stone / Service lines): no stock moves.</summary>
    public const string NotRequired = "NotRequired";

    /// <summary>Posted; Inventory has not answered yet.</summary>
    public const string Pending = "Pending";

    /// <summary>Inventory issued the stock (<c>StockReturnRecordedV1</c>).</summary>
    public const string Issued = "Issued";

    /// <summary>Inventory refused the issue (<c>StockReturnRefusedV1</c>); no accounting until a retry succeeds.</summary>
    public const string Failed = "Failed";
}

/// <summary>Error codes of purchase returns (SupplierBills.md §2).</summary>
public static class ReturnErrors
{
    public const string BillInvalid = "return.bill_invalid";
    public const string ExceedsBill = "return.exceeds_bill";
    public const string StockUnavailable = "return.stock_unavailable";
    public const string LineInvalid = "return.line_invalid";
    public const string ReasonInvalid = "return.reason_invalid";
    public const string StockStatusInvalid = "return.stock_status_invalid";
}

/// <summary>The header of a return as saved (supplier and bill facts copied from the posted bill).</summary>
public sealed record ReturnHeader(
    Guid BillId, string BillNumber, Guid PartyId, string PartyName, string PartyCode, PartySnapshot Party, DateOnly ReturnDate, Guid YearId, bool InterState,
    string TaxTreatment, decimal RoundOff, string Reason);

/// <summary>A return line as computed by the save (weights, amount and tax shares of the bill line); the domain checks its invariants.</summary>
public sealed record ReturnLineValues(
    Guid BillLineId, string LineKind, Guid CategoryId, string CategoryCode, Guid? LotId, IReadOnlyList<Guid> PieceIds, IReadOnlyList<string> TagNumbers,
    decimal? GrossWeight, decimal? NetWeight, decimal? FineWeight, decimal Amount, decimal Cgst, decimal Sgst, decimal Utgst, decimal Igst, decimal Cess);

/// <summary>
/// A purchase return / debit note against one posted supplier bill (SupplierBills.md §2.1–§2.4): a draft with lines that refer to the
/// bill's lines, submitted to Workflow, numbered (<c>DN/…</c>) and immutable once posted (guard trigger). A posted return later records
/// Inventory's stock answer (stock value per line) and the Accounting Engine's answer.
/// </summary>
public sealed class PurchaseReturn : AuditableAggregateRoot<Guid>, IUnitScoped, IAccountingAnswered
{
    public const int MaxLines = 200;
    public const int ReasonMinLength = 3;
    public const int ReasonMaxLength = 500;
    public const int MessageMaxLength = 500;

    private readonly List<PurchaseReturnLine> lines = [];

    private PurchaseReturn()
    {
    }

    public Guid OrganizationId { get; private set; }

    public Guid OrganizationUnitId { get; private set; }

    public Guid BillId { get; private set; }

    public string BillNumber { get; private set; } = string.Empty;

    public Guid PartyId { get; private set; }

    public string PartyName { get; private set; } = string.Empty;

    public string PartyCode { get; private set; } = string.Empty;

    public string? PartyGstin { get; private set; }

    public string? PartyStateCode { get; private set; }

    public string? PartyRegistrationType { get; private set; }

    public string? PartyAddress { get; private set; }

    public DateOnly ReturnDate { get; private set; }

    public Guid YearId { get; private set; }

    public string? Number { get; private set; }

    public string DraftRef { get; private set; } = string.Empty;

    public string Status { get; private set; } = BillStatuses.Draft;

    public string Reason { get; private set; } = string.Empty;

    public bool InterState { get; private set; }

    public string TaxTreatment { get; private set; } = TaxTreatments.Charged;

    public decimal TaxableAmount { get; private set; }

    public decimal TaxAmount { get; private set; }

    public decimal RoundOff { get; private set; }

    public decimal TotalAmount { get; private set; }

    /// <summary>Inventory's value of the returned stock (Σ of the lines; set by the stock answer).</summary>
    public decimal? StockValue { get; private set; }

    public Guid? ApprovalSubmissionId { get; private set; }

    public string? ApprovedBy { get; private set; }

    public DateTimeOffset? ApprovedAt { get; private set; }

    public string? PostedBy { get; private set; }

    public DateTimeOffset? PostedAt { get; private set; }

    public string? RejectionReason { get; private set; }

    public string AccountingStatus { get; private set; } = BillAccountingStatuses.NotRequired;

    public Guid? JournalId { get; private set; }

    public string? JournalNumber { get; private set; }

    public string? AccountingMessage { get; private set; }

    public string StockStatus { get; private set; } = ReturnStockStatuses.NotRequired;

    public Guid? StockDocumentId { get; private set; }

    public string? StockDocumentNumber { get; private set; }

    public string? StockMessage { get; private set; }

    public uint RowVersion { get; private set; }

    public IReadOnlyList<PurchaseReturnLine> Lines => lines;

    public bool HasStockLines => lines.Any(l => BillLineKinds.IsStock(l.LineKind));

    public static PurchaseReturn Draft(Guid organizationId, Guid unitId, ReturnHeader header, IReadOnlyList<ReturnLineValues> lineValues)
    {
        var id = Guid.CreateVersion7();
        var purchaseReturn = new PurchaseReturn
        {
            Id = id,
            OrganizationId = organizationId,
            OrganizationUnitId = unitId,
            DraftRef = "DRAFT-" + id.ToString("N")[^8..].ToUpperInvariant(),
        };
        purchaseReturn.Apply(unitId, header, lineValues);
        return purchaseReturn;
    }

    /// <summary>Replaces header and lines of a draft; the totals follow (taxable + tax + round-off).</summary>
    public void Apply(Guid unitId, ReturnHeader header, IReadOnlyList<ReturnLineValues> lineValues)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(lineValues);
        EnsureStatus(BillStatuses.Draft);
        if (BillId != Guid.Empty && BillId != header.BillId)
        {
            throw new DomainException(ReturnErrors.BillInvalid, "The bill of a return does not change; cancel it and enter a new one.");
        }

        var reason = header.Reason?.Trim() ?? string.Empty;
        if (reason.Length is < ReasonMinLength or > ReasonMaxLength)
        {
            throw new DomainException(ReturnErrors.ReasonInvalid, $"Give the reason of the return ({ReasonMinLength} to {ReasonMaxLength} characters).");
        }

        if (lineValues.Count is 0 or > MaxLines)
        {
            throw new DomainException(ReturnErrors.LineInvalid, $"A return has 1 to {MaxLines} lines.");
        }

        if (lineValues.GroupBy(l => l.BillLineId).Any(g => g.Count() > 1))
        {
            throw new DomainException(ReturnErrors.LineInvalid, "Each bill line appears once on a return.");
        }

        if (!BillMath.IsMoney(header.RoundOff))
        {
            throw new DomainException(BillErrors.RoundOffInvalid, "The round-off has at most 2 decimals.");
        }

        var created = new List<PurchaseReturnLine>();
        var no = 1;
        foreach (var value in lineValues)
        {
            created.Add(PurchaseReturnLine.Create(Id, no++, value));
        }

        var taxable = created.Sum(l => l.Amount);
        var tax = created.Sum(l => l.TaxAmount);
        if (taxable + tax + header.RoundOff < 0)
        {
            throw new DomainException(BillErrors.RoundOffInvalid, "The round-off cannot make the total negative.");
        }

        OrganizationUnitId = unitId;
        BillId = header.BillId;
        BillNumber = header.BillNumber;
        PartyId = header.PartyId;
        PartyName = header.PartyName;
        PartyCode = header.PartyCode;
        PartyGstin = header.Party.Gstin;
        PartyStateCode = header.Party.StateCode;
        PartyRegistrationType = header.Party.RegistrationType;
        PartyAddress = Cut(header.Party.Address, 600);
        ReturnDate = header.ReturnDate;
        YearId = header.YearId;
        InterState = header.InterState;
        TaxTreatment = header.TaxTreatment;
        RoundOff = header.RoundOff;
        Reason = reason;
        lines.Clear();
        lines.AddRange(created);
        TaxableAmount = taxable;
        TaxAmount = tax;
        TotalAmount = taxable + tax + header.RoundOff;
    }

    public void EnsureStatus(params string[] statuses)
    {
        if (!statuses.Contains(Status))
        {
            throw new DomainException(BillErrors.StatusInvalid, $"The return is {Status}; this needs {string.Join(" or ", statuses)}.");
        }
    }

    public void Cancel()
    {
        EnsureStatus(BillStatuses.Draft);
        Status = BillStatuses.Cancelled;
    }

    public void Submit(Guid submissionId)
    {
        EnsureStatus(BillStatuses.Draft);
        Status = BillStatuses.Submitted;
        ApprovalSubmissionId = submissionId;
    }

    public void Approve(string? by, DateTimeOffset at)
    {
        EnsureStatus(BillStatuses.Submitted);
        ApprovedBy = by;
        ApprovedAt = at;
    }

    public void Reject(string reason, string? by, DateTimeOffset at)
    {
        EnsureStatus(BillStatuses.Submitted);
        Status = BillStatuses.Rejected;
        RejectionReason = Cut(reason, PurchaseBill.TextMaxLength);
        ApprovedBy = by;
        ApprovedAt = at;
    }

    public void AssignNumber(string number)
    {
        EnsureStatus(BillStatuses.Submitted);
        Number = number;
    }

    /// <summary>Posted under its number: stock Pending (stock lines) or NotRequired; accounting Pending (published after the stock answer).</summary>
    public void Post(string by, DateTimeOffset at)
    {
        EnsureStatus(BillStatuses.Submitted);
        if (Number is null)
        {
            throw new DomainException(BillErrors.StatusInvalid, "The return has no number yet.");
        }

        Status = BillStatuses.Posted;
        PostedBy = by;
        PostedAt = at;
        AccountingStatus = BillAccountingStatuses.Pending;
        StockStatus = HasStockLines ? ReturnStockStatuses.Pending : ReturnStockStatuses.NotRequired;
        if (!HasStockLines)
        {
            StockValue = 0;
        }
    }

    /// <summary>
    /// Inventory issued the stock (<c>StockReturnRecordedV1</c>): the stock document and the stock value per line. Returns false when the
    /// return was not waiting for it (a repeated answer changes nothing, so the accounting event is published once).
    /// </summary>
    public bool StockIssued(Guid stockDocumentId, string stockDocumentNumber, IReadOnlyDictionary<Guid, decimal> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (Status != BillStatuses.Posted || StockStatus is not (ReturnStockStatuses.Pending or ReturnStockStatuses.Failed))
        {
            return false;
        }

        foreach (var line in lines.Where(l => BillLineKinds.IsStock(l.LineKind)))
        {
            line.SetStockValue(values.TryGetValue(line.Id, out var value) ? value : 0m);
        }

        StockStatus = ReturnStockStatuses.Issued;
        StockDocumentId = stockDocumentId;
        StockDocumentNumber = stockDocumentNumber;
        StockMessage = null;
        StockValue = lines.Sum(l => l.StockValue ?? 0m);
        return true;
    }

    /// <summary>Inventory refused the issue (<c>StockReturnRefusedV1</c>): stock Failed with the reason; accounting stays Pending.</summary>
    public void StockRefused(string reasonCode, string message)
    {
        if (Status != BillStatuses.Posted || StockStatus != ReturnStockStatuses.Pending)
        {
            return;
        }

        StockStatus = ReturnStockStatuses.Failed;
        StockMessage = Cut($"{reasonCode}: {message}", MessageMaxLength);
    }

    /// <summary><i>Retry stock issue</i>: a return whose stock issue failed waits for Inventory again.</summary>
    public void RetryStock()
    {
        EnsureStatus(BillStatuses.Posted);
        if (StockStatus != ReturnStockStatuses.Failed)
        {
            throw new DomainException(ReturnErrors.StockStatusInvalid, $"The stock of the return is {StockStatus}; only a failed stock issue is retried.");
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
        AccountingMessage = Cut($"{reasonCode}: {message}", MessageMaxLength);
    }

    private static string? Cut(string? value, int max) => value is null ? null : value.Length <= max ? value : value[..max];
}

/// <summary>
/// A line of a purchase return (SupplierBills.md §2.1): the bill line it returns, the returned gross weight and the stock it takes back
/// (the bill line's lot, or tagged pieces made from that lot), the amount and the tax shares of the bill line. Stone / Service lines are
/// value only.
/// </summary>
public sealed class PurchaseReturnLine
{
    public const int TagMaxLength = 40;

    private PurchaseReturnLine()
    {
    }

    public Guid Id { get; private set; }

    public Guid ReturnId { get; private set; }

    public Guid BillLineId { get; private set; }

    public int LineNo { get; private set; }

    public string LineKind { get; private set; } = BillLineKinds.Metal;

    public Guid CategoryId { get; private set; }

    public string CategoryCode { get; private set; } = string.Empty;

    public Guid? LotId { get; private set; }

    public Guid[] PieceIds { get; private set; } = [];

    public string[] TagNumbers { get; private set; } = [];

    public decimal? GrossWeight { get; private set; }

    /// <summary>Metal weight of the returned stock: taken from the lot (gross without its share of stones) or the pieces' net weight.</summary>
    public decimal? NetWeight { get; private set; }

    public decimal? FineWeight { get; private set; }

    public decimal Amount { get; private set; }

    public decimal CgstAmount { get; private set; }

    public decimal SgstAmount { get; private set; }

    public decimal UtgstAmount { get; private set; }

    public decimal IgstAmount { get; private set; }

    public decimal CessAmount { get; private set; }

    public decimal TaxAmount { get; private set; }

    /// <summary>Inventory's value of the returned stock (set once by the stock answer).</summary>
    public decimal? StockValue { get; private set; }

    internal static PurchaseReturnLine Create(Guid returnId, int lineNo, ReturnLineValues v)
    {
        var stock = BillLineKinds.IsStock(v.LineKind);
        if (!BillLineKinds.All.Contains(v.LineKind))
        {
            throw new DomainException(ReturnErrors.LineInvalid, $"Line {lineNo}: unknown line kind.");
        }

        if (v.Amount <= 0 || !BillMath.IsMoney(v.Amount))
        {
            throw new DomainException(ReturnErrors.LineInvalid, $"Line {lineNo}: the amount is above zero with at most 2 decimals.");
        }

        var taxes = new[] { v.Cgst, v.Sgst, v.Utgst, v.Igst, v.Cess };
        if (taxes.Any(t => t < 0 || !BillMath.IsMoney(t)))
        {
            throw new DomainException(ReturnErrors.LineInvalid, $"Line {lineNo}: the tax shares are zero or more with at most 2 decimals.");
        }

        if (stock)
        {
            if (v.GrossWeight is not { } gross || gross <= 0 || !BillMath.IsWeight(gross) || v.NetWeight is not { } net || net <= 0 || net > gross || !BillMath.IsWeight(net)
                || v.FineWeight is not { } fine || fine <= 0 || !BillMath.IsWeight(fine))
            {
                throw new DomainException(ReturnErrors.LineInvalid, $"Line {lineNo}: a metal or jewellery line returns a gross weight above 0 (grams, 3 decimals).");
            }

            if ((v.LotId is null) == (v.PieceIds.Count == 0) || (v.PieceIds.Count > 0 && v.LineKind != BillLineKinds.Jewellery))
            {
                throw new DomainException(ReturnErrors.LineInvalid, $"Line {lineNo}: return either weight of the bill's lot or jewellery pieces tagged from it.");
            }
        }
        else if (v.GrossWeight is not null || v.NetWeight is not null || v.LotId is not null || v.PieceIds.Count > 0)
        {
            throw new DomainException(ReturnErrors.LineInvalid, $"Line {lineNo}: stone and service lines return a value only (no weight or stock).");
        }

        if (v.TagNumbers.Any(t => string.IsNullOrWhiteSpace(t) || t.Length > TagMaxLength))
        {
            throw new DomainException(ReturnErrors.LineInvalid, $"Line {lineNo}: tag numbers have 1 to {TagMaxLength} characters.");
        }

        return new PurchaseReturnLine
        {
            Id = Guid.CreateVersion7(),
            ReturnId = returnId,
            BillLineId = v.BillLineId,
            LineNo = lineNo,
            LineKind = v.LineKind,
            CategoryId = v.CategoryId,
            CategoryCode = v.CategoryCode,
            LotId = stock && v.PieceIds.Count == 0 ? v.LotId : null,
            PieceIds = [.. v.PieceIds],
            TagNumbers = [.. v.TagNumbers],
            GrossWeight = stock ? v.GrossWeight : null,
            NetWeight = stock ? v.NetWeight : null,
            FineWeight = stock ? v.FineWeight : null,
            Amount = v.Amount,
            CgstAmount = v.Cgst,
            SgstAmount = v.Sgst,
            UtgstAmount = v.Utgst,
            IgstAmount = v.Igst,
            CessAmount = v.Cess,
            TaxAmount = taxes.Sum(),
        };
    }

    internal void SetStockValue(decimal value) => StockValue = value;
}
