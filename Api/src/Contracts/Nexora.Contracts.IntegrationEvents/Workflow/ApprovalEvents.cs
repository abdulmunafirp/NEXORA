namespace Nexora.Contracts.IntegrationEvents.Workflow;

/// <summary>Display summary of a transaction waiting for approval (shown in My approvals; no business logic).</summary>
/// <param name="Reference">Working reference, e.g. the journal's draft number.</param>
/// <param name="Date">Business date of the transaction.</param>
/// <param name="Description">Narration or description.</param>
/// <param name="LineCount">Number of lines.</param>
public sealed record ApprovalSummary(string Reference, DateOnly Date, string Description, int LineCount);

/// <summary>
/// Command from a business service to the Workflow service: start the approval of one submission (ApprovalWorkflow.md
/// §1.3, JournalManagement.md §1.5). The Workflow answers with <see cref="ApprovalStartedV1"/>,
/// <see cref="ApprovalCompletedV1"/> or <see cref="ApprovalRejectedV1"/>; duplicates are answered again.
/// </summary>
/// <param name="SubmissionId">This submission (idempotency key; answers refer to it).</param>
/// <param name="TransactionType">Registered transaction type, e.g. <c>accounts.journal</c>.</param>
/// <param name="TransactionId">The transaction (journal id).</param>
/// <param name="UnitId">Branch of the transaction (the company id for company level).</param>
/// <param name="UnitPath">Ancestor unit ids from the root down to <paramref name="UnitId"/> (branch rules match on it).</param>
/// <param name="Amount">Amount in the company's base currency.</param>
/// <param name="CurrencyCode">ISO 4217 base currency.</param>
/// <param name="InitiatorUserId">User who submitted.</param>
/// <param name="ApprovalRequiredWithoutRule">True: reject when no rule applies (<c>workflow.no_rule</c>); false: approve automatically.</param>
/// <param name="Summary">Display summary.</param>
public sealed record ApprovalRequestedV1(
    Guid SubmissionId,
    string TransactionType,
    Guid TransactionId,
    Guid UnitId,
    IReadOnlyList<Guid> UnitPath,
    decimal Amount,
    string CurrencyCode,
    Guid InitiatorUserId,
    bool ApprovalRequiredWithoutRule,
    ApprovalSummary Summary) : IntegrationEvent;

/// <summary>Command to the Workflow service: the initiator withdrew a submission; a pending approval becomes Withdrawn.</summary>
/// <param name="SubmissionId">The withdrawn submission.</param>
/// <param name="TransactionId">The transaction.</param>
/// <param name="WithdrawnBy">User who withdrew.</param>
public sealed record ApprovalWithdrawnV1(Guid SubmissionId, Guid TransactionId, Guid WithdrawnBy) : IntegrationEvent;

/// <summary>Published by the Workflow service when a rule applies and the approval waits for its first level.</summary>
/// <param name="SubmissionId">The submission.</param>
/// <param name="TransactionType">Transaction type.</param>
/// <param name="TransactionId">The transaction.</param>
/// <param name="InstanceId">The approval instance.</param>
/// <param name="RuleId">The chosen rule.</param>
/// <param name="LevelCount">Number of levels to approve.</param>
public sealed record ApprovalStartedV1(Guid SubmissionId, string TransactionType, Guid TransactionId, Guid InstanceId, Guid RuleId, int LevelCount) : IntegrationEvent;

/// <summary>Published by the Workflow service when every level approved, or when no rule applies and approval is not required.</summary>
/// <param name="SubmissionId">The submission.</param>
/// <param name="TransactionType">Transaction type.</param>
/// <param name="TransactionId">The transaction.</param>
/// <param name="InstanceId">The approval instance.</param>
/// <param name="AutoApproved">True when no rule applied.</param>
/// <param name="RequireIndependentApprover">The rule's independence flag (the business service re-checks it later).</param>
/// <param name="ApprovedBy">Users who approved, level by level (empty when auto-approved).</param>
public sealed record ApprovalCompletedV1(
    Guid SubmissionId,
    string TransactionType,
    Guid TransactionId,
    Guid InstanceId,
    bool AutoApproved,
    bool RequireIndependentApprover,
    IReadOnlyList<Guid> ApprovedBy) : IntegrationEvent
{
    /// <summary>Phase 3 C7 (E-C7-1, additive): the user who submitted; null in events published before C7.</summary>
    public Guid? InitiatorUserId { get; init; }

    /// <summary>Phase 3 C7 (E-C7-1, additive): the transaction's working reference; null in events published before C7.</summary>
    public string? Reference { get; init; }
}

/// <summary>Published by the Workflow service when an approver rejects, no rule applies while approval is required, or the type is unknown.</summary>
/// <param name="SubmissionId">The submission.</param>
/// <param name="TransactionType">Transaction type.</param>
/// <param name="TransactionId">The transaction.</param>
/// <param name="InstanceId">The approval instance (null when none was stored, e.g. unknown type).</param>
/// <param name="RejectedBy">Approver who rejected (null for a system rejection).</param>
/// <param name="Comment">Rejection comment or the system reason text.</param>
/// <param name="ReasonCode"><c>workflow.rejected</c>, <c>workflow.no_rule</c> or <c>workflow.unknown_type</c>.</param>
public sealed record ApprovalRejectedV1(
    Guid SubmissionId,
    string TransactionType,
    Guid TransactionId,
    Guid? InstanceId,
    Guid? RejectedBy,
    string Comment,
    string ReasonCode) : IntegrationEvent
{
    /// <summary>Phase 3 C7 (E-C7-1, additive): the user who submitted; null in events published before C7.</summary>
    public Guid? InitiatorUserId { get; init; }

    /// <summary>Phase 3 C7 (E-C7-1, additive): the transaction's working reference; null in events published before C7.</summary>
    public string? Reference { get; init; }
}

/// <summary>
/// Published by the Workflow service when an approval level starts waiting for a decision: level 1 when the instance
/// starts, each next level when the previous one is approved (Phase 3 C7, E-C7-1). Used by the Notification service to
/// notify the level's approvers; <paramref name="ExcludedUserIds"/> lists the users who may not decide this level.
/// </summary>
/// <param name="SubmissionId">The submission.</param>
/// <param name="InstanceId">The approval instance.</param>
/// <param name="TransactionType">Transaction type.</param>
/// <param name="TransactionId">The transaction.</param>
/// <param name="Level">The level now waiting (1-based).</param>
/// <param name="LevelCount">Number of levels of the rule.</param>
/// <param name="ApproverRoleId">User Administration role whose holders decide this level.</param>
/// <param name="ApproverRoleName">Role name at rule time (display only).</param>
/// <param name="UnitId">Branch of the transaction.</param>
/// <param name="InitiatorUserId">User who submitted.</param>
/// <param name="Reference">Working reference of the transaction.</param>
/// <param name="Date">Business date of the transaction.</param>
/// <param name="Amount">Amount in the base currency.</param>
/// <param name="CurrencyCode">ISO 4217 base currency.</param>
/// <param name="ExcludedUserIds">The submitter, plus the earlier deciders when the rule requires an independent approver.</param>
public sealed record ApprovalLevelOpenedV1(
    Guid SubmissionId,
    Guid InstanceId,
    string TransactionType,
    Guid TransactionId,
    int Level,
    int LevelCount,
    Guid ApproverRoleId,
    string ApproverRoleName,
    Guid UnitId,
    Guid InitiatorUserId,
    string Reference,
    DateOnly Date,
    decimal Amount,
    string CurrencyCode,
    IReadOnlyList<Guid> ExcludedUserIds) : IntegrationEvent;
