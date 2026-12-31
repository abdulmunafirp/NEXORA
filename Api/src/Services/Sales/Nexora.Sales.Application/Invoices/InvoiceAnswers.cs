using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents.Inventory;
using Nexora.Sales.Domain.Invoices;
using Nexora.Sales.Domain.Orders;

namespace Nexora.Sales.Application.Invoices;

/// <summary>
/// Answers of other services for sales invoices, each idempotent (inbox) under a row lock on the invoice: Workflow (approved → posted at the
/// stored rates, or back to <c>Draft</c> with the reason when the posting is refused; rejected → <c>Draft</c>) and Inventory (pieces issued
/// with their cost, or the issue refused → <i>Retry stock</i>). A draft again holds its pieces with expiry (M3), so an abandoned rejected
/// draft does not lock stock. A dependency outage is thrown so the message is retried.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class SalesInvoiceAnswers(
    IInvoiceRepository invoices, ISalesOrganizationRepository units, IFinancialYears years, ISalesSettings settings, SalesInvoicePricing pricing, SalesInvoicePosting posting,
    SalesInvoiceControls controls, IPartyDirectory parties, IStockReservations stock, IAuditPublisher audit, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork, IDataScope dataScope, TimeProvider clock,
    ILogger<SalesInvoiceAnswers> logger)
{
    public const string WorkflowActor = "system:workflow";
    public const string InventoryActor = "system:inventory";

    public async Task ApprovalAsync(Guid eventId, string consumer, Guid invoiceId, Guid submissionId, bool approved, string? by, string? comment, CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(eventId, consumer, cancellationToken))
        {
            return;
        }

        var actor = by ?? WorkflowActor;
        using var system = SystemActor.Enter(actor);
        using var scope = dataScope.IgnoreDataScope("Workflow answer for a sales invoice (message consumer without a user)");
        var invoice = await invoices.GetBySubmissionAsync(submissionId, cancellationToken);
        string? refusal = approved ? null : string.IsNullOrWhiteSpace(comment) ? "Rejected in the approval workflow." : comment.Trim();
        if (invoice is { Status: SalesInvoiceStatuses.PendingApproval } && invoice.Id == invoiceId && approved)
        {
            try
            {
                await PostApprovedAsync(eventId, consumer, invoice, actor, cancellationToken);
                return;
            }
            catch (DomainException ex)
            {
                // Approved but no longer postable (period closed, GST changed): the cashier sees the reason on the draft.
                logger.LogWarning("Approved sales invoice {InvoiceId} could not be posted: {Code}.", invoiceId, ex.Code);
                invoices.ClearChanges();
                refusal = $"Approved, but the posting was refused: {ex.Message}";
                invoice = await invoices.GetBySubmissionAsync(submissionId, cancellationToken);
            }
        }

        var returning = refusal is not null && invoice is { Status: SalesInvoiceStatuses.PendingApproval } && invoice.Id == invoiceId;
        if (returning)
        {
            // Back to Draft: the holds taken without expiry at submit expire again like any draft's (renewed on the next save); pieces of order
            // lines stay held without expiry (C9b).
            var pieceIds = invoice!.Lines.Where(l => l.PieceId is not null && l.OrderLineId is null).Select(l => l.PieceId!.Value).Distinct().ToList();
            if (pieceIds.Count > 0)
            {
                await stock.ReserveAsync(invoice.OrganizationId, SalesInvoicePricing.LockOwnerType, invoice.Id, pieceIds, cancellationToken, expires: true);
            }
        }

        await using var transaction = await invoices.BeginTransactionAsync(cancellationToken);
        await invoices.LockAsync(invoiceId, cancellationToken);
        if (returning && invoice is not null && refusal is not null)
        {
            invoice.ReturnToDraft(refusal);
            await audit.RecordAsync(SalesInvoicePosting.Entry("sales.invoice.rejected", invoice) with { UserId = actor, OrganizationId = invoice.OrganizationId },
                cancellationToken);
        }

        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Inventory issued the pieces (<c>StockSaleRecordedV1</c>) or refused the issue (<c>StockSaleRefusedV1</c>).</summary>
    public async Task StockAsync(Guid eventId, string consumer, Guid invoiceId, Func<SalesInvoice, bool> apply, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(apply);
        if (await processedEvents.HasBeenProcessedAsync(eventId, consumer, cancellationToken))
        {
            return;
        }

        using var system = SystemActor.Enter(InventoryActor);
        using var scope = dataScope.IgnoreDataScope("Inventory answer for a sales invoice (message consumer without a user)");
        await using var transaction = await invoices.BeginTransactionAsync(cancellationToken);
        await invoices.LockAsync(invoiceId, cancellationToken);
        if (await invoices.GetAnyScopeAsync(invoiceId, cancellationToken) is { } invoice && apply(invoice))
        {
            await audit.RecordAsync(SalesAudit.Entry("sales.invoice.stock-answered", $"Sales invoice {invoice.Number}: stock {invoice.StockStatus}.", invoice.Id, null,
                new Dictionary<string, object?>
                {
                    ["stockStatus"] = invoice.StockStatus,
                    ["stockDocumentNumber"] = invoice.StockDocumentNumber,
                    ["stockMessage"] = invoice.StockMessage,
                }, SalesInvoiceService.EntityType) with { UserId = InventoryActor, OrganizationId = invoice.OrganizationId }, cancellationToken);
        }

        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Posts an approved invoice at its stored rates (SI-P5): period of its date open, same GST, C10a controls again (KYC, cash, credit – a
    /// refusal returns it to <c>Draft</c>), number, outbox – one transaction.
    /// </summary>
    private async Task PostApprovedAsync(Guid eventId, string consumer, SalesInvoice invoice, string actor, CancellationToken cancellationToken)
    {
        var year = await years.ForDateAsync(invoice.OrganizationId, invoice.InvoiceDate, cancellationToken)
            ?? throw new DomainException(SalesErrors.PeriodNotFound, $"No financial year covers {SalesFormat.Date(invoice.InvoiceDate)}.");
        SalesInvoicePosting.RequireOpen(year, invoice.InvoiceDate);
        await pricing.RequireSamePricingAsync(invoice, cancellationToken);
        var companySettings = await settings.GetAsync(invoice.OrganizationId, cancellationToken);
        var unit = await units.GetAsync(invoice.OrganizationUnitId, cancellationToken)
            ?? throw new DomainException(SalesErrors.UnitInvalid, "The invoice's branch is unknown.");
        var customer = new InvoiceCustomer(
            new CustomerSnapshot(invoice.CustomerId, invoice.CustomerName, invoice.CustomerCode, invoice.CustomerGstin, invoice.CustomerStateCode, invoice.CustomerRegistrationType),
            invoice.IsWalkIn, invoice.WalkInName, invoice.WalkInMobile);
        var party = invoice.IsWalkIn ? null : await parties.GetAsync(invoice.OrganizationId, invoice.CustomerId, cancellationToken);
        var outcome = await controls.CheckAsync(invoice.OrganizationId, companySettings, customer, party, invoice.InvoiceDate, invoice.Total,
            SalesInvoicePosting.StoredTenders(invoice), invoice.Id, invoice.DraftRef, actor, cancellationToken, approved: true);
        await using var transaction = await invoices.BeginTransactionAsync(cancellationToken);
        await invoices.LockAsync(invoice.Id, cancellationToken);
        await posting.PostAsync(invoice, unit, year, companySettings.InvoiceFormat, customer, actor, clock.GetUtcNow(), cancellationToken, creditWarning: outcome.CreditWarning);
        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}

/// <summary>Inventory issued the pieces of a posted invoice: stock document number and the cost per line.</summary>
public static class SalesStockSaleRecordedHandler
{
    public const string ConsumerName = "sales.stock-sale-recorded";

    public static Task Handle(StockSaleRecordedV1 recorded, SalesInvoiceAnswers answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recorded);
        if (recorded.SourceModule != SalesInvoicePosting.SourceModule)
        {
            return Task.CompletedTask;
        }

        var costs = recorded.Lines.GroupBy(l => l.SourceLineId).ToDictionary(g => g.Key, g => g.Sum(l => l.CostValue));
        return answers.StockAsync(recorded.EventId, ConsumerName, recorded.SourceDocumentId, invoice => invoice.StockIssued(recorded.StockDocumentNumber, costs), cancellationToken);
    }
}

/// <summary>Inventory refused the issue (a piece no longer reserved for the invoice): <i>Retry stock</i>.</summary>
public static class SalesStockSaleRefusedHandler
{
    public const string ConsumerName = "sales.stock-sale-refused";

    public static Task Handle(StockSaleRefusedV1 refused, SalesInvoiceAnswers answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(refused);
        return refused.SourceModule != SalesInvoicePosting.SourceModule
            ? Task.CompletedTask
            : answers.StockAsync(refused.EventId, ConsumerName, refused.SourceDocumentId, invoice => invoice.StockRefused(refused.ReasonCode, refused.Message), cancellationToken);
    }
}
