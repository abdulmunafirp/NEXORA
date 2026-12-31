using Nexora.BuildingBlocks.Domain;

namespace Nexora.Inventory.Domain.Stock;

/// <summary>The facts of a new piece (opening receipt, tagging, adjustment in).</summary>
public sealed record NewPiece(
    Guid CategoryId, Guid? DesignId, string Description, Guid MetalId, Guid PurityId, decimal PurityPercent, decimal GrossWeight, decimal StoneWeight,
    string? StoneDetails, string? Huid, DateOnly? HallmarkedOn, Guid LocationId, decimal CostMetal, decimal CostMaking, decimal CostStone, decimal CostHallmark);

/// <summary>
/// A tagged piece (StockManagement.md §1.2): weights, purity and cost are fixed at creation (guard trigger); status and location
/// change only through movements and reservations; the HUID may be set later until the piece is sold or melted.
/// </summary>
public sealed class StockPiece : AuditableAggregateRoot<Guid>, IUnitScoped
{
    public const int DescriptionMaxLength = 200;
    public const int StoneDetailsMaxLength = 300;

    private StockPiece()
    {
    }

    public Guid OrganizationId { get; private set; }

    /// <summary>The branch (column <c>unit_id</c>).</summary>
    public Guid OrganizationUnitId { get; private set; }

    public string TagNo { get; private set; } = string.Empty;

    public Guid CategoryId { get; private set; }

    public Guid? DesignId { get; private set; }

    public string Description { get; private set; } = string.Empty;

    public Guid MetalId { get; private set; }

    public Guid PurityId { get; private set; }

    public decimal PurityPercent { get; private set; }

    public decimal GrossWeight { get; private set; }

    public decimal StoneWeight { get; private set; }

    public decimal NetWeight { get; private set; }

    public decimal FineWeight { get; private set; }

    public string? StoneDetails { get; private set; }

    public string? Huid { get; private set; }

    public DateOnly? HallmarkedOn { get; private set; }

    public Guid LocationId { get; private set; }

    public string Status { get; private set; } = PieceStatuses.InStock;

    public decimal CostMetal { get; private set; }

    public decimal CostMaking { get; private set; }

    public decimal CostStone { get; private set; }

    public decimal CostHallmark { get; private set; }

    public decimal CostTotal { get; private set; }

    public Guid SourceDocumentId { get; private set; }

    public Guid? SourceLotId { get; private set; }

    public uint RowVersion { get; private set; }

    /// <summary>Weights of a new piece: net = gross − stone, fine = round(net × purity / 100, 3).</summary>
    public static (decimal Net, decimal Fine) Weights(decimal gross, decimal stone, decimal purityPercent)
    {
        if (gross <= 0 || stone < 0 || stone >= gross || !StockMath.IsWeight(gross) || !StockMath.IsWeight(stone))
        {
            throw new DomainException(StockErrors.LineInvalid, "Gross weight must be above 0 and the stone weight below it (grams, 3 decimals).");
        }

        var net = gross - stone;
        var fine = StockMath.Fine(net, purityPercent);
        return fine > 0 ? (net, fine) : throw new DomainException(StockErrors.LineInvalid, "The fine weight rounds to 0; check the weight and purity.");
    }

    public static StockPiece Create(Guid organizationId, Guid unitId, string tagNo, NewPiece facts, Guid sourceDocumentId, Guid? sourceLotId)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var (net, fine) = Weights(facts.GrossWeight, facts.StoneWeight, facts.PurityPercent);
        if (new[] { facts.CostMetal, facts.CostMaking, facts.CostStone, facts.CostHallmark }.Any(c => c < 0))
        {
            throw new DomainException(StockErrors.LineInvalid, "Costs are zero or more.");
        }

