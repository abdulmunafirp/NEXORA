using Nexora.Contracts.IntegrationEvents.Authorization;

namespace Nexora.Workflow.Application;

/// <summary>Permission keys of the Workflow service (ApprovalWorkflow.md §1.6).</summary>
public static class WorkflowPermissions
{
    public const string ServiceName = "nexora-workflow";
    public const string ApprovalView = "workflow.approval.view";
    public const string ApprovalDecide = "workflow.approval.decide";
    public const string RuleView = "workflow.rule.view";
    public const string RuleConfigure = "workflow.rule.configure";

    /// <summary>The permissions this service enforces (published to User Administration at startup).</summary>
    public static IReadOnlyList<PermissionDeclaration> Catalog { get; } =
    [
        new(ApprovalView, "View My approvals, own decisions and approval trails."),
        new(ApprovalDecide, "Approve or reject, one by one or in bulk (eligibility follows the rule's approver role; System Administrators may decide any level)."),
        new(RuleView, "View approval rules and every approval of the company."),
        new(RuleConfigure, "Create, edit, deactivate and reactivate approval rules."),
    ];
}

/// <summary>Workflow settings (section <c>Workflow</c>): technical configuration, not business rules.</summary>
public sealed class WorkflowOptions
{
    public const string SectionName = "Workflow";

    /// <summary>Registered transaction types and their display names (2A: <c>accounts.journal</c> → "Journal").</summary>
    public Dictionary<string, string> TransactionTypes { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Most levels a rule may have (1–10).</summary>
    public int MaxLevels { get; set; } = 5;

    /// <summary>Most approvals one bulk-approve request may carry (1–500).</summary>
    public int BulkApprovalMaxItems { get; set; } = 100;
}

/// <summary>Error codes of the Workflow service.</summary>
public static class WorkflowErrors
{
    public const string UnknownType = "workflow.unknown_type";
    public const string NoRule = "workflow.no_rule";
    public const string Rejected = "workflow.rejected";
    public const string RuleAmbiguous = "workflow.rule_ambiguous";
    public const string RuleInvalid = "workflow.rule_invalid";
    public const string RoleUnknown = "workflow.role_unknown";
    public const string UnitInvalid = "workflow.unit_invalid";
    public const string InitiatorCannotDecide = "workflow.initiator_cannot_decide";
    public const string AlreadyDecided = "workflow.already_decided";
    public const string NotApprover = "workflow.not_approver";
    public const string NotPending = "workflow.not_pending";
    public const string CommentRequired = "workflow.comment_required";
    public const string BulkInvalid = "workflow.bulk_invalid";
}
