using Nexora.BuildingBlocks.Domain;

namespace Nexora.Inventory.Domain.Stock;

/// <summary>The editable facts of a document line (as entered; weights and values are computed at preview / posting).</summary>
public sealed record StockLineFacts(
    string Direction, Guid? PieceId, Guid? LotId, Guid? CategoryId, Guid? DesignId, Guid? MetalId, Guid? PurityId, string? Description, string? StoneDetails,
    decimal? PurityPercent, decimal? GrossWeight, decimal? StoneWeight, string? Huid, decimal? CostMetal, decimal? CostMaking, decimal? CostStone, decimal? CostHallmark,
    decimal? CostValue, Guid? LocationId);

/// <summary>The header facts of a draft.</summary>
public sealed record StockDocumentFacts(
    DateOnly DocumentDate, string? Reason, string? Note, Guid? TargetUnitId, Guid? TargetLocationId, Guid? SourceLocationId, Guid? SourceLotId);

/// <summary>
/// A stock document (StockManagement.md §1.5–§1.11): a draft with lines, numbered and immutable once posted (guard trigger). Adjustments
/// and melts pass through <c>Submitted</c> (Workflow); transfers between branches through <c>Dispatched</c>; counts are
/// <c>Open</c> until closed.
/// </summary>
public sealed class StockDocument : AuditableAggregateRoot<Guid>, IUnitScoped
{
    public const int MaxLines = 500;
    public const int TextMaxLength = 300;
    public const int ReasonMinLength = 10;

    private readonly List<StockDocumentLine> lines = [];

    private StockDocument()
    {
    }

    public Guid OrganizationId { get; private set; }

    public Guid OrganizationUnitId { get; private set; }

    public string DocumentType { get; private set; } = string.Empty;

    public string? Number { get; private set; }

    public string DraftRef { get; private set; } = string.Empty;

    public DateOnly DocumentDate { get; private set; }

    public string Status { get; private set; } = StockDocumentStatuses.Draft;

    public string? Reason { get; private set; }

    public string? Note { get; private set; }

    public Guid? TargetUnitId { get; private set; }

    public Guid? TargetLocationId { get; private set; }

    public Guid? SourceLocationId { get; private set; }

    public Guid? SourceLotId { get; private set; }

    public Guid? SourceCountId { get; private set; }

    public decimal TotalValue { get; private set; }

    public Guid? ApprovalSubmissionId { get; private set; }

    public string? ApprovedBy { get; private set; }

    public string? ReceivedBy { get; private set; }

    public string? PostedBy { get; private set; }

    public DateTimeOffset? ApprovedAt { get; private set; }

    public DateTimeOffset? PostedAt { get; private set; }

    public DateTimeOffset? DispatchedAt { get; private set; }

    public DateTimeOffset? ReceivedAt { get; private set; }

    public string? RejectionReason { get; private set; }

    public string AccountingStatus { get; private set; } = StockAccountingStatuses.NotRequired;

    /// <summary>The module of the business document the stock came from (C5: <c>Purchasing</c>); null for documents entered in Inventory.</summary>
    public string? SourceModule { get; private set; }

    /// <summary>The source document (e.g. the supplier bill); one stock document per source (unique index).</summary>
    public Guid? SourceDocumentId { get; private set; }

    public string? SourceDocumentNumber { get; private set; }

    /// <summary>A receipt generated from another module's posted document: masters that became inactive since are accepted (SupplierBills.md §1.9).</summary>
    public bool IsSourced => SourceModule is not null;

    public uint RowVersion { get; private set; }

    public IReadOnlyList<StockDocumentLine> Lines => lines;

    public static StockDocument Draft(Guid organizationId, Guid unitId, string type, StockDocumentFacts facts, IReadOnlyList<StockLineFacts> lineFacts, Guid? sourceCountId = null)
    {
        if (!StockDocumentTypes.All.Contains(type))
        {
            throw new DomainException(StockErrors.LineInvalid, "Unknown document type.");
        }

        var id = Guid.CreateVersion7();
        var document = new StockDocument
        {
            Id = id,
            OrganizationId = organizationId,
            OrganizationUnitId = unitId,
            DocumentType = type,
            DraftRef = "DRAFT-" + id.ToString("N")[^8..].ToUpperInvariant(),
            Status = type == StockDocumentTypes.Count ? StockDocumentStatuses.Open : StockDocumentStatuses.Draft,
            SourceCountId = sourceCountId,
        };
        document.Apply(facts, lineFacts);
        return document;
    }

