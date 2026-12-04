using FluentValidation;
using Nexora.AccountingConfig.Application.Organizations;
using Nexora.AccountingConfig.Domain.Chart;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.IntegrationEvents.Accounting;

namespace Nexora.AccountingConfig.Application.Chart;

/// <summary>Creates a root group (with <paramref name="AccountTypeCode"/>) or a child group (with <paramref name="ParentId"/>).</summary>
public sealed record CreateAccountGroup(Guid? ParentId, string? AccountTypeCode, string Code, string Name, int SortOrder);

public sealed record UpdateAccountGroup(Guid Id, string Code, string Name, int SortOrder, uint RowVersion);

public sealed record SetAccountGroupStatus(Guid Id, bool Active, uint RowVersion);

public sealed class CreateAccountGroupValidator : AbstractValidator<CreateAccountGroup>
{
    public CreateAccountGroupValidator()
    {
        RuleFor(c => c.Code).Must(c => ChartCodes.IsValid(ChartCodes.Normalize(c))).WithErrorCode(ChartErrors.CodeInvalid)
            .WithMessage("Code must be 1-30 letters, digits, '.', '-' or '_'.");
        RuleFor(c => c.Name).NotEmpty().MaximumLength(AccountGroup.NameMaxLength);
        RuleFor(c => c.SortOrder).GreaterThanOrEqualTo(0);
        RuleFor(c => c.AccountTypeCode).NotEmpty().When(c => c.ParentId is null).WithErrorCode(ChartErrors.AccountTypeInvalid)
            .WithMessage("A root group needs an account type.");
    }
}

public sealed class UpdateAccountGroupValidator : AbstractValidator<UpdateAccountGroup>
{
    public UpdateAccountGroupValidator()
    {
        RuleFor(c => c.Code).Must(c => ChartCodes.IsValid(ChartCodes.Normalize(c))).WithErrorCode(ChartErrors.CodeInvalid)
            .WithMessage("Code must be 1-30 letters, digits, '.', '-' or '_'.");
        RuleFor(c => c.Name).NotEmpty().MaximumLength(AccountGroup.NameMaxLength);
        RuleFor(c => c.SortOrder).GreaterThanOrEqualTo(0);
    }
}