        return new StockPiece
        {
            Id = Guid.CreateVersion7(),
            OrganizationId = organizationId,
            OrganizationUnitId = unitId,
            TagNo = StockMath.TagNumber(tagNo),
            CategoryId = facts.CategoryId,
            DesignId = facts.DesignId,
            Description = facts.Description.Trim(),
            MetalId = facts.MetalId,
            PurityId = facts.PurityId,
            PurityPercent = facts.PurityPercent,
            GrossWeight = facts.GrossWeight,
            StoneWeight = facts.StoneWeight,
            NetWeight = net,
            FineWeight = fine,
            StoneDetails = string.IsNullOrWhiteSpace(facts.StoneDetails) ? null : facts.StoneDetails.Trim(),
            Huid = StockMath.Huid(facts.Huid),
            HallmarkedOn = facts.Huid is null ? null : facts.HallmarkedOn,
            LocationId = facts.LocationId,
            Status = PieceStatuses.InStock,
            CostMetal = facts.CostMetal,
            CostMaking = facts.CostMaking,
            CostStone = facts.CostStone,
            CostHallmark = facts.CostHallmark,
            CostTotal = facts.CostMetal + facts.CostMaking + facts.CostStone + facts.CostHallmark,
            SourceDocumentId = sourceDocumentId,
            SourceLotId = sourceLotId,
        };
    }

    public bool IsGone => PieceStatuses.Gone.Contains(Status);

    /// <summary>Sets or corrects the HUID and hallmark date (W8); refused once sold or melted.</summary>
    public void SetHuid(string? huid, DateOnly? hallmarkedOn)
    {
        if (Status is PieceStatuses.Sold or PieceStatuses.Melted)
        {
            throw new DomainException(StockErrors.PieceLocked, $"Piece {TagNo} is {Status}; its HUID cannot change.");
        }

        Huid = StockMath.Huid(huid);
        HallmarkedOn = Huid is null ? null : hallmarkedOn;
    }

    /// <summary>The piece must be in stock (not reserved, in transit or gone) for a transfer, adjustment or melt.</summary>
    public void EnsureAvailable(Guid unitId)
    {
        if (Status != PieceStatuses.InStock || OrganizationUnitId != unitId)
        {
            throw new DomainException(StockErrors.PieceUnavailable, $"Piece {TagNo} is {(OrganizationUnitId != unitId ? "of another branch" : Status)}; only pieces in stock of the branch can be used.");
        }
    }

    public void Reserve()
    {
        if (Status != PieceStatuses.InStock)
        {
            throw new DomainException(StockErrors.PieceUnavailable, $"Piece {TagNo} is {Status}.");
        }

        Status = PieceStatuses.Reserved;
    }

    public void ReleaseReservation()
    {
        if (Status == PieceStatuses.Reserved)
        {
            Status = PieceStatuses.InStock;
        }
    }

    public void MoveTo(Guid locationId) => LocationId = locationId;

    /// <summary>Dispatched to another branch: sits in the source warehouse's in-transit location.</summary>
    public void Dispatch(Guid transitLocationId)
    {
        LocationId = transitLocationId;
        Status = PieceStatuses.InTransit;
    }

    /// <summary>Received by the target branch.</summary>
    public void Receive(Guid unitId, Guid locationId)
    {
        OrganizationUnitId = unitId;
        LocationId = locationId;
        Status = PieceStatuses.InStock;
    }

    public void WriteOff() => Status = PieceStatuses.WrittenOff;

    public void Melt() => Status = PieceStatuses.Melted;

    /// <summary>Returned to the supplier with a purchase return (C6b).</summary>
    public void ReturnToSupplier() => Status = PieceStatuses.ReturnedToSupplier;

    /// <summary>Sold on a posted sales invoice (C9a): only a piece of the branch reserved for that invoice.</summary>
    public void Sell(Guid unitId)
    {
        if (Status != PieceStatuses.Reserved || OrganizationUnitId != unitId)
        {
            throw new DomainException(StockErrors.PieceUnavailable, $"Piece {TagNo} is {(OrganizationUnitId != unitId ? "of another branch" : Status)}; only a piece reserved for the invoice is sold.");
        }

        Status = PieceStatuses.Sold;
    }

    /// <summary>Back from a posted sales return (C10b): only a sold piece of the branch; it is stock again in its last location (HUID and tag unchanged).</summary>
    public void ReturnFromSale(Guid unitId)
    {
        if (Status != PieceStatuses.Sold || OrganizationUnitId != unitId)
        {
            throw new DomainException(StockErrors.PieceNotSold, $"Piece {TagNo} is {(OrganizationUnitId != unitId ? "of another branch" : Status)}; only a piece sold by the branch can be returned.");
        }

        Status = PieceStatuses.InStock;
    }
}

/// <summary>The facts of a new lot (opening receipt, transfer target, melt output).</summary>
public sealed record NewLot(
    Guid CategoryId, Guid MetalId, Guid PurityId, decimal PurityPercent, string Valuation, decimal GrossWeight, Guid LocationId, decimal CostReceived);

