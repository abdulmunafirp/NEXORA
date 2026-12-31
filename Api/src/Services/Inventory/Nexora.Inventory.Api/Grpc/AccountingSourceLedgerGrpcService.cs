using Microsoft.AspNetCore.Authorization;
using Nexora.BuildingBlocks.Application.Accounting;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Security.Grpc;
using Nexora.Inventory.Application;

namespace Nexora.Inventory.Api.Grpc;

/// <summary>
/// Phase 4 C11b (E-C11-6): gRPC <c>AccountingSourceLedger</c> of Inventory – the accounting source events of sales, sale returns,
/// melts and adjustments for the Reporting reconciliation (stock legs: none – Inventory documents are the stock legs). Service
/// clients with <c>inventory.accounting.reconcile</c> only (O26).
/// </summary>
[Authorize(AuthenticationSchemes = ServiceIdentity.Schemes)]
public sealed class AccountingSourceLedgerGrpcService(IAccountingSourceReader reader) : AccountingSourceLedgerServiceBase(reader)
{
    protected override string Permission => InventoryPermissions.AccountingReconcile;
}
