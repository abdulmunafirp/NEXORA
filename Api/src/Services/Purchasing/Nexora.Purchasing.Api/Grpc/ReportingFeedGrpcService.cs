using Microsoft.AspNetCore.Authorization;
using Nexora.BuildingBlocks.Application.Reporting;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Security.Grpc;
using Nexora.Purchasing.Application;

namespace Nexora.Purchasing.Api.Grpc;

/// <summary>
/// Phase 4 C12a (E-C12-3): gRPC <c>ReportingFeed</c> of Purchasing – posted supplier bills and purchase returns – for the Reporting projections'
/// loads, rebuilds and reconciliation. Service clients with <c>purchasing.reporting.feed</c> only (R4).
/// </summary>
[Authorize(AuthenticationSchemes = ServiceIdentity.Schemes)]
public sealed class ReportingFeedGrpcService(IReportingFeedReader reader) : ReportingFeedServiceBase(reader)
{
    protected override string Permission => PurchasingPermissions.ReportingFeed;
}
