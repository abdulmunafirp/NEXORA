using FluentValidation;
using FluentValidation.Results;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Workflow.Application.Organizations;
using Nexora.Workflow.Domain.Approvals;

namespace Nexora.Workflow.Application.Approvals;

/// <summary>A level in a save request: the role decides; its name is read from User Administration.</summary>
public sealed record RuleLevelRequest(int Level, Guid ApproverRoleId);

/// <summary>Content of a rule in a create or edit request.</summary>
public sealed record RuleRequest(
    string TransactionType,
    string Name,
    Guid? OrganizationUnitId,
    decimal AmountFrom,
    decimal? AmountTo,
    bool RequireIndependentApprover,
    int Priority,
    IReadOnlyList<RuleLevelRequest> Levels);

public sealed record CreateApprovalRule(RuleRequest Rule);

public sealed record UpdateApprovalRule(Guid Id, RuleRequest Rule, uint RowVersion);

public sealed record SetApprovalRuleStatus(Guid Id, bool Active, uint RowVersion);

public sealed record ListApprovalRules(string? TransactionType);

public sealed record GetApprovalRule(Guid Id);

public sealed record ListApproverRoles;

public sealed class RuleRequestValidator : AbstractValidator<RuleRequest>
{
    public RuleRequestValidator()
    {
        RuleFor(r => r.TransactionType).NotEmpty().MaximumLength(ApprovalRule.TypeMaxLength);
        RuleFor(r => r.Name).NotEmpty().MaximumLength(ApprovalRule.NameMaxLength);
        RuleFor(r => r).Must(r => r.AmountFrom >= 0 && (r.AmountTo is null || r.AmountTo > r.AmountFrom) && Precise(r.AmountFrom) && (r.AmountTo is null || Precise(r.AmountTo.Value)))
            .WithName("amountTo").WithErrorCode(WorkflowErrors.RuleInvalid)
            .WithMessage("The amount range starts at 0 or more; the upper bound (exclusive) is greater than the lower bound; at most 4 decimals.");
        RuleFor(r => r.Priority).GreaterThanOrEqualTo(0);
        RuleFor(r => r.Levels).NotNull();
    }

    private static bool Precise(decimal value) => Math.Round(value, 4) == value && value < 1_000_000_000_000_000m;
}

public sealed class CreateApprovalRuleValidator : AbstractValidator<CreateApprovalRule>
{
    public CreateApprovalRuleValidator() => RuleFor(c => c.Rule).NotNull().SetValidator(new RuleRequestValidator());
}

public sealed class UpdateApprovalRuleValidator : AbstractValidator<UpdateApprovalRule>
{
    public UpdateApprovalRuleValidator() => RuleFor(c => c.Rule).NotNull().SetValidator(new RuleRequestValidator());
}

