using FluentValidation;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Workflow.Application.Organizations;
using Nexora.Workflow.Domain.Approvals;

namespace Nexora.Workflow.Application.Approvals;

public sealed record ApproveInstance(Guid Id, string? Comment, uint RowVersion);

public sealed record RejectInstance(Guid Id, string? Comment, uint RowVersion);

public sealed record ListMyApprovals(int PageNumber, int PageSize);

public sealed record ListMyDecisions(int PageNumber, int PageSize);

public sealed record GetApprovalInstance(Guid Id);

public sealed record GetApprovalTrail(string TransactionType, Guid TransactionId);

public sealed record SearchApprovalInstances(string? Status, string? TransactionType, int PageNumber, int PageSize);

public sealed class ApproveInstanceValidator : AbstractValidator<ApproveInstance>
{
    public ApproveInstanceValidator() => RuleFor(c => c.Comment).MaximumLength(ApprovalStep.CommentMaxLength);
}

public sealed class RejectInstanceValidator : AbstractValidator<RejectInstance>
{
    public RejectInstanceValidator() =>
        RuleFor(c => c.Comment).Must(c => c is not null && c.Trim().Length is >= ApprovalStep.CommentMinLength and <= ApprovalStep.CommentMaxLength)
            .WithErrorCode(WorkflowErrors.CommentRequired).WithMessage($"A rejection needs a comment of {ApprovalStep.CommentMinLength} to {ApprovalStep.CommentMaxLength} characters.");
}

/// <summary>Who decides a level: the display name stored on the step and whether it is a System Administrator override.</summary>
public sealed record ApprovalDecider(string Name, bool Override);

