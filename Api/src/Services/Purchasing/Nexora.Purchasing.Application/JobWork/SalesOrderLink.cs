using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents.Purchasing;
using Nexora.Contracts.IntegrationEvents.Sales;
using Nexora.Purchasing.Application.Organizations;
using Nexora.Purchasing.Domain;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.JobWork;

namespace Nexora.Purchasing.Application.JobWork;

/// <summary>
/// Job orders for sales orders (Phase4_C8_Task_Plan.md §2.5, E-C8-4, L20, L22). A confirmed custom order with a karigar becomes a
/// <b>Draft</b> job order (system actor, note <i>"For SO/… – customer"</i>), with the karigar re-checked and wastage / making from the
/// categories; Sales is answered with <c>SalesJobOrderCreatedV1</c> or <c>SalesJobOrderRefusedV1</c>. A cancelled sales order cancels its
/// job order while it is a draft or open without receipts; otherwise the job order is kept and Sales is told why. Idempotent (inbox and
/// <c>ux_job_orders_sales_order</c>); an outage is thrown (retry).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class SalesOrderJobOrders(
    PurchasingOrganizationResolver organizations, IJobWorkRepository jobWork, IInventoryCatalogue inventory, JobWorkSupport support, IIntegrationEventPublisher publisher,
    IAuditPublisher audit, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork, IDataScope dataScope, ILogger<SalesOrderJobOrders> logger)
{
    public const string SalesActor = "system:sales";

    public async Task CreateAsync(SalesOrderConfirmedV1 confirmed, string consumer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(confirmed);
        if (await processedEvents.HasBeenProcessedAsync(confirmed.EventId, consumer, cancellationToken))
        {
            return;
        }

        using var system = SystemActor.Enter(SalesActor);
        using var scope = dataScope.IgnoreDataScope("Job order for a confirmed sales order (message consumer without a user)");
        var organizationId = confirmed.OrganizationId ?? Guid.Empty;
        if (await jobWork.GetOrderBySalesOrderAsync(organizationId, confirmed.SalesOrderId, cancellationToken) is { } existing)
        {
            // A redelivered or retried request: the same job order is the answer.
            await publisher.PublishAsync(Created(confirmed, existing));
            await DoneAsync(confirmed.EventId, consumer, cancellationToken);
            return;
        }

        JobOrder order;
        try
        {
            order = await DraftAsync(confirmed, organizationId, cancellationToken);
        }
        catch (Exception ex) when (ex is DomainException or FluentValidation.ValidationException or NotFoundException or ForbiddenAccessException)
        {
            var (code, message) = ex switch
            {
                DomainException d => (d.Code, d.Message),
                FluentValidation.ValidationException v => (v.Errors.FirstOrDefault()?.ErrorCode ?? JobWorkErrors.LineInvalid, v.Errors.FirstOrDefault()?.ErrorMessage ?? v.Message),
                _ => (BillErrors.StatusInvalid, ex.Message),
            };
            logger.LogWarning("No job order for sales order {SalesOrderId}: {Code}.", confirmed.SalesOrderId, code);
            await publisher.PublishAsync(new SalesJobOrderRefusedV1(confirmed.SalesOrderId, code, message) { OrganizationId = organizationId });
            await DoneAsync(confirmed.EventId, consumer, cancellationToken);
            return;
        }

        jobWork.Add(order);
        await audit.RecordAsync(JobOrderService.Entry("purchasing.job-order.created", order) with { UserId = SalesActor, OrganizationId = organizationId }, cancellationToken);
        await publisher.PublishAsync(Created(confirmed, order));
        await DoneAsync(confirmed.EventId, consumer, cancellationToken);
    }

    public async Task CancelAsync(SalesOrderCancelledV1 cancelled, string consumer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cancelled);
        if (await processedEvents.HasBeenProcessedAsync(cancelled.EventId, consumer, cancellationToken))
        {
            return;
        }

        using var system = SystemActor.Enter(SalesActor);
        using var scope = dataScope.IgnoreDataScope("Cancellation of the job order of a cancelled sales order (message consumer without a user)");
        await using var transaction = await jobWork.BeginTransactionAsync(cancellationToken);
        var found = await jobWork.GetOrderBySalesOrderAsync(cancelled.OrganizationId ?? Guid.Empty, cancelled.SalesOrderId, cancellationToken);
        if (found is not null)
        {
            await jobWork.LockOrderAsync(found.Id, cancellationToken);
            var order = await jobWork.GetOrderAnyScopeAsync(found.Id, cancellationToken) ?? found;
            var receipts = order.Status == JobOrderStatuses.Open && await jobWork.HasLiveReceiptsAsync(order.Id, cancellationToken);
            if (order.Status == JobOrderStatuses.Draft || (order.Status == JobOrderStatuses.Open && !receipts && order.Lines.All(l => l.PiecesReceived == 0)))
            {
                order.Cancel();
                await JobOrderService.PublishStatusAsync(publisher, order, $"Cancelled with sales order {cancelled.SalesOrderNumber}.");
                await audit.RecordAsync(JobOrderService.Entry("purchasing.job-order.cancelled", order) with { UserId = SalesActor, OrganizationId = order.OrganizationId },
                    cancellationToken);
            }
            else if (order.Status != JobOrderStatuses.Cancelled)
            {
                await JobOrderService.PublishStatusAsync(publisher, order,
                    $"Job order {order.Number ?? order.DraftRef} is kept: pieces were received or are being received against it ({order.Status}).");
            }
        }

        processedEvents.MarkProcessed(cancelled.EventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// The draft: branch and karigar checked again (job worker, active, used by the branch), today's date and its year, one line per metal
    /// line of the sales order with the category's wastage and per-gram making (one metal per job order).
    /// </summary>
    private async Task<JobOrder> DraftAsync(SalesOrderConfirmedV1 confirmed, Guid organizationId, CancellationToken cancellationToken)
    {
        var company = await organizations.FindAsync(organizationId, cancellationToken) ?? throw new NotFoundException("Organisation", organizationId);
        var unit = await organizations.FindAsync(confirmed.UnitId, cancellationToken) ?? throw new NotFoundException("Organisation", confirmed.UnitId);
        var karigar = await support.RequireKarigarAsync(company, unit, confirmed.KarigarId, cancellationToken);
        var date = await support.DateAsync(company, null, "orderDate", requireOpen: false, cancellationToken);
        if (confirmed.Lines.Count == 0)
        {
            throw new DomainException(JobWorkErrors.LineInvalid, "The sales order has no metal line for the karigar.");
        }

        var categoriesTask = inventory.GetCategoriesAsync(company.Id, confirmed.Lines.Select(l => l.CategoryId).Distinct().ToList(), cancellationToken);
        var puritiesTask = inventory.GetPuritiesAsync(company.Id, null, cancellationToken);
        await Task.WhenAll(categoriesTask, puritiesTask);
        var categories = (await categoriesTask).ToDictionary(c => c.Id);
        var purities = (await puritiesTask).ToDictionary(p => p.Id);
        var values = confirmed.Lines.OrderBy(l => l.LineNo).Select(line =>
        {
            var category = categories.GetValueOrDefault(line.CategoryId);
            if (category is not { Active: true, Kind: "Jewellery", MetalId: not null })
            {
                throw new DomainException(JobWorkErrors.LineInvalid, $"Line {line.LineNo}: the category is not an active jewellery category.");
            }

            var purity = line.PurityId is { } pid ? purities.GetValueOrDefault(pid) : null;
            if (purity is not { Active: true } || purity.MetalId != category.MetalId)
            {
                throw new DomainException(JobWorkErrors.LineInvalid, $"Line {line.LineNo}: the karat is not a karat of the category's metal ({category.MetalCode}).");
            }

            var making = string.Equals(category.MakingBasis, JobOrderService.PerGram, StringComparison.Ordinal) ? category.MakingValue ?? 0m : 0m;
            return new JobOrderLineValues(
                category.Id, category.Code, purity.MetalId, purity.Id, purity.PurityPercent, string.IsNullOrWhiteSpace(line.Description) ? category.Name : line.Description,
                Details(line), line.Pieces, line.EstGrossWeight, line.EstNetWeight, category.WastagePercent ?? 0m, making, line.LineId);
        }).ToList();
        if (values.Select(v => v.MetalId).Distinct().Count() > 1)
        {
            throw new DomainException(JobWorkErrors.MetalMixed, "The lines of a job order are of one metal; the sales order mixes metals.");
        }

        var promised = confirmed.PromisedDate >= date.Date ? confirmed.PromisedDate : (DateOnly?)null;
        return JobOrder.ForSalesOrder(company.Id, unit.Id, new KarigarSnapshot(karigar.Id, karigar.Name, karigar.Code), date.Date, promised, date.Year.YearId,
            $"For {confirmed.SalesOrderNumber} - {confirmed.CustomerName}", values, confirmed.SalesOrderId, confirmed.SalesOrderNumber, confirmed.CustomerName);
    }

    /// <summary>Stone details and the design reference of the sales order line (the karigar sees both).</summary>
    private static string? Details(SalesOrderJobLine line)
    {
        var parts = new[] { line.StoneDetails, line.DesignRef is null ? null : $"Design {line.DesignRef}" }.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        return parts.Count == 0 ? null : string.Join("; ", parts);
    }

    private static SalesJobOrderCreatedV1 Created(SalesOrderConfirmedV1 confirmed, JobOrder order) =>
        new(confirmed.SalesOrderId, order.Id, order.Number ?? order.DraftRef, order.Status) { OrganizationId = order.OrganizationId };

    private async Task DoneAsync(Guid eventId, string consumer, CancellationToken cancellationToken)
    {
        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

/// <summary><c>SalesOrderConfirmedV1</c> (custom order with a karigar): a Draft job order linked to the sales order.</summary>
public static class SalesOrderConfirmedHandler
{
    public const string ConsumerName = "purchasing.sales-order-confirmed";

    public static Task Handle(SalesOrderConfirmedV1 confirmed, SalesOrderJobOrders jobOrders, CancellationToken cancellationToken) =>
        jobOrders.CreateAsync(confirmed, ConsumerName, cancellationToken);
}

/// <summary><c>SalesOrderCancelledV1</c>: the linked job order is cancelled when allowed (L22).</summary>
public static class SalesOrderCancelledHandler
{
    public const string ConsumerName = "purchasing.sales-order-cancelled";

    public static Task Handle(SalesOrderCancelledV1 cancelled, SalesOrderJobOrders jobOrders, CancellationToken cancellationToken) =>
        jobOrders.CancelAsync(cancelled, ConsumerName, cancellationToken);
}