/// <summary>The services every rule use case needs.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class RuleWorkspace(
    FinancialEntityGuard guard,
    WorkflowOrganizationResolver organizations,
    IApprovalRuleRepository rules,
    IApproverDirectory approvers,
    IOptions<WorkflowOptions> options,
    IAuditPublisher audit,
    IUnitOfWork unitOfWork)
{
    public FinancialEntityGuard Guard => guard;

    public IApprovalRuleRepository Rules => rules;

    public IApproverDirectory Approvers => approvers;

    public IAuditPublisher Audit => audit;

    public IUnitOfWork UnitOfWork => unitOfWork;

    /// <summary>Checks type, levels, roles and branch; returns the domain input with role names from User Administration.</summary>
    public async Task<ApprovalRuleInput> ResolveAsync(Guid companyId, RuleRequest request, CancellationToken cancellationToken)
    {
        if (!options.Value.TransactionTypes.ContainsKey(request.TransactionType.Trim()))
        {
            throw Invalid("transactionType", $"Unknown transaction type '{request.TransactionType}'. Known: {string.Join(", ", options.Value.TransactionTypes.Keys)}.");
        }

        var max = Math.Clamp(options.Value.MaxLevels, 1, ApprovalRule.LevelLimit);
        var levels = request.Levels.OrderBy(l => l.Level).ToList();
        if (levels.Count < 1 || levels.Count > max || levels.Where((l, i) => l.Level != i + 1).Any())
        {
            throw Invalid("levels", $"A rule has 1 to {max} levels numbered 1, 2, 3 … without gaps.");
        }

        var roles = (await approvers.RolesAsync(companyId, cancellationToken)).ToDictionary(r => r.Id);
        if (levels.FirstOrDefault(l => !roles.ContainsKey(l.ApproverRoleId)) is { } unknown)
        {
            throw Invalid("levels", $"Level {unknown.Level}: the role does not exist or is inactive.", WorkflowErrors.RoleUnknown);
        }

        await EnsureUnitAsync(companyId, request.OrganizationUnitId, cancellationToken);
        return new ApprovalRuleInput(request.TransactionType.Trim(), request.Name, request.OrganizationUnitId == companyId ? null : request.OrganizationUnitId,
            request.AmountFrom, request.AmountTo, request.RequireIndependentApprover, request.Priority,
            levels.Select(l => new ApprovalLevelInput(l.Level, l.ApproverRoleId, roles[l.ApproverRoleId].Name)).ToList());
    }

    /// <summary>No other active rule may compete for the same requests (409 <c>workflow.rule_ambiguous</c>).</summary>
    public async Task EnsureUnambiguousAsync(ApprovalRule rule, CancellationToken cancellationToken)
    {
        if (!rule.Active)
        {
            return;
        }

        var competitor = (await rules.ListActiveAsync(rule.OrganizationId, rule.TransactionType, cancellationToken)).FirstOrDefault(rule.Overlaps);
        if (competitor is not null)
        {
            throw new ConflictException(WorkflowErrors.RuleAmbiguous,
                $"Rule '{competitor.Name}' has the same branch, priority {rule.Priority} and an overlapping amount range. Change the priority or the range.");
        }
    }

    public async Task<ApprovalRuleDto> ToDtoAsync(ApprovalRule rule, CancellationToken cancellationToken)
    {
        var levels = new List<ApprovalLevelDto>();
        foreach (var level in rule.Levels.OrderBy(l => l.Level))
        {
            var holders = await approvers.RoleHoldersAsync(level.ApproverRoleId, rule.OrganizationId, cancellationToken);
            levels.Add(new ApprovalLevelDto(level.Level, level.ApproverRoleId, level.ApproverRoleName, holders.Count));
        }

        var unitCode = rule.OrganizationUnitId is { } unitId ? (await organizations.FindAsync(unitId, cancellationToken))?.Code : null;
        var warnings = levels.Where(l => l.ActiveHolders == 0).Select(l => $"Level {l.Level}: role '{l.ApproverRoleName}' has no active holder; matching requests will wait.").ToList();
        return RuleMapping.ToDto(rule, unitCode, levels, warnings);
    }

    private async Task EnsureUnitAsync(Guid companyId, Guid? unitId, CancellationToken cancellationToken)
    {
        if (unitId is null || unitId == companyId)
        {
            return;
        }

        var unit = await organizations.FindWithPathAsync(unitId.Value, cancellationToken);
        if (unit is null || unit.Path is null || !unit.Path.Contains($"/{companyId}/", StringComparison.Ordinal))
        {
            throw Invalid("organizationUnitId", "The branch must be a unit of the active company.", WorkflowErrors.UnitInvalid);
        }
    }

    private static ValidationException Invalid(string field, string message, string code = WorkflowErrors.RuleInvalid) =>
        new([new ValidationFailure(field, message) { ErrorCode = code }]);
}

public static class RuleMapping
{
    public static ApprovalRuleDto ToDto(ApprovalRule rule, string? unitCode, IReadOnlyList<ApprovalLevelDto> levels, IReadOnlyList<string> warnings) => new(
        rule.Id, rule.TransactionType, rule.Name, rule.OrganizationUnitId, unitCode, rule.AmountFrom, rule.AmountTo, rule.RequireIndependentApprover,
        rule.Priority, rule.Active, rule.RowVersion, levels, warnings);

    public static Dictionary<string, object?> Snapshot(ApprovalRule rule) => new()
    {
        ["transactionType"] = rule.TransactionType,
        ["name"] = rule.Name,
        ["organizationUnitId"] = rule.OrganizationUnitId,
        ["amountFrom"] = rule.AmountFrom,
        ["amountTo"] = rule.AmountTo,
        ["requireIndependentApprover"] = rule.RequireIndependentApprover,
        ["priority"] = rule.Priority,
        ["active"] = rule.Active,
        ["levels"] = rule.Levels.OrderBy(l => l.Level).Select(l => $"{l.Level}:{l.ApproverRoleName}").ToList(),
    };

    public static AuditEntry Audit(string action, ApprovalRule rule, string summary, IReadOnlyDictionary<string, object?>? previous, IReadOnlyDictionary<string, object?>? current) => new()
    {
        Category = AuditCategories.Configuration,
        Action = action,
        Summary = summary,
        EntityType = "ApprovalRule",
        EntityId = rule.Id.ToString(),
        PreviousValues = previous,
        NewValues = current,
    };

    public static void ExpectVersion(IApprovalRuleRepository rules, ApprovalRule rule, uint rowVersion)
    {
        if (rule.RowVersion != rowVersion)
        {
            throw new ConflictException("concurrency_conflict", "The rule was changed by someone else. Reload it and try again.");
        }

        rules.ExpectVersion(rule, rowVersion);
    }
}

