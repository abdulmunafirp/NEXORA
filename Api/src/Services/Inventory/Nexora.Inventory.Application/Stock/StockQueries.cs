using FluentValidation;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Inventory.Application.Organizations;
using Nexora.Inventory.Domain.Organizations;
using Nexora.Inventory.Domain.Stock;

namespace Nexora.Inventory.Application.Stock;

// ---- DTOs (cost fields are null without inventory.cost.view) ---------------------------------------------------------

public sealed record StockPieceDto(
    Guid Id, Guid UnitId, string TagNo, Guid CategoryId, string CategoryCode, Guid? DesignId, string? DesignCode, string Description, Guid MetalId, string MetalCode,
    Guid PurityId, string PurityCode, decimal PurityPercent, decimal GrossWeight, decimal StoneWeight, decimal NetWeight, decimal FineWeight, string? StoneDetails, string? Huid,
    DateOnly? HallmarkedOn, bool HuidRequired, Guid LocationId, string LocationName, string Status, decimal? CostMetal, decimal? CostMaking, decimal? CostStone,
    decimal? CostHallmark, decimal? CostTotal, Guid SourceDocumentId, DateTimeOffset CreatedAt, uint RowVersion);

public sealed record StockLotDto(
    Guid Id, Guid UnitId, string LotNo, Guid CategoryId, string CategoryCode, Guid MetalId, string MetalCode, Guid PurityId, string PurityCode, decimal PurityPercent,
    string Valuation, decimal GrossWeight, decimal FineWeight, decimal OpenGrossWeight, decimal OpenFineWeight, decimal? CostReceived, decimal? OpenCost, Guid LocationId,
    string LocationName, string Status, Guid SourceDocumentId, DateTimeOffset CreatedAt, uint RowVersion);

public sealed record StockDocumentLineDto(
    int LineNo, string Direction, Guid? PieceId, string? TagNo, Guid? LotId, string? LotNo, Guid? CategoryId, string? CategoryCode, Guid? DesignId, Guid? PurityId,
    string? PurityCode, string? Description, string? StoneDetails, decimal? PurityPercent, decimal? GrossWeight, decimal? StoneWeight, decimal? NetWeight, decimal? FineWeight,
    decimal? CountedGrossWeight, bool? CountedFound, string? Huid, decimal? CostMetal, decimal? CostMaking, decimal? CostStone, decimal? CostHallmark, decimal? CostValue,
    Guid? LocationId, string? LocationName);

public sealed record StockAccountingDto(Guid EventId, string EventCode, string Status, Guid? JournalId, string? JournalNumber, string? ReasonCode, string? Message,
    DateTimeOffset PublishedAt, DateTimeOffset? AnsweredAt);

public sealed record StockDocumentDto(
    Guid Id, string DocumentType, string? Number, string DraftRef, DateOnly DocumentDate, string Status, Guid UnitId, string UnitName, string? Reason, string? Note,
    Guid? TargetUnitId, Guid? TargetLocationId, string? TargetLocationName, Guid? SourceLocationId, string? SourceLocationName, Guid? SourceLotId, Guid? SourceCountId,
    decimal? TotalValue, string? ApprovedBy, DateTimeOffset? ApprovedAt, string? PostedBy, DateTimeOffset? PostedAt, DateTimeOffset? DispatchedAt, string? ReceivedBy,
    DateTimeOffset? ReceivedAt, string? RejectionReason, string AccountingStatus, IReadOnlyList<StockAccountingDto> Accounting, IReadOnlyList<StockDocumentLineDto> Lines,
    string? CreatedBy, DateTimeOffset CreatedAt, uint RowVersion, string? SourceModule = null, Guid? SourceDocumentId = null, string? SourceDocumentNumber = null);

public sealed record StockDocumentSummaryDto(
    Guid Id, string DocumentType, string? Number, string DraftRef, DateOnly DocumentDate, string Status, Guid UnitId, Guid? TargetUnitId, int LineCount, decimal? TotalValue,
    string AccountingStatus, string? CreatedBy, DateTimeOffset CreatedAt);

public sealed record StockMovementDto(
    Guid Id, Guid DocumentId, string DocumentType, string DocumentNumber, int LineNo, string MovementType, Guid? PieceId, Guid? LotId, Guid? FromLocationId,
    string? FromLocationName, Guid? ToLocationId, string? ToLocationName, int Pieces, decimal GrossWeight, decimal NetWeight, decimal FineWeight, decimal? CostValue,
    DateOnly BusinessDate, DateTimeOffset OccurredAt, string CreatedBy);

