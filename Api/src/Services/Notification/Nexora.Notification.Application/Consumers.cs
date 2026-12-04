using System.Globalization;
using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents;
using Nexora.Contracts.IntegrationEvents.Accounting;
using Nexora.Contracts.IntegrationEvents.Notifications;
using Nexora.Contracts.IntegrationEvents.Workflow;

namespace Nexora.Notification.Application;

/// <summary>
/// Shared frame of the consumers (Notifications.md §1.5): a message already handled by the consumer is skipped; the
/// notifications are created and the message marked processed in one transaction. Recipient lookups that fail (User
/// Administration unavailable, contacts not projected yet) throw, so the message is retried – nothing lost, nothing sent twice.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class NotificationConsumer(NotificationDispatcher dispatcher, IUserDirectory directory, INotificationStore store, IProcessedEventStore processed, IUnitOfWork unitOfWork)
{
    public IUserDirectory Directory => directory;

    public INotificationStore Store => store;

    public NotificationDispatcher Dispatcher => dispatcher;

    public async Task RunAsync(IIntegrationEvent message, string consumer, Func<Task> apply, CancellationToken cancellationToken)
    {
        if (await processed.HasBeenProcessedAsync(message.EventId, consumer, cancellationToken))
        {
            return;
        }

        await apply();
        processed.MarkProcessed(message.EventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Display name of a user from the contacts projection (empty when unknown).</summary>
    public async Task<string> NameOfAsync(Guid userId, CancellationToken cancellationToken) =>
        (await store.FindContactsAsync([userId], cancellationToken)).TryGetValue(userId, out var contact) ? contact.DisplayName : string.Empty;

    public static string Amount(decimal amount, string currency) => $"{amount.ToString("N2", CultureInfo.InvariantCulture)} {currency}".Trim();
}

/// <summary>E-C7-1: an approval level waits – its role holders are notified, the excluded users (submitter, earlier deciders) are not.</summary>
public sealed partial class ApprovalLevelOpenedHandler(NotificationConsumer consumer, ITransactionTypeCatalog types, ILogger<ApprovalLevelOpenedHandler> logger)
{
    public const string ConsumerName = "notification.approval-level-opened";

    public Task Handle(ApprovalLevelOpenedV1 opened, CancellationToken cancellationToken) =>
        consumer.RunAsync(opened, ConsumerName, async () =>
        {
            if (opened.OrganizationId is not { } companyId)
            {
                LogNoCompany(logger, opened.SubmissionId);
                return;
            }

            var holders = await consumer.Directory.RoleHoldersAsync(companyId, opened.ApproverRoleId, cancellationToken);
            var recipients = holders.Except(opened.ExcludedUserIds).ToList();
            var (name, _) = types.Describe(opened.TransactionType);
            var model = new Dictionary<string, string>
            {
                ["reference"] = opened.Reference,
                ["transactionType"] = name,
                ["date"] = opened.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["amount"] = NotificationConsumer.Amount(opened.Amount, opened.CurrencyCode),
                ["level"] = opened.Level.ToString(CultureInfo.InvariantCulture),
                ["levelCount"] = opened.LevelCount.ToString(CultureInfo.InvariantCulture),
                ["roleName"] = opened.ApproverRoleName,
                ["submitterName"] = await consumer.NameOfAsync(opened.InitiatorUserId, cancellationToken),
            };
            await consumer.Dispatcher.DispatchAsync(
                new DispatchRequest(NotificationTypeCodes.ApprovalRequested, companyId, recipients, model, null, $"approval-level:{opened.InstanceId}:{opened.Level}"), cancellationToken);
        }, cancellationToken);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Approval level of submission {SubmissionId} has no company; nobody notified.")]
    private static partial void LogNoCompany(ILogger logger, Guid submissionId);
}

/// <summary>Approval completed: the submitter is notified, except for automatic approvals (N7) and events without a submitter (before C7).</summary>
public sealed partial class ApprovalCompletedHandler(NotificationConsumer consumer, ITransactionTypeCatalog types, ILogger<ApprovalCompletedHandler> logger)
{
    public const string ConsumerName = "notification.approval-completed";

    public Task Handle(ApprovalCompletedV1 completed, CancellationToken cancellationToken) =>
        consumer.RunAsync(completed, ConsumerName, async () =>
        {
            if (completed.AutoApproved || completed.InitiatorUserId is not { } submitter || completed.OrganizationId is not { } companyId)
            {
                LogSkipped(logger, completed.SubmissionId, completed.AutoApproved);
                return;
            }

            var (name, link) = types.Describe(completed.TransactionType);
            var model = new Dictionary<string, string> { ["reference"] = completed.Reference ?? string.Empty, ["transactionType"] = name };
            await consumer.Dispatcher.DispatchAsync(
                new DispatchRequest(NotificationTypeCodes.ApprovalCompleted, companyId, [submitter], model, link, $"approval-completed:{completed.SubmissionId}"), cancellationToken);
        }, cancellationToken);

    [LoggerMessage(Level = LogLevel.Information, Message = "Approval completion of submission {SubmissionId} not notified (auto-approved {AutoApproved}, or no submitter / company in the event).")]
    private static partial void LogSkipped(ILogger logger, Guid submissionId, bool autoApproved);
}

/// <summary>Approval rejected: the submitter is notified with the comment, unless they rejected it themselves.</summary>
public sealed partial class ApprovalRejectedHandler(NotificationConsumer consumer, ITransactionTypeCatalog types, ILogger<ApprovalRejectedHandler> logger)
{
    public const string ConsumerName = "notification.approval-rejected";

    public Task Handle(ApprovalRejectedV1 rejected, CancellationToken cancellationToken) =>
        consumer.RunAsync(rejected, ConsumerName, async () =>
        {
            if (rejected.InitiatorUserId is not { } submitter || rejected.OrganizationId is not { } companyId || rejected.RejectedBy == submitter)
            {
                LogSkipped(logger, rejected.SubmissionId);
                return;
            }

            var (name, link) = types.Describe(rejected.TransactionType);
            var model = new Dictionary<string, string>
            {
                ["reference"] = rejected.Reference ?? string.Empty,
                ["transactionType"] = name,
                ["comment"] = rejected.Comment,
                ["rejectedBy"] = rejected.RejectedBy is { } by ? await consumer.NameOfAsync(by, cancellationToken) : "the approval workflow",
            };
            await consumer.Dispatcher.DispatchAsync(
                new DispatchRequest(NotificationTypeCodes.ApprovalRejected, companyId, [submitter], model, link, $"approval-rejected:{rejected.SubmissionId}"), cancellationToken);
        }, cancellationToken);

    [LoggerMessage(Level = LogLevel.Information, Message = "Rejection of submission {SubmissionId} not notified (no submitter / company in the event, or rejected by the submitter).")]
    private static partial void LogSkipped(ILogger logger, Guid submissionId);
}

/// <summary>A posting exception: holders of <c>accounts.posting-exception.view</c> are notified, bursts coalesced (N9); discards raise nothing.</summary>
public sealed partial class PostingFailedHandler(NotificationConsumer consumer, ILogger<PostingFailedHandler> logger)
{
    public const string ConsumerName = "notification.posting-failed";
    public const string ViewPermission = "accounts.posting-exception.view";
    public const string DiscardedReason = "discarded";

    public Task Handle(AccountingPostingFailedV1 failed, CancellationToken cancellationToken) =>
        consumer.RunAsync(failed, ConsumerName, async () =>
        {
            if (failed.ReasonCode == DiscardedReason || failed.OrganizationId is not { } companyId)
            {
                LogSkipped(logger, failed.SourceEventId, failed.ReasonCode);
                return;
            }

            var recipients = await consumer.Directory.PermissionHoldersAsync(companyId, ViewPermission, cancellationToken);
            var model = new Dictionary<string, string>
            {
                ["sourceDocument"] = failed.SourceDocumentId,
                ["reason"] = failed.ReasonCode,
                ["message"] = failed.Message,
            };
            await consumer.Dispatcher.DispatchAsync(
                new DispatchRequest(NotificationTypeCodes.PostingException, companyId, recipients, model, null, $"posting-failed:{failed.EventId}", Coalesce: true), cancellationToken);
        }, cancellationToken);

    [LoggerMessage(Level = LogLevel.Information, Message = "Posting failure of source event {SourceEventId} not notified (reason {Reason} or no company).")]
    private static partial void LogSkipped(ILogger logger, Guid sourceEventId, string reason);
}

/// <summary>
/// <c>NotificationRequestedV1</c> (Notifications.md §1.4): user ids or the holders of a permission in the request's
/// company. A malformed request (both or neither recipient form, unknown type or model keys) is a coding error and is
/// dead-lettered at once.
/// </summary>
public sealed class NotificationRequestedHandler(NotificationConsumer consumer)
{
    public const string ConsumerName = "notification.requested";

    public Task Handle(NotificationRequestedV1 request, CancellationToken cancellationToken) =>
        consumer.RunAsync(request, ConsumerName, async () =>
        {
            var byUsers = request.RecipientUserIds is { Count: > 0 };
            var byPermission = !string.IsNullOrWhiteSpace(request.RecipientPermission);
            if (byUsers == byPermission)
            {
                throw new DomainException("notification.recipients_invalid", "Exactly one of RecipientUserIds and RecipientPermission must be given.");
            }

            IReadOnlyCollection<Guid> recipients;
            if (byPermission)
            {
                var companyId = request.OrganizationId ?? throw new DomainException("notification.recipients_invalid", "A permission recipient needs the request's company (OrganizationId).");
                recipients = await consumer.Directory.PermissionHoldersAsync(companyId, request.RecipientPermission!.Trim(), cancellationToken);
            }
            else
            {
                recipients = request.RecipientUserIds;
            }

            await consumer.Dispatcher.DispatchAsync(
                new DispatchRequest(request.TypeCode, request.OrganizationId, recipients, request.Model ?? new Dictionary<string, string>(), request.Link, $"request:{request.EventId}"), cancellationToken);
        }, cancellationToken);
}
