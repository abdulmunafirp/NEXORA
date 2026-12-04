using Microsoft.Extensions.Logging;
using Nexora.AccountingEngine.Application.Organizations;
using Nexora.AccountingEngine.Domain.Journals;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.IntegrationEvents.Workflow;

namespace Nexora.AccountingEngine.Application.Journals;

/// <summary>Transaction type of journals in the Workflow service (ApprovalWorkflow.md §1.1).</summary>
public static class JournalApprovalTypes
{
    public const string Journal = "accounts.journal";
    public const string Receipt = "accounts.voucher.receipt";
    public const string Payment = "accounts.voucher.payment";
    public const string Contra = "accounts.voucher.contra";
    public const string Opening = "accounts.opening";

    /// <summary>The Workflow transaction type of a journal type (Phase2B_Overview.md §4.1).</summary>
    public static string For(string journalType) => journalType switch
    {
        JournalTypes.Receipt => Receipt,
        JournalTypes.Payment => Payment,
        JournalTypes.Contra => Contra,
        JournalTypes.Opening => Opening,
        _ => Journal,
    };

    /// <summary>True for every transaction type the engine submits (answers for other services' types are ignored).</summary>
    public static bool IsEngineType(string transactionType) =>
        transactionType is Journal or Receipt or Payment or Contra or Opening;

    public const string WorkflowActor = "system:workflow";
    public const string NotInitiator = "journal.not_initiator";
    public const string NotWithdrawable = "journal.not_withdrawable";
}

/// <summary>
/// The company's approval policy: whether a journal without a matching approval rule is rejected
/// (<c>accounts.journal.approval-required</c>, read at submit with the caller's token – Phase2A_Sprint8_Plan.md D-C7-1).
/// </summary>
public interface IApprovalPolicy
{
    /// <param name="organizationId">The company.</param>
    /// <param name="journalType">Journal type: vouchers read <c>accounts.voucher.approval-required</c>, others the journal setting.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <exception cref="DependencyUnavailableException">The Configuration service and its cache did not answer.</exception>
    Task<bool> ApprovalRequiredWithoutRuleAsync(Guid organizationId, string journalType, CancellationToken cancellationToken);
}

/// <summary>Builds the approval request of a submitted journal (JournalManagement.md §1.2 step 2).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class JournalApprovalRequests(AccountingOrganizationResolver organizations, IApprovalPolicy policy)
{
    public async Task<ApprovalRequestedV1> BuildAsync(Journal journal, Guid initiatorUserId, CancellationToken cancellationToken)
    {
        var path = await organizations.PathAsync(journal.OrganizationUnitId, cancellationToken);
        var required = await policy.ApprovalRequiredWithoutRuleAsync(journal.OrganizationId, journal.JournalType, cancellationToken);
        return new ApprovalRequestedV1(
            journal.SubmissionId!.Value,
            JournalApprovalTypes.For(journal.JournalType),
            journal.Id,
            journal.OrganizationUnitId,
            path,
            journal.BaseTotalDebit,
            journal.CurrencyCode,
            initiatorUserId,
            required,
            new ApprovalSummary(journal.DraftNumber, journal.JournalDate, journal.Narration, journal.Lines.Count))
        {
            OrganizationId = journal.OrganizationId,
            UserId = initiatorUserId.ToString(),
        };
    }
}

/// <summary>Withdraw a submission (initiator only): Submitted / Under approval → Draft, <c>ApprovalWithdrawnV1</c>.</summary>
public sealed record WithdrawJournal(Guid Id, uint RowVersion);

public static class WithdrawJournalHandler
{
    public static async Task<JournalDto> Handle(WithdrawJournal command, JournalWorkspace ws, IIntegrationEventPublisher publisher, JournalReader reader, CancellationToken cancellationToken)
    {
        var company = await ws.Guard.RequireActiveCompanyAsync(cancellationToken);
        var journal = await JournalRules.RequireAsync(ws.Repository, company.Id, command.Id, cancellationToken);
        if (journal.Status is not (JournalStatuses.Submitted or JournalStatuses.UnderApproval))
        {
            throw new ConflictException(JournalApprovalTypes.NotWithdrawable, $"Only journals waiting for approval can be withdrawn; this journal is {journal.Status}.");
        }

        if (ws.ActorId is not { } actor || journal.SubmittedByUserId != actor)
        {
            throw new ForbiddenAccessException("Only the user who submitted the journal can withdraw it.", JournalApprovalTypes.NotInitiator);
        }

        JournalRules.ExpectVersion(ws.Repository, journal, command.RowVersion);
        var submissionId = journal.SubmissionId!.Value;
        var change = journal.Withdraw(ws.Actor, ws.Now);
        ws.Repository.Add(change);
        await publisher.PublishAsync(new ApprovalWithdrawnV1(submissionId, journal.Id, actor) { OrganizationId = company.Id, UserId = ws.Actor });
        await ws.Audit.RecordAsync(JournalRules.Audit("accounts.journal.withdrawn", journal, $"Journal {journal.DraftNumber} withdrawn from approval.",
            new Dictionary<string, object?> { ["status"] = change.FromStatus }, new Dictionary<string, object?> { ["status"] = journal.Status }), cancellationToken);
        await ws.UnitOfWork.SaveChangesAsync(cancellationToken);
        return await reader.ReadAsync(journal, cancellationToken);
    }
}