public sealed record StockReservationDto(Guid Id, Guid PieceId, string OwnerType, Guid OwnerId, DateTimeOffset ReservedAt, DateTimeOffset? ExpiresAt);

public sealed record StockPieceDetailDto(StockPieceDto Piece, IReadOnlyList<StockMovementDto> History, StockReservationDto? Reservation);

public sealed record StockLotDetailDto(StockLotDto Lot, IReadOnlyList<StockMovementDto> History);

public sealed record StockSummaryDto(
    Guid UnitId, Guid LocationId, string LocationName, Guid CategoryId, string CategoryCode, Guid PurityId, string PurityCode, int Pieces, decimal GrossWeight, decimal NetWeight,
    decimal FineWeight, decimal? Value);

public sealed record StockPoolDto(Guid MetalId, string MetalCode, decimal FineWeight, decimal? Value, decimal? AverageRatePerFineGram);

/// <summary>A tag label (no cost).</summary>
public sealed record StockLabelDto(string TagNo, string Description, string CategoryCode, string PurityCode, decimal GrossWeight, decimal StoneWeight, decimal NetWeight, string? Huid,
    string? DesignCode);

public sealed record StockOption(Guid Id, string Code, string Name, Guid? ParentId, string? Kind, decimal? Percent, bool Flag, string? MainCategoryName = null);

/// <summary>Masters for the line grids of the branch's documents (active rows only).</summary>
public sealed record StockFormOptionsDto(
    IReadOnlyList<StockOption> Metals, IReadOnlyList<StockOption> Purities, IReadOnlyList<StockOption> Categories, IReadOnlyList<StockOption> Locations, bool CanSeeCost);

// ---- Queries ----------------------------------------------------------------------------------------------------------

public sealed record ListStockPieces(Guid? UnitId, Guid? LocationId, Guid? CategoryId, Guid? PurityId, string? Status, Guid? DesignId, bool? HasHuid, string? Search, int PageNumber = 1,
    int PageSize = 25);

public sealed record ListStockLots(Guid? UnitId, Guid? LocationId, Guid? CategoryId, Guid? PurityId, string? Status, string? Search, int PageNumber = 1, int PageSize = 25);

public sealed record ListStockDocuments(string DocumentType, string? Status, Guid? UnitId, bool IncomingOnly, int PageNumber = 1, int PageSize = 25);

public sealed record GetStockPiece(Guid Id);

public sealed record GetStockPieceByTag(string TagNo);

public sealed record GetStockLot(Guid Id);

public sealed record GetStockDocument(string DocumentType, Guid Id);

public sealed record GetStockSummary(Guid? UnitId, Guid? LocationId);

public sealed record GetStockPools;

public sealed record GetStockLabels(IReadOnlyList<Guid> PieceIds);

public sealed record GetStockFormOptions(Guid UnitId);

public sealed record ExportStockPieces(Guid? UnitId, Guid? LocationId, Guid? CategoryId, Guid? PurityId, string? Status, string? Search);

public sealed record ExportStockLots(Guid? UnitId, Guid? LocationId, Guid? CategoryId, Guid? PurityId, string? Status, string? Search);

public sealed record ExportStockDocuments(string DocumentType, string? Status, Guid? UnitId);

public sealed record ExportStockSummary(Guid? UnitId, Guid? LocationId);

public sealed class ListStockPiecesValidator : AbstractValidator<ListStockPieces>
{
    public ListStockPiecesValidator()
    {
        RuleFor(q => q.PageNumber).GreaterThanOrEqualTo(1);
        RuleFor(q => q.PageSize).InclusiveBetween(1, StockQueryService.MaxPageSize);
        RuleFor(q => q.Search).MaximumLength(100);
        RuleFor(q => q.Status).Must(s => s is null || PieceStatuses.All.Contains(s)).WithMessage("Unknown piece status.");
    }
}

