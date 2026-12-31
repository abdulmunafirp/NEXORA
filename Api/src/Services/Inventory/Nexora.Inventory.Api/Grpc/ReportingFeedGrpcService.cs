using Microsoft.AspNetCore.Authorization;
using Nexora.BuildingBlocks.Application.Reporting;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Security.Grpc;
using Nexora.Inventory.Application;

namespace Nexora.Inventory.Api.Grpc;

/// <summary>
/// Phase 4 C12b (E-C12-4): gRPC <c>ReportingFeed</c> of Inventory – stock movements, active board rates and the inventory reference – for the
/// Reporting projections' loads, rebuilds and reconciliation. Service clients with <c>inventory.reporting.feed</c> only (R4).
/// </summary>
[Authorize(AuthenticationSchemes = ServiceIdentity.Schemes)]
public sealed class ReportingFeedGrpcService(IReportingFeedReader reader) : ReportingFeedServiceBase(reader)
{
    protected override string Permission => InventoryPermissions.ReportingFeed;
}
