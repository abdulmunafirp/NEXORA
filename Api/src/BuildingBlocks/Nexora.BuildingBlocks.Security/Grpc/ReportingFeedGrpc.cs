using Grpc.Core;
using Nexora.BuildingBlocks.Application.Reporting;
using Nexora.Contracts.Protos.Operations.V1;

namespace Nexora.BuildingBlocks.Security.Grpc;

/// <summary>
/// Phase 4 C12 (E-C12-1): the shared <c>ReportingFeed</c> contract over a service's own <see cref="IReportingFeedReader"/>. Service clients only
/// (<see cref="ServiceOnlyGrpc"/> – a user token is refused, the client needs the service's <c>*.reporting.feed</c> key); every read filters by
/// the requested organisation. Each operational service maps a sealed subclass that names its key.
/// </summary>
public abstract class ReportingFeedServiceBase(IReportingFeedReader reader) : ReportingFeed.ReportingFeedBase
{
    /// <summary>The service-only permission (<c>sales.reporting.feed</c>, …) the caller's token must hold.</summary>
    protected abstract string Permission { get; }

    public override async Task<ListFeedRecordsReply> ListRecords(ListFeedRecordsRequest request, ServerCallContext context)
    {
        var organizationId = ServiceOnlyGrpc.ParseId(request.OrganizationId, "organization_id");
        var kind = RequireKind(request.Kind);
        if (request.Ids.Count > 0)
        {
            if (request.Ids.Count > ServiceOnlyGrpc.MaxPageSize)
            {
                throw new RpcException(new Status(StatusCode.InvalidArgument, $"ids accepts at most {ServiceOnlyGrpc.MaxPageSize} ids per request."));
            }

            var ids = request.Ids.Select(id => ServiceOnlyGrpc.ParseId(id, "ids")).ToList();
            var known = await ServiceOnlyGrpc.RunAsync(context, Permission, () => reader.ListByIdsAsync(organizationId, kind, ids, context.CancellationToken));
            return Reply(known, hasMore: false, request.AfterId);
        }

        Guid? afterId = string.IsNullOrEmpty(request.AfterId) ? null : ServiceOnlyGrpc.ParseId(request.AfterId, "after_id");
        var limit = request.Limit <= 0 ? ServiceOnlyGrpc.MaxPageSize : Math.Min(request.Limit, ServiceOnlyGrpc.MaxPageSize);
        var rows = await ServiceOnlyGrpc.RunAsync(context, Permission, () => reader.ListAsync(organizationId, kind, afterId, limit + 1, context.CancellationToken));
        return Reply(rows.Take(limit).ToList(), rows.Count > limit, request.AfterId);
    }

    public override async Task<GetFeedTotalsReply> GetTotals(GetFeedTotalsRequest request, ServerCallContext context)
    {
        var organizationId = ServiceOnlyGrpc.ParseId(request.OrganizationId, "organization_id");
        var kind = RequireKind(request.Kind);
        var totals = await ServiceOnlyGrpc.RunAsync(context, Permission, () => reader.TotalsAsync(organizationId, kind, context.CancellationToken));
        var reply = new GetFeedTotalsReply();
        foreach (var total in totals)
        {
            var row = new FeedTotal { Key = total.Key, Count = total.Count };
            row.Values.AddRange(total.Values.Select(ServiceOnlyGrpc.Amount));
            reply.Totals.Add(row);
        }

        return reply;
    }

    private string RequireKind(string kind) =>
        reader.Kinds.Contains(kind, StringComparer.Ordinal)
            ? kind
            : throw new RpcException(new Status(StatusCode.InvalidArgument, $"kind must be one of: {string.Join(", ", reader.Kinds)}."));

    private static ListFeedRecordsReply Reply(IReadOnlyList<FeedRecordRow> page, bool hasMore, string afterId)
    {
        var reply = new ListFeedRecordsReply { HasMore = hasMore, LastId = page.Count > 0 ? page[^1].Id.ToString() : afterId };
        reply.Records.AddRange(page.Select(r => new FeedRecord { Id = r.Id.ToString(), Json = r.Json }));
        return reply;
    }
}
