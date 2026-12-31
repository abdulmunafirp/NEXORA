using Microsoft.AspNetCore.Authorization;
using Nexora.BuildingBlocks.Application.Reporting;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Security.Grpc;
using Nexora.Sales.Application;

namespace Nexora.Sales.Api.Grpc;

/// <summary>
/// Phase 4 C12a (E-C12-2): gRPC <c>ReportingFeed</c> of Sales – posted invoices and returns, confirmed orders – for the Reporting projections'
/// loads, rebuilds and reconciliation. Service clients with <c>sales.reporting.feed</c> only (R4).
/// </summary>
[Authorize(AuthenticationSchemes = ServiceIdentity.Schemes)]
public sealed class ReportingFeedGrpcService(IReportingFeedReader reader) : ReportingFeedServiceBase(reader)
{
    protected override string Permission => SalesPermissions.ReportingFeed;
}
