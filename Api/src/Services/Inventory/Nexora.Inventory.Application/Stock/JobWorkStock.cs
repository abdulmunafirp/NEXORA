using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents.Inventory;
using Nexora.Contracts.IntegrationEvents.Purchasing;
using Nexora.Inventory.Domain.Masters;
using Nexora.Inventory.Domain.Stock;

namespace Nexora.Inventory.Application.Stock;

/// <summary>Source document types of Purchasing's job-work documents (the answers name them).</summary>
public static class JobWorkSourceTypes
{
    public const string MetalIssue = "MetalIssue";
    public const string MetalReturn = "MetalReturn";
    public const string JobReceipt = "JobReceipt";
    public const string MetalSettlement = "MetalSettlement";
}

/// <summary>
/// The stock side of karigar job work (KarigarJobWork.md §1.3–§1.4, Phase4_C7_Task_Plan.md J12–J14): one posted <c>KarigarIssue</c>,
/// <c>KarigarReturn</c> or <c>KarigarReceipt</c> document per Purchasing document (unique source), posted as <c>system:purchasing</c> with no
/// accounting event (Purchasing publishes it with the values answered here). The karigar's location is created on demand in the source
/// lot's warehouse (J12). A rule that no longer holds (lot or karigar metal short, HUID taken) creates nothing and answers
/// <c>JobWorkStockRefusedV1</c>; a repeated event for a posted document answers again and changes nothing. A dependency outage is thrown
/// so the message is retried.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class JobWorkStock(
    StockPostingCore core, ILocationRepository locations, IIntegrationEventPublisher publisher, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork,
    IDataScope dataScope, ILogger<JobWorkStock> logger)
{
    public const string KarigarCodePrefix = "K-";

    public Task PostMetalAsync(JobWorkMetalPostedV1 posted, string consumer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(posted);
        var issue = posted.Kind == "Issue";
        var sourceType = issue ? JobWorkSourceTypes.MetalIssue : JobWorkSourceTypes.MetalReturn;
        var lines = posted.Lines.OrderBy(l => l.LineNo).ToList();
        return RunAsync(posted.EventId, consumer, posted.OrganizationId, sourceType, posted.DocumentId, posted.Number, lines.Select(l => l.LineId).ToList(), cancellationToken,
            async organizationId =>
            {
                Guid? karigarLocation = issue ? await KarigarLocationAsync(organizationId, posted, lines, cancellationToken) : null;
                var facts = new StockDocumentFacts(posted.DocumentDate, null, $"{(issue ? "Metal issue" : "Metal return")} {posted.Number} – {posted.PartyName}", null,
                    karigarLocation, null, null);
                var stockLines = lines.Select(l => issue
                    ? Line(LineDirections.Out, null, l.LotId, null, null, null, null, l.GrossWeight, null, null, null, null, null, null)
                    : Line(LineDirections.In, l.CategoryId, null, l.PurityId, null, null, l.PurityPercent, l.GrossWeight, null, null, null, null, null, l.LocationId)).ToList();
                var document = StockDocument.Draft(organizationId, posted.UnitId, issue ? StockDocumentTypes.KarigarIssue : StockDocumentTypes.KarigarReturn, facts, stockLines);
                return (document, new KarigarContext(posted.PartyId, posted.MetalId, karigarLocation, 0, new Dictionary<int, decimal>()));
            });
    }

    public Task PostReceiptAsync(JobWorkReceiptPostedV1 posted, string consumer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(posted);
        var pieces = posted.Pieces.OrderBy(p => p.LineNo).ToList();
        return RunAsync(posted.EventId, consumer, posted.OrganizationId, JobWorkSourceTypes.JobReceipt, posted.ReceiptId, posted.Number, pieces.Select(p => p.LineId).ToList(),
            cancellationToken, organizationId =>
            {
                var facts = new StockDocumentFacts(posted.ReceiptDate, null, $"Job-work receipt {posted.Number} – {posted.JobOrderNumber}", null, null, null, null);
                var stockLines = pieces.Select(p => Line(LineDirections.In, p.CategoryId, null, p.PurityId, p.DesignId, p.Description, p.PurityPercent, p.GrossWeight, p.StoneWeight,
                    p.StoneDetails, p.Huid, p.OwedValue, p.MakingAmount, posted.LocationId, p.StoneValue, p.HallmarkCharge)).ToList();
                var document = StockDocument.Draft(organizationId, posted.UnitId, StockDocumentTypes.KarigarReceipt, facts, stockLines);
                var weights = document.Lines.OrderBy(l => l.LineNo).Zip(pieces).ToDictionary(x => x.First.LineNo, x => x.Second.ConsumedWeight);
                return Task.FromResult((document, new KarigarContext(posted.PartyId, posted.MetalId, null, posted.FromBalanceWeight, (IReadOnlyDictionary<int, decimal>)weights)));
            });
    }

    /// <summary>
    /// A posted fine-gold settlement (KarigarJobWork.md §2.1): a posted <c>MetalSettlement</c> document whose Out lines give lot weight out of
    /// the company; the answer carries the inventory cost per line and item category.
    /// </summary>
    public Task PostSettlementAsync(MetalSettlementPostedV1 posted, string consumer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(posted);
        var lines = posted.Lines.OrderBy(l => l.LineNo).ToList();
        return RunAsync(posted.EventId, consumer, posted.OrganizationId, JobWorkSourceTypes.MetalSettlement, posted.SettlementId, posted.Number, lines.Select(l => l.LineId).ToList(),
            cancellationToken, organizationId =>
            {
                var facts = new StockDocumentFacts(posted.SettlementDate, null, $"Fine-gold settlement {posted.Number} – {posted.PartyName}", null, null, null, null);
                var stockLines = lines.Select(l => Line(LineDirections.Out, null, l.LotId, null, null, null, null, l.GrossWeight, null, null, null, null, null, null)).ToList();
                var document = StockDocument.Draft(organizationId, posted.UnitId, StockDocumentTypes.MetalSettlement, facts, stockLines);
                return Task.FromResult((document, new KarigarContext(posted.PartyId, posted.MetalId, null, 0, new Dictionary<int, decimal>())));
            });
    }

    private async Task RunAsync(
        Guid eventId, string consumer, Guid? organization, string sourceType, Guid sourceId, string number, IReadOnlyList<Guid> sourceLines, CancellationToken cancellationToken,
        Func<Guid, Task<(StockDocument Document, KarigarContext Karigar)>> build)
    {
        if (await processedEvents.HasBeenProcessedAsync(eventId, consumer, cancellationToken))
        {
            return;
        }

        using var system = SystemActor.Enter(PurchaseReceipts.Actor);
        using var scope = dataScope.IgnoreDataScope("Stock side of a posted job-work document (message consumer without a user)");
        if (await core.Stock.FindBySourceAsync(PurchaseReceipts.SourceModule, sourceId, cancellationToken) is { } existing)
        {
            // One stock document per Purchasing document: a repeated event (or a retry after it was posted) answers again.
            if (existing.Status == StockDocumentStatuses.Posted)
            {
                await publisher.PublishAsync(await PersistedAnswerAsync(existing, sourceType, cancellationToken));
            }

            processedEvents.MarkProcessed(eventId, consumer);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return;
        }

        if (sourceLines.Count == 0 || organization is not { } organizationId)
        {
            processedEvents.MarkProcessed(eventId, consumer);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return;
        }

        try
        {
            var (document, karigar) = await build(organizationId);
            document.SetSource(PurchaseReceipts.SourceModule, sourceId, number, sourceLines);
            core.Stock.Add(document);
            await core.PostAsync(document, StockDocumentStatuses.Posted, PurchaseReceipts.Actor, $"inventory.{StockDocumentService.Noun(document.DocumentType)}.posted", cancellationToken, async run =>
            {
                await publisher.PublishAsync(RunAnswer(document, sourceType, run));
                processedEvents.MarkProcessed(eventId, consumer);
            }, karigar);
        }
        catch (DomainException ex)
        {
            // The stock changed after Purchasing's posting check: nothing is created; Purchasing shows the reason and may retry.
            logger.LogWarning("Job-work document {SourceId} ({SourceType}) could not be posted in stock: {Code}.", sourceId, sourceType, ex.Code);
            core.Stock.ClearChanges();
            await publisher.PublishAsync(new JobWorkStockRefusedV1(PurchaseReceipts.SourceModule, sourceType, sourceId, ex.Code, ex.Message) { OrganizationId = organizationId });
            processedEvents.MarkProcessed(eventId, consumer);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
    }

    /// <summary>
    /// The karigar's active location in the warehouse of the issue's first lot; created when missing (code <c>K-{party code}</c>, the karigar's
    /// name) and saved at once, so a retry finds it.
    /// </summary>
    private async Task<Guid> KarigarLocationAsync(Guid organizationId, JobWorkMetalPostedV1 posted, IReadOnlyList<JobWorkMetalLine> lines, CancellationToken cancellationToken)
    {
        var lotId = lines.Select(l => l.LotId).FirstOrDefault(id => id is not null)
            ?? throw new DomainException(StockErrors.LotInvalid, "A metal issue names the lots the metal is taken from.");
        var lot = (await core.Stock.GetLotsAsync(organizationId, [lotId], anyScope: true, cancellationToken)).SingleOrDefault()
            ?? throw new DomainException(StockErrors.LotInvalid, "The lot of the metal issue is not known in this company.");
        var all = await locations.ListLocationsAsync(organizationId, null, cancellationToken);
        var warehouseId = all.FirstOrDefault(l => l.Id == lot.LocationId)?.WarehouseId
            ?? throw new DomainException(StockErrors.LocationInvalid, "The lot's location is not known.");
        if (all.FirstOrDefault(l => l.WarehouseId == warehouseId && l.Type == LocationTypes.Karigar && l.PartyId == posted.PartyId && l.Active) is { } existing)
        {
            return existing.Id;
        }

        var warehouse = await locations.GetWarehouseAsync(organizationId, warehouseId, cancellationToken)
            ?? throw new DomainException(StockErrors.LocationInvalid, "The lot's warehouse is not known.");
        var codes = all.Where(l => l.WarehouseId == warehouseId).Select(l => l.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var baseCode = KarigarCodePrefix + new string(posted.PartyCode.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.').ToArray());
        baseCode = baseCode.Length > 25 ? baseCode[..25] : baseCode;
        var code = baseCode;
        for (var n = 2; codes.Contains(code); n++)
        {
            code = $"{baseCode}-{n}";
        }

        var name = posted.PartyName.Length > 100 ? posted.PartyName[..100] : posted.PartyName;
        var location = Location.Create(warehouse, code, name, LocationTypes.Karigar, posted.PartyId);
        locations.Add(location);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Karigar location {Code} created on demand in warehouse {WarehouseId}.", code, warehouseId);
        return location.Id;
    }

    private static StockLineFacts Line(
        string direction, Guid? categoryId, Guid? lotId, Guid? purityId, Guid? designId, string? description, decimal? purityPercent, decimal? gross, decimal? stone, string? stoneDetails,
        string? huid, decimal? costMetal, decimal? costMaking, Guid? locationId, decimal? costStone = null, decimal? costHallmark = null) =>
        new(direction, null, lotId, categoryId, designId, null, purityId, description, stoneDetails, purityPercent, gross, stone, huid, costMetal, costMaking, costStone, costHallmark, null,
            locationId);

    /// <summary>The answer of a document just posted (values from the run; issue lines name the lot created at the karigar).</summary>
    private static JobWorkStockRecordedV1 RunAnswer(StockDocument document, string sourceType, StockRunResult run)
    {
        var sources = document.Lines.ToDictionary(l => l.LineNo, l => l.SourceLineId!.Value);
        var lines = run.Lines.Select(p => new JobWorkStockLine(sources[p.LineNo], StockMath.Money(p.Value), p.LotId, p.Kind == StockEngine.LotKind ? p.Code : null, p.PieceId,
            p.Kind == StockEngine.PieceKind ? p.Code : null, p.CategoryCode)).ToList();
        var consumed = (run.Consumed ?? []).Select(c => new JobWorkConsumedValue(c.CategoryCode, StockMath.Money(c.Value))).ToList();
        return new JobWorkStockRecordedV1(PurchaseReceipts.SourceModule, sourceType, document.SourceDocumentId!.Value, document.Id, document.Number ?? document.DraftRef, lines, consumed)
        {
            OrganizationId = document.OrganizationId,
        };
    }

    /// <summary>The answer of a document posted earlier (a repeated event): values from the lines, consumption from the movements.</summary>
    private async Task<JobWorkStockRecordedV1> PersistedAnswerAsync(StockDocument document, string sourceType, CancellationToken cancellationToken)
    {
        var masters = await core.Engine.MastersAsync(document.OrganizationId, cancellationToken);
        var movements = await core.Stock.DocumentMovementsAsync(document.Id, cancellationToken);
        var lotIds = document.Lines.Where(l => l.LotId is not null).Select(l => l.LotId!.Value)
            .Concat(movements.Where(m => m.LotId is not null).Select(m => m.LotId!.Value)).Distinct().ToList();
        var lots = (await core.Stock.GetLotsAsync(document.OrganizationId, lotIds, anyScope: true, cancellationToken)).ToDictionary(l => l.Id);
        var pieces = (await core.Stock.GetPiecesAsync(document.OrganizationId, document.Lines.Where(l => l.PieceId is not null).Select(l => l.PieceId!.Value).ToList(), anyScope: true,
            cancellationToken)).ToDictionary(p => p.Id);
        string Code(Guid categoryId) => masters.Categories.GetValueOrDefault(categoryId)?.Code ?? string.Empty;
        var lines = document.Lines.OrderBy(l => l.LineNo).Select(l =>
        {
            var lot = l.LotId is { } lotId ? lots.GetValueOrDefault(lotId) : null;
            var piece = l.PieceId is { } pieceId ? pieces.GetValueOrDefault(pieceId) : null;
            var categoryId = piece?.CategoryId ?? lot?.CategoryId ?? l.CategoryId ?? Guid.Empty;
            return new JobWorkStockLine(l.SourceLineId!.Value, StockMath.Money(l.CostValue ?? 0), lot?.Id, lot?.LotNo, piece?.Id, piece?.TagNo, Code(categoryId));
        }).ToList();
        var consumed = movements.Where(m => m.MovementType == MovementTypes.JobWorkConsume && m.LotId is not null)
            .GroupBy(m => lots.GetValueOrDefault(m.LotId!.Value)?.CategoryId ?? Guid.Empty)
            .Select(g => new JobWorkConsumedValue(Code(g.Key), StockMath.Money(g.Sum(m => m.CostValue)))).ToList();
        return new JobWorkStockRecordedV1(PurchaseReceipts.SourceModule, sourceType, document.SourceDocumentId!.Value, document.Id, document.Number ?? document.DraftRef, lines, consumed)
        {
            OrganizationId = document.OrganizationId,
        };
    }
}

public static class JobWorkMetalPostedHandler
{
    public const string ConsumerName = "inventory.jobwork-metal-posted";

    public static Task Handle(JobWorkMetalPostedV1 posted, JobWorkStock stock, CancellationToken cancellationToken) =>
        stock.PostMetalAsync(posted, ConsumerName, cancellationToken);
}

public static class JobWorkReceiptPostedHandler
{
    public const string ConsumerName = "inventory.jobwork-receipt-posted";

    public static Task Handle(JobWorkReceiptPostedV1 posted, JobWorkStock stock, CancellationToken cancellationToken) =>
        stock.PostReceiptAsync(posted, ConsumerName, cancellationToken);
}

/// <summary>
/// Development harness of the runtime tests (JW-07, MS-05): takes fine weight from a karigar's lots of a branch and metal (oldest first)
/// without a document, so that a later Purchasing posting meets less karigar metal than its own balance shows. Reachable only through
/// the harness endpoint (Harness:Enabled and the Development environment). Answers the fine weight taken.
/// </summary>
public sealed record ConsumeKarigarMetalForTest(Guid OrganizationId, Guid UnitId, Guid PartyId, Guid MetalId, decimal Fine);

public static class ConsumeKarigarMetalForTestHandler
{
    public static async Task<decimal> Handle(ConsumeKarigarMetalForTest command, IStockRepository stock, IUnitOfWork unitOfWork, IDataScope dataScope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.Fine <= 0)
        {
            throw new DomainException(StockErrors.LineInvalid, "The fine weight must be greater than zero.");
        }

        using var scope = dataScope.IgnoreDataScope("Runtime-test harness: consumes karigar metal");
        var remaining = command.Fine;
        foreach (var lot in await stock.KarigarLotsAsync(command.OrganizationId, command.UnitId, command.PartyId, command.MetalId, true, cancellationToken))
        {
            if (remaining <= 0)
            {
                break;
            }

            if (lot.Status != LotStatuses.Open)
            {
                continue;
            }

            var take = Math.Min(remaining, lot.OpenFineWeight);
            lot.IssueFine(take);
            remaining -= take;
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return command.Fine - remaining;
    }
}

public static class MetalSettlementPostedHandler
{
    public const string ConsumerName = "inventory.metal-settlement-posted";

    public static Task Handle(MetalSettlementPostedV1 posted, JobWorkStock stock, CancellationToken cancellationToken) =>
        stock.PostSettlementAsync(posted, ConsumerName, cancellationToken);
}
