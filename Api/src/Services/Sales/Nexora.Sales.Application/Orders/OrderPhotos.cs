using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents.Documents;
using Nexora.Sales.Application.Organizations;
using Nexora.Sales.Domain.Orders;

namespace Nexora.Sales.Application.Orders;

/// <summary>The order-line facts the Document service's access check needs, read in the caller's branch scope.</summary>
public sealed record GetOrderLineAccessFacts(Guid LineId);

public sealed record OrderLineAccessFacts(Guid OrganizationId, Guid UnitId, string Status);

/// <summary>Wrapper so a line outside the scope answers "no facts" rather than an exception.</summary>
public sealed record OrderLineAccessLookup(OrderLineAccessFacts? Facts);

public static class PhotoActions
{
    public const string View = "View";
    public const string Attach = "Attach";
    public const string Remove = "Remove";

    public static bool IsKnown(string action) => action is View or Attach or Remove;
}

/// <summary>
/// Design photos of order lines (SalesOrders.md §2.4, L15): view needs <c>sales.order.view</c>; attach and remove need
/// <c>sales.order.create</c> while the order is a draft and <c>sales.order.edit</c> once confirmed; a cancelled order keeps its photos.
/// </summary>
public static class PhotoPolicy
{
    /// <summary>The permission the action needs in this status, or null when the status does not allow it.</summary>
    public static string? RequiredKey(string status, string action) => action switch
    {
        PhotoActions.View => SalesPermissions.OrderView,
        PhotoActions.Attach or PhotoActions.Remove when status == SalesOrderStatuses.Draft => SalesPermissions.OrderCreate,
        PhotoActions.Attach or PhotoActions.Remove when status is SalesOrderStatuses.Confirmed or SalesOrderStatuses.InProduction or SalesOrderStatuses.Ready
            or SalesOrderStatuses.CancelPending => SalesPermissions.OrderEdit,
        _ => null,
    };

    public static string StatusMessage(string status) => $"Design photos cannot be changed on a {status} order.";
}

public static class OrderLineAccessHandler
{
    public static async Task<OrderLineAccessLookup> Handle(
        GetOrderLineAccessFacts query, CompanyGuard guard, IOrderRepository orders, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        Domain.Organizations.SalesOrganization company;
        try
        {
            company = await guard.RequireCompanyAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is NotFoundException or ForbiddenAccessException or DomainException)
        {
            return new OrderLineAccessLookup(null);
        }

        if (await orders.OrderIdOfLineAsync(company.Id, query.LineId, false, cancellationToken) is not { } orderId)
        {
            return new OrderLineAccessLookup(null);
        }

        var order = await orders.GetAsync(company.Id, orderId, cancellationToken);
        return new OrderLineAccessLookup(order is null ? null : new OrderLineAccessFacts(order.OrganizationId, order.OrganizationUnitId, order.Status));
    }
}

/// <summary>
/// The Document service's photo counts of order lines, applied without a user (inbox, idempotent; data scope off). The count stops a
/// line with photos from being removed (SO-R12).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class OrderPhotoAnswers(IOrderRepository orders, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork, IDataScope dataScope)
{
    public const string Reason = "Document service photo count of a sales order line (message consumer)";

    public async Task ApplyAsync(Guid eventId, string consumer, Guid lineId, Func<SalesOrder, bool> apply, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(apply);
        if (await processedEvents.HasBeenProcessedAsync(eventId, consumer, cancellationToken))
        {
            return;
        }

        using var scope = dataScope.IgnoreDataScope(Reason);
        await using var transaction = await orders.BeginTransactionAsync(cancellationToken);
        if (await orders.OrderIdOfLineAsync(Guid.Empty, lineId, true, cancellationToken) is { } orderId)
        {
            await orders.LockAsync(orderId, cancellationToken);
            if (await orders.GetAnyScopeAsync(orderId, cancellationToken) is { } order)
            {
                apply(order);
            }
        }

        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}

/// <summary>A design photo was attached to an order line (owner type <c>sales.order-line</c>).</summary>
public static class OrderPhotoAttachedHandler
{
    public const string ConsumerName = "sales.document-attached";

    public static Task Handle(DocumentAttachedV1 attached, OrderPhotoAnswers answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(attached);
        return attached.OwnerType != SalesAttachmentOwners.OrderLine
            ? Task.CompletedTask
            : answers.ApplyAsync(attached.EventId, ConsumerName, attached.OwnerId, o => o.PhotoAdded(attached.OwnerId), cancellationToken);
    }
}

/// <summary>A design photo was removed from an order line (never below zero).</summary>
public static class OrderPhotoRemovedHandler
{
    public const string ConsumerName = "sales.document-removed";

    public static Task Handle(DocumentRemovedV1 removed, OrderPhotoAnswers answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(removed);
        return removed.OwnerType != SalesAttachmentOwners.OrderLine
            ? Task.CompletedTask
            : answers.ApplyAsync(removed.EventId, ConsumerName, removed.OwnerId, o => o.PhotoRemoved(removed.OwnerId), cancellationToken);
    }
}
