using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Security.Grpc;
using Nexora.Contracts.Protos.Purchasing.V1;
using Nexora.Purchasing.Application;
using Nexora.Purchasing.Application.JobWork;

namespace Nexora.Purchasing.Api.Grpc;

/// <summary>
/// Phase 4 C11b (E-C11-5): gRPC <c>JobWorkLedger</c> – Σ karigar metal owed (check M) and per karigar the job-work charges
/// accrued and billed (check J, information) for the Reporting reconciliation. Service clients with
/// <c>purchasing.accounting.reconcile</c> only (O26).
/// </summary>
[Authorize(AuthenticationSchemes = ServiceIdentity.Schemes)]
public sealed class JobWorkLedgerGrpcService(IJobWorkLedgerReader reader) : JobWorkLedger.JobWorkLedgerBase
{
    public override async Task<GetJobWorkBalancesReply> GetBalances(GetJobWorkBalancesRequest request, ServerCallContext context)
    {
        var organizationId = ServiceOnlyGrpc.ParseId(request.OrganizationId, "organization_id");
        var (owed, karigars) = await ServiceOnlyGrpc.RunAsync(context, PurchasingPermissions.AccountingReconcile, async () =>
            (await reader.OwedValuesAsync(organizationId, context.CancellationToken), await reader.KarigarChargesAsync(organizationId, context.CancellationToken)));
        var reply = new GetJobWorkBalancesReply { OwedValueTotal = ServiceOnlyGrpc.Amount(owed.Sum(o => o.OwedValue)) };
        reply.Owed.AddRange(owed.Select(o => new Contracts.Protos.Purchasing.V1.OwedValueRow { UnitId = o.UnitId.ToString(), MetalId = o.MetalId.ToString(), OwedValue = ServiceOnlyGrpc.Amount(o.OwedValue) }));
        reply.Karigars.AddRange(karigars.Select(k => new KarigarCharges
        {
            PartyId = k.PartyId.ToString(), PartyCode = k.PartyCode ?? string.Empty, PartyName = k.PartyName ?? string.Empty,
            Accrued = ServiceOnlyGrpc.Amount(k.Accrued), Billed = ServiceOnlyGrpc.Amount(k.Billed),
        }));
        return reply;
    }
}