/// <summary>
/// Applies the Workflow's answers (JournalManagement.md §1.2 step 3). Messages have no user, so the data scope is switched
/// off for the lookup by id. An answer is applied only while the journal still waits for that submission; a late answer
/// (after a withdraw, or a duplicate) is logged and ignored. Idempotent through the processed-event store.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed partial class JournalApprovalAnswers(
    IJournalRepository repository,
    IDataScope dataScope,
    IProcessedEventStore processedEvents,
    IAuditPublisher audit,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<JournalApprovalAnswers> logger)
{
    public async Task ApplyAsync(Guid eventId, string consumer, Guid journalId, Guid submissionId, Func<Journal, DateTimeOffset, Task> apply, CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(eventId, consumer, cancellationToken))
        {
            return;
        }

        using (dataScope.IgnoreDataScope("Workflow answer for a journal (message without a user)"))
        {
            var journal = await repository.FindAsync(journalId, cancellationToken);
            if (journal is not null && journal.AwaitsApproval(submissionId))
            {
                await apply(journal, timeProvider.GetUtcNow());
            }
            else
            {
                LogIgnored(logger, consumer, journalId, submissionId, journal?.Status);
            }

            processedEvents.MarkProcessed(eventId, consumer);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
    }

    public IJournalRepository Repository => repository;

    public async Task AuditAsync(Journal journal, string action, string summary, string fromStatus, IReadOnlyDictionary<string, object?>? extra = null)
    {
        var current = new Dictionary<string, object?> { ["status"] = journal.Status };
        foreach (var (key, value) in extra ?? new Dictionary<string, object?>())
        {
            current[key] = value;
        }

        await audit.RecordAsync(JournalRules.Audit(action, journal, summary, new Dictionary<string, object?> { ["status"] = fromStatus }, current)
            with { UserId = JournalApprovalTypes.WorkflowActor, OrganizationId = journal.OrganizationId }, CancellationToken.None);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Consumer}: answer for journal {JournalId} / submission {SubmissionId} ignored (journal status {Status}; withdrawn, resubmitted or already answered).")]
    private static partial void LogIgnored(ILogger logger, string consumer, Guid journalId, Guid submissionId, string? status);
}

/// <summary><c>ApprovalStartedV1</c>: Submitted → Under approval.</summary>
public static class ApprovalStartedHandler
{
    public const string ConsumerName = "engine.approval-started";

    public static Task Handle(ApprovalStartedV1 started, JournalApprovalAnswers answers, CancellationToken cancellationToken) =>
        !JournalApprovalTypes.IsEngineType(started.TransactionType) ? Task.CompletedTask : answers.ApplyAsync(started.EventId, ConsumerName, started.TransactionId, started.SubmissionId,
            async (journal, at) =>
            {
                if (journal.Status != JournalStatuses.Submitted)
                {
                    return;
                }

                answers.Repository.Add(journal.StartApproval(started.InstanceId, started.LevelCount, JournalApprovalTypes.WorkflowActor, at));
                await answers.AuditAsync(journal, "accounts.journal.under-approval", $"Journal {journal.DraftNumber} waits for approval ({started.LevelCount} level(s)).",
                    JournalStatuses.Submitted, new Dictionary<string, object?> { ["approvalInstanceId"] = started.InstanceId });
            }, cancellationToken);
}

/// <summary><c>ApprovalCompletedV1</c>: Submitted / Under approval → Approved (also auto-approval).</summary>
public static class ApprovalCompletedHandler
{
    public const string ConsumerName = "engine.approval-completed";

    public static Task Handle(ApprovalCompletedV1 completed, JournalApprovalAnswers answers, CancellationToken cancellationToken) =>
        !JournalApprovalTypes.IsEngineType(completed.TransactionType) ? Task.CompletedTask : answers.ApplyAsync(completed.EventId, ConsumerName, completed.TransactionId, completed.SubmissionId,
            async (journal, at) =>
            {
                var from = journal.Status;
                answers.Repository.Add(journal.Approve(completed.InstanceId, completed.ApprovedBy, completed.RequireIndependentApprover, JournalApprovalTypes.WorkflowActor, at));
                var summary = completed.AutoApproved
                    ? $"Journal {journal.DraftNumber} approved automatically (no approval rule applies)."
                    : $"Journal {journal.DraftNumber} approved ({completed.ApprovedBy.Count} level(s)).";
                await answers.AuditAsync(journal, "accounts.journal.approved", summary, from,
                    new Dictionary<string, object?> { ["autoApproved"] = completed.AutoApproved, ["approvedBy"] = completed.ApprovedBy });
            }, cancellationToken);
}

/// <summary><c>ApprovalRejectedV1</c>: Submitted / Under approval → Rejected with the comment.</summary>
public static class ApprovalRejectedHandler
{
    public const string ConsumerName = "engine.approval-rejected";

    public static Task Handle(ApprovalRejectedV1 rejected, JournalApprovalAnswers answers, CancellationToken cancellationToken) =>
        !JournalApprovalTypes.IsEngineType(rejected.TransactionType) ? Task.CompletedTask : answers.ApplyAsync(rejected.EventId, ConsumerName, rejected.TransactionId, rejected.SubmissionId,
            async (journal, at) =>
            {
                var from = journal.Status;
                answers.Repository.Add(journal.Reject(rejected.InstanceId, rejected.Comment, JournalApprovalTypes.WorkflowActor, at));
                await answers.AuditAsync(journal, "accounts.journal.rejected", $"Journal {journal.DraftNumber} rejected ({rejected.ReasonCode}).", from,
                    new Dictionary<string, object?> { ["reasonCode"] = rejected.ReasonCode, ["comment"] = journal.RejectionComment, ["rejectedBy"] = rejected.RejectedBy });
            }, cancellationToken);
}
