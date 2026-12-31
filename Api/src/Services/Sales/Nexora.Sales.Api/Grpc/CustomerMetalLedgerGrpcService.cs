using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Security.Grpc;
using Nexora.Contracts.Protos.Sales.V1;
using Nexora.Sales.Application;
using Nexora.Sales.Application.OldGold;

namespace Nexora.Sales.Api.Grpc;

/// <summary>
/// Phase 4 C14b (OG-13): gRPC <c>CustomerMetalLedger</c> – Σ carried value of the customers' old-gold metal balances (check C of the
/// Reporting operational reconciliation, against GL <i>Old gold payable – customers</i>). Service clients with
/// <c>sales.accounting.reconcile</c> only (O26).
/// </summary>
[Authorize(AuthenticationSchemes = ServiceIdentity.Schemes)]
public sealed class CustomerMetalLedgerGrpcService(IOldGoldRepository repository) : CustomerMetalLedger.CustomerMetalLedgerBase
{
    public override async Task<GetCustomerMetalBalancesReply> GetBalances(GetCustomerMetalBalancesRequest request, ServerCallContext context)
    {
        var organizationId = ServiceOnlyGrpc.ParseId(request.OrganizationId, "organization_id");
        var rows = await ServiceOnlyGrpc.RunAsync(context, SalesPermissions.AccountingReconcile,
            () => repository.CarriedValuesAsync(organizationId, context.CancellationToken));
        var active = await ServiceOnlyGrpc.RunAsync(context, SalesPermissions.AccountingReconcile,
            () => repository.HasActivityAsync(organizationId, context.CancellationToken));
        var reply = new GetCustomerMetalBalancesReply { CarriedValueTotal = ServiceOnlyGrpc.Amount(rows.Sum(r => r.CarriedValue)), HasActivity = active };
        reply.Rows.AddRange(rows.Select(r => new Contracts.Protos.Sales.V1.CustomerMetalValueRow
        {
            UnitId = r.UnitId.ToString(), MetalId = r.MetalId.ToString(), FineWeight = ServiceOnlyGrpc.Amount(r.FineWeight), CarriedValue = ServiceOnlyGrpc.Amount(r.CarriedValue),
        }));
        return reply;
    }
}
