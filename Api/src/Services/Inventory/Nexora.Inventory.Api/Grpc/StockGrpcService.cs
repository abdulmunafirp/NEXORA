using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Security;
using Nexora.Contracts.Protos.Inventory.V1;
using Nexora.Inventory.Application;
using Nexora.Inventory.Application.Stock;
using Wolverine;
using static Nexora.Inventory.Api.Grpc.InventoryGrpcCall;

namespace Nexora.Inventory.Api.Grpc;

/// <summary>
/// gRPC <c>StockService</c> (StockManagement.md §1.7). <c>Reserve</c> / <c>Release</c>: service token with
/// <c>inventory.stock.reserve</c> only. <c>GetPieces</c> / <c>GetLots</c>: service token or user token with <c>inventory.stock.view</c>
/// (a user sees only its branches); C6b: <c>GetLots.lot_ids</c> and <c>StockPiece.source_lot_id</c>; C7: <c>GetPieces.huids</c>
/// and <c>StockLot.location_type</c>. State rules answer
/// <c>FailedPrecondition "code: message"</c>. No cost is returned.
/// </summary>
[Authorize(AuthenticationSchemes = ServiceIdentity.Schemes)]
public sealed class StockGrpcService(IMessageBus bus, StockReservationService stock) : StockService.StockServiceBase
{
    public override async Task<PiecesReply> Reserve(ReserveRequest request, ServerCallContext context)
    {
        var organizationId = ParseId(request.OrganizationId, "organization_id");
        var takeOverId = string.IsNullOrWhiteSpace(request.TakeOverOwnerId) ? (Guid?)null : ParseId(request.TakeOverOwnerId, "take_over_owner_id");
        var command = new ReserveStock(organizationId, request.OwnerType, ParseId(request.OwnerId, "owner_id"), Ids(request.PieceIds, "piece_ids"), request.TagNos.ToList(),
            request.Expires, string.IsNullOrWhiteSpace(request.TakeOverOwnerType) ? null : request.TakeOverOwnerType, takeOverId);
        var pieces = await RunAsync(context, organizationId, InventoryPermissions.StockReserve, userPermission: null,
            () => Conflicts(() => bus.InvokeAsync<IReadOnlyList<StockPieceFacts>>(command, context.CancellationToken)));
        return Pieces(pieces);
    }

    public override async Task<ReleaseReply> Release(ReleaseRequest request, ServerCallContext context)
    {
        var organizationId = ParseId(request.OrganizationId, "organization_id");
        var command = new ReleaseStock(organizationId, request.OwnerType, ParseId(request.OwnerId, "owner_id"), Ids(request.PieceIds, "piece_ids"));
        var result = await RunAsync(context, organizationId, InventoryPermissions.StockReserve, userPermission: null,
            () => Conflicts(() => bus.InvokeAsync<ReleaseStockResult>(command, context.CancellationToken)));
        return new ReleaseReply { Released = result.Released };
    }

    public override async Task<PiecesReply> GetPieces(GetPiecesRequest request, ServerCallContext context)
    {
        var organizationId = ParseId(request.OrganizationId, "organization_id");
        var ids = Ids(request.PieceIds, "piece_ids");
        if (ids.Count + request.TagNos.Count + request.Huids.Count is 0 or > ReserveStockValidator.MaxPieces)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, $"Ask for 1 to {ReserveStockValidator.MaxPieces} pieces (ids, tag nos or HUIDs)."));
        }

        var service = IsService(context);
        var pieces = await RunAsync(context, organizationId, InventoryPermissions.StockView, InventoryPermissions.StockView,
            () => stock.GetPiecesAsync(organizationId, ids, request.TagNos.ToList(), service, context.CancellationToken, request.Huids.ToList()));
        return Pieces(pieces);
    }

    public override async Task<LotsReply> GetLots(GetLotsRequest request, ServerCallContext context)
    {
        var organizationId = ParseId(request.OrganizationId, "organization_id");
        var service = IsService(context);
        var lots = await RunAsync(context, organizationId, InventoryPermissions.StockView, InventoryPermissions.StockView,
            () => stock.GetLotsAsync(organizationId, Optional(request.LocationId, "location_id"), Optional(request.MetalId, "metal_id"), Optional(request.CategoryId, "category_id"),
                service, context.CancellationToken, request.LotIds.Count == 0 ? null : Ids(request.LotIds, "lot_ids")));
        var reply = new LotsReply();
        reply.Lots.AddRange(lots.Select(l => new Contracts.Protos.Inventory.V1.StockLot
        {
            Id = l.Id.ToString(),
            UnitId = l.UnitId.ToString(),
            LotNo = l.LotNo,
            CategoryId = l.CategoryId.ToString(),
            CategoryCode = l.CategoryCode,
            MetalId = l.MetalId.ToString(),
            PurityId = l.PurityId.ToString(),
            PurityCode = l.PurityCode,
            PurityPercent = Number(l.PurityPercent),
            OpenGrossWeight = Number(l.OpenGrossWeight),
            OpenFineWeight = Number(l.OpenFineWeight),
            LocationId = l.LocationId.ToString(),
            LocationType = l.LocationType,
        }));
        return reply;
    }

    /// <summary>State rules of reservations (409 in REST) answer <c>FailedPrecondition "code: message"</c>.</summary>
    private static async Task<T> Conflicts<T>(Func<Task<T>> call)
    {
        try
        {
            return await call();
        }
        catch (ConflictException ex)
        {
            throw new RpcException(new Status(StatusCode.FailedPrecondition, $"{ex.Code}: {ex.Message}"));
        }
    }

    private static bool IsService(ServerCallContext context) => ServiceIdentity.ClientId(context.GetHttpContext().User) is not null;

    private static List<Guid> Ids(IEnumerable<string> values, string field) => values.Select(v => ParseId(v, field)).ToList();

    private static Guid? Optional(string value, string field) => string.IsNullOrWhiteSpace(value) ? null : ParseId(value, field);

    private static PiecesReply Pieces(IReadOnlyList<StockPieceFacts> pieces)
    {
        var reply = new PiecesReply();
        reply.Pieces.AddRange(pieces.Select(p => new Contracts.Protos.Inventory.V1.StockPiece
        {
            Id = p.Id.ToString(),
            UnitId = p.UnitId.ToString(),
            TagNo = p.TagNo,
            CategoryId = p.CategoryId.ToString(),
            CategoryCode = p.CategoryCode,
            DesignId = p.DesignId?.ToString() ?? string.Empty,
            Description = p.Description,
            MetalId = p.MetalId.ToString(),
            PurityId = p.PurityId.ToString(),
            PurityCode = p.PurityCode,
            PurityPercent = Number(p.PurityPercent),
            GrossWeight = Number(p.GrossWeight),
            StoneWeight = Number(p.StoneWeight),
            NetWeight = Number(p.NetWeight),
            FineWeight = Number(p.FineWeight),
            Huid = p.Huid ?? string.Empty,
            LocationId = p.LocationId.ToString(),
            Status = p.Status,
            ReservedByType = p.ReservedByType ?? string.Empty,
            ReservedById = p.ReservedById?.ToString() ?? string.Empty,
            SourceLotId = p.SourceLotId?.ToString() ?? string.Empty,
        }));
        return reply;
    }
}