/// <summary>The services every approval use case needs.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class ApprovalWorkspace(
    FinancialEntityGuard guard,
    WorkflowOrganizationResolver organizations,
    IApprovalInstanceRepository instances,
    IApproverDirectory approvers,
    ICurrentUser currentUser,
    IDataScope dataScope,
    IOptions<WorkflowOptions> options,
    TimeProvider timeProvider)
{
    private const string SystemAdministratorFallbackName = "System Administrator";

    public FinancialEntityGuard Guard => guard;

    public IApprovalInstanceRepository Instances => instances;

    public IApproverDirectory Approvers => approvers;

    public WorkflowOptions Options => options.Value;

    public DateTimeOffset Now => timeProvider.GetUtcNow();

    public Guid UserId => Guid.TryParse(currentUser.UserId, out var id) ? id : throw new ForbiddenAccessException("Approvals need a signed-in user.");

    /// <summary>
    /// The caller holds the system-defined System Administrator role in the active company (data scope from User
    /// Administration, never from the client). Such callers may decide any level and any branch (next_step 2026-11-24,
    /// NS4-1/NS4-2); segregation of duties still applies.
    /// </summary>
    public bool IsSystemAdministrator =>
        dataScope.Current is { Granted: true, SystemAdministrator: true } scope && scope.OrganizationId == currentUser.OrganizationId;

    /// <summary>
    /// For a System Administrator the branch filter of the data scope is switched off until the handle is disposed (every
    /// approval query filters the company explicitly); null for everybody else, whose data scope stays in force.
    /// </summary>
    public IDisposable? WidenForSystemAdministrator() =>
        IsSystemAdministrator ? dataScope.IgnoreDataScope("System Administrator: approvals are not limited by branch (next_step 2026-11-24, NS4)") : null;

    /// <summary>
    /// The caller may decide the instance's current level (ApprovalWorkflow.md §1.3): pending, segregation of duties
    /// (403 <c>workflow.initiator_cannot_decide</c> / <c>workflow.already_decided</c>) and the level's role held now
    /// (403 <c>workflow.not_approver</c>) – or System Administrator (override). Returns the name for the step.
    /// </summary>
    public async Task<ApprovalDecider> EnsureCanDecideAsync(ApprovalInstance instance, CancellationToken cancellationToken)
    {
        var level = instance.PendingLevel ?? throw new ConflictException(WorkflowErrors.NotPending, $"The approval is {instance.Status}; no decision is possible.");
        var user = UserId;
        if (instance.RequireIndependentApprover && instance.InitiatorUserId == user)
        {
            throw new ForbiddenAccessException("You submitted this transaction; another user must decide it.", WorkflowErrors.InitiatorCannotDecide);
        }

        if (instance.RequireIndependentApprover && instance.HasDecided(user))
        {
            throw new ForbiddenAccessException("You already decided a level of this approval; another user must decide this level.", WorkflowErrors.AlreadyDecided);
        }

        var holder = (await approvers.RoleHoldersAsync(level.ApproverRoleId, instance.OrganizationId, cancellationToken)).FirstOrDefault(h => h.UserId == user);
        if (holder is not null)
        {
            return new ApprovalDecider(holder.DisplayName, false);
        }

        if (!IsSystemAdministrator)
        {
            throw new ForbiddenAccessException($"Level {level.Level} is decided by holders of the role '{level.ApproverRoleName}'.", WorkflowErrors.NotApprover);
        }

        var names = await approvers.UserNamesAsync([user], instance.OrganizationId, cancellationToken);
        return new ApprovalDecider(names.GetValueOrDefault(user) ?? SystemAdministratorFallbackName, true);
    }

    /// <summary>Whether the caller would pass the checks with the given roles (My approvals, no exception).</summary>
    public bool MayDecide(ApprovalInstance instance, Guid user, IReadOnlyCollection<Guid> roles, bool systemAdministrator) =>
        instance.PendingLevel is { } level
        && (systemAdministrator || roles.Contains(level.ApproverRoleId))
        && !(instance.RequireIndependentApprover && (instance.InitiatorUserId == user || instance.HasDecided(user)));

    public async Task<ApprovalInstanceDto> ToDtoAsync(ApprovalInstance instance, CancellationToken cancellationToken) =>
        (await ToDtosAsync([instance], cancellationToken))[0];

    /// <summary>DTOs with unit codes and the submitters' names (one User Administration call for the whole list).</summary>
    public async Task<IReadOnlyList<ApprovalInstanceDto>> ToDtosAsync(IReadOnlyList<ApprovalInstance> instances, CancellationToken cancellationToken)
    {
        if (instances.Count == 0)
        {
            return [];
        }

        var names = await approvers.UserNamesAsync(instances.Select(i => i.InitiatorUserId).Distinct().ToList(), instances[0].OrganizationId, cancellationToken);
        var result = new List<ApprovalInstanceDto>();
        foreach (var instance in instances)
        {
            var unit = await organizations.FindAsync(instance.OrganizationUnitId, cancellationToken);
            result.Add(InstanceMapping.ToDto(instance, unit?.Code, options.Value.TransactionTypes.GetValueOrDefault(instance.TransactionType, instance.TransactionType),
                names.GetValueOrDefault(instance.InitiatorUserId)));
        }

        return result;
    }

    public async Task<PagedResult<ApprovalInstanceDto>> PageAsync(IReadOnlyList<ApprovalInstance> items, int pageNumber, int pageSize, CancellationToken cancellationToken)
    {
        var page = items.Skip(PagingLimits.Skip(pageNumber, pageSize)).Take(pageSize).ToList();
        return new PagedResult<ApprovalInstanceDto>(await ToDtosAsync(page, cancellationToken), pageNumber, pageSize, items.Count);
    }
}
public static class InstanceMapping
{
    public static ApprovalInstanceDto ToDto(ApprovalInstance instance, string? unitCode, string typeName, string? initiatorName) => new(
        instance.Id, instance.SubmissionId, instance.TransactionType, typeName, instance.TransactionId, instance.OrganizationUnitId, unitCode,
        instance.Amount, instance.CurrencyCode, instance.InitiatorUserId, initiatorName, instance.Summary, instance.Status, instance.CurrentLevel, instance.LevelCount,
        instance.PendingLevel?.ApproverRoleName, instance.RequireIndependentApprover, instance.RuleSnapshot?.Name, instance.CreatedAt, instance.CompletedAt,
        instance.RowVersion, instance.RuleSnapshot?.Levels ?? [],
        instance.Steps.OrderBy(s => s.Level).Select(s => new ApprovalStepDto(s.Level, s.ApproverRoleId, s.DecidedByUserId, s.DecidedByName, s.Decision, s.Comment, s.DecidedAt, s.Override)).ToList());