public static class CreateApprovalRuleHandler
{
    public static async Task<ApprovalRuleDto> Handle(CreateApprovalRule command, RuleWorkspace ws, CancellationToken cancellationToken)
    {
        var company = await ws.Guard.RequireActiveCompanyAsync(cancellationToken);
        var input = await ws.ResolveAsync(company.Id, command.Rule, cancellationToken);
        var rule = ApprovalRule.Create(company.Id, input);
        await using (await ws.Rules.LockAsync(company.Id, cancellationToken))
        {
            await ws.EnsureUnambiguousAsync(rule, cancellationToken);
            ws.Rules.Add(rule);
            await ws.Audit.RecordAsync(RuleMapping.Audit("workflow.rule.created", rule, $"Approval rule '{rule.Name}' created.", null, RuleMapping.Snapshot(rule)), cancellationToken);
            await ws.UnitOfWork.SaveChangesAsync(cancellationToken);
        }

        return await ws.ToDtoAsync(rule, cancellationToken);
    }
}

public static class UpdateApprovalRuleHandler
{
    public static async Task<ApprovalRuleDto> Handle(UpdateApprovalRule command, RuleWorkspace ws, CancellationToken cancellationToken)
    {
        var company = await ws.Guard.RequireActiveCompanyAsync(cancellationToken);
        var input = await ws.ResolveAsync(company.Id, command.Rule, cancellationToken);
        await using (await ws.Rules.LockAsync(company.Id, cancellationToken))
        {
            var rule = await ws.Rules.GetAsync(company.Id, command.Id, cancellationToken) ?? throw new NotFoundException("Approval rule", command.Id);
            RuleMapping.ExpectVersion(ws.Rules, rule, command.RowVersion);
            var before = RuleMapping.Snapshot(rule);
            rule.Update(input);
            await ws.EnsureUnambiguousAsync(rule, cancellationToken);
            await ws.Audit.RecordAsync(RuleMapping.Audit("workflow.rule.updated", rule, $"Approval rule '{rule.Name}' changed.", before, RuleMapping.Snapshot(rule)), cancellationToken);
            await ws.UnitOfWork.SaveChangesAsync(cancellationToken);
            return await ws.ToDtoAsync(rule, cancellationToken);
        }
    }
}

public static class SetApprovalRuleStatusHandler
{
    public static async Task<ApprovalRuleDto> Handle(SetApprovalRuleStatus command, RuleWorkspace ws, CancellationToken cancellationToken)
    {
        var company = await ws.Guard.RequireActiveCompanyAsync(cancellationToken);
        await using (await ws.Rules.LockAsync(company.Id, cancellationToken))
        {
            var rule = await ws.Rules.GetAsync(company.Id, command.Id, cancellationToken) ?? throw new NotFoundException("Approval rule", command.Id);
            RuleMapping.ExpectVersion(ws.Rules, rule, command.RowVersion);
            if (rule.Active == command.Active)
            {
                return await ws.ToDtoAsync(rule, cancellationToken);
            }

            if (command.Active)
            {
                rule.Reactivate();
                await ws.EnsureUnambiguousAsync(rule, cancellationToken);
            }
            else
            {
                rule.Deactivate();
            }

            var action = command.Active ? "workflow.rule.reactivated" : "workflow.rule.deactivated";
            await ws.Audit.RecordAsync(RuleMapping.Audit(action, rule, $"Approval rule '{rule.Name}' {(command.Active ? "reactivated" : "deactivated")}.",
                new Dictionary<string, object?> { ["active"] = !command.Active }, new Dictionary<string, object?> { ["active"] = command.Active }), cancellationToken);
            await ws.UnitOfWork.SaveChangesAsync(cancellationToken);
            return await ws.ToDtoAsync(rule, cancellationToken);
        }
    }
}

public static class RuleQueryHandler
{
    public static async Task<IReadOnlyList<ApprovalRuleDto>> Handle(ListApprovalRules query, RuleWorkspace ws, CancellationToken cancellationToken)
    {
        var company = await ws.Guard.RequireCompanyAsync(cancellationToken);
        var result = new List<ApprovalRuleDto>();
        foreach (var rule in await ws.Rules.ListAsync(company.Id, query.TransactionType, cancellationToken))
        {
            result.Add(await ws.ToDtoAsync(rule, cancellationToken));
        }

        return result;
    }

    public static async Task<ApprovalRuleDto> Handle(GetApprovalRule query, RuleWorkspace ws, CancellationToken cancellationToken)
    {
        var company = await ws.Guard.RequireCompanyAsync(cancellationToken);
        var rule = await ws.Rules.GetAsync(company.Id, query.Id, cancellationToken) ?? throw new NotFoundException("Approval rule", query.Id);
        return await ws.ToDtoAsync(rule, cancellationToken);
    }

    public static async Task<IReadOnlyList<ApproverRoleDto>> Handle(ListApproverRoles query, RuleWorkspace ws, CancellationToken cancellationToken)
    {
        var company = await ws.Guard.RequireCompanyAsync(cancellationToken);
        return await ws.Approvers.RolesAsync(company.Id, cancellationToken);
    }
}
