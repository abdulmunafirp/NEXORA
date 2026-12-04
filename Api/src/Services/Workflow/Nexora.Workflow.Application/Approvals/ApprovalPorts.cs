using Nexora.Workflow.Domain.Approvals;

namespace Nexora.Workflow.Application.Approvals;

/// <summary>Persistence of approval rules (data scope: company).</summary>
public interface IApprovalRuleRepository
{
    Task<ApprovalRule?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    /// <summary>Rules of the company (inactive included), newest first.</summary>
    Task<IReadOnlyList<ApprovalRule>> ListAsync(Guid organizationId, string? transactionType, CancellationToken cancellationToken);

    /// <summary>Active rules of a company and type for selection (message handlers: call inside <c>IgnoreDataScope</c>).</summary>
    Task<IReadOnlyList<ApprovalRule>> ListActiveAsync(Guid organizationId, string transactionType, CancellationToken cancellationToken);

    /// <summary>Serialises rule changes of a company until disposed (the ambiguity check needs a stable set).</summary>
    Task<IAsyncDisposable> LockAsync(Guid organizationId, CancellationToken cancellationToken);

    void Add(ApprovalRule rule);

    void ExpectVersion(ApprovalRule rule, uint rowVersion);
}

/// <summary>Filters of an instance list.</summary>
public sealed record InstanceSearch(Guid OrganizationId, string? Status, string? TransactionType, int PageNumber, int PageSize);

/// <summary>Persistence of approval instances (data scope: company and branch).</summary>
public interface IApprovalInstanceRepository
{
    Task<ApprovalInstance?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    /// <summary>The instance of a submission (message handlers: call inside <c>IgnoreDataScope</c>).</summary>
    Task<ApprovalInstance?> FindBySubmissionAsync(Guid submissionId, CancellationToken cancellationToken);

    /// <summary>Pending instances of the company visible to the caller, oldest first.</summary>
    Task<IReadOnlyList<ApprovalInstance>> ListPendingAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Instances in which the user decided a level, newest decision first.</summary>
    Task<IReadOnlyList<ApprovalInstance>> ListDecidedByAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken);

    /// <summary>Instances of one transaction, oldest first (one per submission).</summary>
    Task<IReadOnlyList<ApprovalInstance>> ListByTransactionAsync(Guid organizationId, string transactionType, Guid transactionId, CancellationToken cancellationToken);

    Task<(IReadOnlyList<ApprovalInstance> Items, long Total)> SearchAsync(InstanceSearch search, CancellationToken cancellationToken);

    void Add(ApprovalInstance instance);

    void ExpectVersion(ApprovalInstance instance, uint rowVersion);
}

/// <summary>A role offered as approver role.</summary>
public sealed record ApproverRoleDto(Guid Id, string Code, string Name);

/// <summary>A user holding a role.</summary>
public sealed record RoleHolderDto(Guid UserId, string DisplayName);

/// <summary>
/// Role facts from User Administration (gRPC <c>ApproverCheck</c>, caller's token; always fresh, never cached).
/// </summary>
public interface IApproverDirectory
{
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">User Administration did not answer.</exception>
    Task<bool> HoldsRoleAsync(Guid userId, Guid roleId, Guid organizationId, CancellationToken cancellationToken);

    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">User Administration did not answer.</exception>
    Task<IReadOnlyList<Guid>> UserRolesAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken);

    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">User Administration did not answer.</exception>
    Task<IReadOnlyList<RoleHolderDto>> RoleHoldersAsync(Guid roleId, Guid organizationId, CancellationToken cancellationToken);

    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">User Administration did not answer.</exception>
    Task<IReadOnlyList<ApproverRoleDto>> RolesAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Display names of users of the organisation (unknown ids are left out).</summary>
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">User Administration did not answer.</exception>
    Task<IReadOnlyDictionary<Guid, string>> UserNamesAsync(IReadOnlyCollection<Guid> userIds, Guid organizationId, CancellationToken cancellationToken);
}

public sealed record ApprovalLevelDto(int Level, Guid ApproverRoleId, string ApproverRoleName, int ActiveHolders);

public sealed record ApprovalRuleDto(
    Guid Id,
    string TransactionType,
    string Name,
    Guid? OrganizationUnitId,
    string? UnitCode,
    decimal AmountFrom,
    decimal? AmountTo,
    bool RequireIndependentApprover,
    int Priority,
    bool Active,
    uint RowVersion,
    IReadOnlyList<ApprovalLevelDto> Levels,
    IReadOnlyList<string> Warnings);

/// <summary>One decision; <c>Override</c> marks a System Administrator who decided without holding the level's role.</summary>
public sealed record ApprovalStepDto(int Level, Guid ApproverRoleId, Guid DecidedByUserId, string DecidedByName, string Decision, string? Comment, DateTimeOffset DecidedAt, bool Override);

public sealed record ApprovalInstanceDto(
    Guid Id,
    Guid SubmissionId,
    string TransactionType,
    string TransactionTypeName,
    Guid TransactionId,
    Guid OrganizationUnitId,
    string? UnitCode,
    decimal Amount,
    string CurrencyCode,
    Guid InitiatorUserId,
    string? InitiatorName,
    InstanceSummary Summary,
    string Status,
    int CurrentLevel,
    int LevelCount,
    string? PendingRoleName,
    bool RequireIndependentApprover,
    string? RuleName,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt,
    uint RowVersion,
    IReadOnlyList<SnapshotLevel> Levels,
    IReadOnlyList<ApprovalStepDto> Steps);
