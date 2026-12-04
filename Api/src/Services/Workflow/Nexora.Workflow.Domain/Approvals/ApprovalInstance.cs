using Nexora.BuildingBlocks.Domain;

namespace Nexora.Workflow.Domain.Approvals;

public static class ApprovalStatuses
{
    public const string Pending = "Pending";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
    public const string Withdrawn = "Withdrawn";
    public const string AutoApproved = "AutoApproved";
}

public static class ApprovalDecisions
{
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
}

/// <summary>Display summary of the transaction (stored as jsonb; never interpreted).</summary>
public sealed record InstanceSummary(string Reference, DateOnly Date, string Description, int LineCount);

/// <summary>A level as it was when the rule was chosen.</summary>
public sealed record SnapshotLevel(int Level, Guid ApproverRoleId, string ApproverRoleName);

/// <summary>The chosen rule at selection time (stored as jsonb): later rule changes do not affect the instance.</summary>
public sealed record RuleSnapshot(Guid RuleId, string Name, Guid? OrganizationUnitId, decimal AmountFrom, decimal? AmountTo, bool RequireIndependentApprover, int Priority, IReadOnlyList<SnapshotLevel> Levels)
{
    public static RuleSnapshot Of(ApprovalRule rule) => new(rule.Id, rule.Name, rule.OrganizationUnitId, rule.AmountFrom, rule.AmountTo, rule.RequireIndependentApprover, rule.Priority,
        rule.Levels.OrderBy(l => l.Level).Select(l => new SnapshotLevel(l.Level, l.ApproverRoleId, l.ApproverRoleName)).ToList());
}

/// <summary>The facts of an approval request (from <c>ApprovalRequestedV1</c>).</summary>
public sealed record ApprovalRequest(
    Guid SubmissionId,
    string TransactionType,
    Guid TransactionId,
    Guid OrganizationId,
    Guid UnitId,
    decimal Amount,
    string CurrencyCode,
    Guid InitiatorUserId,
    InstanceSummary Summary);

/// <summary>
/// One approval of one submission (ApprovalWorkflow.md §1.3) with the chosen rule's snapshot, the current level and the
/// decisions (append-only steps). Never deleted. Scoped by company and branch (data scopes apply to approvers).
/// </summary>
public sealed class ApprovalInstance : AuditableAggregateRoot<Guid>, IUnitScoped
{
    private readonly List<ApprovalStep> steps = [];

    private ApprovalInstance()
    {
    }

    public Guid SubmissionId { get; private set; }

    public string TransactionType { get; private set; } = string.Empty;

    public Guid TransactionId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid OrganizationUnitId { get; private set; }

    public decimal Amount { get; private set; }

    public string CurrencyCode { get; private set; } = string.Empty;

    public Guid InitiatorUserId { get; private set; }

    public InstanceSummary Summary { get; private set; } = new(string.Empty, default, string.Empty, 0);

    public Guid? RuleId { get; private set; }

    public RuleSnapshot? RuleSnapshot { get; private set; }

    public short CurrentLevel { get; private set; } = 1;

    public string Status { get; private set; } = ApprovalStatuses.Pending;

    public DateTimeOffset? CompletedAt { get; private set; }

    public uint RowVersion { get; private set; }

    public IReadOnlyList<ApprovalStep> Steps => steps;

    public bool IsPending => Status == ApprovalStatuses.Pending;

    public int LevelCount => RuleSnapshot?.Levels.Count ?? 0;

    public bool RequireIndependentApprover => RuleSnapshot?.RequireIndependentApprover ?? false;

    /// <summary>The level waiting for a decision (null when not pending).</summary>
    public SnapshotLevel? PendingLevel => IsPending ? RuleSnapshot?.Levels.FirstOrDefault(l => l.Level == CurrentLevel) : null;

    /// <summary>A rule applies: Pending at level 1 with the rule's snapshot.</summary>
    public static ApprovalInstance Start(ApprovalRequest request, ApprovalRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var instance = New(request, ApprovalStatuses.Pending);
        instance.RuleId = rule.Id;
        instance.RuleSnapshot = RuleSnapshot.Of(rule);
        return instance;
    }

    /// <summary>No rule applies and approval is not required: stored for the trail as AutoApproved.</summary>
    public static ApprovalInstance AutoApprove(ApprovalRequest request, DateTimeOffset at)
    {
        var instance = New(request, ApprovalStatuses.AutoApproved);
        instance.CompletedAt = at;
        return instance;
    }

