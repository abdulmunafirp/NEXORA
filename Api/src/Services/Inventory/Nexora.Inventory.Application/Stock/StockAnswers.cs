using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents.Accounting;
using Nexora.Inventory.Domain.Stock;

namespace Nexora.Inventory.Application.Stock;

/// <summary>
/// Workflow answers for adjustments and melts (Phase4_C4_Task_Plan.md §2.3, W11 / W12): an approval posts the document as the
/// approver (or <c>system:workflow</c>); when a line no longer holds at that moment (piece sold, lot short, no financial year) the
/// document becomes Rejected with the reason instead. A rejection sets Rejected. Idempotent (inbox); a document that is no longer
/// Submitted is left as it is. A dependency outage is thrown so the message is retried.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class StockApprovalAnswers(
    StockPostingCore core, IAuditPublisher audit, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork, IDataScope dataScope, ILogger<StockApprovalAnswers> logger)
{
    public const string WorkflowActor = "system:workflow";

    public async Task ApplyAsync(Guid eventId, string consumer, Guid submissionId, bool approved, string? by, string? comment, DateTimeOffset at, CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(eventId, consumer, cancellationToken))
        {
            return;
        }

        var actor = by ?? WorkflowActor;
        using var system = SystemActor.Enter(actor);
        using var scope = dataScope.IgnoreDataScope("Workflow answer for a stock document (message consumer without a user)");
        var document = await core.Stock.FindBySubmissionAsync(submissionId, cancellationToken);
        if (document is null || document.Status != StockDocumentStatuses.Submitted)
        {
            processedEvents.MarkProcessed(eventId, consumer);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return;
        }

        if (!approved)
        {
            await RejectAsync(document, string.IsNullOrWhiteSpace(comment) ? "Rejected in the approval workflow." : comment.Trim(), by, at, eventId, consumer, cancellationToken);
            return;
        }

        try
        {
            document.Approve(actor, at);
            await core.PostAsync(document, StockDocumentStatuses.Posted, actor, $"inventory.{StockDocumentService.Noun(document.DocumentType)}.posted", cancellationToken, _ =>
            {
                processedEvents.MarkProcessed(eventId, consumer);
                return Task.CompletedTask;
            });
        }
        catch (DomainException ex)
        {
            // W12: the stock changed while the document waited; it is rejected with the reason, nothing else changes.
            logger.LogWarning("Approved stock document {DocumentId} could not be posted: {Code}.", document.Id, ex.Code);
            core.Stock.ClearChanges();
            var current = await core.Stock.FindBySubmissionAsync(submissionId, cancellationToken);
            if (current is null || current.Status != StockDocumentStatuses.Submitted)
            {
                processedEvents.MarkProcessed(eventId, consumer);
                await unitOfWork.SaveChangesAsync(cancellationToken);
                return;
            }

            // W12: whatever rule the changed stock now breaks, the reason is stock.line_changed with the rule's message; a missing
            // financial year keeps its own code (nothing in the stock changed).
            var code = ex.Code == StockErrors.PeriodNotFound ? ex.Code : StockErrors.LineChanged;
            await RejectAsync(current, $"{code}: {ex.Message}", actor, at, eventId, consumer, cancellationToken);
        }
    }

    private async Task RejectAsync(StockDocument document, string reason, string? by, DateTimeOffset at, Guid eventId, string consumer, CancellationToken cancellationToken)
    {
        document.Reject(reason, by ?? WorkflowActor, at);
        await audit.RecordAsync(StockAudit.Document($"inventory.{StockDocumentService.Noun(document.DocumentType)}.rejected", document, null)
            with { UserId = by ?? WorkflowActor, OrganizationId = document.OrganizationId }, cancellationToken);
        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>
/// Accounting Engine answers to <c>STOCK_ADJUSTMENT_POSTED</c> / <c>METAL_LOSS_POSTED</c>: the document's accounting status becomes
/// Posted (journal id and number) or Failed (reason; the Engine's posting exception is reprocessed there and answers again).
/// Answers for events Inventory did not publish are ignored.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class StockAccountingAnswers(IStockRepository stock, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork, IDataScope dataScope, TimeProvider clock)
{
    public async Task ApplyAsync(Guid eventId, string consumer, Guid sourceEventId, Action<StockAccountingEvent, DateTimeOffset> apply, CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(eventId, consumer, cancellationToken))
        {
            return;
        }

        using var scope = dataScope.IgnoreDataScope("Accounting Engine answer for a stock document (message consumer without a user)");
        if (await stock.GetAccountingEventAsync(sourceEventId, cancellationToken) is { } accounting)
        {
            apply(accounting, clock.GetUtcNow());
            var events = await stock.DocumentAccountingEventsAsync(accounting.DocumentId, cancellationToken);
            if (await stock.GetDocumentAsync(accounting.OrganizationId, accounting.DocumentId, anyScope: true, cancellationToken) is { } document)
            {
                document.SetAccountingStatus(events.Any(e => e.Status == StockAccountingStatuses.Failed) ? StockAccountingStatuses.Failed
                    : events.All(e => e.Status == StockAccountingStatuses.Posted) ? StockAccountingStatuses.Posted
                    : StockAccountingStatuses.Pending);
            }
        }

        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

public static class StockAccountingPostingCompletedHandler
{
    public const string ConsumerName = "inventory.accounting-posting-completed";

    public static Task Handle(AccountingPostingCompletedV1 completed, StockAccountingAnswers answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(completed);
        return answers.ApplyAsync(completed.EventId, ConsumerName, completed.SourceEventId, (e, at) => e.Completed(completed.JournalId, completed.JournalNumber, at), cancellationToken);
    }
}

public static class StockAccountingPostingFailedHandler
{
    public const string ConsumerName = "inventory.accounting-posting-failed";

    public static Task Handle(AccountingPostingFailedV1 failed, StockAccountingAnswers answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(failed);
        return answers.ApplyAsync(failed.EventId, ConsumerName, failed.SourceEventId, (e, at) => e.Failed(failed.ReasonCode, failed.Message, at), cancellationToken);
    }
}