/// <summary>
/// Stock held by weight (StockManagement.md §1.3): open weights fall with every issue; <c>Specific</c> lots carry their own cost,
/// <c>Average</c> lots are valued by the company's metal pool. Closes when the open fine weight reaches 0.
/// </summary>
public sealed class StockLot : AuditableAggregateRoot<Guid>, IUnitScoped
{
    private StockLot()
    {
    }

    public Guid OrganizationId { get; private set; }

    public Guid OrganizationUnitId { get; private set; }

    public string LotNo { get; private set; } = string.Empty;

    public Guid CategoryId { get; private set; }

    public Guid MetalId { get; private set; }

    public Guid PurityId { get; private set; }

    public decimal PurityPercent { get; private set; }

    public string Valuation { get; private set; } = LotValuations.Average;

    public decimal GrossWeight { get; private set; }

    public decimal FineWeight { get; private set; }

    public decimal OpenGrossWeight { get; private set; }

    public decimal OpenFineWeight { get; private set; }

    public decimal CostReceived { get; private set; }

    public decimal OpenCost { get; private set; }

    public Guid LocationId { get; private set; }

    public string Status { get; private set; } = LotStatuses.Open;

    public Guid SourceDocumentId { get; private set; }

    public uint RowVersion { get; private set; }

    public static decimal FineOf(decimal gross, decimal purityPercent)
    {
        if (gross <= 0 || !StockMath.IsWeight(gross))
        {
            throw new DomainException(StockErrors.LineInvalid, "The lot weight must be above 0 (grams, 3 decimals).");
        }

        var fine = StockMath.Fine(gross, purityPercent);
        return fine > 0 ? fine : throw new DomainException(StockErrors.LineInvalid, "The fine weight rounds to 0; check the weight and purity.");
    }

    public static StockLot Create(Guid organizationId, Guid unitId, string lotNo, NewLot facts, Guid sourceDocumentId)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var fine = FineOf(facts.GrossWeight, facts.PurityPercent);
        var specific = facts.Valuation == LotValuations.Specific;
        if (facts.CostReceived < 0)
        {
            throw new DomainException(StockErrors.LineInvalid, "The lot cost is zero or more.");
        }

        return new StockLot
        {
            Id = Guid.CreateVersion7(),
            OrganizationId = organizationId,
            OrganizationUnitId = unitId,
            LotNo = StockMath.TagNumber(lotNo),
            CategoryId = facts.CategoryId,
            MetalId = facts.MetalId,
            PurityId = facts.PurityId,
            PurityPercent = facts.PurityPercent,
            Valuation = facts.Valuation,
            GrossWeight = facts.GrossWeight,
            FineWeight = fine,
            OpenGrossWeight = facts.GrossWeight,
            OpenFineWeight = fine,
            CostReceived = specific ? facts.CostReceived : 0,
            OpenCost = specific ? facts.CostReceived : 0,
            LocationId = facts.LocationId,
            Status = LotStatuses.Open,
            SourceDocumentId = sourceDocumentId,
        };
    }

    public bool IsSpecific => Valuation == LotValuations.Specific;

    /// <summary>The fine weight of a gross issue at the lot's purity (the whole open fine when the lot is emptied).</summary>
    public decimal FineFor(decimal gross) => gross >= OpenGrossWeight ? OpenFineWeight : Math.Min(OpenFineWeight, StockMath.Fine(gross, PurityPercent));

    /// <summary>The lot must be open, of the branch and hold the weight.</summary>
    public void EnsureCanIssue(Guid unitId, decimal gross)
    {
        if (Status != LotStatuses.Open || OrganizationUnitId != unitId)
        {
            throw new DomainException(StockErrors.PieceUnavailable, $"Lot {LotNo} is {(OrganizationUnitId != unitId ? "of another branch" : "closed")}.");
        }

        if (gross <= 0 || !StockMath.IsWeight(gross))
        {
            throw new DomainException(StockErrors.LineInvalid, "The weight taken from a lot must be above 0 (grams, 3 decimals).");
        }

        if (gross > OpenGrossWeight)
        {
            throw new DomainException(StockErrors.LotInsufficient, $"Lot {LotNo} holds {OpenGrossWeight} g; {gross} g cannot be issued.");
        }
    }

    /// <summary>Issues gross weight; returns the fine weight and, for a specific lot, the cost share taken.</summary>
    public (decimal Fine, decimal Cost) Issue(decimal gross)
    {
        var fine = FineFor(gross);
        var cost = IsSpecific ? StockMath.Share(OpenCost, OpenFineWeight, fine) : 0;
        OpenGrossWeight -= gross;
        OpenFineWeight -= fine;
        OpenCost -= cost;
        if (OpenGrossWeight <= 0 || OpenFineWeight <= 0)
        {
            OpenGrossWeight = 0;
            OpenFineWeight = 0;
            OpenCost = 0;
            Status = LotStatuses.Closed;
        }

        return (fine, cost);
    }

    /// <summary>
    /// Issues a fine weight (C7: consumption of a karigar's metal); the gross weight follows from the purity (3 decimals, never above the
    /// open gross) and a specific lot gives its cost share. Taking the whole open fine empties the lot.
    /// </summary>
    public (decimal Gross, decimal Cost) IssueFine(decimal fine)
    {
        if (Status != LotStatuses.Open || fine <= 0)
        {
            throw new DomainException(StockErrors.LotInsufficient, $"Lot {LotNo} is closed or the weight is not above 0.");
        }

        if (fine >= OpenFineWeight)
        {
            var all = (OpenGrossWeight, OpenCost);
            OpenGrossWeight = 0;
            OpenFineWeight = 0;
            OpenCost = 0;
            Status = LotStatuses.Closed;
            return all;
        }

        var gross = Math.Min(OpenGrossWeight, decimal.Round(fine * 100m / PurityPercent, 3, MidpointRounding.AwayFromZero));
        var cost = IsSpecific ? StockMath.Share(OpenCost, OpenFineWeight, fine) : 0;
        OpenGrossWeight -= gross;
        OpenFineWeight -= fine;
        OpenCost -= cost;
        return (gross, cost);
    }

    /// <summary>Weight added to an open lot (adjustment in); a specific lot gains cost at its cost per fine gram.</summary>
    public (decimal Fine, decimal Cost) Receive(decimal gross)
    {
        if (Status != LotStatuses.Open)
        {
            throw new DomainException(StockErrors.PieceUnavailable, $"Lot {LotNo} is closed.");
        }

        var fine = FineOf(gross, PurityPercent);
        var cost = IsSpecific && OpenFineWeight > 0 ? StockMath.Money(OpenCost * fine / OpenFineWeight) : 0;
        OpenGrossWeight += gross;
        OpenFineWeight += fine;
        GrossWeight += gross;
        FineWeight += fine;
        OpenCost += cost;
        CostReceived += cost;
        return (fine, cost);
    }

    public void MoveTo(Guid locationId) => LocationId = locationId;
}

