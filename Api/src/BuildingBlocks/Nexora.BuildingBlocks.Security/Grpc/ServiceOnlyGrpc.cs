using System.Globalization;
using Grpc.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Accounting;
using Nexora.Contracts.Protos.Operations.V1;

namespace Nexora.BuildingBlocks.Security.Grpc;

/// <summary>
/// Phase 4 C11b (O26): frame of the reconciliation read RPCs – service clients only (a user token is refused even for a System
/// Administrator), the client needs the service's own <c>*.accounting.reconcile</c> key in its token, and the read runs without
/// data scope because every statement filters by the requested organisation.
/// </summary>
public static class ServiceOnlyGrpc
{
    /// <summary>Largest page or id list one call accepts (the contracts' documented server maximum).</summary>
    public const int MaxPageSize = 5000;

    public static async Task<T> RunAsync<T>(ServerCallContext context, string permission, Func<Task<T>> call)
    {
        var http = context.GetHttpContext();
        if (ServiceIdentity.ClientId(http.User) is not { } clientId)
        {
            throw new RpcException(new Status(StatusCode.PermissionDenied, "This call is available to service clients only."));
        }

        ServiceIdentity.EnsureServicePermission(http, context.Method, permission);
        using var unscoped = http.RequestServices.GetRequiredService<IDataScope>().IgnoreDataScope($"service client {clientId}: reconciliation reads filter by the requested organisation");
        return await call();
    }

    public static Guid ParseId(string value, string field) =>
        Guid.TryParse(value, out var id) && id != Guid.Empty ? id : throw new RpcException(new Status(StatusCode.InvalidArgument, $"{field} must be a non-empty GUID."));

    public static DateOnly ParseDate(string value, string field) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : throw new RpcException(new Status(StatusCode.InvalidArgument, $"{field} must be a date (yyyy-MM-dd)."));

    public static DateTimeOffset ParseTime(string value, string field) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time)
            ? time
            : throw new RpcException(new Status(StatusCode.InvalidArgument, $"{field} must be an ISO 8601 time."));

    public static string Amount(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    public static string Date(DateOnly? value) => value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;

    public static string Time(DateTimeOffset? value) => value?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty;
}

/// <summary>
/// Phase 4 C11b (E-C11-1): the shared <c>AccountingSourceLedger</c> contract over a service's own <see cref="IAccountingSourceReader"/>.
/// Each operational service maps a sealed subclass that names its service-only key; the reader is the service's own SQL.
/// </summary>
public abstract class AccountingSourceLedgerServiceBase(IAccountingSourceReader reader) : AccountingSourceLedger.AccountingSourceLedgerBase
{
    /// <summary>The service-only permission (<c>sales.accounting.reconcile</c>, …) the caller's token must hold.</summary>
    protected abstract string Permission { get; }

    public override async Task<ListSourceEventsReply> ListEvents(ListSourceEventsRequest request, ServerCallContext context)
    {
        var organizationId = ServiceOnlyGrpc.ParseId(request.OrganizationId, "organization_id");
        if (request.EventIds.Count > 0)
        {
            if (request.EventIds.Count > ServiceOnlyGrpc.MaxPageSize)
            {
                throw new RpcException(new Status(StatusCode.InvalidArgument, $"event_ids accepts at most {ServiceOnlyGrpc.MaxPageSize} ids per request."));
            }

            var ids = request.EventIds.Select(id => ServiceOnlyGrpc.ParseId(id, "event_ids")).ToList();
            var known = await ServiceOnlyGrpc.RunAsync(context, Permission, () => reader.ListEventsByIdsAsync(organizationId, ids, context.CancellationToken));
            var byIds = new ListSourceEventsReply();
            byIds.Events.AddRange(known.Select(ToEvent));
            return byIds;
        }

        return await WindowAsync(request, organizationId, context);
    }

    public override async Task<ListStockLegsReply> ListStockLegs(ListStockLegsRequest request, ServerCallContext context)
    {
        var organizationId = ServiceOnlyGrpc.ParseId(request.OrganizationId, "organization_id");
        var olderThan = ServiceOnlyGrpc.ParseTime(request.OlderThan, "older_than");
        var legs = await ServiceOnlyGrpc.RunAsync(context, Permission, () => reader.StockLegsAsync(organizationId, olderThan, context.CancellationToken));
        var reply = new ListStockLegsReply();
        reply.Legs.AddRange(legs.Select(l => new StockLeg
        {
            DocumentType = l.DocumentType, DocumentId = l.DocumentId.ToString(), DocumentNumber = l.DocumentNumber ?? string.Empty, DocumentDate = ServiceOnlyGrpc.Date(l.DocumentDate),
            UnitId = l.UnitId.ToString(), StockStatus = l.StockStatus, Message = l.Message ?? string.Empty, PostedAt = ServiceOnlyGrpc.Time(l.PostedAt),
        }));
        return reply;
    }

    private async Task<ListSourceEventsReply> WindowAsync(ListSourceEventsRequest request, Guid organizationId, ServerCallContext context)
    {
        var from = ServiceOnlyGrpc.ParseDate(request.From, "from");
        var to = ServiceOnlyGrpc.ParseDate(request.To, "to");
        Guid? afterId = string.IsNullOrEmpty(request.AfterId) ? null : ServiceOnlyGrpc.ParseId(request.AfterId, "after_id");
        var limit = request.Limit <= 0 ? ServiceOnlyGrpc.MaxPageSize : Math.Min(request.Limit, ServiceOnlyGrpc.MaxPageSize);
        var rows = await ServiceOnlyGrpc.RunAsync(context, Permission, () => reader.ListEventsAsync(organizationId, from, to, afterId, limit + 1, context.CancellationToken));
        var page = rows.Take(limit).ToList();
        var reply = new ListSourceEventsReply { HasMore = rows.Count > limit, LastId = page.Count > 0 ? page[^1].EventId.ToString() : request.AfterId };
        reply.Events.AddRange(page.Select(ToEvent));
        if (afterId is null)
        {
            var missing = await ServiceOnlyGrpc.RunAsync(context, Permission, () => reader.DocumentsWithoutEventAsync(organizationId, from, to, context.CancellationToken));
            reply.DocumentsWithoutEvent.AddRange(missing.Select(d => new DocumentWithoutEvent
            {
                DocumentType = d.DocumentType, DocumentId = d.DocumentId.ToString(), DocumentNumber = d.DocumentNumber ?? string.Empty, DocumentDate = ServiceOnlyGrpc.Date(d.DocumentDate),
                UnitId = d.UnitId.ToString(), AccountingStatus = d.AccountingStatus,
            }));
        }

        return reply;
    }

    private static SourceEvent ToEvent(SourceEventRow e) => new()
    {
        EventId = e.EventId.ToString(), EventCode = e.EventCode, DocumentType = e.DocumentType, DocumentId = e.DocumentId?.ToString() ?? string.Empty,
        DocumentNumber = e.DocumentNumber ?? string.Empty, DocumentDate = ServiceOnlyGrpc.Date(e.DocumentDate), UnitId = e.UnitId?.ToString() ?? string.Empty, Status = e.Status,
        JournalId = e.JournalId?.ToString() ?? string.Empty, JournalNumber = e.JournalNumber ?? string.Empty, ReasonCode = e.ReasonCode ?? string.Empty, Message = e.Message ?? string.Empty,
        PublishedAt = ServiceOnlyGrpc.Time(e.PublishedAt),
    };
}
