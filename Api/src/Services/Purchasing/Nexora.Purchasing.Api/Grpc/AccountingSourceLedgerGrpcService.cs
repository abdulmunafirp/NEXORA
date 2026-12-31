using Microsoft.AspNetCore.Authorization;
using Nexora.BuildingBlocks.Application.Accounting;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Security.Grpc;
using Nexora.Purchasing.Application;

namespace Nexora.Purchasing.Api.Grpc;

/// <summary>
/// Phase 4 C11b (E-C11-5): gRPC <c>AccountingSourceLedger</c> of Purchasing – the accounting source events of bills, payments,
/// returns, metal documents, job receipts and settlements, and their stock legs, for the Reporting reconciliation. Service
/// clients with <c>purchasing.accounting.reconcile</c> only (O26).
/// </summary>
[Authorize(AuthenticationSchemes = ServiceIdentity.Schemes)]
public sealed class AccountingSourceLedgerGrpcService(IAccountingSourceReader reader) : AccountingSourceLedgerServiceBase(reader)
{
    protected override string Permission => PurchasingPermissions.AccountingReconcile;
}
