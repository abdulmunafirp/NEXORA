using Microsoft.AspNetCore.Authorization;
using Nexora.BuildingBlocks.Application.Accounting;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Security.Grpc;
using Nexora.Sales.Application;

namespace Nexora.Sales.Api.Grpc;

/// <summary>
/// Phase 4 C11b (E-C11-4): gRPC <c>AccountingSourceLedger</c> of Sales – the accounting source events of invoices, returns,
/// receipts, refunds, advances and order cancellations, and the stock legs of posted invoices and returns, for the Reporting
/// reconciliation. Service clients with <c>sales.accounting.reconcile</c> only (O26).
/// </summary>
[Authorize(AuthenticationSchemes = ServiceIdentity.Schemes)]
public sealed class AccountingSourceLedgerGrpcService(IAccountingSourceReader reader) : AccountingSourceLedgerServiceBase(reader)
{
    protected override string Permission => SalesPermissions.AccountingReconcile;
}
