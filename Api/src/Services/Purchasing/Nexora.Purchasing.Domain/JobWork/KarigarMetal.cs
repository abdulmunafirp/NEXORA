using Nexora.BuildingBlocks.Domain;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.Returns;

namespace Nexora.Purchasing.Domain.JobWork;

/// <summary>Kinds of karigar metal documents (KarigarJobWork.md §1.3).</summary>
public static class MetalDocumentKinds
{
    public const string Issue = "Issue";
    public const string Return = "Return";

    public static IReadOnlyList<string> All { get; } = [Issue, Return];
}

/// <summary>Status of metal documents and job-work receipts: posted without Workflow (J11).</summary>
public static class JobWorkDocumentStatuses
{
    public const string Draft = BillStatuses.Draft;
    public const string Posted = BillStatuses.Posted;
    public const string Cancelled = BillStatuses.Cancelled;

    public static IReadOnlyList<string> All { get; } = [Draft, Posted, Cancelled];
}

/// <summary>A metal document line as computed by the save: an issue takes weight of a branch lot, a return brings metal to a location.</summary>
public sealed record MetalLineValues(
    Guid? LotId, string? LotNumber, Guid CategoryId, string CategoryCode, Guid PurityId, decimal PurityPercent, decimal GrossWeight, decimal FineWeight, Guid? LocationId);

/// <summary>
/// Metal sent to a karigar (<c>Issue</c>, <c>MI/…</c>) or unused metal coming back (<c>Return</c>, <c>MR/…</c>) (KarigarJobWork.md §1.3).
/// Posted at once (no Workflow): the karigar's ledger and balance move in the posting transaction; Inventory then moves the stock and
/// answers with its values, after which Purchasing publishes <c>JOBWORK_METAL_ISSUED</c>.
/// </summary>
public sealed class KarigarMetalDocument : AuditableAggregateRoot<Guid>, IUnitScoped, IAccountingAnswered
{
    public const int MaxLines = 50;
    public const int NoteMaxLength = 500;

    private readonly List<KarigarMetalLine> lines = [];

    private KarigarMetalDocument()
    {
    }

    public Guid OrganizationId { get; private set; }

    public Guid OrganizationUnitId { get; private set; }

    public string Kind { get; private set; } = MetalDocumentKinds.Issue;

    public Guid PartyId { get; private set; }

    public string PartyName { get; private set; } = string.Empty;

    public string PartyCode { get; private set; } = string.Empty;

    public Guid? JobOrderId { get; private set; }

    public string? JobOrderNumber { get; private set; }

    public DateOnly DocumentDate { get; private set; }

    public Guid YearId { get; private set; }

    public string? Number { get; private set; }

    public string DraftRef { get; private set; } = string.Empty;

    public string Status { get; private set; } = JobWorkDocumentStatuses.Draft;

    public Guid MetalId { get; private set; }

    public decimal TotalFineWeight { get; private set; }

    public decimal? StockValue { get; private set; }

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

    public IReadOnlyList<KarigarMetalLine> Lines => lines;

    public bool IsIssue => Kind == MetalDocumentKinds.Issue;

    /// <summary>The ledger document type (<c>MetalIssue</c> / <c>MetalReturn</c>).</summary>
    public string DocumentType => IsIssue ? DocumentTypes.MetalIssue : DocumentTypes.MetalReturn;

    public static KarigarMetalDocument Draft(
        Guid organizationId, Guid unitId, string kind, KarigarSnapshot karigar, DateOnly date, Guid yearId, Guid? jobOrderId, string? jobOrderNumber, Guid metalId, string? note,
        IReadOnlyList<MetalLineValues> values)
    {
        if (!MetalDocumentKinds.All.Contains(kind))
        {
            throw new DomainException(JobWorkErrors.LineInvalid, "The kind is Issue or Return.");
        }

        var id = Guid.CreateVersion7();
        var document = new KarigarMetalDocument
        {
            Id = id, OrganizationId = organizationId, Kind = kind, DraftRef = "DRAFT-" + id.ToString("N")[^8..].ToUpperInvariant(),
        };
        document.Apply(unitId, karigar, date, yearId, jobOrderId, jobOrderNumber, metalId, note, values);
        return document;
    }

