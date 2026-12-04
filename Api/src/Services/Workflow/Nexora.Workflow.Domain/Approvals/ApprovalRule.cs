using Nexora.BuildingBlocks.Domain;

namespace Nexora.Workflow.Domain.Approvals;

/// <summary>One level of a rule: the role whose holders approve it.</summary>
/// <param name="Level">1..n without gaps.</param>
/// <param name="ApproverRoleId">Role in User Administration.</param>
/// <param name="ApproverRoleName">Role name at the time of saving (display).</param>
public sealed record ApprovalLevelInput(int Level, Guid ApproverRoleId, string ApproverRoleName);

/// <summary>The editable content of a rule.</summary>
public sealed record ApprovalRuleInput(
    string TransactionType,
    string Name,
    Guid? OrganizationUnitId,
    decimal AmountFrom,
    decimal? AmountTo,
    bool RequireIndependentApprover,
    int Priority,
    IReadOnlyList<ApprovalLevelInput> Levels);

/// <summary>
/// Approval rule (ApprovalWorkflow.md §1.2): for one transaction type and company, optionally one branch (it and the units
/// below it), an amount range <c>[from, to)</c>, ordered levels with one approver role each and the independence flag.
/// Never deleted; deactivated. Changes never affect running instances (they keep a snapshot).
/// </summary>
public sealed class ApprovalRule : AuditableAggregateRoot<Guid>, IOrganizationScoped
{
    public const int NameMaxLength = 200;
    public const int TypeMaxLength = 100;
    public const int RoleNameMaxLength = 200;
    public const int LevelLimit = 10;

    private readonly List<ApprovalRuleLevel> levels = [];

    private ApprovalRule()
    {
    }

    public Guid OrganizationId { get; private set; }

    public Guid? OrganizationUnitId { get; private set; }

    public string TransactionType { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public decimal AmountFrom { get; private set; }

    public decimal? AmountTo { get; private set; }

    public bool RequireIndependentApprover { get; private set; } = true;

    public int Priority { get; private set; } = 100;

    public bool Active { get; private set; } = true;

    public uint RowVersion { get; private set; }

    public IReadOnlyList<ApprovalRuleLevel> Levels => levels;

    public static ApprovalRule Create(Guid organizationId, ApprovalRuleInput input)
    {
        var rule = new ApprovalRule { Id = Guid.CreateVersion7(), OrganizationId = organizationId };
        rule.Apply(input);
        return rule;
    }

    public void Update(ApprovalRuleInput input) => Apply(input);

    public void Deactivate() => Active = false;

    public void Reactivate() => Active = true;

    /// <summary>Whether the rule applies to a request of this type, branch ancestry and amount (selection steps 1–3).</summary>
    public bool Matches(string transactionType, IReadOnlyCollection<Guid> unitPath, decimal amount) =>
        Active
        && TransactionType == transactionType
        && (OrganizationUnitId is null || unitPath.Contains(OrganizationUnitId.Value))
        && AmountFrom <= amount
        && (AmountTo is null || amount < AmountTo);

    /// <summary>Whether two rules would compete for the same requests (same unit and type, overlapping ranges, same priority).</summary>
    public bool Overlaps(ApprovalRule other) =>
        other.Id != Id
        && other.Active
        && other.TransactionType == TransactionType
        && other.OrganizationUnitId == OrganizationUnitId
        && other.Priority == Priority
        && (other.AmountTo is null || AmountFrom < other.AmountTo)
        && (AmountTo is null || other.AmountFrom < AmountTo);

    private void Apply(ApprovalRuleInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        TransactionType = input.TransactionType.Trim();
        Name = input.Name.Trim();
        OrganizationUnitId = input.OrganizationUnitId;
        AmountFrom = input.AmountFrom;
        AmountTo = input.AmountTo;
        RequireIndependentApprover = input.RequireIndependentApprover;
        Priority = input.Priority;
        levels.Clear();
        levels.AddRange(input.Levels.OrderBy(l => l.Level).Select(l => new ApprovalRuleLevel(Id, l)));
    }
}

/// <summary>A level of a rule (table <c>approval_rule_levels</c>, owned by the rule).</summary>
public sealed class ApprovalRuleLevel
{
    private ApprovalRuleLevel()
    {
    }

    internal ApprovalRuleLevel(Guid ruleId, ApprovalLevelInput input)
    {
        Id = Guid.CreateVersion7();
        RuleId = ruleId;
        Level = (short)input.Level;
        ApproverRoleId = input.ApproverRoleId;
        ApproverRoleName = input.ApproverRoleName.Trim();
    }

    public Guid Id { get; private set; }

    public Guid RuleId { get; private set; }

    public short Level { get; private set; }

    public Guid ApproverRoleId { get; private set; }

    public string ApproverRoleName { get; private set; } = string.Empty;
}