    public static void ExpectVersion(IApprovalInstanceRepository instances, ApprovalInstance instance, uint rowVersion)
    {
        if (instance.RowVersion != rowVersion)
        {
            throw new ConflictException("concurrency_conflict", "The approval was decided or changed by someone else. Reload it and try again.");
        }

        instances.ExpectVersion(instance, rowVersion);
    }
}

/// <summary>Approve the current level; the last level completes the instance (<c>ApprovalCompletedV1</c>).</summary>
public static class ApproveInstanceHandler
{
    public static async Task<ApprovalInstanceDto> Handle(
        ApproveInstance command, ApprovalWorkspace ws, IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await ws.Guard.RequireActiveCompanyAsync(cancellationToken);
        using var widened = ws.WidenForSystemAdministrator();
        var instance = await ws.Instances.GetAsync(company.Id, command.Id, cancellationToken) ?? throw new NotFoundException("Approval", command.Id);
        var decider = await ws.EnsureCanDecideAsync(instance, cancellationToken);
        InstanceMapping.ExpectVersion(ws.Instances, instance, command.RowVersion);
        var level = instance.CurrentLevel;
        var completed = instance.Approve(ws.UserId, decider.Name, command.Comment, ws.Now, decider.Override);
        if (completed)
        {
            await publisher.PublishAsync(ApprovalAnswers.Completed(instance));
        }
        else
        {
            // Phase 3 C7 (E-C7-1): the next level waits; its approvers are notified.
            await publisher.PublishAsync(ApprovalAnswers.LevelOpened(instance));
        }

        var suffix = decider.Override ? " (System Administrator override)" : string.Empty;
        await audit.RecordAsync(ApprovalAudit.Entry(instance, "workflow.approval.approved", $"{instance.Summary.Reference}: level {level} of {instance.LevelCount} approved{suffix}.", null,
            new Dictionary<string, object?> { ["level"] = level, ["role"] = instance.RuleSnapshot!.Levels[level - 1].ApproverRoleName, ["comment"] = command.Comment, ["status"] = instance.Status, ["override"] = decider.Override }), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await ws.ToDtoAsync(instance, cancellationToken);
    }
}

/// <summary>Reject the current level (comment required); the instance ends Rejected (<c>ApprovalRejectedV1</c>).</summary>
public static class RejectInstanceHandler
{
    public static async Task<ApprovalInstanceDto> Handle(
        RejectInstance command, ApprovalWorkspace ws, IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await ws.Guard.RequireActiveCompanyAsync(cancellationToken);
        using var widened = ws.WidenForSystemAdministrator();
        var instance = await ws.Instances.GetAsync(company.Id, command.Id, cancellationToken) ?? throw new NotFoundException("Approval", command.Id);
        var decider = await ws.EnsureCanDecideAsync(instance, cancellationToken);
        InstanceMapping.ExpectVersion(ws.Instances, instance, command.RowVersion);
        var level = instance.CurrentLevel;
        var comment = command.Comment!.Trim();
        instance.Reject(ws.UserId, decider.Name, comment, ws.Now, decider.Override);
        await publisher.PublishAsync(ApprovalAnswers.Rejected(instance, ws.UserId, comment));
        var suffix = decider.Override ? " (System Administrator override)" : string.Empty;
        await audit.RecordAsync(ApprovalAudit.Entry(instance, "workflow.approval.rejected", $"{instance.Summary.Reference}: rejected at level {level} of {instance.LevelCount}{suffix}.", null,
            new Dictionary<string, object?> { ["level"] = level, ["role"] = instance.RuleSnapshot!.Levels[level - 1].ApproverRoleName, ["comment"] = comment, ["status"] = instance.Status, ["override"] = decider.Override }), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await ws.ToDtoAsync(instance, cancellationToken);
    }
}

public static class ApprovalQueryHandler
{
    /// <summary>
    /// Pending instances the caller may decide now (current level's role held, segregation passed), in their data scope.
    /// A System Administrator sees every pending instance of the company that segregation of duties lets them decide.
    /// </summary>
    public static async Task<PagedResult<ApprovalInstanceDto>> Handle(ListMyApprovals query, ApprovalWorkspace ws, CancellationToken cancellationToken)
    {
        var company = await ws.Guard.RequireCompanyAsync(cancellationToken);
        using var widened = ws.WidenForSystemAdministrator();
        var user = ws.UserId;
        var administrator = ws.IsSystemAdministrator;
        var roles = await ws.Approvers.UserRolesAsync(user, company.Id, cancellationToken);
        var pending = (await ws.Instances.ListPendingAsync(company.Id, cancellationToken)).Where(i => ws.MayDecide(i, user, roles, administrator)).ToList();
        return await ws.PageAsync(pending, query.PageNumber, query.PageSize, cancellationToken);
    }