public sealed class ListStockLotsValidator : AbstractValidator<ListStockLots>
{
    public ListStockLotsValidator()
    {
        RuleFor(q => q.PageNumber).GreaterThanOrEqualTo(1);
        RuleFor(q => q.PageSize).InclusiveBetween(1, StockQueryService.MaxPageSize);
        RuleFor(q => q.Search).MaximumLength(100);
        RuleFor(q => q.Status).Must(s => s is null || LotStatuses.All.Contains(s)).WithMessage("Unknown lot status.");
    }
}

public sealed class ListStockDocumentsValidator : AbstractValidator<ListStockDocuments>
{
    public ListStockDocumentsValidator()
    {
        RuleFor(q => q.PageNumber).GreaterThanOrEqualTo(1);
        RuleFor(q => q.PageSize).InclusiveBetween(1, StockQueryService.MaxPageSize);
        RuleFor(q => q.Status).Must(s => s is null || StockDocumentStatuses.All.Contains(s)).WithMessage("Unknown document status.");
    }
}

public sealed class GetStockLabelsValidator : AbstractValidator<GetStockLabels>
{
    public GetStockLabelsValidator() => RuleFor(q => q.PieceIds).NotEmpty().Must(ids => ids.Count <= StockQueryService.MaxLabels)
        .WithMessage($"Print at most {StockQueryService.MaxLabels} labels at a time.");
}