    /// <summary>Replaces header and lines of a draft (counts keep their scanned lines).</summary>
    public void Apply(StockDocumentFacts facts, IReadOnlyList<StockLineFacts> lineFacts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(lineFacts);
        EnsureStatus(DocumentType == StockDocumentTypes.Count ? StockDocumentStatuses.Open : StockDocumentStatuses.Draft);
        var reason = Text(facts.Reason);
        if (DocumentType is StockDocumentTypes.Adjustment && (reason is null || reason.Length < ReasonMinLength))
        {
            throw new DomainException(StockErrors.ReasonRequired, $"Give a reason of {ReasonMinLength} to {TextMaxLength} characters.");
        }

        if (DocumentType != StockDocumentTypes.Count && lineFacts.Count is 0 or > MaxLines)
        {
            throw new DomainException(StockErrors.LineInvalid, $"A document has 1 to {MaxLines} lines.");
        }

        DocumentDate = facts.DocumentDate;
        Reason = reason;
        Note = Text(facts.Note);
        TargetUnitId = facts.TargetUnitId;
        TargetLocationId = facts.TargetLocationId;
        SourceLocationId = facts.SourceLocationId;
        SourceLotId = facts.SourceLotId;
        if (DocumentType != StockDocumentTypes.Count)
        {
            lines.Clear();
            var no = 1;
            foreach (var line in lineFacts)
            {
                lines.Add(StockDocumentLine.Create(Id, no++, line));
            }
        }
    }

    public bool IsDraft => Status == StockDocumentStatuses.Draft;

    public void EnsureStatus(params string[] statuses)
    {
        if (!statuses.Contains(Status))
        {
            throw new DomainException(StockErrors.StatusInvalid, $"The {DocumentType.ToLowerInvariant()} is {Status}; this needs {string.Join(" or ", statuses)}.");
        }
    }

    public void Cancel()
    {
        EnsureStatus(DocumentType == StockDocumentTypes.Count ? StockDocumentStatuses.Open : StockDocumentStatuses.Draft);
        Status = StockDocumentStatuses.Cancelled;
    }

    /// <summary>Adjustment / melt submitted to Workflow with its value.</summary>
    public void Submit(Guid submissionId, decimal totalValue)
    {
        EnsureStatus(StockDocumentStatuses.Draft);
        Status = StockDocumentStatuses.Submitted;
        ApprovalSubmissionId = submissionId;
        TotalValue = totalValue;
    }

    public void Approve(string? by, DateTimeOffset at)
    {
        ApprovedBy = by;
        ApprovedAt = at;
    }

    public void Reject(string reason, string? by, DateTimeOffset at)
    {
        EnsureStatus(StockDocumentStatuses.Submitted);
        Status = StockDocumentStatuses.Rejected;
        RejectionReason = reason.Length > TextMaxLength ? reason[..TextMaxLength] : reason;
        ApprovedBy = by;
        ApprovedAt = at;
    }

    /// <summary>The number taken inside the posting transaction (before the movements are written, which carry it).</summary>
    /// <summary>
    /// Marks a draft as generated from another module's posted document; <paramref name="sourceLineIds"/> are in line order
    /// (the stock lines of the source, one per line).
    /// </summary>
    public void SetSource(string module, Guid documentId, string documentNumber, IReadOnlyList<Guid> sourceLineIds)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(module);
        ArgumentNullException.ThrowIfNull(sourceLineIds);
        EnsureStatus(StockDocumentStatuses.Draft);
        if (sourceLineIds.Count != lines.Count)
        {
            throw new DomainException(StockErrors.LineInvalid, "Every line of a sourced document needs its source line.");
        }

        SourceModule = module;
        SourceDocumentId = documentId;
        SourceDocumentNumber = documentNumber;
        foreach (var (line, sourceLineId) in lines.OrderBy(l => l.LineNo).Zip(sourceLineIds))
        {
            line.SourceLineId = sourceLineId;
        }
    }

    public void AssignNumber(string number) => Number = number;

    /// <summary>Posted (or dispatched for a transfer between branches; closed for a count) under its assigned number.</summary>
    public void Post(string status, decimal totalValue, string by, DateTimeOffset at, bool accountingPending)
    {
        if (Number is null)
        {
            throw new DomainException(StockErrors.StatusInvalid, "The document has no number yet.");
        }

        Status = status;
        TotalValue = totalValue;
        PostedBy = by;
        PostedAt = at;
        if (status == StockDocumentStatuses.Dispatched)
        {
            DispatchedAt = at;
        }

        AccountingStatus = accountingPending ? StockAccountingStatuses.Pending : StockAccountingStatuses.NotRequired;
    }

    public void Receive(string by, DateTimeOffset at)
    {
        EnsureStatus(StockDocumentStatuses.Dispatched);
        Status = StockDocumentStatuses.Received;
        ReceivedBy = by;
        ReceivedAt = at;
    }

    public void SetAccountingStatus(string status) => AccountingStatus = status;

    /// <summary>A scan or counted weight of an open count (one line per piece / lot; repeated scans change nothing).</summary>
    public StockDocumentLine Count(Guid? pieceId, Guid? lotId, decimal? countedGross)
    {
        EnsureStatus(StockDocumentStatuses.Open);
        var line = lines.FirstOrDefault(l => (pieceId is not null && l.PieceId == pieceId) || (lotId is not null && l.LotId == lotId));
        if (line is null)
        {
            line = StockDocumentLine.Counted(Id, lines.Count + 1, pieceId, lotId);
            lines.Add(line);
        }

        line.SetCounted(pieceId is not null ? null : countedGross);
        return line;
    }

    private static string? Text(string? value)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        return text.Length <= TextMaxLength ? text : throw new DomainException(StockErrors.LineInvalid, $"Reason and note have at most {TextMaxLength} characters.");
    }
}