    public void Apply(
        Guid unitId, KarigarSnapshot karigar, DateOnly date, Guid yearId, Guid? jobOrderId, string? jobOrderNumber, Guid metalId, string? note, IReadOnlyList<MetalLineValues> values)
    {
        ArgumentNullException.ThrowIfNull(karigar);
        ArgumentNullException.ThrowIfNull(values);
        EnsureStatus(JobWorkDocumentStatuses.Draft);
        if (values.Count is 0 or > MaxLines)
        {
            throw new DomainException(JobWorkErrors.LineInvalid, $"A metal document has 1 to {MaxLines} lines.");
        }

        var created = new List<KarigarMetalLine>();
        var no = 1;
        foreach (var value in values)
        {
            created.Add(KarigarMetalLine.Create(Id, no++, IsIssue, value));
        }

        OrganizationUnitId = unitId;
        PartyId = karigar.PartyId;
        PartyName = karigar.PartyName;
        PartyCode = karigar.PartyCode;
        DocumentDate = date;
        YearId = yearId;
        JobOrderId = jobOrderId;
        JobOrderNumber = jobOrderNumber;
        MetalId = metalId;
        Note = JobWorkMath.Cut(string.IsNullOrWhiteSpace(note) ? null : note.Trim(), NoteMaxLength);
        lines.Clear();
        lines.AddRange(created);
        TotalFineWeight = created.Sum(l => l.FineWeight);
    }

    public void EnsureStatus(params string[] statuses)
    {
        if (!statuses.Contains(Status))
        {
            throw new DomainException(BillErrors.StatusInvalid, $"The metal document is {Status}; this needs {string.Join(" or ", statuses)}.");
        }
    }

    public void Cancel()
    {
        EnsureStatus(JobWorkDocumentStatuses.Draft);
        Status = JobWorkDocumentStatuses.Cancelled;
    }

