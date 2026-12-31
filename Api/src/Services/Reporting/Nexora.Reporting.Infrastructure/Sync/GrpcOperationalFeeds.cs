using System.Globalization;
using Grpc.Core;
using Grpc.Net.ClientFactory;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Reporting;
using Nexora.Contracts.Protos.Accounts.V1;
using Nexora.Contracts.Protos.Operations.V1;
using Nexora.Reporting.Application.Companies;
using Nexora.Reporting.Application.OperationalData;

namespace Nexora.Reporting.Infrastructure.Sync;

/// <summary>
/// C12a: the owners' <c>ReportingFeed</c> services (named clients <c>reporting-feed-sales</c> / <c>reporting-feed-purchasing</c> / C12b
/// <c>reporting-feed-inventory</c>, registered
/// only for a configured address – C11b pattern) and Accounting Configuration's tax regions, called with the Reporting service token.
/// An owner that is not configured or does not answer throws <see cref="DependencyUnavailableException"/> naming the service.
/// </summary>
public sealed class GrpcOperationalFeeds(GrpcClientFactory clients, TaxService.TaxServiceClient tax, IServiceTokenProvider tokens, IOptions<ReportingOptions> options)
    : IOperationalFeeds
{
    public static string ClientName(string owner) => $"reporting-feed-{owner.ToLowerInvariant()}";

    public async Task<FeedRecordsPage> ListAsync(string kind, Guid organizationId, Guid? afterId, int limit, CancellationToken cancellationToken)
    {
        var owner = IOperationalFeeds.OwnerOf(kind);
        var client = Client(owner);
        var request = new ListFeedRecordsRequest { OrganizationId = organizationId.ToString(), Kind = kind, AfterId = afterId?.ToString() ?? string.Empty, Limit = limit };
        var reply = await CallAsync(owner, (h, d) => client.ListRecordsAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
        var rows = reply.Records.Select(r => new FeedRecordRow(Guid.Parse(r.Id), r.Json)).ToList();
        return new FeedRecordsPage(rows, Guid.TryParse(reply.LastId, out var last) ? last : null, reply.HasMore);
    }

    public async Task<IReadOnlyList<FeedTotalRow>> TotalsAsync(string kind, Guid organizationId, CancellationToken cancellationToken)
    {
        var owner = IOperationalFeeds.OwnerOf(kind);
        var client = Client(owner);
        var request = new GetFeedTotalsRequest { OrganizationId = organizationId.ToString(), Kind = kind };
        var reply = await CallAsync(owner, (h, d) => client.GetTotalsAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
        return reply.Totals.Select(t => new FeedTotalRow(t.Key, t.Count, t.Values.Select(Amount).ToList())).ToList();
    }

    public async Task<IReadOnlyList<TaxRegionFact>> TaxRegionsAsync(CancellationToken cancellationToken)
    {
        var reply = await CallAsync("Accounting Configuration", (h, d) => tax.GetRegionsAsync(new GetTaxRegionsRequest(), h, d, cancellationToken).ResponseAsync, cancellationToken);
        return reply.Regions.Select(r => new TaxRegionFact(r.Code, r.Name)).ToList();
    }

    private ReportingFeed.ReportingFeedClient Client(string owner)
    {
        var address = owner switch
        {
            "Purchasing" => options.Value.PurchasingAddress,
            "Inventory" => options.Value.InventoryAddress,
            _ => options.Value.SalesAddress,
        };
        return Uri.TryCreate(address, UriKind.Absolute, out _)
            ? clients.CreateClient<ReportingFeed.ReportingFeedClient>(ClientName(owner))
            : throw new DependencyUnavailableException($"{owner} is not configured for Reporting ('{ReportingOptions.SectionName}:{owner}Address').");
    }

    private async Task<TReply> CallAsync<TReply>(string service, Func<Metadata, DateTime, Task<TReply>> call, CancellationToken cancellationToken)
    {
        var token = await tokens.GetTokenAsync(cancellationToken);
        try
        {
            return await call(new Metadata { { "Authorization", $"Bearer {token}" } }, DateTime.UtcNow.AddSeconds(options.Value.CallTimeoutSeconds));
        }
        catch (RpcException ex)
        {
            throw new DependencyUnavailableException($"{service} did not answer ({ex.StatusCode}).", ex);
        }
    }

    private static decimal Amount(string value) => string.IsNullOrEmpty(value) ? 0m : decimal.Parse(value, NumberStyles.Number, CultureInfo.InvariantCulture);
}
