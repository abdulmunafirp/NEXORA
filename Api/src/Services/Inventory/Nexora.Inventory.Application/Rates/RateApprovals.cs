using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.Contracts.IntegrationEvents.Workflow;
using Nexora.Inventory.Application.Stock;
using Nexora.Inventory.Domain.Rates;

namespace Nexora.Inventory.Application.Rates;

/// <summary>
/// Workflow answers for board-rate entries (BoardRates.md §1.1 step 4): the pending rows of the entry become Active (events,
/// audit with the approver, cache removed) or Rejected. Idempotent (inbox); rows already decided are left as they are. A
/// late approval still activates the rows; they serve only their own rate date.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class RateApprovalAnswers(
    IRateRepository rates, IMasterRepository masters, IRateCache cache, IIntegrationEventPublisher publisher, IAuditPublisher audit, IProcessedEventStore processedEvents,
    IUnitOfWork unitOfWork)
{
    /// <summary>Audit user of an automatic approval (as the Accounting Engine records Workflow decisions).</summary>
    public const string WorkflowActor = "system:workflow";

    public async Task ApplyAsync(Guid eventId, string consumer, Guid entryId, Guid submissionId, bool approved, string? by, DateTimeOffset at, CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(eventId, consumer, cancellationToken))
        {
            return;
        }

        var rows = (await rates.ListEntryAsync(entryId, cancellationToken)).Where(r => r.ApprovalSubmissionId == submissionId).ToList();
        var decided = rows.Where(r => r.Decide(approved, by, at)).ToList();
        if (decided.Count > 0)
        {
            var organizationId = decided[0].OrganizationId;
            var purities = (await masters.ListPuritiesAsync(organizationId, cancellationToken)).ToDictionary(p => p.Id);
            if (approved)
            {
                await RateActivation.PublishAsync(publisher, organizationId, decided, purities);
            }

            var action = approved ? "inventory.rate.approved" : "inventory.rate.rejected";
            var summary = $"Board rates of {InventoryFormat.Date(decided[0].RateDate)} {(approved ? "approved" : "rejected")} ({decided.Count} rows).";
            // A message handler has no request user or organisation: the decision is recorded for the deciding user (the
            // Workflow itself for an automatic approval) in the entry's company.
            var entry = RateActivation.Audit(action, summary, entryId, decided, purities) with { UserId = by ?? WorkflowActor, OrganizationId = organizationId };
            await audit.RecordAsync(entry, cancellationToken);
        }

        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        if (approved && decided.Count > 0)
        {
            await RateActivation.ForgetAsync(cache, decided[0].OrganizationId, decided[0].RateDate, cancellationToken);
        }
    }
}

/// <summary>
/// <c>ApprovalCompletedV1</c> of Inventory's types: <c>inventory.board-rate</c> pending rows → Active; <c>inventory.adjustment</c> /
/// <c>inventory.melt</c> → the document posts (one handler per message type: Wolverine combines handlers of one message).
/// </summary>
public static class BoardRateApprovalCompletedHandler
{
    public const string ConsumerName = "inventory.approval-completed";

    public static Task Handle(ApprovalCompletedV1 completed, RateApprovalAnswers answers, StockApprovalAnswers stock, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(completed);
        // approved_by holds the last approver (varchar(100)); an automatic approval records no user.
        var by = completed.ApprovedBy.Count > 0 ? completed.ApprovedBy[^1].ToString() : null;
        if (InventoryApprovalTypes.IsStockType(completed.TransactionType))
        {
            return stock.ApplyAsync(completed.EventId, ConsumerName, completed.SubmissionId, approved: true, by, null, completed.OccurredAt, cancellationToken);
        }

        return !InventoryApprovalTypes.IsBoardRate(completed.TransactionType)
            ? Task.CompletedTask
            : answers.ApplyAsync(completed.EventId, ConsumerName, completed.TransactionId, completed.SubmissionId, approved: true, by, completed.OccurredAt, cancellationToken);
    }
}

/// <summary><c>ApprovalRejectedV1</c> of Inventory's types: board-rate rows → Rejected; adjustment / melt documents → Rejected.</summary>
public static class BoardRateApprovalRejectedHandler
{
    public const string ConsumerName = "inventory.approval-rejected";

    public static Task Handle(ApprovalRejectedV1 rejected, RateApprovalAnswers answers, StockApprovalAnswers stock, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rejected);
        if (InventoryApprovalTypes.IsStockType(rejected.TransactionType))
        {
            return stock.ApplyAsync(rejected.EventId, ConsumerName, rejected.SubmissionId, approved: false, rejected.RejectedBy?.ToString(), rejected.Comment, rejected.OccurredAt,
                cancellationToken);
        }

        return !InventoryApprovalTypes.IsBoardRate(rejected.TransactionType)
            ? Task.CompletedTask
            : answers.ApplyAsync(rejected.EventId, ConsumerName, rejected.TransactionId, rejected.SubmissionId, approved: false, rejected.RejectedBy?.ToString(), rejected.OccurredAt, cancellationToken);
    }
}
