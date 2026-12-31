using Nexora.BuildingBlocks.Application.Numbering;
using Nexora.BuildingBlocks.Domain;
using Nexora.Inventory.Domain.Masters;
using Nexora.Inventory.Domain.Organizations;
using Nexora.Inventory.Domain.Stock;

namespace Nexora.Inventory.Application.Stock;

/// <summary>
/// How far a run goes: <c>Preview</c> and <c>Value</c> work on rows that are never saved (values for the screen / the approval
/// request); <c>Post</c> writes pieces, lots, movements and pools inside the caller's transaction.
/// </summary>
public enum StockRunMode
{
    Preview,
    Value,
    Post,
}

/// <summary>A line as it posts: the item, its weights, value and movement.</summary>
public sealed record PlannedLine(
    int LineNo, string Direction, string Kind, Guid? PieceId, Guid? LotId, string? Code, Guid CategoryId, string CategoryCode, Guid PurityId, decimal GrossWeight, decimal NetWeight,
    decimal FineWeight, decimal Value, string MovementType);

/// <summary>Weights and values of a melt (StockManagement.md §1.10).</summary>
public sealed record MeltOutcome(decimal InputFine, decimal OutputFine, decimal LossFine, decimal InputValue, decimal LossValue, decimal OutputValue);

/// <summary>Value consumed from a karigar's lots of one item category (C7a: returns and job-work receipts).</summary>
public sealed record ConsumedValue(Guid CategoryId, string CategoryCode, decimal Value);

public sealed record StockRunResult(IReadOnlyList<PlannedLine> Lines, decimal TotalValue, MeltOutcome? Melt, IReadOnlyList<StockMovement> Movements, IReadOnlyList<ConsumedValue>? Consumed = null);

/// <summary>
/// The karigar facts of a job-work stock document (C7a, KarigarJobWork.md §1.3–§1.4): the karigar and metal; for an issue the karigar's
/// location; for a receipt the fine weight taken from the karigar's lots and each piece line's consumption (shares of the consumed value).
/// </summary>
public sealed record KarigarContext(Guid PartyId, Guid MetalId, Guid? KarigarLocationId, decimal FromBalanceFine, IReadOnlyDictionary<int, decimal> Weights);

/// <summary>Masters of a company for the line checks (all branches; the caller decides the data scope).</summary>
public sealed record StockMasters(
    IReadOnlyDictionary<Guid, Metal> Metals, IReadOnlyDictionary<Guid, Purity> Purities, IReadOnlyDictionary<Guid, ItemCategory> Categories,
    IReadOnlyDictionary<Guid, Location> Locations, IReadOnlyDictionary<Guid, Warehouse> Warehouses);