    /// <summary>Posted under its number: stock Pending (Inventory moves the metal), accounting Pending (published after the stock answer).</summary>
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
    /// Inventory moved the metal (<c>JobWorkStockRecordedV1</c>): the stock document and the value per line (a return line also gets the
    /// lot it created). False when the document was not waiting (a repeated answer changes nothing). A value-free document needs no
    /// accounting.
    /// </summary>
    public bool StockRecorded(Guid stockDocumentId, string stockDocumentNumber, IReadOnlyDictionary<Guid, (decimal Value, Guid? LotId, string? LotNumber)> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (Status != JobWorkDocumentStatuses.Posted || StockStatus is not (ReturnStockStatuses.Pending or ReturnStockStatuses.Failed))
        {
            return false;
        }

        foreach (var line in lines)
        {
            var (value, lotId, lotNumber) = values.TryGetValue(line.Id, out var v) ? v : (0m, null, null);
            line.SetStock(value, IsIssue ? null : lotId, IsIssue ? null : lotNumber);
        }

        StockStatus = ReturnStockStatuses.Issued;
        StockDocumentId = stockDocumentId;
        StockDocumentNumber = stockDocumentNumber;
        StockMessage = null;
        StockValue = lines.Sum(l => l.StockValue ?? 0m);
        if (JobWorkMath.Money(StockValue.Value) == 0m)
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
            throw new DomainException(ReturnErrors.StockStatusInvalid, $"The stock of the document is {StockStatus}; only a failed stock posting is retried.");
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

/// <summary>A line of a metal document: issue lines name the branch lot, return lines the receiving location.</summary>
public sealed class KarigarMetalLine
{
    private KarigarMetalLine()
    {
    }

    public Guid Id { get; private set; }

    public Guid DocumentId { get; private set; }

    public int LineNo { get; private set; }

    /// <summary>Issue: the source lot; return: the lot Inventory created (from its answer).</summary>
    public Guid? LotId { get; private set; }

    public string? LotNumber { get; private set; }

    public Guid CategoryId { get; private set; }

    public string CategoryCode { get; private set; } = string.Empty;

    public Guid PurityId { get; private set; }

    public decimal PurityPercent { get; private set; }

    public decimal GrossWeight { get; private set; }

    public decimal FineWeight { get; private set; }

    public Guid? LocationId { get; private set; }

    public decimal? StockValue { get; private set; }

    internal static KarigarMetalLine Create(Guid documentId, int lineNo, bool issue, MetalLineValues v)
    {
        if (v.GrossWeight <= 0 || !BillMath.IsWeight(v.GrossWeight) || v.FineWeight <= 0 || !BillMath.IsWeight(v.FineWeight))
        {
            throw new DomainException(JobWorkErrors.LineInvalid, $"Line {lineNo}: the gross weight is above 0 grams with at most 3 decimals.");
        }

        if (v.PurityPercent is <= 0 or > 100)
        {
            throw new DomainException(JobWorkErrors.LineInvalid, $"Line {lineNo}: the purity is above 0 and at most 100 %.");
        }

        if (issue ? v.LotId is null || v.LocationId is not null : v.LocationId is null)
        {
            throw new DomainException(JobWorkErrors.LineInvalid, issue ? $"Line {lineNo}: an issue line takes metal of a lot." : $"Line {lineNo}: a return line needs the receiving location.");
        }

        return new KarigarMetalLine
        {
            Id = Guid.CreateVersion7(),
            DocumentId = documentId,
            LineNo = lineNo,
            LotId = issue ? v.LotId : null,
            LotNumber = issue ? v.LotNumber : null,
            CategoryId = v.CategoryId,
            CategoryCode = v.CategoryCode,
            PurityId = v.PurityId,
            PurityPercent = v.PurityPercent,
            GrossWeight = v.GrossWeight,
            FineWeight = v.FineWeight,
            LocationId = issue ? null : v.LocationId,
        };
    }

    internal void SetStock(decimal value, Guid? lotId, string? lotNumber)
    {
        StockValue = value;
        if (lotId is not null)
        {
            LotId = lotId;
            LotNumber = lotNumber;
        }
    }
}

/// <summary>
/// One row of the append-only karigar metal ledger (KarigarJobWork.md §1.5): per posted document and metal a debit (the karigar holds our
/// metal) or a credit (consumed by a receipt, returned, or – C7b – settled), with the change of the owed value. Never changed or removed.
/// </summary>
public sealed class KarigarMetalLedgerEntry : IUnitScoped
{
    private KarigarMetalLedgerEntry()
    {
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid OrganizationUnitId { get; private set; }

    public Guid PartyId { get; private set; }

    public Guid MetalId { get; private set; }

    public DateOnly EntryDate { get; private set; }

    public string DocumentType { get; private set; } = string.Empty;

    public Guid DocumentId { get; private set; }

    public string DocumentNumber { get; private set; } = string.Empty;

    public decimal DebitWeight { get; private set; }

    public decimal CreditWeight { get; private set; }

    public decimal OwedValueChange { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public string? CreatedBy { get; private set; }

    public static KarigarMetalLedgerEntry Create(
        KarigarMetalBalance balance, DateOnly date, string documentType, Guid documentId, string documentNumber, decimal debit, decimal credit, decimal owedValueChange,
        string by, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(balance);
        if (debit < 0 || credit < 0 || (debit > 0) == (credit > 0))
        {
            throw new DomainException(JobWorkErrors.LineInvalid, "A ledger row is either a debit or a credit above zero.");
        }

        return new KarigarMetalLedgerEntry
        {
            Id = Guid.CreateVersion7(),
            OrganizationId = balance.OrganizationId,
            OrganizationUnitId = balance.OrganizationUnitId,
            PartyId = balance.PartyId,
            MetalId = balance.MetalId,
            EntryDate = date,
            DocumentType = documentType,
            DocumentId = documentId,
            DocumentNumber = documentNumber,
            DebitWeight = debit,
            CreditWeight = credit,
            OwedValueChange = owedValueChange,
            CreatedAt = at,
            CreatedBy = by,
        };
    }
}

/// <summary>
/// The karigar's metal balance of a branch and metal (KarigarJobWork.md §1.5): fine balance (Dr +, Cr −), the owed fine weight
/// (= max(−balance, 0)) and its carrying value on <i>Metal payable – job workers</i>. Locked <c>FOR UPDATE</c> by every posting.
/// </summary>
public sealed class KarigarMetalBalance : IUnitScoped
{
    private KarigarMetalBalance()
    {
    }

    public Guid OrganizationId { get; private set; }

    public Guid OrganizationUnitId { get; private set; }

    public Guid PartyId { get; private set; }

    public Guid MetalId { get; private set; }

    public decimal FineBalance { get; private set; }

    public decimal OwedFine { get; private set; }

    public decimal OwedValue { get; private set; }

    public DateTimeOffset ModifiedAt { get; private set; }

    public uint RowVersion { get; private set; }

    /// <summary>Fine weight the karigar holds of ours (0 while metal is owed).</summary>
    public decimal Held => Math.Max(FineBalance, 0m);

    public static KarigarMetalBalance Open(Guid organizationId, Guid unitId, Guid partyId, Guid metalId, DateTimeOffset at) =>
        new() { OrganizationId = organizationId, OrganizationUnitId = unitId, PartyId = partyId, MetalId = metalId, ModifiedAt = at };

    /// <summary>Metal sent to the karigar; refused while metal is owed (409 <c>jobwork.metal_owed</c>, J9).</summary>
    public void Debit(decimal fine, DateTimeOffset at)
    {
        if (OwedFine > 0 || FineBalance < 0)
        {
            throw new DomainException(JobWorkErrors.MetalOwed, $"{OwedFine} g fine is owed to the karigar; settle the owed metal before issuing more.");
        }

        FineBalance += fine;
        ModifiedAt = at;
    }

    /// <summary>Metal returned by the karigar: at most what the karigar holds (409 <c>jobwork.metal_exceeds_balance</c>).</summary>
    public void Return(decimal fine, DateTimeOffset at)
    {
        if (fine > Held)
        {
            throw new DomainException(JobWorkErrors.MetalExceedsBalance, $"The karigar holds {Held} g fine of this metal in the branch; {fine} g cannot be returned.");
        }

        FineBalance -= fine;
        ModifiedAt = at;
    }

    /// <summary>
    /// A job-work receipt consumes <paramref name="consumed"/> fine: the karigar's holding first, the rest becomes owed metal carried at
    /// <paramref name="owedValue"/> (J8).
    /// </summary>
    public void Consume(decimal consumed, decimal owedFine, decimal owedValue, DateTimeOffset at)
    {
        if (consumed - Math.Min(consumed, Held) != owedFine || (owedFine == 0) != (owedValue == 0))
        {
            throw new DomainException(JobWorkErrors.LineInvalid, "The receipt's metal from the karigar's balance changed; preview it again.");
        }

        FineBalance -= consumed;
        OwedFine = Math.Max(-FineBalance, 0m);
        OwedValue += owedValue;
        ModifiedAt = at;
    }

    /// <summary>
    /// The payable a settlement of <paramref name="fine"/> relieves (J17): owed value × fine ÷ owed fine (2 decimals); a settlement clearing the
    /// owed fine takes the whole owed value. 409 <c>metal.nothing_owed</c> without owed metal, <c>metal.settlement_exceeds_owed</c> above it.
    /// </summary>
    public decimal Relief(decimal fine)
    {
        if (OwedFine <= 0)
        {
            throw new DomainException(SettlementErrors.NothingOwed, "The karigar is owed no metal of this metal in the branch.");
        }

        if (fine <= 0 || fine > OwedFine)
        {
            throw new DomainException(SettlementErrors.ExceedsOwed, $"{OwedFine} g fine is owed to the karigar; {fine} g cannot be settled.");
        }

        return fine == OwedFine ? JobWorkMath.Money(OwedValue) : JobWorkMath.Money(OwedValue * fine / OwedFine);
    }

    /// <summary>A fine-gold settlement: the owed fine and value go down by the settled fine and the payable relieved (<see cref="Relief"/>).</summary>
    public decimal Settle(decimal fine, DateTimeOffset at)
    {
        var relieved = Relief(fine);
        FineBalance += fine;
        OwedFine = Math.Max(-FineBalance, 0m);
        OwedValue = OwedFine == 0 ? 0m : OwedValue - relieved;
        ModifiedAt = at;
        return relieved;
    }
}