public static class CreateAccountGroupHandler
{
    public static async Task<AccountGroupDto> Handle(
        CreateAccountGroup command, FinancialEntityGuard guard, ChartRules rules, IChartRepository repository, ChartProfileRecorder profiles, IChartSettings settings,
        IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var group = await NewGroupAsync(command, company.Id, rules, cancellationToken);
        await using (await repository.LockChartAsync(company.Id, cancellationToken))
        {
            await rules.EnsureUniqueCodeAsync(company.Id, group.Code, null, cancellationToken);
            await RecordDefaultStandardAsync(company.Id, repository, profiles, settings, cancellationToken);
            repository.Add(group);
            await publisher.PublishAsync(AccountGroupEvents.Changed(group, AccountGroupChanges.Created));
            await audit.RecordAsync(ChartAudit.Entry("accounts.coa.group-created", $"Account group {group.Code} created.", "AccountGroup", group.Id, null, ChartAudit.Snapshot(group)), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return AccountGroupEvents.ToDto(group);
    }

    /// <summary>The first group of an empty chart without a recorded standard records the default standard (source Manual).</summary>
    private static async Task RecordDefaultStandardAsync(Guid organizationId, IChartRepository repository, ChartProfileRecorder profiles, IChartSettings settings, CancellationToken cancellationToken)
    {
        if (await repository.HasAnyNodeAsync(organizationId, cancellationToken) || await repository.GetProfileAsync(organizationId, cancellationToken) is not null)
        {
            return;
        }

        await profiles.RecordAsync(organizationId, await settings.DefaultStandardAsync(organizationId, cancellationToken), ChartProfileSources.Manual, null, cancellationToken);
    }

    private static async Task<AccountGroup> NewGroupAsync(CreateAccountGroup command, Guid organizationId, ChartRules rules, CancellationToken cancellationToken)
    {
        if (command.ParentId is not { } parentId)
        {
            var type = await rules.TypeAsync(command.AccountTypeCode, cancellationToken);
            return AccountGroup.CreateRoot(organizationId, type.Code, command.Code, command.Name, command.SortOrder);
        }

        var parent = await rules.GroupAsync(organizationId, parentId, cancellationToken);
        if (!parent.Active)
        {
            throw new ConflictException(ChartErrors.ParentInactive, "The parent group is inactive; reactivate it first.");
        }

        await rules.EnsureDepthAsync(organizationId, parent.Depth + 1, cancellationToken);
        return AccountGroup.CreateChild(parent, command.Code, command.Name, command.SortOrder);
    }
}

public static class UpdateAccountGroupHandler
{
    public static async Task<AccountGroupDto> Handle(
        UpdateAccountGroup command, FinancialEntityGuard guard, ChartRules rules, IChartRepository repository, IAccountActivityChecker activity,
        IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        await using (await repository.LockChartAsync(company.Id, cancellationToken))
        {
            var group = await rules.GroupAsync(company.Id, command.Id, cancellationToken);
            rules.ExpectVersion(group, group.RowVersion, command.RowVersion);
            var code = ChartCodes.Normalize(command.Code);
            if (code != group.Code)
            {
                await rules.EnsureUniqueCodeAsync(company.Id, code, group.Id, cancellationToken);
                await EnsureNoPostingsBelowAsync(group, repository, activity, cancellationToken);
            }

            var before = ChartAudit.Snapshot(group);
            group.Update(code, command.Name, command.SortOrder);
            var (previous, current) = AuditChanges.Diff(before, ChartAudit.Snapshot(group));
            if (current is { Count: > 0 })
            {
                await publisher.PublishAsync(AccountGroupEvents.Changed(group, AccountGroupChanges.Updated));
                await audit.RecordAsync(ChartAudit.Entry("accounts.coa.group-updated", $"Account group {group.Code} updated.", "AccountGroup", group.Id, previous, current), cancellationToken);
                await unitOfWork.SaveChangesAsync(cancellationToken);
            }

            return AccountGroupEvents.ToDto(group);
        }
    }

    private static async Task EnsureNoPostingsBelowAsync(AccountGroup group, IChartRepository repository, IAccountActivityChecker activity, CancellationToken cancellationToken)
    {
        var accountIds = await repository.ListAccountIdsInSubtreeAsync(group.OrganizationId, group.Path, cancellationToken);
        if (accountIds.Count == 0)
        {
            return;
        }

        var facts = await activity.GetAsync(group.OrganizationId, accountIds, cancellationToken);
        if (facts.Values.Any(f => f.HasPostings))
        {
            throw new ConflictException(ChartErrors.CodeLocked, "The group code cannot change: accounts below it already have postings.");
        }
    }
}

public static class SetAccountGroupStatusHandler
{
    public static async Task<AccountGroupDto> Handle(
        SetAccountGroupStatus command, FinancialEntityGuard guard, ChartRules rules, IChartRepository repository,
        IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        await using (await repository.LockChartAsync(company.Id, cancellationToken))
        {
            var group = await rules.GroupAsync(company.Id, command.Id, cancellationToken);
            rules.ExpectVersion(group, group.RowVersion, command.RowVersion);
            if (group.Active == command.Active)
            {
                return AccountGroupEvents.ToDto(group);
            }

            await CheckTransitionAsync(group, command.Active, rules, repository, cancellationToken);
            group.SetActive(command.Active);
            var action = command.Active ? "accounts.coa.group-reactivated" : "accounts.coa.group-deactivated";
            await publisher.PublishAsync(AccountGroupEvents.Changed(group, AccountGroupChanges.StatusChanged));
            await audit.RecordAsync(ChartAudit.Entry(action, $"Account group {group.Code} {(command.Active ? "reactivated" : "deactivated")}.", "AccountGroup", group.Id,
                new Dictionary<string, object?> { ["active"] = !command.Active }, new Dictionary<string, object?> { ["active"] = command.Active }), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return AccountGroupEvents.ToDto(group);
        }
    }

    private static async Task CheckTransitionAsync(AccountGroup group, bool activate, ChartRules rules, IChartRepository repository, CancellationToken cancellationToken)
    {
        if (!activate && await repository.HasActiveChildrenAsync(group.Id, cancellationToken))
        {
            throw new ConflictException(ChartErrors.GroupHasActiveChildren, "Deactivate the active groups and accounts below this group first.");
        }

        if (activate && group.ParentId is { } parentId && !(await rules.GroupAsync(group.OrganizationId, parentId, cancellationToken)).Active)
        {
            throw new ConflictException(ChartErrors.ParentInactive, "The parent group is inactive; reactivate it first.");
        }
    }
}

/// <summary>Event and DTO of an account group.</summary>
public static class AccountGroupEvents
{
    public static AccountGroupChangedV1 Changed(AccountGroup group, string change) =>
        new(group.Id, group.ParentId, group.Code, group.Name, group.AccountTypeCode, change, group.Active) { OrganizationId = group.OrganizationId };

    public static AccountGroupDto ToDto(AccountGroup group) =>
        new(group.Id, group.ParentId, group.AccountTypeCode, group.Code, group.Name, group.SortOrder, group.Path, group.Depth, group.Active, group.RowVersion);
}
