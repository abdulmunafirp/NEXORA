using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Security.Grpc;
using Nexora.Contracts.Protos.Inventory.V1;
using Nexora.Inventory.Application;
using Nexora.Inventory.Application.Reconciliation;

namespace Nexora.Inventory.Api.Grpc;

/// <summary>
/// Phase 4 C11b (E-C11-6): gRPC <c>StockValuation</c> – the company's current stock value with its splits per location type and
/// item category (check S). Totals only, no piece cost. Service clients with <c>inventory.accounting.reconcile</c> only (O26).
/// </summary>
[Authorize(AuthenticationSchemes = ServiceIdentity.Schemes)]
public sealed class StockValuationGrpcService(StockValuationTotals totals) : StockValuation.StockValuationBase
{
    public override async Task<GetStockTotalsReply> GetTotals(GetStockTotalsRequest request, ServerCallContext context)
    {
        var organizationId = ServiceOnlyGrpc.ParseId(request.OrganizationId, "organization_id");
        var result = await ServiceOnlyGrpc.RunAsync(context, InventoryPermissions.AccountingReconcile, () => totals.GetAsync(organizationId, context.CancellationToken));
        var reply = new GetStockTotalsReply { Total = ServiceOnlyGrpc.Amount(result.Total), Pieces = result.Pieces, Lots = result.Lots };
        reply.ByLocationType.AddRange(result.ByLocationType.Select(Row));
        reply.ByCategory.AddRange(result.ByCategory.Select(Row));
        return reply;
    }

    private static StockValueRow Row(StockValueSplit split) => new() { Key = split.Key, Name = split.Name, Value = ServiceOnlyGrpc.Amount(split.Value) };
}