/// <summary>
/// The posting engine of stock documents (Phase4_C4_Task_Plan.md §2.2): checks every line against the current rows, values the
/// lines (piece cost, specific lot share, metal pool average) and, in <see cref="StockRunMode.Post"/>, creates pieces and lots with
/// their numbers, moves items and writes the ledger. Pools are locked <c>FOR UPDATE</c> while posting.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class StockEngine(IStockRepository stock, IMasterRepository masters, ILocationRepository locations)
{
    public const string PieceKind = "Piece";
    public const string LotKind = "Lot";

    private IStockRepository Stock { get; } = stock;

    private IMasterRepository Masters { get; } = masters;

    public async Task<StockMasters> MastersAsync(Guid organizationId, CancellationToken cancellationToken) => new(
        (await Masters.ListMetalsAsync(organizationId, cancellationToken)).ToDictionary(m => m.Id),
        (await Masters.ListPuritiesAsync(organizationId, cancellationToken)).ToDictionary(p => p.Id),
        (await Masters.ListCategoriesAsync(organizationId, cancellationToken)).ToDictionary(c => c.Id),
        (await locations.ListLocationsAsync(organizationId, null, cancellationToken)).ToDictionary(l => l.Id),
        (await locations.ListWarehousesAsync(organizationId, cancellationToken)).ToDictionary(w => w.Id));

    public Task<IReadOnlyDictionary<Guid, string>> DesignCodesAsync(Guid organizationId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        Masters.DesignCodesAsync(organizationId, ids, cancellationToken);

    /// <summary>Kind of a line that creates an item: a piece has a description, a lot has none.</summary>
    public static string KindOf(StockDocumentLine line) => line.PieceId is not null || line.Description is not null ? PieceKind : LotKind;

    /// <summary>
    /// Runs the document. <paramref name="unit"/> is the document's branch, <paramref name="settings"/> are needed for numbers and the
    /// melt tolerance. In Post mode the movements carry the number the caller assigned to the document.
    /// </summary>
    public async Task<StockRunResult> RunAsync(
        StockDocument document, InventoryOrganization unit, StockSettings settings, StockRunMode mode, string actor, DateTimeOffset at, CancellationToken cancellationToken,
        KarigarContext? karigar = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(unit);
        ArgumentNullException.ThrowIfNull(settings);
        var run = new Run(this, document, unit, settings, mode, actor, at, await MastersAsync(document.OrganizationId, cancellationToken), karigar);
        await run.LoadAsync(cancellationToken);
        await RunTypeAsync(run, document.DocumentType, cancellationToken);
        await run.FinishAsync(cancellationToken);
        return run.Result();
    }

    private static async Task RunTypeAsync(Run run, string documentType, CancellationToken cancellationToken)
    {
        switch (documentType)
        {
            case StockDocumentTypes.Receipt:
                await run.ReceiptAsync(MovementTypes.Receipt, cancellationToken);
                break;
            case StockDocumentTypes.Tagging:
                await run.TaggingAsync(cancellationToken);
                break;
            case StockDocumentTypes.Transfer:
                await run.TransferAsync(cancellationToken);
                break;
            case StockDocumentTypes.Adjustment:
                await run.AdjustmentAsync(cancellationToken);
                break;
            case StockDocumentTypes.Melt:
                await run.MeltAsync(cancellationToken);
                break;
            case StockDocumentTypes.PurchaseReturn:
                await run.PurchaseReturnAsync(cancellationToken);
                break;
            case StockDocumentTypes.KarigarIssue:
                await run.KarigarIssueAsync(cancellationToken);
                break;
            case StockDocumentTypes.KarigarReturn:
                await run.KarigarReturnAsync(cancellationToken);
                break;
            case StockDocumentTypes.KarigarReceipt:
                await run.KarigarReceiptAsync(cancellationToken);
                break;
            case StockDocumentTypes.MetalSettlement:
                await run.MetalSettlementAsync(cancellationToken);
                break;
            case StockDocumentTypes.Sale:
                run.Sale();
                break;
            case StockDocumentTypes.SaleReturn:
                run.SaleReturn();
                break;
            case StockDocumentTypes.OldGoldReceipt:
                await run.ReceiptAsync(MovementTypes.OldGoldReceipt, cancellationToken);
                break;
            case StockDocumentTypes.CustomerMetalIssue:
                await run.CustomerMetalIssueAsync(cancellationToken);
                break;
            default:
                throw new DomainException(StockErrors.StatusInvalid, "Counts are closed, not posted.");
        }
    }

    /// <summary>Receipt of a dispatched transfer by the target branch (pieces back in stock, lot weights into new lots).</summary>
    public async Task<StockRunResult> ReceiveAsync(StockDocument document, InventoryOrganization target, StockSettings settings, string actor, DateTimeOffset at, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        var run = new Run(this, document, target, settings, StockRunMode.Post, actor, at, await MastersAsync(document.OrganizationId, cancellationToken));
        await run.LoadAsync(cancellationToken);
        await run.ReceiveTransferAsync(cancellationToken);
        await run.FinishAsync(cancellationToken);
        return run.Result();
    }

    /// <summary>The state of one run: loaded items, pools, planned lines and movements.</summary>
    private sealed class Run(
        StockEngine engine, StockDocument document, InventoryOrganization unit, StockSettings settings, StockRunMode mode, string actor, DateTimeOffset at, StockMasters m,
        KarigarContext? karigar = null)
    {
        private readonly List<ConsumedValue> consumed = [];
        private List<StockLot> karigarLots = [];
        private readonly List<PlannedLine> planned = [];
        private readonly List<StockMovement> movements = [];
        private readonly Dictionary<Guid, PoolState> pools = [];
        private Dictionary<Guid, StockPiece> pieces = [];
        private Dictionary<Guid, StockLot> lots = [];
        private IReadOnlySet<Guid> heldPieces = new HashSet<Guid>();
        private IReadOnlySet<Guid> heldLots = new HashSet<Guid>();
        private MeltOutcome? melt;

        private bool Posting => mode == StockRunMode.Post;

        private IStockRepository Stock => engine.Stock;

        public StockRunResult Result() => new(planned, planned.Sum(p => p.Value), melt, movements,
            consumed.GroupBy(c => (c.CategoryId, c.CategoryCode)).Select(g => new ConsumedValue(g.Key.CategoryId, g.Key.CategoryCode, g.Sum(c => c.Value))).ToList());

        public async Task LoadAsync(CancellationToken cancellationToken)
        {
            var pieceIds = document.Lines.Where(l => l.PieceId is not null).Select(l => l.PieceId!.Value).Distinct().ToList();
            var lotIds = document.Lines.Where(l => l.LotId is not null).Select(l => l.LotId!.Value).Append(document.SourceLotId ?? Guid.Empty).Where(id => id != Guid.Empty).Distinct().ToList();
            pieces = (await Stock.GetPiecesAsync(document.OrganizationId, pieceIds, anyScope: true, cancellationToken)).ToDictionary(p => p.Id);
            lots = (await Stock.GetLotsAsync(document.OrganizationId, lotIds, anyScope: true, cancellationToken)).ToDictionary(l => l.Id);
            if (document.DocumentType is StockDocumentTypes.Transfer or StockDocumentTypes.Adjustment or StockDocumentTypes.Melt or StockDocumentTypes.PurchaseReturn or StockDocumentTypes.MetalSettlement
                or StockDocumentTypes.CustomerMetalIssue)
            {
                (heldPieces, heldLots) = await Stock.HeldAsync(document.OrganizationId, document.Id, cancellationToken);
            }

            if (karigar is not null && document.DocumentType is StockDocumentTypes.KarigarReturn or StockDocumentTypes.KarigarReceipt)
            {
                karigarLots = (await Stock.KarigarLotsAsync(document.OrganizationId, unit.Id, karigar.PartyId, karigar.MetalId, Posting, cancellationToken)).ToList();
            }
        }

        // ---- Document types ------------------------------------------------------------------------------------------

        public async Task ReceiptAsync(string movementType, CancellationToken cancellationToken)
        {
            await EnsureNewHuidsAsync(cancellationToken);
            foreach (var line in document.Lines)
            {
                RequireDirection(line, LineDirections.In);
                await NewItemAsync(line, movementType, cancellationToken);
            }
        }

        public async Task TaggingAsync(CancellationToken cancellationToken)
        {
            var lot = document.SourceLotId is { } id ? lots.GetValueOrDefault(id) : null;
            var category = lot is null ? null : m.Categories.GetValueOrDefault(lot.CategoryId);
            if (lot is null || category is null || !lot.IsSpecific || lot.Status != LotStatuses.Open || lot.OrganizationUnitId != unit.Id
                || m.Locations.GetValueOrDefault(lot.LocationId)?.Type == LocationTypes.Karigar || category.Kind != CategoryKinds.Jewellery)
            {
                throw Invalid(StockErrors.LotInvalid, "Choose an open untagged jewellery lot (specific cost) of this branch.");
            }

            if (heldLots.Contains(lot.Id))
            {
                throw Invalid(StockErrors.PieceUnavailable, $"Lot {lot.LotNo} is on a submitted adjustment or melt.");
            }

            await EnsureNewHuidsAsync(cancellationToken);
            var purity = m.Purities[lot.PurityId];
            var nets = new List<decimal>();
            foreach (var line in document.Lines)
            {
                RequireDirection(line, LineDirections.In);
                if (line.Description is null)
                {
                    throw Line(line, "Each tagged piece needs a description.");
                }

                nets.Add(StockPiece.Weights(line.GrossWeight ?? 0, line.StoneWeight ?? 0, lot.PurityPercent).Net);
            }

            if (nets.Sum() > lot.OpenGrossWeight)
            {
                throw Invalid(StockErrors.LotInsufficient, $"The pieces need {nets.Sum()} g net; lot {lot.LotNo} holds {lot.OpenGrossWeight} g.");
            }

            var lotLocation = lot.LocationId;
            foreach (var line in document.Lines)
            {
                await EnsureDesignAsync(line, lot.CategoryId, cancellationToken);
                var location = RequireLocation(line, line.LocationId ?? lotLocation);
                var net = StockPiece.Weights(line.GrossWeight!.Value, line.StoneWeight ?? 0, lot.PurityPercent).Net;
                var (fine, share) = lot.Issue(net);
                var facts = new NewPiece(lot.CategoryId, line.DesignId, line.Description!, lot.MetalId, lot.PurityId, lot.PurityPercent, line.GrossWeight.Value, line.StoneWeight ?? 0,
                    line.StoneDetails, line.Huid, line.Huid is null ? null : document.DocumentDate, location.Id, share, 0, line.CostStone ?? 0, line.CostHallmark ?? 0);
                var piece = await CreatePieceAsync(facts, lot.Id, cancellationToken);
                planned.Add(Plan(line, PieceKind, piece.Id, null, piece.TagNo, category, purity.Id, piece.GrossWeight, piece.NetWeight, piece.FineWeight, piece.CostTotal, MovementTypes.TagReceipt));
                if (Posting)
                {
                    movements.Add(StockMovement.ForLot(document, line.LineNo, MovementTypes.TagIssue, lot, net, fine, share, lotLocation, null, unit.Id, at, actor));
                    movements.Add(StockMovement.ForPiece(document, line.LineNo, MovementTypes.TagReceipt, piece, null, location.Id, unit.Id, at, actor));
                    line.Fix(piece.Id, null, piece.NetWeight, piece.FineWeight, piece.CostTotal, share);
                }
            }
        }

        public async Task TransferAsync(CancellationToken cancellationToken)
        {
            var target = document.TargetLocationId is { } id ? m.Locations.GetValueOrDefault(id) : null;
            if (target is not { Active: true } || target.Type is LocationTypes.Karigar or LocationTypes.InTransit)
            {
                throw Invalid(StockErrors.LocationInvalid, "The target location must be an active location that is not a karigar or in-transit location.");
            }

            var withinBranch = target.OrganizationUnitId == unit.Id;
            foreach (var line in document.Lines)
            {
                RequireDirection(line, LineDirections.Out);
                if (line.PieceId is { } pieceId)
                {
                    var piece = AvailablePiece(line, pieceId);
                    if (piece.LocationId == target.Id)
                    {
                        throw Invalid(StockErrors.LocationInvalid, $"Piece {piece.TagNo} is already at the target location.");
                    }

                    var category = m.Categories[piece.CategoryId];
                    planned.Add(Plan(line, PieceKind, piece.Id, null, piece.TagNo, category, piece.PurityId, piece.GrossWeight, piece.NetWeight, piece.FineWeight, piece.CostTotal,
                        withinBranch ? MovementTypes.Move : MovementTypes.TransferOut));
                    if (Posting)
                    {
                        var from = piece.LocationId;
                        var to = withinBranch ? target.Id : TransitOf(from);
                        if (withinBranch)
                        {
                            piece.MoveTo(to);
                        }
                        else
                        {
                            piece.Dispatch(to);
                        }

                        movements.Add(StockMovement.ForPiece(document, line.LineNo, withinBranch ? MovementTypes.Move : MovementTypes.TransferOut, piece, from, to, unit.Id, at, actor));
                        line.Fix(null, null, piece.NetWeight, piece.FineWeight, piece.CostTotal);
                    }
                }
                else
                {
                    var lot = AvailableLot(line);
                    if (lot.LocationId == target.Id)
                    {
                        throw Invalid(StockErrors.LocationInvalid, $"Lot {lot.LotNo} is already at the target location.");
                    }

                    var gross = line.GrossWeight!.Value;
                    var from = lot.LocationId;
                    var whole = gross == lot.OpenGrossWeight;
                    var (fine, cost) = withinBranch && whole ? (lot.OpenFineWeight, lot.OpenCost) : lot.Issue(gross);
                    var value = lot.IsSpecific ? cost : await PoolValueAsync(lot.MetalId, fine, issue: false, cancellationToken);
                    var category = m.Categories[lot.CategoryId];
                    planned.Add(Plan(line, LotKind, null, lot.Id, lot.LotNo, category, lot.PurityId, gross, gross, fine, value, withinBranch ? MovementTypes.Move : MovementTypes.TransferOut));
                    if (!Posting)
                    {
                        continue;
                    }

                    line.Fix(null, null, gross, fine, value);
                    if (withinBranch && whole)
                    {
                        lot.MoveTo(target.Id);
                        movements.Add(StockMovement.ForLot(document, line.LineNo, MovementTypes.Move, lot, gross, fine, value, from, target.Id, unit.Id, at, actor));
                    }
                    else if (withinBranch)
                    {
                        // A part of the lot moves into a new lot at the target (same purity %, cost share).
                        var split = await CreateLotAsync(new NewLot(lot.CategoryId, lot.MetalId, lot.PurityId, lot.PurityPercent, lot.Valuation, gross, target.Id, cost), unit, cancellationToken);
                        movements.Add(StockMovement.ForLot(document, line.LineNo, MovementTypes.Move, lot, gross, fine, value, from, null, unit.Id, at, actor));
                        movements.Add(StockMovement.ForLot(document, line.LineNo, MovementTypes.Move, split, gross, split.FineWeight, value, null, target.Id, unit.Id, at, actor));
                    }
                    else
                    {
                        movements.Add(StockMovement.ForLot(document, line.LineNo, MovementTypes.TransferOut, lot, gross, fine, value, from, TransitOf(from), unit.Id, at, actor));
                    }
                }
            }
        }

        public async Task ReceiveTransferAsync(CancellationToken cancellationToken)
        {
            var target = m.Locations[document.TargetLocationId!.Value];
            foreach (var line in document.Lines)
            {
                if (line.PieceId is { } pieceId && pieces.GetValueOrDefault(pieceId) is { } piece)
                {
                    if (piece.Status != PieceStatuses.InTransit)
                    {
                        throw Invalid(StockErrors.LineChanged, $"Piece {piece.TagNo} is no longer in transit.");
                    }

                    var from = piece.LocationId;
                    piece.Receive(unit.Id, target.Id);
                    movements.Add(StockMovement.ForPiece(document, line.LineNo, MovementTypes.TransferIn, piece, from, target.Id, unit.Id, at, actor));
                    planned.Add(Plan(line, PieceKind, piece.Id, null, piece.TagNo, m.Categories[piece.CategoryId], piece.PurityId, piece.GrossWeight, piece.NetWeight, piece.FineWeight,
                        piece.CostTotal, MovementTypes.TransferIn));
                }
                else if (line.LotId is { } lotId && lots.GetValueOrDefault(lotId) is { } source)
                {
                    var gross = line.GrossWeight!.Value;
                    var value = line.CostValue ?? 0;
                    var received = await CreateLotAsync(
                        new NewLot(source.CategoryId, source.MetalId, source.PurityId, source.PurityPercent, source.Valuation, gross, target.Id, source.IsSpecific ? value : 0), unit, cancellationToken);
                    var transit = TransitOf(source.LocationId);
                    movements.Add(StockMovement.ForLot(document, line.LineNo, MovementTypes.TransferIn, received, gross, received.FineWeight, value, transit, target.Id, unit.Id, at, actor));
                    planned.Add(Plan(line, LotKind, null, received.Id, received.LotNo, m.Categories[source.CategoryId], source.PurityId, gross, gross, received.FineWeight, value,
                        MovementTypes.TransferIn));
                }
            }
        }

        public async Task AdjustmentAsync(CancellationToken cancellationToken)
        {
            await EnsureNewHuidsAsync(cancellationToken);
            foreach (var line in document.Lines)
            {
                if (line.Direction == LineDirections.Out)
                {
                    await IssueAsync(line, MovementTypes.AdjustmentOut, piece => piece.WriteOff(), cancellationToken);
                }
                else if (line.LotId is not null)
                {
                    var lot = AvailableLot(line, checkWeight: false);
                    var gross = line.GrossWeight ?? 0;
                    var (fine, cost) = lot.Receive(gross);
                    var value = lot.IsSpecific ? cost : await PoolValueAsync(lot.MetalId, fine, issue: false, cancellationToken);
                    if (!lot.IsSpecific)
                    {
                        await AddToPoolAsync(lot.MetalId, fine, value, cancellationToken);
                    }

                    planned.Add(Plan(line, LotKind, null, lot.Id, lot.LotNo, m.Categories[lot.CategoryId], lot.PurityId, gross, gross, fine, value, MovementTypes.AdjustmentIn));
                    if (Posting)
                    {
                        movements.Add(StockMovement.ForLot(document, line.LineNo, MovementTypes.AdjustmentIn, lot, gross, fine, value, null, lot.LocationId, unit.Id, at, actor));
                        line.Fix(null, null, gross, fine, value);
                    }
                }
                else
                {
                    await NewItemAsync(line, MovementTypes.AdjustmentIn, cancellationToken);
                }
            }
        }

        public async Task MeltAsync(CancellationToken cancellationToken)
        {
            var outputs = document.Lines.Where(l => l.Direction == LineDirections.In).ToList();
            var inputs = document.Lines.Where(l => l.Direction == LineDirections.Out).ToList();
            if (outputs.Count != 1 || inputs.Count == 0)
            {
                throw Invalid(StockErrors.MeltInvalid, "A melt has its inputs (pieces, lot weights) and exactly one output lot.");
            }

            var output = outputs[0];
            var outCategory = output.CategoryId is { } oc ? m.Categories.GetValueOrDefault(oc) : null;
            var outPurity = output.PurityId is { } op ? m.Purities.GetValueOrDefault(op) : null;
            if (outCategory is not { Active: true, Kind: CategoryKinds.Metal } || outPurity is not { Active: true } || outPurity.MetalId != outCategory.MetalId)
            {
                throw Line(output, "The output needs an active metal category and an active purity of its metal.");
            }

            var metalIds = new HashSet<Guid>();
            foreach (var line in inputs)
            {
                metalIds.Add(line.PieceId is { } pid ? AvailablePiece(line, pid).MetalId : AvailableLot(line).MetalId);
            }

            if (metalIds.Count != 1 || !metalIds.Contains(outPurity.MetalId))
            {
                throw Invalid(StockErrors.MeltInvalid, "Inputs and output must all be of one metal.");
            }

            decimal inputFine = 0, inputValue = 0;
            foreach (var line in inputs)
            {
                var issued = await IssueAsync(line, MovementTypes.MeltIssue, piece => piece.Melt(), cancellationToken);
                inputFine += issued.FineWeight;
                inputValue += issued.Value;
            }

            var percent = output.PurityPercent ?? outPurity.PurityPercent;
            var outputFine = StockLot.FineOf(output.GrossWeight ?? 0, percent);
            if (outputFine > inputFine + settings.MeltGainToleranceGrams)
            {
                throw Invalid(StockErrors.MeltInvalid, $"The output holds {outputFine} g fine; the inputs hold {inputFine} g (tolerance {settings.MeltGainToleranceGrams} g).");
            }

            var lossFine = Math.Max(0, inputFine - outputFine);
            var lossValue = inputFine > 0 ? StockMath.Money(inputValue * lossFine / inputFine) : 0;
            var outputValue = inputValue - lossValue;
            melt = new MeltOutcome(inputFine, outputFine, lossFine, inputValue, lossValue, outputValue);
            var location = RequireLocation(output, output.LocationId);
            var lot = await CreateLotAsync(new NewLot(outCategory.Id, outPurity.MetalId, outPurity.Id, percent, LotValuations.Average, output.GrossWeight!.Value, location.Id, 0), unit, cancellationToken);
            await AddToPoolAsync(lot.MetalId, lot.FineWeight, outputValue, cancellationToken);
            planned.Add(Plan(output, LotKind, null, lot.Id, lot.LotNo, outCategory, outPurity.Id, lot.GrossWeight, lot.GrossWeight, lot.FineWeight, outputValue, MovementTypes.MeltReceipt));
            if (Posting)
            {
                movements.Add(StockMovement.ForLot(document, output.LineNo, MovementTypes.MeltReceipt, lot, lot.GrossWeight, lot.FineWeight, outputValue, null, location.Id, unit.Id, at, actor));
                output.Fix(null, lot.Id, lot.GrossWeight, lot.FineWeight, outputValue);
            }
        }

        /// <summary>
        /// Stock returned to the supplier (SupplierBills.md §2.4, Z12): every line is an Out line – lot weight (specific share or
        /// pool average, as every issue) or a piece, which becomes <c>ReturnedToSupplier</c>. No accounting event (Purchasing's debit
        /// note carries the value Inventory answers).
        /// </summary>
        public async Task PurchaseReturnAsync(CancellationToken cancellationToken)
        {
            foreach (var line in document.Lines)
            {
                RequireDirection(line, LineDirections.Out);
                await IssueAsync(line, MovementTypes.PurchaseReturn, piece => piece.ReturnToSupplier(), cancellationToken);
            }
        }

        /// <summary>
        /// Pieces sold on a posted sales invoice (SalesInvoices.md §3, C9a): every line is an Out line of a piece of the branch reserved for the
        /// invoice (the caller checked the reservation's owner); the piece becomes <c>Sold</c> at its cost (movement <c>SaleIssue</c>). The cost
        /// of sales is the document's accounting event <c>STOCK_ISSUED_FOR_SALE</c>.
        /// </summary>
        public void Sale()
        {
            foreach (var line in document.Lines)
            {
                RequireDirection(line, LineDirections.Out);
                var piece = (line.PieceId is { } pieceId ? pieces.GetValueOrDefault(pieceId) : null) ?? throw Line(line, "A sale issues tagged pieces of this company.");
                planned.Add(Plan(line, PieceKind, piece.Id, null, piece.TagNo, m.Categories[piece.CategoryId], piece.PurityId, piece.GrossWeight, piece.NetWeight, piece.FineWeight,
                    piece.CostTotal, MovementTypes.SaleIssue));
                if (Posting)
                {
                    var from = piece.LocationId;
                    piece.Sell(unit.Id);
                    movements.Add(StockMovement.ForPiece(document, line.LineNo, MovementTypes.SaleIssue, piece, from, null, unit.Id, at, actor));
                    line.Fix(null, null, piece.NetWeight, piece.FineWeight, piece.CostTotal);
                }
            }
        }

        /// <summary>
        /// Pieces back from a posted sales return (SalesReturnsAndReceipts.md §5.3, C10b N21): every line is an In line of a piece the branch sold
        /// (the caller checked that it was sold on the return's invoice); the piece is <c>InStock</c> again in its last location at the cost of its sale
        /// issue (movement <c>SaleReturn</c>; a piece's cost never changes). The cost-of-sales reversal is the document's accounting event
        /// <c>STOCK_RETURNED_FROM_SALE</c>.
        /// </summary>
        public void SaleReturn()
        {
            foreach (var line in document.Lines)
            {
                RequireDirection(line, LineDirections.In);
                var piece = (line.PieceId is { } pieceId ? pieces.GetValueOrDefault(pieceId) : null) ?? throw Line(line, "A sale return takes back tagged pieces of this company.");
                planned.Add(Plan(line, PieceKind, piece.Id, null, piece.TagNo, m.Categories[piece.CategoryId], piece.PurityId, piece.GrossWeight, piece.NetWeight, piece.FineWeight,
                    piece.CostTotal, MovementTypes.SaleReturn));
                if (Posting)
                {
                    piece.ReturnFromSale(unit.Id);
                    movements.Add(StockMovement.ForPiece(document, line.LineNo, MovementTypes.SaleReturn, piece, null, piece.LocationId, unit.Id, at, actor));
                    line.Fix(null, null, piece.NetWeight, piece.FineWeight, piece.CostTotal);
                }
            }
        }

        /// <summary>
        /// Metal given to a karigar to settle owed metal (KarigarJobWork.md §2.1): every Out line takes lot weight of an open metal lot of the
        /// settlement's metal in a branch location (not a karigar, in-transit or melting location), valued as every issue (pool average or
        /// cost share); the weight leaves the company (movement <c>SettlementIssue</c>, no lot is created). No accounting event (Purchasing
        /// publishes the settlement's accounting event with the value answered).
        /// </summary>
        public async Task MetalSettlementAsync(CancellationToken cancellationToken)
        {
            var context = Karigar();
            foreach (var line in document.Lines)
            {
                RequireDirection(line, LineDirections.Out);
                var lot = line.PieceId is null && line.LotId is { } lotId ? lots.GetValueOrDefault(lotId) : null;
                var category = lot is null ? null : m.Categories.GetValueOrDefault(lot.CategoryId);
                if (lot is null || category is not { Kind: CategoryKinds.Metal } || lot.MetalId != context.MetalId
                    || m.Locations.GetValueOrDefault(lot.LocationId)?.Type is LocationTypes.InTransit or LocationTypes.Melting or LocationTypes.Karigar)
                {
                    throw Invalid(StockErrors.LotInvalid, $"Line {line.LineNo}: a settlement gives weight of a metal lot of the settlement's metal in a branch location.");
                }

                await IssueAsync(line, MovementTypes.SettlementIssue, _ => { }, cancellationToken);
            }
        }

        /// <summary>
        /// Gold given back to a customer for an old-gold balance (OldGoldExchange.md §3.2, C14b): every Out line takes lot weight of an open metal
        /// lot of the return's metal in a branch location (not a karigar, in-transit or melting location), valued as every issue (pool average or
        /// cost share); the weight leaves the company (movement <c>CustomerMetalIssue</c>, no lot is created). No accounting event (Sales publishes
        /// <c>OLD_GOLD_BALANCE_RETURNED</c> with the value answered).
        /// </summary>
        public async Task CustomerMetalIssueAsync(CancellationToken cancellationToken)
        {
            var context = Karigar();
            foreach (var line in document.Lines)
            {
                RequireDirection(line, LineDirections.Out);
                var lot = line.PieceId is null && line.LotId is { } lotId ? lots.GetValueOrDefault(lotId) : null;
                var category = lot is null ? null : m.Categories.GetValueOrDefault(lot.CategoryId);
                if (lot is null || category is not { Kind: CategoryKinds.Metal } || lot.MetalId != context.MetalId
                    || m.Locations.GetValueOrDefault(lot.LocationId)?.Type is LocationTypes.InTransit or LocationTypes.Melting or LocationTypes.Karigar)
                {
                    throw Invalid(StockErrors.LotInvalid, $"Line {line.LineNo}: gold given back is lot weight of a metal lot of the return's metal in a branch location.");
                }

                await IssueAsync(line, MovementTypes.CustomerMetalIssue, _ => { }, cancellationToken);
            }
        }

        /// <summary>
        /// Metal sent to a karigar (KarigarJobWork.md §1.3, J13): every Out line takes lot weight of a branch metal lot (pool average or
        /// cost share, as every issue) and puts it into a new <c>Specific</c> lot at the karigar's location that carries that value. The
        /// planned line holds the new lot.
        /// </summary>
        public async Task KarigarIssueAsync(CancellationToken cancellationToken)
        {
            var context = Karigar();
            var target = context.KarigarLocationId is { } id ? m.Locations.GetValueOrDefault(id) : null;
            if (target is not { Type: LocationTypes.Karigar } || target.PartyId != context.PartyId)
            {
                throw Invalid(StockErrors.LocationInvalid, "The karigar's location is not known.");
            }

            foreach (var line in document.Lines)
            {
                RequireDirection(line, LineDirections.Out);
                var lot = AvailableLot(line);
                var category = m.Categories[lot.CategoryId];
                if (category.Kind != CategoryKinds.Metal || lot.MetalId != context.MetalId
                    || m.Locations.GetValueOrDefault(lot.LocationId)?.Type is LocationTypes.InTransit or LocationTypes.Melting or LocationTypes.Karigar)
                {
                    throw Invalid(StockErrors.LotInvalid, $"Lot {lot.LotNo} is not a metal lot of the document's metal in a branch location.");
                }

                var gross = line.GrossWeight!.Value;
                var from = lot.LocationId;
                var (fine, cost) = lot.Issue(gross);
                var value = lot.IsSpecific ? cost : await PoolValueAsync(lot.MetalId, fine, issue: true, cancellationToken);
                var held = await CreateLotAsync(new NewLot(lot.CategoryId, lot.MetalId, lot.PurityId, lot.PurityPercent, LotValuations.Specific, gross, target.Id, value), unit, cancellationToken);
                planned.Add(Plan(line, LotKind, null, held.Id, held.LotNo, category, lot.PurityId, gross, gross, held.FineWeight, value, MovementTypes.JobWorkIssue));
                if (Posting)
                {
                    movements.Add(StockMovement.ForLot(document, line.LineNo, MovementTypes.JobWorkIssue, lot, gross, fine, value, from, null, unit.Id, at, actor));
                    movements.Add(StockMovement.ForLot(document, line.LineNo, MovementTypes.JobWorkIssue, held, gross, held.FineWeight, value, null, target.Id, unit.Id, at, actor));
                    line.Fix(null, null, gross, fine, value);
                }
            }
        }

        /// <summary>
        /// Unused metal back from a karigar (KarigarJobWork.md §1.3): every In line consumes its fine weight from the karigar's lots of the
        /// branch and metal (oldest first, cost share) and receives it as a new lot at the receiving location with that value (a metal
        /// category lot joins the pool).
        /// </summary>
        public async Task KarigarReturnAsync(CancellationToken cancellationToken)
        {
            var context = Karigar();
            foreach (var line in document.Lines)
            {
                RequireDirection(line, LineDirections.In);
                var category = line.CategoryId is { } cid ? m.Categories.GetValueOrDefault(cid) : null;
                var purity = line.PurityId is { } pid ? m.Purities.GetValueOrDefault(pid) : null;
                if (category is not { Kind: CategoryKinds.Metal } || purity is null || purity.MetalId != category.MetalId || purity.MetalId != context.MetalId)
                {
                    throw Line(line, "Returned metal needs a metal category and a purity of the document's metal.");
                }

                var location = RequireLocation(line, line.LocationId);
                var percent = line.PurityPercent ?? purity.PurityPercent;
                var gross = line.GrossWeight ?? 0;
                var fine = StockLot.FineOf(gross, percent);
                var value = Consume(line.LineNo, fine);
                var lot = await CreateLotAsync(new NewLot(category.Id, purity.MetalId, purity.Id, percent, LotValuations.Average, gross, location.Id, value), unit, cancellationToken);
                await AddToPoolAsync(lot.MetalId, lot.FineWeight, value, cancellationToken);
                planned.Add(Plan(line, LotKind, null, lot.Id, lot.LotNo, category, purity.Id, gross, gross, lot.FineWeight, value, MovementTypes.JobWorkReturn));
                if (Posting)
                {
                    movements.Add(StockMovement.ForLot(document, line.LineNo, MovementTypes.JobWorkReturn, lot, gross, lot.FineWeight, value, null, location.Id, unit.Id, at, actor));
                    line.Fix(null, lot.Id, gross, lot.FineWeight, value);
                }
            }
        }

        /// <summary>
        /// Finished pieces from a karigar (KarigarJobWork.md §1.4, J8): the fine weight Purchasing took from the karigar's balance is consumed
        /// from the karigar's lots (oldest first); its value is shared over the pieces by their consumption (the last piece takes the rest).
        /// A piece's metal cost = that share + its owed-metal value (given on the line as metal cost); making, stones and hallmarking as
        /// given. Pieces are created in stock at the receiving location with their tags.
        /// </summary>
        public async Task KarigarReceiptAsync(CancellationToken cancellationToken)
        {
            var context = Karigar();
            await EnsureNewHuidsAsync(cancellationToken);
            var pieceLines = document.Lines.OrderBy(l => l.LineNo).ToList();
            var consumedValue = context.FromBalanceFine > 0 ? Consume(pieceLines[0].LineNo, context.FromBalanceFine) : 0;
            var totalWeight = pieceLines.Sum(l => context.Weights.GetValueOrDefault(l.LineNo));
            var remaining = consumedValue;
            for (var i = 0; i < pieceLines.Count; i++)
            {
                var line = pieceLines[i];
                RequireDirection(line, LineDirections.In);
                var category = line.CategoryId is { } cid ? m.Categories.GetValueOrDefault(cid) : null;
                var purity = line.PurityId is { } pid ? m.Purities.GetValueOrDefault(pid) : null;
                if (category is not { Kind: CategoryKinds.Jewellery } || purity is null || purity.MetalId != category.MetalId || purity.MetalId != context.MetalId || line.Description is null)
                {
                    throw Line(line, "A finished piece needs a jewellery category, a purity of the document's metal and a description.");
                }

                await EnsureDesignAsync(line, category.Id, cancellationToken);
                var location = RequireLocation(line, line.LocationId);
                var share = i == pieceLines.Count - 1 || totalWeight <= 0
                    ? remaining
                    : Math.Min(remaining, StockMath.Money(consumedValue * context.Weights.GetValueOrDefault(line.LineNo) / totalWeight));
                remaining -= share;
                var costMetal = share + (line.CostMetal ?? 0);
                var facts = new NewPiece(category.Id, line.DesignId, line.Description, purity.MetalId, purity.Id, line.PurityPercent ?? purity.PurityPercent, line.GrossWeight ?? 0,
                    line.StoneWeight ?? 0, line.StoneDetails, line.Huid, line.Huid is null ? null : document.DocumentDate, location.Id, costMetal, line.CostMaking ?? 0, line.CostStone ?? 0,
                    line.CostHallmark ?? 0);
                var piece = await CreatePieceAsync(facts, null, cancellationToken);
                planned.Add(Plan(line, PieceKind, piece.Id, null, piece.TagNo, category, purity.Id, piece.GrossWeight, piece.NetWeight, piece.FineWeight, piece.CostTotal,
                    MovementTypes.JobWorkReceipt));
                if (Posting)
                {
                    movements.Add(StockMovement.ForPiece(document, line.LineNo, MovementTypes.JobWorkReceipt, piece, null, location.Id, unit.Id, at, actor));
                    line.Fix(piece.Id, null, piece.NetWeight, piece.FineWeight, piece.CostTotal, costMetal);
                }
            }
        }

        private KarigarContext Karigar() =>
            karigar ?? throw Invalid(StockErrors.LineInvalid, "Karigar documents are created only from Purchasing's job-work documents.");

        /// <summary>Consumes fine weight from the karigar's lots, oldest first; returns the value taken (cost shares).</summary>
        private decimal Consume(int lineNo, decimal fine)
        {
            var available = karigarLots.Where(l => l.Status == LotStatuses.Open).Sum(l => l.OpenFineWeight);
            if (fine > available)
            {
                throw Invalid(StockErrors.LotInsufficient, $"The karigar holds {available} g fine of this metal in the branch; {fine} g cannot be taken.");
            }

            var remaining = fine;
            decimal value = 0;
            foreach (var lot in karigarLots.Where(l => l.Status == LotStatuses.Open).ToList())
            {
                if (remaining <= 0)
                {
                    break;
                }

                var take = Math.Min(remaining, lot.OpenFineWeight);
                var from = lot.LocationId;
                var (gross, cost) = lot.IssueFine(take);
                remaining -= take;
                value += cost;
                var category = m.Categories[lot.CategoryId];
                consumed.Add(new ConsumedValue(category.Id, category.Code, cost));
                if (Posting)
                {
                    movements.Add(StockMovement.ForLot(document, lineNo, MovementTypes.JobWorkConsume, lot, gross, take, cost, from, null, unit.Id, at, actor));
                }
            }

            return value;
        }

        // ---- Shared steps --------------------------------------------------------------------------------------------

        /// <summary>A new piece (has a description) or a new lot (none) on an In line of a receipt or adjustment.</summary>
        private async Task NewItemAsync(StockDocumentLine line, string movementType, CancellationToken cancellationToken)
        {
            var category = line.CategoryId is { } cid ? m.Categories.GetValueOrDefault(cid) : null;
            if (category is null || !(category.Active || document.IsSourced) || category.Kind is not (CategoryKinds.Jewellery or CategoryKinds.Metal))
            {
                throw Line(line, "Choose an active Jewellery or Metal category.");
            }

            var purity = (line.PurityId ?? category.PurityId) is { } pid ? m.Purities.GetValueOrDefault(pid) : null;
            if (purity is null || !(purity.Active || document.IsSourced) || purity.MetalId != category.MetalId)
            {
                throw Line(line, "Choose an active purity of the category's metal.");
            }

            var location = RequireLocation(line, line.LocationId);
            var percent = line.PurityPercent ?? purity.PurityPercent;
            if (KindOf(line) == PieceKind)
            {
                if (category.Kind != CategoryKinds.Jewellery)
                {
                    throw Line(line, "Pieces belong to a Jewellery category.");
                }

                await EnsureDesignAsync(line, category.Id, cancellationToken);
                var facts = new NewPiece(category.Id, line.DesignId, line.Description!, purity.MetalId, purity.Id, percent, line.GrossWeight ?? 0, line.StoneWeight ?? 0, line.StoneDetails,
                    line.Huid, line.Huid is null ? null : document.DocumentDate, location.Id, line.CostMetal ?? 0, line.CostMaking ?? 0, line.CostStone ?? 0, line.CostHallmark ?? 0);
                var piece = await CreatePieceAsync(facts, null, cancellationToken);
                planned.Add(Plan(line, PieceKind, piece.Id, null, piece.TagNo, category, purity.Id, piece.GrossWeight, piece.NetWeight, piece.FineWeight, piece.CostTotal, movementType));
                if (Posting)
                {
                    movements.Add(StockMovement.ForPiece(document, line.LineNo, movementType, piece, null, location.Id, unit.Id, at, actor));
                    line.Fix(piece.Id, null, piece.NetWeight, piece.FineWeight, piece.CostTotal);
                }
            }
            else
            {
                var valuation = category.Kind == CategoryKinds.Metal ? LotValuations.Average : LotValuations.Specific;
                var cost = line.CostValue ?? 0;

                // A lot holds metal weight (tagging takes each piece's net weight from it): stones given on the line are left out, so
                // the lot's fine weight is net × purity, as on the supplier bill (F-C5-3, fixed in C6b).
                var stone = line.StoneWeight ?? 0;
                if (stone > 0 && stone >= (line.GrossWeight ?? 0))
                {
                    throw Line(line, "The stone weight is less than the gross weight.");
                }

                var weight = (line.GrossWeight ?? 0) - stone;
                var lot = await CreateLotAsync(new NewLot(category.Id, purity.MetalId, purity.Id, percent, valuation, weight, location.Id, cost), unit, cancellationToken);
                if (valuation == LotValuations.Average)
                {
                    await AddToPoolAsync(lot.MetalId, lot.FineWeight, cost, cancellationToken);
                }

                planned.Add(Plan(line, LotKind, null, lot.Id, lot.LotNo, category, purity.Id, line.GrossWeight ?? lot.GrossWeight, lot.GrossWeight, lot.FineWeight, cost, movementType));
                if (Posting)
                {
                    movements.Add(StockMovement.ForLot(document, line.LineNo, movementType, lot, lot.GrossWeight, lot.FineWeight, cost, null, location.Id, unit.Id, at, actor));
                    line.Fix(null, lot.Id, lot.GrossWeight, lot.FineWeight, cost);
                }
            }
        }

        /// <summary>An Out line: a piece (its cost) or lot weight (specific share or pool average).</summary>
        private async Task<PlannedLine> IssueAsync(StockDocumentLine line, string movementType, Action<StockPiece> onPiece, CancellationToken cancellationToken)
        {
            PlannedLine result;
            if (line.PieceId is { } pieceId)
            {
                var piece = AvailablePiece(line, pieceId);
                result = Plan(line, PieceKind, piece.Id, null, piece.TagNo, m.Categories[piece.CategoryId], piece.PurityId, piece.GrossWeight, piece.NetWeight, piece.FineWeight, piece.CostTotal,
                    movementType);
                if (Posting)
                {
                    var from = piece.LocationId;
                    onPiece(piece);
                    movements.Add(StockMovement.ForPiece(document, line.LineNo, movementType, piece, from, null, unit.Id, at, actor));
                    line.Fix(null, null, piece.NetWeight, piece.FineWeight, piece.CostTotal);
                }
            }
            else
            {
                var lot = AvailableLot(line);
                var gross = line.GrossWeight!.Value;
                var (fine, cost) = lot.Issue(gross);
                var value = lot.IsSpecific ? cost : await PoolValueAsync(lot.MetalId, fine, issue: true, cancellationToken);
                result = Plan(line, LotKind, null, lot.Id, lot.LotNo, m.Categories[lot.CategoryId], lot.PurityId, gross, gross, fine, value, movementType);
                if (Posting)
                {
                    movements.Add(StockMovement.ForLot(document, line.LineNo, movementType, lot, gross, fine, value, lot.LocationId, null, unit.Id, at, actor));
                    line.Fix(null, null, gross, fine, value);
                }
            }

            planned.Add(result);
            return result;
        }

        private StockPiece AvailablePiece(StockDocumentLine line, Guid pieceId)
        {
            var piece = pieces.GetValueOrDefault(pieceId) ?? throw Line(line, "The piece is not known in this company.");
            piece.EnsureAvailable(unit.Id);
            return heldPieces.Contains(piece.Id)
                ? throw Invalid(StockErrors.PieceUnavailable, $"Piece {piece.TagNo} is on a submitted adjustment or melt.")
                : piece;
        }

        private StockLot AvailableLot(StockDocumentLine line, bool checkWeight = true)
        {
            var lot = (line.LotId is { } lotId ? lots.GetValueOrDefault(lotId) : null) ?? throw Line(line, "Choose a piece or a lot of this company.");
            if (!StockDocumentTypes.IsKarigar(document.DocumentType) && m.Locations.GetValueOrDefault(lot.LocationId)?.Type == LocationTypes.Karigar)
            {
                throw Invalid(StockErrors.LotInvalid, $"Lot {lot.LotNo} is with a karigar; it moves only through job-work documents.");
            }

            if (heldLots.Contains(lot.Id))
            {
                throw Invalid(StockErrors.PieceUnavailable, $"Lot {lot.LotNo} is on a submitted adjustment or melt.");
            }

            if (checkWeight)
            {
                lot.EnsureCanIssue(unit.Id, line.GrossWeight ?? 0);
            }
            else if (lot.Status != LotStatuses.Open || lot.OrganizationUnitId != unit.Id || (line.GrossWeight ?? 0) <= 0)
            {
                throw Line(line, $"Weight goes into an open lot of this branch (lot {lot.LotNo}) and is above 0.");
            }

            return lot;
        }

        private Location RequireLocation(StockDocumentLine line, Guid? locationId)
        {
            var location = locationId is { } id ? m.Locations.GetValueOrDefault(id) : null;
            return location is not null && (location.Active || document.IsSourced) && location.OrganizationUnitId == unit.Id && location.Type is not (LocationTypes.Karigar or LocationTypes.InTransit)
                ? location
                : throw Line(line, "Choose an active location of the branch (not a karigar or in-transit location).");
        }

        /// <summary>The in-transit location of the warehouse a location belongs to.</summary>
        private Guid TransitOf(Guid locationId)
        {
            var warehouseId = m.Locations[locationId].WarehouseId;
            return m.Locations.Values.FirstOrDefault(l => l.WarehouseId == warehouseId && l.Type == LocationTypes.InTransit)?.Id
                ?? throw Invalid(StockErrors.LocationInvalid, "The source warehouse has no in-transit location.");
        }

        private async Task EnsureDesignAsync(StockDocumentLine line, Guid categoryId, CancellationToken cancellationToken)
        {
            if (line.DesignId is not { } designId)
            {
                return;
            }

            var design = await engine.Masters.GetDesignAsync(document.OrganizationId, designId, cancellationToken);
            if (design is not { Active: true } || design.CategoryId != categoryId)
            {
                throw Line(line, "The design must be an active design of the item's category.");
            }
        }

        private async Task EnsureNewHuidsAsync(CancellationToken cancellationToken)
        {
            var huids = document.Lines.Where(l => l.PieceId is null && l.Huid is not null).Select(l => l.Huid!).ToList();
            if (huids.Count != huids.Distinct().Count())
            {
                throw Invalid(StockErrors.HuidDuplicate, "A HUID appears twice in the document.");
            }

            foreach (var huid in huids)
            {
                if (await Stock.HuidExistsAsync(document.OrganizationId, huid, null, cancellationToken))
                {
                    throw Invalid(StockErrors.HuidDuplicate, $"HUID {huid} is already on another piece of the company.");
                }
            }
        }

        private async Task<StockPiece> CreatePieceAsync(NewPiece facts, Guid? sourceLotId, CancellationToken cancellationToken)
        {
            var tag = Posting ? await CodeAsync(StockCodeKinds.Tag, settings.TagFormat, cancellationToken) : "PREVIEW";
            var piece = StockPiece.Create(document.OrganizationId, unit.Id, tag, facts, document.Id, sourceLotId);
            if (Posting)
            {
                Stock.Add(piece);
            }

            return piece;
        }

        private async Task<StockLot> CreateLotAsync(NewLot facts, InventoryOrganization owner, CancellationToken cancellationToken)
        {
            var number = Posting ? await CodeAsync(StockCodeKinds.Lot, settings.LotFormat, cancellationToken, owner) : "PREVIEW";
            var lot = StockLot.Create(document.OrganizationId, owner.Id, number, facts, document.Id);
            if (Posting)
            {
                Stock.Add(lot);
            }

            return lot;
        }

        private async Task<string> CodeAsync(string kind, string format, CancellationToken cancellationToken, InventoryOrganization? owner = null)
        {
            var branch = owner ?? unit;
            var value = await Stock.NextCodeValueAsync(document.OrganizationId, branch.Id, kind, cancellationToken);
            return StockMath.TagNumber(CodeFormat.Render(format, value, at, branch.Code));
        }

        private async Task<PoolState> PoolAsync(Guid metalId, CancellationToken cancellationToken)
        {
            if (!pools.TryGetValue(metalId, out var pool))
            {
                pool = Posting
                    ? await Stock.LockPoolAsync(document.OrganizationId, metalId, cancellationToken)
                    : (await Stock.PoolsAsync(document.OrganizationId, cancellationToken)).FirstOrDefault(p => p.MetalId == metalId) ?? new PoolState(metalId, 0, 0);
                pools[metalId] = pool;
            }

            return pool;
        }

        /// <summary>Value of fine weight at the pool's current average; an issue also lowers the pool.</summary>
        private async Task<decimal> PoolValueAsync(Guid metalId, decimal fine, bool issue, CancellationToken cancellationToken)
        {
            var pool = await PoolAsync(metalId, cancellationToken);
            var value = StockMath.PoolIssue(pool.Value, pool.FineWeight, fine);
            if (issue)
            {
                pools[metalId] = pool with { FineWeight = Math.Max(0, pool.FineWeight - fine), Value = Math.Max(0, pool.Value - value) };
            }

            return value;
        }

        private async Task AddToPoolAsync(Guid metalId, decimal fine, decimal value, CancellationToken cancellationToken)
        {
            var pool = await PoolAsync(metalId, cancellationToken);
            pools[metalId] = pool with { FineWeight = pool.FineWeight + fine, Value = pool.Value + value };
        }

        /// <summary>Writes the changed pools (Post mode; they are locked since their first read).</summary>
        public async Task FinishAsync(CancellationToken cancellationToken)
        {
            if (!Posting)
            {
                return;
            }

            foreach (var pool in pools.Values)
            {
                await Stock.SavePoolAsync(document.OrganizationId, pool, cancellationToken);
            }
        }
        private static void RequireDirection(StockDocumentLine line, string direction)
        {
            if (line.Direction != direction)
            {
                throw Line(line, $"Lines of this document are {direction} lines.");
            }
        }

        private static PlannedLine Plan(StockDocumentLine line, string kind, Guid? pieceId, Guid? lotId, string? code, ItemCategory category, Guid purityId, decimal gross, decimal net, decimal fine,
            decimal value, string movementType) =>
            new(line.LineNo, line.Direction, kind, pieceId, lotId, code == "PREVIEW" ? null : code, category.Id, category.Code, purityId, gross, net, fine, value, movementType);

        private static DomainException Line(StockDocumentLine line, string message) => new(StockErrors.LineInvalid, $"Line {line.LineNo}: {message}");

        private static DomainException Invalid(string code, string message) => new(code, message);
    }
}