/// <summary>
/// Reads of pieces, lots, documents, the ledger and the summary (data scope applies: the user's branches; a dispatched transfer is
/// also visible to its target branch). Cost and value are returned only with <c>inventory.cost.view</c> (never logged).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class StockQueryService(
    CompanyGuard guard, InventoryOrganizationResolver organizations, IStockRepository stock, StockEngine engine, IPermissionProbe permissions, IDataScope dataScope,
    IMasterRepository masterRepository)
{
    public const int MaxPageSize = 100;
    public const int MaxLabels = 200;

    private bool? canSeeCost;

    /// <summary>Whether the user holds <c>inventory.cost.view</c> (asked once per request).</summary>
    public async Task<bool> CanSeeCostAsync(CancellationToken cancellationToken) =>
        canSeeCost ??= await permissions.HasAsync(InventoryPermissions.CostView, cancellationToken);

    public async Task<PagedResult<StockPieceDto>> PiecesAsync(ListStockPieces query, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var page = await stock.SearchPiecesAsync(new PieceSearch(company.Id, query.UnitId, query.LocationId, query.CategoryId, query.PurityId, query.Status, query.DesignId, query.HasHuid,
            Clean(query.Search), query.PageNumber, query.PageSize), cancellationToken);
        return new PagedResult<StockPieceDto>(await PiecesAsync(company, page.Items, cancellationToken), page.PageNumber, page.PageSize, page.TotalCount);
    }

    public async Task<StockPieceDetailDto> PieceAsync(Guid? id, string? tagNo, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var piece = id is { } pieceId
            ? (await stock.GetPiecesAsync(company.Id, [pieceId], anyScope: false, cancellationToken)).FirstOrDefault()
            : (await stock.GetPiecesByTagAsync(company.Id, [tagNo?.Trim() ?? string.Empty], anyScope: false, cancellationToken)).FirstOrDefault();
        if (piece is null)
        {
            throw new NotFoundException("Piece", (object?)id ?? tagNo ?? string.Empty);
        }

        var masters = await engine.MastersAsync(company.Id, cancellationToken);
        var history = await MovementsAsync(await stock.HistoryAsync(company.Id, piece.Id, null, cancellationToken), masters, cancellationToken);
        var reservation = (await stock.ActiveReservationsAsync(company.Id, [piece.Id], cancellationToken)).FirstOrDefault();
        return new StockPieceDetailDto((await PiecesAsync(company, [piece], cancellationToken))[0], history,
            reservation is null ? null : new StockReservationDto(reservation.Id, reservation.PieceId, reservation.OwnerType, reservation.OwnerId, reservation.ReservedAt, reservation.ExpiresAt));
    }

    public async Task<PagedResult<StockLotDto>> LotsAsync(ListStockLots query, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var page = await stock.SearchLotsAsync(new LotSearch(company.Id, query.UnitId, query.LocationId, query.CategoryId, query.PurityId, query.Status, Clean(query.Search),
            query.PageNumber, query.PageSize), cancellationToken);
        return new PagedResult<StockLotDto>(await LotsAsync(company, page.Items, cancellationToken), page.PageNumber, page.PageSize, page.TotalCount);
    }

    public async Task<StockLotDetailDto> LotAsync(Guid id, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var lot = (await stock.GetLotsAsync(company.Id, [id], anyScope: false, cancellationToken)).FirstOrDefault() ?? throw new NotFoundException("Lot", id);
        var masters = await engine.MastersAsync(company.Id, cancellationToken);
        return new StockLotDetailDto((await LotsAsync(company, [lot], cancellationToken))[0],
            await MovementsAsync(await stock.HistoryAsync(company.Id, null, lot.Id, cancellationToken), masters, cancellationToken));
    }

    public async Task<PagedResult<StockDocumentSummaryDto>> DocumentsAsync(ListStockDocuments query, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var page = await stock.SearchDocumentsAsync(new DocumentSearch(company.Id, query.DocumentType, query.Status, query.UnitId, query.IncomingOnly, query.PageNumber, query.PageSize),
            TargetUnits(), cancellationToken);
        var cost = await CanSeeCostAsync(cancellationToken);
        return new PagedResult<StockDocumentSummaryDto>(
            page.Items.Select(d => new StockDocumentSummaryDto(d.Id, d.DocumentType, d.Number, d.DraftRef, d.DocumentDate, d.Status, d.OrganizationUnitId, d.TargetUnitId, d.Lines.Count,
                cost ? d.TotalValue : null, d.AccountingStatus, d.CreatedBy, d.CreatedAt)).ToList(),
            page.PageNumber, page.PageSize, page.TotalCount);
    }

    public async Task<StockDocumentDto> DocumentAsync(string documentType, Guid id, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var document = await stock.GetDocumentAsync(company.Id, id, anyScope: false, cancellationToken)
            ?? (documentType == StockDocumentTypes.Transfer ? await IncomingAsync(company, id, cancellationToken) : null);
        return document is null || document.DocumentType != documentType ? throw new NotFoundException(documentType, id) : await DocumentAsync(company, document, cancellationToken);
    }

    /// <summary>
    /// A transfer of another branch that is dispatched (or received) to one of the user's branches (the target reads and receives it;
    /// Phase4_C4_Task_Plan.md §2.6).
    /// </summary>
    public async Task<StockDocument?> IncomingAsync(InventoryOrganization company, Guid id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        var document = await stock.GetDocumentAsync(company.Id, id, anyScope: true, cancellationToken);
        var targets = TargetUnits();
        return document is { DocumentType: StockDocumentTypes.Transfer, TargetUnitId: { } target }
               && document.Status is StockDocumentStatuses.Dispatched or StockDocumentStatuses.Received
               && (targets is null || targets.Contains(target))
            ? document
            : null;
    }

    public async Task<StockDocumentDto> DocumentAsync(InventoryOrganization company, StockDocument document, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(document);
        var cost = await CanSeeCostAsync(cancellationToken);
        var masters = await engine.MastersAsync(company.Id, cancellationToken);
        var pieceIds = document.Lines.Where(l => l.PieceId is not null).Select(l => l.PieceId!.Value).Distinct().ToList();
        var lotIds = document.Lines.Where(l => l.LotId is not null).Select(l => l.LotId!.Value).Distinct().ToList();
        var tags = pieceIds.Count == 0 ? new Dictionary<Guid, string>() : (await stock.GetPiecesAsync(company.Id, pieceIds, anyScope: true, cancellationToken)).ToDictionary(p => p.Id, p => p.TagNo);
        var lotNos = lotIds.Count == 0 ? new Dictionary<Guid, string>() : (await stock.GetLotsAsync(company.Id, lotIds, anyScope: true, cancellationToken)).ToDictionary(l => l.Id, l => l.LotNo);
        var accounting = await stock.DocumentAccountingEventsAsync(document.Id, cancellationToken);
        var unit = await organizations.FindAsync(document.OrganizationUnitId, cancellationToken);
        string? LocationName(Guid? locationId) => locationId is { } l ? masters.Locations.GetValueOrDefault(l)?.Name : null;
        return new StockDocumentDto(
            document.Id, document.DocumentType, document.Number, document.DraftRef, document.DocumentDate, document.Status, document.OrganizationUnitId, unit?.Name ?? string.Empty,
            document.Reason, document.Note, document.TargetUnitId, document.TargetLocationId, LocationName(document.TargetLocationId), document.SourceLocationId,
            LocationName(document.SourceLocationId), document.SourceLotId, document.SourceCountId, cost ? document.TotalValue : null, document.ApprovedBy, document.ApprovedAt,
            document.PostedBy, document.PostedAt, document.DispatchedAt, document.ReceivedBy, document.ReceivedAt, document.RejectionReason, document.AccountingStatus,
            accounting.Select(a => new StockAccountingDto(a.EventId, a.EventCode, a.Status, a.JournalId, a.JournalNumber, a.ReasonCode, a.Message, a.PublishedAt, a.AnsweredAt)).ToList(),
            document.Lines.OrderBy(l => l.LineNo).Select(l => new StockDocumentLineDto(
                l.LineNo, l.Direction, l.PieceId, l.PieceId is { } p ? tags.GetValueOrDefault(p) : null, l.LotId, l.LotId is { } lot ? lotNos.GetValueOrDefault(lot) : null, l.CategoryId,
                l.CategoryId is { } c ? masters.Categories.GetValueOrDefault(c)?.Code : null, l.DesignId, l.PurityId, l.PurityId is { } pu ? masters.Purities.GetValueOrDefault(pu)?.Code : null,
                l.Description, l.StoneDetails, l.PurityPercent, l.GrossWeight, l.StoneWeight, l.NetWeight, l.FineWeight, l.CountedGrossWeight, l.CountedFound, l.Huid,
                cost ? l.CostMetal : null, cost ? l.CostMaking : null, cost ? l.CostStone : null, cost ? l.CostHallmark : null, cost ? l.CostValue : null, l.LocationId,
                LocationName(l.LocationId))).ToList(),
            document.CreatedBy, document.CreatedAt, document.RowVersion, document.SourceModule, document.SourceDocumentId, document.SourceDocumentNumber);
    }

    public async Task<IReadOnlyList<StockSummaryDto>> SummaryAsync(GetStockSummary query, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var cost = await CanSeeCostAsync(cancellationToken);
        var masters = await engine.MastersAsync(company.Id, cancellationToken);
        var rows = await stock.SummaryAsync(company.Id, query.UnitId, query.LocationId, cancellationToken);
        return rows.Select(r => new StockSummaryDto(r.UnitId, r.LocationId, masters.Locations.GetValueOrDefault(r.LocationId)?.Name ?? string.Empty, r.CategoryId,
                masters.Categories.GetValueOrDefault(r.CategoryId)?.Code ?? string.Empty, r.PurityId, masters.Purities.GetValueOrDefault(r.PurityId)?.Code ?? string.Empty, r.Pieces,
                r.GrossWeight, r.NetWeight, r.FineWeight, cost ? r.Value : null))
            .OrderBy(r => r.LocationName, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.CategoryCode, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Metal pools of the company (average cost of Average lots); values with <c>inventory.cost.view</c> only.</summary>
    public async Task<IReadOnlyList<StockPoolDto>> PoolsAsync(CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var cost = await CanSeeCostAsync(cancellationToken);
        var masters = await engine.MastersAsync(company.Id, cancellationToken);
        return (await stock.PoolsAsync(company.Id, cancellationToken)).Select(p => new StockPoolDto(p.MetalId, masters.Metals.GetValueOrDefault(p.MetalId)?.Code ?? string.Empty,
            p.FineWeight, cost ? p.Value : null, cost && p.FineWeight > 0 ? StockMath.Money(p.Value / p.FineWeight) : null)).ToList();
    }

    public async Task<IReadOnlyList<StockLabelDto>> LabelsAsync(GetStockLabels query, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var masters = await engine.MastersAsync(company.Id, cancellationToken);
        var pieces = await stock.GetPiecesAsync(company.Id, query.PieceIds.Distinct().ToList(), anyScope: false, cancellationToken);
        var designs = await DesignCodesAsync(company.Id, pieces, cancellationToken);
        var order = query.PieceIds.Select((id, index) => (id, index)).GroupBy(x => x.id).ToDictionary(g => g.Key, g => g.First().index);
        return pieces.OrderBy(p => order.GetValueOrDefault(p.Id)).Select(p => new StockLabelDto(p.TagNo, p.Description, masters.Categories.GetValueOrDefault(p.CategoryId)?.Code ?? string.Empty,
            masters.Purities.GetValueOrDefault(p.PurityId)?.Code ?? string.Empty, p.GrossWeight, p.StoneWeight, p.NetWeight, p.Huid,
            p.DesignId is { } d ? designs.GetValueOrDefault(d) : null)).ToList();
    }

    public async Task<StockFormOptionsDto> FormOptionsAsync(GetStockFormOptions query, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var unit = await organizations.RequireUnitAsync(company, query.UnitId, "unitId", cancellationToken);
        var masters = await engine.MastersAsync(company.Id, cancellationToken);
        var mainCategories = (await masterRepository.ListMainCategoriesAsync(company.Id, cancellationToken)).ToDictionary(m => m.Id, m => m.Name);
        return new StockFormOptionsDto(
            masters.Metals.Values.Where(m => m.Active).OrderBy(m => m.Code).Select(m => new StockOption(m.Id, m.Code, m.Name, null, null, null, false)).ToList(),
            masters.Purities.Values.Where(p => p.Active).OrderBy(p => p.Code).Select(p => new StockOption(p.Id, p.Code, p.Name, p.MetalId, null, p.PurityPercent, false)).ToList(),
            masters.Categories.Values.Where(c => c.Active).OrderBy(c => c.Code).Select(c => new StockOption(c.Id, c.Code, c.Name, c.MetalId, c.Kind, null, c.HuidRequired,
                c.MainCategoryId is { } main ? mainCategories.GetValueOrDefault(main) : null)).ToList(),
            masters.Locations.Values.Where(l => l.Active && (l.OrganizationUnitId == unit.Id || unit.Id == company.Id)).OrderBy(l => l.Name)
                .Select(l => new StockOption(l.Id, l.Code, l.Name, l.WarehouseId, l.Type, null, l.OrganizationUnitId == unit.Id)).ToList(),
            await CanSeeCostAsync(cancellationToken));
    }

    public async Task<IReadOnlyList<StockPieceDto>> PiecesAsync(InventoryOrganization company, IReadOnlyList<StockPiece> pieces, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(pieces);
        var cost = await CanSeeCostAsync(cancellationToken);
        var masters = await engine.MastersAsync(company.Id, cancellationToken);
        var designs = await DesignCodesAsync(company.Id, pieces, cancellationToken);
        return pieces.Select(p =>
        {
            var category = masters.Categories.GetValueOrDefault(p.CategoryId);
            return new StockPieceDto(p.Id, p.OrganizationUnitId, p.TagNo, p.CategoryId, category?.Code ?? string.Empty, p.DesignId, p.DesignId is { } d ? designs.GetValueOrDefault(d) : null,
                p.Description, p.MetalId, masters.Metals.GetValueOrDefault(p.MetalId)?.Code ?? string.Empty, p.PurityId, masters.Purities.GetValueOrDefault(p.PurityId)?.Code ?? string.Empty,
                p.PurityPercent, p.GrossWeight, p.StoneWeight, p.NetWeight, p.FineWeight, p.StoneDetails, p.Huid, p.HallmarkedOn, category?.HuidRequired ?? false, p.LocationId,
                masters.Locations.GetValueOrDefault(p.LocationId)?.Name ?? string.Empty, p.Status, cost ? p.CostMetal : null, cost ? p.CostMaking : null, cost ? p.CostStone : null,
                cost ? p.CostHallmark : null, cost ? p.CostTotal : null, p.SourceDocumentId, p.CreatedAt, p.RowVersion);
        }).ToList();
    }

    public async Task<IReadOnlyList<StockLotDto>> LotsAsync(InventoryOrganization company, IReadOnlyList<StockLot> lots, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(lots);
        var cost = await CanSeeCostAsync(cancellationToken);
        var masters = await engine.MastersAsync(company.Id, cancellationToken);
        return lots.Select(l => new StockLotDto(l.Id, l.OrganizationUnitId, l.LotNo, l.CategoryId, masters.Categories.GetValueOrDefault(l.CategoryId)?.Code ?? string.Empty, l.MetalId,
            masters.Metals.GetValueOrDefault(l.MetalId)?.Code ?? string.Empty, l.PurityId, masters.Purities.GetValueOrDefault(l.PurityId)?.Code ?? string.Empty, l.PurityPercent,
            l.Valuation, l.GrossWeight, l.FineWeight, l.OpenGrossWeight, l.OpenFineWeight, cost ? l.CostReceived : null, cost ? l.OpenCost : null, l.LocationId,
            masters.Locations.GetValueOrDefault(l.LocationId)?.Name ?? string.Empty, l.Status, l.SourceDocumentId, l.CreatedAt, l.RowVersion)).ToList();
    }

    private async Task<IReadOnlyList<StockMovementDto>> MovementsAsync(IReadOnlyList<StockMovement> movements, StockMasters masters, CancellationToken cancellationToken)
    {
        var cost = await CanSeeCostAsync(cancellationToken);
        string? Name(Guid? id) => id is { } l ? masters.Locations.GetValueOrDefault(l)?.Name : null;
        return movements.Select(m => new StockMovementDto(m.Id, m.DocumentId, m.DocumentType, m.DocumentNumber, m.LineNo, m.MovementType, m.PieceId, m.LotId, m.FromLocationId,
            Name(m.FromLocationId), m.ToLocationId, Name(m.ToLocationId), m.Pieces, m.GrossWeight, m.NetWeight, m.FineWeight, cost ? m.CostValue : null, m.BusinessDate, m.OccurredAt,
            m.CreatedBy)).ToList();
    }

    private async Task<IReadOnlyDictionary<Guid, string>> DesignCodesAsync(Guid organizationId, IReadOnlyList<StockPiece> pieces, CancellationToken cancellationToken)
    {
        var ids = pieces.Where(p => p.DesignId is not null).Select(p => p.DesignId!.Value).ToHashSet();
        return ids.Count == 0 ? new Dictionary<Guid, string>() : await engine.DesignCodesAsync(organizationId, ids, cancellationToken);
    }

    /// <summary>The units the user may act for as target branch (null: all units).</summary>
    private IReadOnlyCollection<Guid>? TargetUnits()
    {
        var scope = dataScope.Current;
        return dataScope.IsIgnored ? null : scope.UnitIds;
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}

public static class StockQueryHandler
{
    public static Task<PagedResult<StockPieceDto>> Handle(ListStockPieces query, StockQueryService service, CancellationToken cancellationToken) => service.PiecesAsync(query, cancellationToken);

    public static Task<StockPieceDetailDto> Handle(GetStockPiece query, StockQueryService service, CancellationToken cancellationToken) => service.PieceAsync(query.Id, null, cancellationToken);

    public static Task<StockPieceDetailDto> Handle(GetStockPieceByTag query, StockQueryService service, CancellationToken cancellationToken) => service.PieceAsync(null, query.TagNo, cancellationToken);

    public static Task<PagedResult<StockLotDto>> Handle(ListStockLots query, StockQueryService service, CancellationToken cancellationToken) => service.LotsAsync(query, cancellationToken);

    public static Task<StockLotDetailDto> Handle(GetStockLot query, StockQueryService service, CancellationToken cancellationToken) => service.LotAsync(query.Id, cancellationToken);

    public static Task<PagedResult<StockDocumentSummaryDto>> Handle(ListStockDocuments query, StockQueryService service, CancellationToken cancellationToken) =>
        service.DocumentsAsync(query, cancellationToken);

    public static Task<StockDocumentDto> Handle(GetStockDocument query, StockQueryService service, CancellationToken cancellationToken) =>
        service.DocumentAsync(query.DocumentType, query.Id, cancellationToken);

    public static Task<IReadOnlyList<StockSummaryDto>> Handle(GetStockSummary query, StockQueryService service, CancellationToken cancellationToken) => service.SummaryAsync(query, cancellationToken);

    public static Task<IReadOnlyList<StockPoolDto>> Handle(GetStockPools query, StockQueryService service, CancellationToken cancellationToken) => service.PoolsAsync(cancellationToken);

    public static Task<IReadOnlyList<StockLabelDto>> Handle(GetStockLabels query, StockQueryService service, CancellationToken cancellationToken) => service.LabelsAsync(query, cancellationToken);

    public static Task<StockFormOptionsDto> Handle(GetStockFormOptions query, StockQueryService service, CancellationToken cancellationToken) => service.FormOptionsAsync(query, cancellationToken);
}

/// <summary>Stock exports (shared list conventions): up to <c>Export:MaxRows</c>, audited <c>Transaction</c> (filters only, no values).</summary>
public static class StockExportHandler
{
    public static async Task<ExportResult<StockPieceDto>> Handle(
        ExportStockPieces query, StockQueryService service, IAuditPublisher audit, IUnitOfWork unitOfWork, IOptions<ExportOptions> options, CancellationToken cancellationToken)
    {
        var rows = await AllAsync(options.Value.MaxRows, (page, size) => service.PiecesAsync(
            new ListStockPieces(query.UnitId, query.LocationId, query.CategoryId, query.PurityId, query.Status, null, null, query.Search, page, size), cancellationToken));
        var result = ExportResult<StockPieceDto>.FromList(rows, options.Value.MaxRows);
        await RecordAsync(audit, unitOfWork, "inventory.piece.exported", "StockPiece", result, Filters(query.UnitId, query.LocationId, query.Status, query.Search), cancellationToken);
        return result;
    }

    public static async Task<ExportResult<StockLotDto>> Handle(
        ExportStockLots query, StockQueryService service, IAuditPublisher audit, IUnitOfWork unitOfWork, IOptions<ExportOptions> options, CancellationToken cancellationToken)
    {
        var rows = await AllAsync(options.Value.MaxRows, (page, size) => service.LotsAsync(
            new ListStockLots(query.UnitId, query.LocationId, query.CategoryId, query.PurityId, query.Status, query.Search, page, size), cancellationToken));
        var result = ExportResult<StockLotDto>.FromList(rows, options.Value.MaxRows);
        await RecordAsync(audit, unitOfWork, "inventory.lot.exported", "StockLot", result, Filters(query.UnitId, query.LocationId, query.Status, query.Search), cancellationToken);
        return result;
    }

    public static async Task<ExportResult<StockDocumentSummaryDto>> Handle(
        ExportStockDocuments query, StockQueryService service, IAuditPublisher audit, IUnitOfWork unitOfWork, IOptions<ExportOptions> options, CancellationToken cancellationToken)
    {
        var rows = await AllAsync(options.Value.MaxRows, (page, size) => service.DocumentsAsync(
            new ListStockDocuments(query.DocumentType, query.Status, query.UnitId, false, page, size), cancellationToken));
        var result = ExportResult<StockDocumentSummaryDto>.FromList(rows, options.Value.MaxRows);
        var filters = Filters(query.UnitId, null, query.Status, null);
        await RecordAsync(audit, unitOfWork, $"inventory.{StockDocumentService.Noun(query.DocumentType)}.exported", "StockDocument", result,
            new Dictionary<string, object?>(filters) { ["documentType"] = query.DocumentType }, cancellationToken);
        return result;
    }

    public static async Task<ExportResult<StockSummaryDto>> Handle(
        ExportStockSummary query, StockQueryService service, IAuditPublisher audit, IUnitOfWork unitOfWork, IOptions<ExportOptions> options, CancellationToken cancellationToken)
    {
        var result = ExportResult<StockSummaryDto>.FromList(await service.SummaryAsync(new GetStockSummary(query.UnitId, query.LocationId), cancellationToken), options.Value.MaxRows);
        await RecordAsync(audit, unitOfWork, "inventory.stock-summary.exported", "StockSummary", result, Filters(query.UnitId, query.LocationId, null, null), cancellationToken);
        return result;
    }

    /// <summary>Reads pages until <paramref name="maxRows"/> + 1 rows (so the export can say it was cut) or the end.</summary>
    private static async Task<IReadOnlyList<T>> AllAsync<T>(int maxRows, Func<int, int, Task<PagedResult<T>>> page)
    {
        var rows = new List<T>();
        for (var number = 1; rows.Count <= maxRows; number++)
        {
            var result = await page(number, StockQueryService.MaxPageSize);
            rows.AddRange(result.Items);
            if (result.Items.Count < StockQueryService.MaxPageSize)
            {
                break;
            }
        }

        return rows;
    }

    private static Dictionary<string, object?> Filters(Guid? unitId, Guid? locationId, string? status, string? search) => new()
    {
        ["unitId"] = unitId,
        ["locationId"] = locationId,
        ["status"] = status,
        ["search"] = search,
    };

    private static async Task RecordAsync<T>(
        IAuditPublisher audit, IUnitOfWork unitOfWork, string action, string entityType, ExportResult<T> result, IReadOnlyDictionary<string, object?> filters,
        CancellationToken cancellationToken)
    {
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.Transaction, action, entityType, result, filters), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}