    /// <summary>Whether the user decided a level of this instance already.</summary>
    public bool HasDecided(Guid userId) => steps.Any(s => s.DecidedByUserId == userId);

    /// <summary>
    /// Records the approval of the current level; returns true when it was the last level (instance Approved).
    /// <paramref name="isOverride"/>: decided by a System Administrator without holding the level's role.
    /// </summary>
    public bool Approve(Guid userId, string userName, string? comment, DateTimeOffset at, bool isOverride = false)
    {
        var level = RequirePendingLevel();
        steps.Add(new ApprovalStep(Id, level, userId, userName, ApprovalDecisions.Approved, comment, at, RequireIndependentApprover, isOverride));
        if (CurrentLevel < LevelCount)
        {
            CurrentLevel++;
            return false;
        }

        Status = ApprovalStatuses.Approved;
        CompletedAt = at;
        return true;
    }

    /// <summary>Records the rejection of the current level (instance Rejected, final).</summary>
    public void Reject(Guid userId, string userName, string comment, DateTimeOffset at, bool isOverride = false)
    {
        var level = RequirePendingLevel();
        steps.Add(new ApprovalStep(Id, level, userId, userName, ApprovalDecisions.Rejected, comment, at, RequireIndependentApprover, isOverride));
        Status = ApprovalStatuses.Rejected;
        CompletedAt = at;
    }

    /// <summary>The initiator withdrew the submission. Returns false when the instance was no longer pending.</summary>
    public bool Withdraw(DateTimeOffset at)
    {
        if (!IsPending)
        {
            return false;
        }

        Status = ApprovalStatuses.Withdrawn;
        CompletedAt = at;
        return true;
    }

    /// <summary>Users who approved, level by level.</summary>
    public IReadOnlyList<Guid> Approvers() =>
        steps.Where(s => s.Decision == ApprovalDecisions.Approved).OrderBy(s => s.Level).Select(s => s.DecidedByUserId).ToList();

    private SnapshotLevel RequirePendingLevel() =>
        PendingLevel ?? throw new DomainException("workflow.not_pending", $"The approval is {Status}; no decision is possible.");

    private static ApprovalInstance New(ApprovalRequest request, string status)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new ApprovalInstance
        {
            Id = Guid.CreateVersion7(),
            SubmissionId = request.SubmissionId,
            TransactionType = request.TransactionType,
            TransactionId = request.TransactionId,
            OrganizationId = request.OrganizationId,
            OrganizationUnitId = request.UnitId,
            Amount = request.Amount,
            CurrencyCode = request.CurrencyCode,
            InitiatorUserId = request.InitiatorUserId,
            Summary = request.Summary,
            Status = status,
        };
    }
}

/// <summary>One decision on one level (table <c>approval_steps</c>, append-only).</summary>
public sealed class ApprovalStep
{
    public const int CommentMaxLength = 1000;
    public const int CommentMinLength = 5;
    public const int NameMaxLength = 200;

    private ApprovalStep()
    {
    }

    internal ApprovalStep(Guid instanceId, SnapshotLevel level, Guid userId, string userName, string decision, string? comment, DateTimeOffset at, bool independent, bool isOverride)
    {
        Override = isOverride;
        Id = Guid.CreateVersion7();
        InstanceId = instanceId;
        Level = (short)level.Level;
        ApproverRoleId = level.ApproverRoleId;
        DecidedByUserId = userId;
        DecidedByName = userName.Length <= NameMaxLength ? userName : userName[..NameMaxLength];
        Decision = decision;
        Comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
        DecidedAt = at;
        Independent = independent;
    }

    public Guid Id { get; private set; }

    public Guid InstanceId { get; private set; }

    public short Level { get; private set; }

    public Guid ApproverRoleId { get; private set; }

    public Guid DecidedByUserId { get; private set; }

    public string DecidedByName { get; private set; } = string.Empty;

    public string Decision { get; private set; } = string.Empty;

    public string? Comment { get; private set; }

    public DateTimeOffset DecidedAt { get; private set; }

    public bool Independent { get; private set; }

    /// <summary>Decided by a System Administrator who did not hold the level's role (next_step 2026-11-24, NS4-2).</summary>
    public bool Override { get; private set; }
}