/// <summary>One row of the stock ledger (append-only, StockManagement.md §1.4).</summary>
public sealed class StockMovement : IUnitScoped
{
    private StockMovement()
    {
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid OrganizationUnitId { get; private set; }

    public Guid DocumentId { get; private set; }

    public string DocumentType { get; private set; } = string.Empty;

    public string DocumentNumber { get; private set; } = string.Empty;

    public int LineNo { get; private set; }

    public string MovementType { get; private set; } = string.Empty;

    public Guid? PieceId { get; private set; }

    public Guid? LotId { get; private set; }

    public Guid? FromLocationId { get; private set; }

    public Guid? ToLocationId { get; private set; }

    public short Pieces { get; private set; }

    public decimal GrossWeight { get; private set; }

    public decimal NetWeight { get; private set; }

    public decimal FineWeight { get; private set; }

    public decimal CostValue { get; private set; }

    public DateOnly BusinessDate { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public Guid? SourceEventId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public string CreatedBy { get; private set; } = string.Empty;

    public static StockMovement ForPiece(StockDocument document, int lineNo, string type, StockPiece piece, Guid? from, Guid? to, Guid unitId, DateTimeOffset at, string by)
    {
        ArgumentNullException.ThrowIfNull(piece);
        return New(document, lineNo, type, unitId, from, to, at, by, m =>
        {
            m.PieceId = piece.Id;
            m.Pieces = 1;
            m.GrossWeight = piece.GrossWeight;
            m.NetWeight = piece.NetWeight;
            m.FineWeight = piece.FineWeight;
            m.CostValue = piece.CostTotal;
        });
    }

    public static StockMovement ForLot(StockDocument document, int lineNo, string type, StockLot lot, decimal gross, decimal fine, decimal cost, Guid? from, Guid? to, Guid unitId, DateTimeOffset at, string by)
    {
        ArgumentNullException.ThrowIfNull(lot);
        return New(document, lineNo, type, unitId, from, to, at, by, m =>
        {
            m.LotId = lot.Id;
            m.GrossWeight = gross;
            m.NetWeight = gross;
            m.FineWeight = fine;
            m.CostValue = cost;
        });
    }

    private static StockMovement New(StockDocument document, int lineNo, string type, Guid unitId, Guid? from, Guid? to, DateTimeOffset at, string by, Action<StockMovement> item)
    {
        ArgumentNullException.ThrowIfNull(document);
        var movement = new StockMovement
        {
            Id = Guid.CreateVersion7(),
            OrganizationId = document.OrganizationId,
            OrganizationUnitId = unitId,
            DocumentId = document.Id,
            DocumentType = document.DocumentType,
            DocumentNumber = document.Number ?? document.DraftRef,
            LineNo = lineNo,
            MovementType = type,
            FromLocationId = from,
            ToLocationId = to,
            BusinessDate = document.DocumentDate,
            OccurredAt = at,
            CreatedAt = at,
            CreatedBy = by,
        };
        item(movement);
        return movement;
    }
}

/// <summary>A reservation of a piece by a document of another service (StockManagement.md §1.7); never deleted.</summary>
public sealed class StockReservation : IOrganizationScoped
{
    public const int OwnerTypeMaxLength = 50;

    private StockReservation()
    {
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid PieceId { get; private set; }

    public string OwnerType { get; private set; } = string.Empty;

    public Guid OwnerId { get; private set; }

    public DateTimeOffset ReservedAt { get; private set; }

    public DateTimeOffset? ExpiresAt { get; private set; }

    public DateTimeOffset? ReleasedAt { get; private set; }

    public string? ReleaseReason { get; private set; }

    public string CreatedBy { get; private set; } = string.Empty;

    public static StockReservation Create(StockPiece piece, string ownerType, Guid ownerId, DateTimeOffset at, DateTimeOffset? expiresAt, string by)
    {
        ArgumentNullException.ThrowIfNull(piece);
        piece.Reserve();
        return new StockReservation
        {
            Id = Guid.CreateVersion7(), OrganizationId = piece.OrganizationId, PieceId = piece.Id, OwnerType = ownerType, OwnerId = ownerId, ReservedAt = at, ExpiresAt = expiresAt,
            CreatedBy = by,
        };
    }

    public bool IsActive => ReleasedAt is null;

    public bool IsOwnedBy(string ownerType, Guid ownerId) => OwnerType == ownerType && OwnerId == ownerId;

    public void Release(StockPiece piece, string reason, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(piece);
        if (!IsActive)
        {
            return;
        }

        ReleasedAt = at;
        ReleaseReason = reason;
        if (reason != ReleaseReasons.Issued)
        {
            piece.ReleaseReservation();
        }
    }
}

/// <summary>An accounting event published for a stock document and the Engine's answer (W20).</summary>
public sealed class StockAccountingEvent : IOrganizationScoped
{
    public const int MessageMaxLength = 500;

    private StockAccountingEvent()
    {
    }

    public Guid EventId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid DocumentId { get; private set; }

    public string EventCode { get; private set; } = string.Empty;

    public string Status { get; private set; } = StockAccountingStatuses.Pending;

    public Guid? JournalId { get; private set; }

    public string? JournalNumber { get; private set; }

    public string? ReasonCode { get; private set; }

    public string? Message { get; private set; }

    public DateTimeOffset PublishedAt { get; private set; }

    public DateTimeOffset? AnsweredAt { get; private set; }

    public static StockAccountingEvent Published(Guid eventId, StockDocument document, string eventCode, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(document);
        return new StockAccountingEvent { EventId = eventId, OrganizationId = document.OrganizationId, DocumentId = document.Id, EventCode = eventCode, PublishedAt = at };
    }

    /// <summary>The journal was posted (also after a reprocess of a failed event).</summary>
    public void Completed(Guid journalId, string journalNumber, DateTimeOffset at)
    {
        Status = StockAccountingStatuses.Posted;
        JournalId = journalId;
        JournalNumber = journalNumber;
        ReasonCode = null;
        Message = null;
        AnsweredAt = at;
    }

    /// <summary>The event became a posting exception (or was discarded); a later completion still wins.</summary>
    public void Failed(string reasonCode, string message, DateTimeOffset at)
    {
        if (Status == StockAccountingStatuses.Posted)
        {
            return;
        }

        Status = StockAccountingStatuses.Failed;
        ReasonCode = reasonCode.Length > 60 ? reasonCode[..60] : reasonCode;
        Message = message.Length > MessageMaxLength ? message[..MessageMaxLength] : message;
        AnsweredAt = at;
    }
}