    /// <summary>Instances in which the caller decided a level.</summary>
    public static async Task<PagedResult<ApprovalInstanceDto>> Handle(ListMyDecisions query, ApprovalWorkspace ws, CancellationToken cancellationToken)
    {
        var company = await ws.Guard.RequireCompanyAsync(cancellationToken);
        using var widened = ws.WidenForSystemAdministrator();
        var decided = await ws.Instances.ListDecidedByAsync(company.Id, ws.UserId, cancellationToken);
        return await ws.PageAsync(decided, query.PageNumber, query.PageSize, cancellationToken);
    }

    /// <summary>One instance: for the initiator, an approver (eligible now or decided before) or holders of <c>workflow.rule.view</c>.</summary>
    public static async Task<ApprovalInstanceDto> Handle(GetApprovalInstance query, ApprovalWorkspace ws, IPermissionGuard permissions, CancellationToken cancellationToken)
    {
        var company = await ws.Guard.RequireCompanyAsync(cancellationToken);
        using var widened = ws.WidenForSystemAdministrator();
        var instance = await ws.Instances.GetAsync(company.Id, query.Id, cancellationToken) ?? throw new NotFoundException("Approval", query.Id);
        var user = ws.UserId;
        if (instance.InitiatorUserId != user && !instance.HasDecided(user)
            && !(instance.PendingLevel is { } level && (await ws.Approvers.UserRolesAsync(user, company.Id, cancellationToken)).Contains(level.ApproverRoleId)))
        {
            await permissions.EnsureAsync(WorkflowPermissions.RuleView, cancellationToken);
        }

        return await ws.ToDtoAsync(instance, cancellationToken);
    }

    /// <summary>Every instance of one transaction (the approval trail of a journal), oldest first.</summary>
    public static async Task<IReadOnlyList<ApprovalInstanceDto>> Handle(GetApprovalTrail query, ApprovalWorkspace ws, CancellationToken cancellationToken)
    {
        var company = await ws.Guard.RequireCompanyAsync(cancellationToken);
        using var widened = ws.WidenForSystemAdministrator();
        return await ws.ToDtosAsync(await ws.Instances.ListByTransactionAsync(company.Id, query.TransactionType, query.TransactionId, cancellationToken), cancellationToken);
    }

    /// <summary>All instances of the company (administration / monitoring).</summary>
    public static async Task<PagedResult<ApprovalInstanceDto>> Handle(SearchApprovalInstances query, ApprovalWorkspace ws, CancellationToken cancellationToken)
    {
        var company = await ws.Guard.RequireCompanyAsync(cancellationToken);
        using var widened = ws.WidenForSystemAdministrator();
        var (items, total) = await ws.Instances.SearchAsync(new InstanceSearch(company.Id, query.Status, query.TransactionType, query.PageNumber, query.PageSize), cancellationToken);
        return new PagedResult<ApprovalInstanceDto>(await ws.ToDtosAsync(items, cancellationToken), query.PageNumber, query.PageSize, total);
    }
}
