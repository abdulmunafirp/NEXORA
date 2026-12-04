using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.Contracts.IntegrationEvents.Workflow;
using Nexora.Workflow.Domain.Approvals;

namespace Nexora.Workflow.Application.Approvals;

/// <summary>
/// Rule selection (ApprovalWorkflow.md §1.2 step 2): active rules of the company and type, matching branch (the request's
/// unit or an ancestor) and amount; the deepest branch wins, then the lowest priority, then the oldest rule.
/// </summary>
public static class RuleSelection
{
    public static ApprovalRule? Select(IEnumerable<ApprovalRule> rules, string transactionType, IReadOnlyList<Guid> unitPath, decimal amount) =>
        rules.Where(r => r.Matches(transactionType, unitPath, amount))
            .OrderByDescending(r => Depth(r, unitPath))
            .ThenBy(r => r.Priority)
            .ThenBy(r => r.CreatedAt)
            .ThenBy(r => r.Id)
            .FirstOrDefault();

    // Company-wide rules have depth -1; a branch rule's depth is its position in the request's path.
    private static int Depth(ApprovalRule rule, IReadOnlyList<Guid> unitPath) =>
        rule.OrganizationUnitId is { } unitId ? unitPath.ToList().IndexOf(unitId) : -1;
}

/// <summary>
/// <c>ApprovalRequestedV1</c> (idempotent on the submission): unknown type → rejected; a rule → Pending instance and
/// <c>ApprovalStartedV1</c>; no rule → AutoApproved instance and <c>ApprovalCompletedV1</c>, or <c>ApprovalRejectedV1</c>
/// (<c>workflow.no_rule</c>) when the request says approval is required. A duplicate request repeats the stored answer.
/// Messages have no user: the data scope is switched off for this handler.
/// </summary>
public sealed partial class ApprovalRequestedHandler(
    IApprovalRuleRepository rules,
    IApprovalInstanceRepository instances,
    IDataScope dataScope,
    IIntegrationEventPublisher publisher,
    IAuditPublisher audit,
    IUnitOfWork unitOfWork,
    IOptions<WorkflowOptions> options,
    TimeProvider timeProvider,
    ILogger<ApprovalRequestedHandler> logger)
{
    public async Task Handle(ApprovalRequestedV1 request, CancellationToken cancellationToken)
    {
        using var system = dataScope.IgnoreDataScope("Workflow handles an approval request (message without a user)");
        if (request.OrganizationId is not { } organizationId)
        {
            LogInvalid(logger, request.SubmissionId, "no organisation");
            return;
        }

        if (await instances.FindBySubmissionAsync(request.SubmissionId, cancellationToken) is { } existing)
        {
            await ApprovalAnswers.PublishAsync(publisher, existing);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return;
        }

        if (!options.Value.TransactionTypes.ContainsKey(request.TransactionType))
        {
            LogInvalid(logger, request.SubmissionId, $"unknown transaction type '{request.TransactionType}'");
            await publisher.PublishAsync(ApprovalAnswers.Rejected(request, "The transaction type is not registered in the Workflow service.", WorkflowErrors.UnknownType));
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return;
        }

        await StartAsync(request, organizationId, cancellationToken);
    }

    private async Task StartAsync(ApprovalRequestedV1 request, Guid organizationId, CancellationToken cancellationToken)
    {
        var facts = new ApprovalRequest(request.SubmissionId, request.TransactionType, request.TransactionId, organizationId, request.UnitId, request.Amount, request.CurrencyCode,
            request.InitiatorUserId, new InstanceSummary(request.Summary.Reference, request.Summary.Date, request.Summary.Description, request.Summary.LineCount));
        var path = request.UnitPath.Count > 0 ? request.UnitPath : [request.UnitId];
        var rule = RuleSelection.Select(await rules.ListActiveAsync(organizationId, request.TransactionType, cancellationToken), request.TransactionType, path, request.Amount);
        if (rule is null && request.ApprovalRequiredWithoutRule)
        {
            await publisher.PublishAsync(ApprovalAnswers.Rejected(request, "No approval rule applies – contact your administrator.", WorkflowErrors.NoRule));
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return;
        }

        var instance = rule is null ? ApprovalInstance.AutoApprove(facts, timeProvider.GetUtcNow()) : ApprovalInstance.Start(facts, rule);
        instances.Add(instance);
        await ApprovalAnswers.PublishAsync(publisher, instance);
        await audit.RecordAsync(ApprovalAudit.Entry(instance, rule is null ? "workflow.approval.auto-approved" : "workflow.approval.started",
            rule is null ? $"{request.Summary.Reference} approved automatically (no approval rule applies)." : $"{request.Summary.Reference} waits for approval by rule '{rule.Name}' ({instance.LevelCount} level(s)).",
            request.UserId), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Approval request {SubmissionId} rejected: {Reason}.")]
    private static partial void LogInvalid(ILogger logger, Guid submissionId, string reason);
}

/// <summary><c>ApprovalWithdrawnV1</c>: a pending instance becomes Withdrawn; any other status stays (logged).</summary>
public sealed partial class ApprovalWithdrawnHandler(
    IApprovalInstanceRepository instances,
    IDataScope dataScope,
    IProcessedEventStore processedEvents,
    IAuditPublisher audit,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<ApprovalWithdrawnHandler> logger)
{
    public const string ConsumerName = "workflow.approval-withdrawn";

    public async Task Handle(ApprovalWithdrawnV1 withdrawn, CancellationToken cancellationToken)
    {
        using var system = dataScope.IgnoreDataScope("Workflow handles a withdrawal (message without a user)");
        if (await processedEvents.HasBeenProcessedAsync(withdrawn.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        var instance = await instances.FindBySubmissionAsync(withdrawn.SubmissionId, cancellationToken);
        if (instance is not null && instance.Withdraw(timeProvider.GetUtcNow()))
        {
            await audit.RecordAsync(ApprovalAudit.Entry(instance, "workflow.approval.withdrawn", $"{instance.Summary.Reference} withdrawn by the initiator.", withdrawn.WithdrawnBy.ToString()), cancellationToken);
        }
        else
        {
            LogNotPending(logger, withdrawn.SubmissionId, instance?.Status);
        }

        processedEvents.MarkProcessed(withdrawn.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Withdrawal of submission {SubmissionId} ignored (approval status {Status}).")]
    private static partial void LogNotPending(ILogger logger, Guid submissionId, string? status);
}

/// <summary>The answer events of an instance (published with their own type so routing follows the event type).</summary>
public static class ApprovalAnswers
{
    /// <summary>Publishes the answer matching the instance's status (also repeated for a duplicate request).</summary>
    public static async Task PublishAsync(IIntegrationEventPublisher publisher, ApprovalInstance instance)
    {
        switch (instance.Status)
        {
            case ApprovalStatuses.AutoApproved or ApprovalStatuses.Approved:
                await publisher.PublishAsync(Completed(instance));
                break;
            case ApprovalStatuses.Rejected:
                var last = instance.Steps.OrderBy(s => s.Level).LastOrDefault();
                await publisher.PublishAsync(Rejected(instance, last?.DecidedByUserId ?? Guid.Empty, last?.Comment ?? string.Empty));
                break;
            case ApprovalStatuses.Pending:
                await publisher.PublishAsync(Started(instance));
                // Phase 3 C7 (E-C7-1): the waiting level for the Notification service (idempotent there per instance and level).
                await publisher.PublishAsync(LevelOpened(instance));
                break;
            default:
                // Withdrawn: the business service already moved on; nothing to repeat.
                break;
        }
    }

    public static ApprovalStartedV1 Started(ApprovalInstance instance) =>
        new(instance.SubmissionId, instance.TransactionType, instance.TransactionId, instance.Id, instance.RuleId!.Value, instance.LevelCount) { OrganizationId = instance.OrganizationId };

    public static ApprovalCompletedV1 Completed(ApprovalInstance instance) =>
        new(instance.SubmissionId, instance.TransactionType, instance.TransactionId, instance.Id, instance.Status == ApprovalStatuses.AutoApproved,
            instance.RequireIndependentApprover, instance.Approvers())
        {
            OrganizationId = instance.OrganizationId, InitiatorUserId = instance.InitiatorUserId, Reference = instance.Summary.Reference,
        };

    public static ApprovalRejectedV1 Rejected(ApprovalRequestedV1 request, string comment, string reasonCode) =>
        new(request.SubmissionId, request.TransactionType, request.TransactionId, null, null, comment, reasonCode)
        {
            OrganizationId = request.OrganizationId, InitiatorUserId = request.InitiatorUserId, Reference = request.Summary.Reference,
        };

    public static ApprovalRejectedV1 Rejected(ApprovalInstance instance, Guid rejectedBy, string comment) =>
        new(instance.SubmissionId, instance.TransactionType, instance.TransactionId, instance.Id, rejectedBy, comment, WorkflowErrors.Rejected)
        {
            OrganizationId = instance.OrganizationId, InitiatorUserId = instance.InitiatorUserId, Reference = instance.Summary.Reference,
        };

    /// <summary>
    /// Phase 3 C7 (E-C7-1): the level now waiting for a decision. Excluded from notification: the submitter always
    /// (segregation of duties, P3-Q14) and, under the independence rule, every user who decided an earlier level.
    /// </summary>
    public static ApprovalLevelOpenedV1 LevelOpened(ApprovalInstance instance)
    {
        var level = instance.PendingLevel ?? throw new InvalidOperationException("Only a pending approval has an open level.");
        var excluded = new List<Guid> { instance.InitiatorUserId };
        if (instance.RequireIndependentApprover)
        {
            excluded.AddRange(instance.Steps.Select(s => s.DecidedByUserId).Where(id => !excluded.Contains(id)).Distinct());
        }

        return new ApprovalLevelOpenedV1(instance.SubmissionId, instance.Id, instance.TransactionType, instance.TransactionId, level.Level, instance.LevelCount,
            level.ApproverRoleId, level.ApproverRoleName, instance.OrganizationUnitId, instance.InitiatorUserId, instance.Summary.Reference, instance.Summary.Date,
            instance.Amount, instance.CurrencyCode, excluded) { OrganizationId = instance.OrganizationId };
    }
}

/// <summary>Audit records of approvals (category Transaction, ApprovalWorkflow.md §1.3 step 5).</summary>
public static class ApprovalAudit
{
    public static AuditEntry Entry(ApprovalInstance instance, string action, string summary, string? userId, IReadOnlyDictionary<string, object?>? values = null) => new()
    {
        Category = AuditCategories.Transaction,
        Action = action,
        Summary = summary,
        EntityType = "ApprovalInstance",
        EntityId = instance.Id.ToString(),
        NewValues = values ?? new Dictionary<string, object?>
        {
            ["status"] = instance.Status,
            ["transactionType"] = instance.TransactionType,
            ["transactionId"] = instance.TransactionId,
            ["level"] = instance.CurrentLevel,
        },
        UserId = userId,
        OrganizationId = instance.OrganizationId,
    };
}