/// <summary>A line of a stock document: an existing piece / lot or one the posting creates, with the values fixed at posting.</summary>
public sealed class StockDocumentLine
{
    private StockDocumentLine()
    {
    }

    public Guid Id { get; private set; }

    public Guid DocumentId { get; private set; }

    public int LineNo { get; private set; }

    public string Direction { get; private set; } = LineDirections.In;

    public Guid? PieceId { get; private set; }

    public Guid? LotId { get; private set; }

    public Guid? CategoryId { get; private set; }

    public Guid? DesignId { get; private set; }

    public Guid? MetalId { get; private set; }

    public Guid? PurityId { get; private set; }

    public string? Description { get; private set; }

    public string? StoneDetails { get; private set; }

    public decimal? PurityPercent { get; private set; }

    public decimal? GrossWeight { get; private set; }

    public decimal? StoneWeight { get; private set; }

    public decimal? NetWeight { get; private set; }

    public decimal? FineWeight { get; private set; }

    public decimal? CountedGrossWeight { get; private set; }

    public bool? CountedFound { get; private set; }

    public string? Huid { get; private set; }

    public decimal? CostMetal { get; private set; }

    public decimal? CostMaking { get; private set; }

    public decimal? CostStone { get; private set; }

    public decimal? CostHallmark { get; private set; }

    public decimal? CostValue { get; private set; }

    public Guid? LocationId { get; private set; }

    /// <summary>The line of the source document (sourced receipts).</summary>
    public Guid? SourceLineId { get; internal set; }

    internal static StockDocumentLine Create(Guid documentId, int lineNo, StockLineFacts f)
    {
        if (f.Direction is not (LineDirections.In or LineDirections.Out))
        {
            throw new DomainException(StockErrors.LineInvalid, $"Line {lineNo}: the direction is In or Out.");
        }

        if (new[] { f.CostMetal, f.CostMaking, f.CostStone, f.CostHallmark, f.CostValue }.Any(c => c < 0)
            || new[] { f.GrossWeight, f.StoneWeight }.Any(w => w is { } v && (v < 0 || !StockMath.IsWeight(v)))
            || f.PurityPercent is { } p && (p <= 0 || p > 100))
        {
            throw new DomainException(StockErrors.LineInvalid, $"Line {lineNo}: weights (grams, 3 decimals) and costs are zero or more; purity % is above 0 and at most 100.");
        }

        if (f.Description?.Trim().Length > StockPiece.DescriptionMaxLength || f.StoneDetails?.Trim().Length > StockPiece.StoneDetailsMaxLength)
        {
            throw new DomainException(StockErrors.LineInvalid, $"Line {lineNo}: description up to {StockPiece.DescriptionMaxLength}, stone details up to {StockPiece.StoneDetailsMaxLength} characters.");
        }

        return new StockDocumentLine
        {
            Id = Guid.CreateVersion7(),
            DocumentId = documentId,
            LineNo = lineNo,
            Direction = f.Direction,
            PieceId = f.PieceId,
            LotId = f.LotId,
            CategoryId = f.CategoryId,
            DesignId = f.DesignId,
            MetalId = f.MetalId,
            PurityId = f.PurityId,
            Description = string.IsNullOrWhiteSpace(f.Description) ? null : f.Description.Trim(),
            StoneDetails = string.IsNullOrWhiteSpace(f.StoneDetails) ? null : f.StoneDetails.Trim(),
            PurityPercent = f.PurityPercent,
            GrossWeight = f.GrossWeight,
            StoneWeight = f.StoneWeight,
            Huid = StockMath.Huid(f.Huid),
            CostMetal = f.CostMetal,
            CostMaking = f.CostMaking,
            CostStone = f.CostStone,
            CostHallmark = f.CostHallmark,
            CostValue = f.CostValue,
            LocationId = f.LocationId,
        };
    }

    internal static StockDocumentLine Counted(Guid documentId, int lineNo, Guid? pieceId, Guid? lotId) => new()
    {
        Id = Guid.CreateVersion7(), DocumentId = documentId, LineNo = lineNo, Direction = LineDirections.In, PieceId = pieceId, LotId = lotId,
    };

    internal void SetCounted(decimal? countedGross)
    {
        CountedFound = true;
        if (LotId is not null)
        {
            CountedGrossWeight = countedGross is { } g && g >= 0 && StockMath.IsWeight(g)
                ? g
                : throw new DomainException(StockErrors.LineInvalid, "The counted weight is zero or more (grams, 3 decimals).");
        }
    }

    /// <summary>The piece or lot the posting created or used, with the weights and values fixed at posting.</summary>
    public void Fix(Guid? pieceId, Guid? lotId, decimal? net, decimal? fine, decimal value, decimal? costMetal = null)
    {
        PieceId = pieceId ?? PieceId;
        LotId = lotId ?? LotId;
        NetWeight = net;
        FineWeight = fine;
        CostValue = value;
        CostMetal = costMetal ?? CostMetal;
    }
}
