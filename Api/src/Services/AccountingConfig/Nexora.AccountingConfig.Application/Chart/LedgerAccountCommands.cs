using FluentValidation;
using Nexora.AccountingConfig.Application.Organizations;
using Nexora.AccountingConfig.Domain.Chart;
using Nexora.AccountingConfig.Domain.Organizations;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.IntegrationEvents.Accounting;
using Nexora.Contracts.IntegrationEvents.Organizations;

namespace Nexora.AccountingConfig.Application.Chart;

/// <summary>Attributes of a ledger account in a request (<see cref="CreateLedgerAccount"/>, <see cref="UpdateLedgerAccount"/>).</summary>
public sealed record LedgerAccountInput(
    Guid GroupId,
    string Code,
    string Name,
    string? Description,
    bool IsContra,
    string StatementClassificationCode,
    string? CashFlowCategory,
    bool IsPostingAllowed,
    string? ControlKind,
    int SortOrder,
    bool? IsOpeningDifference = null,
    bool? IsRetainedEarnings = null)
{
    public LedgerAccountDetails ToDetails() =>
        new(Code, Name, Description, IsContra, StatementClassificationCode, CashFlowCategory ?? string.Empty, IsPostingAllowed, ControlKind, SortOrder);
}

public sealed record CreateLedgerAccount(LedgerAccountInput Account);

public sealed record UpdateLedgerAccount(Guid Id, LedgerAccountInput Account, uint RowVersion);

public sealed record SetLedgerAccountStatus(Guid Id, bool Active, uint RowVersion);

public sealed class LedgerAccountInputValidator : AbstractValidator<LedgerAccountInput>
{
    public LedgerAccountInputValidator()
    {
        RuleFor(a => a.GroupId).NotEmpty();
        RuleFor(a => a.Code).Must(c => ChartCodes.IsValid(ChartCodes.Normalize(c))).WithErrorCode(ChartErrors.CodeInvalid)
            .WithMessage("Code must be 1-30 letters, digits, '.', '-' or '_'.");
        RuleFor(a => a.Name).NotEmpty().MaximumLength(LedgerAccount.NameMaxLength);
        RuleFor(a => a.Description).MaximumLength(LedgerAccount.DescriptionMaxLength);
        RuleFor(a => a.StatementClassificationCode).NotEmpty().WithErrorCode(ChartErrors.ClassificationMismatch);
        RuleFor(a => a.SortOrder).GreaterThanOrEqualTo(0);
    }
}

public sealed class CreateLedgerAccountValidator : AbstractValidator<CreateLedgerAccount>
{
    public CreateLedgerAccountValidator() => RuleFor(c => c.Account).NotNull().SetValidator(new LedgerAccountInputValidator());
}

public sealed class UpdateLedgerAccountValidator : AbstractValidator<UpdateLedgerAccount>
{
    public UpdateLedgerAccountValidator() => RuleFor(c => c.Account).NotNull().SetValidator(new LedgerAccountInputValidator());
}

public static class CreateLedgerAccountHandler
{
    public static async Task<LedgerAccountDto> Handle(
        CreateLedgerAccount command, FinancialEntityGuard guard, ChartRules rules, IChartRepository repository,
        IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var currency = LedgerAccountEvents.BaseCurrency(company);
        await using (await repository.LockChartAsync(company.Id, cancellationToken))
        {
            var group = await LedgerAccountEvents.ActiveGroupAsync(rules, company.Id, command.Account.GroupId, cancellationToken);
            var type = await rules.TypeAsync(group.AccountTypeCode, cancellationToken);
            var details = await rules.CheckAccountDetailsAsync(type, command.Account.ToDetails(), cancellationToken);
            await rules.EnsureUniqueCodeAsync(company.Id, ChartCodes.Normalize(details.Code), null, cancellationToken);
            var account = LedgerAccount.Create(group, type, details, currency);
            await AccountFlags.ApplyAsync(account, command.Account.IsOpeningDifference, command.Account.IsRetainedEarnings, repository, null, cancellationToken);
            repository.Add(account);
            await publisher.PublishAsync(LedgerAccountEvents.Created(account));
            await audit.RecordAsync(ChartAudit.Entry("accounts.coa.account-created", $"Ledger account {account.Code} created.", "LedgerAccount", account.Id, null, ChartAudit.Snapshot(account)), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return LedgerAccountEvents.ToDto(account, group);
        }
    }
}

public static class UpdateLedgerAccountHandler
{
    public static async Task<LedgerAccountDto> Handle(
        UpdateLedgerAccount command, FinancialEntityGuard guard, ChartRules rules, IChartRepository repository, IAccountActivityChecker activity,
        IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        await using (await repository.LockChartAsync(company.Id, cancellationToken))
        {
            var account = await rules.AccountAsync(company.Id, command.Id, cancellationToken);
            rules.ExpectVersion(account, account.RowVersion, command.RowVersion);
            var group = await TargetGroupAsync(account, command.Account.GroupId, rules, cancellationToken);
            var type = await rules.TypeAsync(group.AccountTypeCode, cancellationToken);
            var details = await rules.CheckAccountDetailsAsync(type, command.Account.ToDetails(), cancellationToken);
            await CheckCodeChangeAsync(account, ChartCodes.Normalize(details.Code), rules, activity, cancellationToken);

            var before = ChartAudit.Snapshot(account);
            account.Apply(group, type, details);
            await AccountFlags.ApplyAsync(account, command.Account.IsOpeningDifference, command.Account.IsRetainedEarnings, repository, activity, cancellationToken);
            var (previous, current) = AuditChanges.Diff(before, ChartAudit.Snapshot(account));
            if (current is { Count: > 0 })
            {
                await publisher.PublishAsync(new LedgerAccountUpdatedV1(account.Id, account.Code, account.Name, current.Keys.ToList()) { OrganizationId = account.OrganizationId });
                await audit.RecordAsync(ChartAudit.Entry("accounts.coa.account-updated", $"Ledger account {account.Code} updated.", "LedgerAccount", account.Id, previous, current), cancellationToken);
                await unitOfWork.SaveChangesAsync(cancellationToken);
            }

            return LedgerAccountEvents.ToDto(account, group);
        }
    }

    /// <summary>The current group, or another active group of the same type (accounts move only within their type).</summary>
    private static async Task<AccountGroup> TargetGroupAsync(LedgerAccount account, Guid groupId, ChartRules rules, CancellationToken cancellationToken)
    {
        if (groupId == account.GroupId)
        {
            return await rules.GroupAsync(account.OrganizationId, groupId, cancellationToken);
        }

        var group = await LedgerAccountEvents.ActiveGroupAsync(rules, account.OrganizationId, groupId, cancellationToken);
        return group.AccountTypeCode == account.AccountTypeCode
            ? group
            : throw ChartErrors.Invalid(ChartErrors.GroupTypeMismatch, "groupId", "An account can move only to a group of the same account type.");
    }

    private static async Task CheckCodeChangeAsync(LedgerAccount account, string code, ChartRules rules, IAccountActivityChecker activity, CancellationToken cancellationToken)
    {
        if (code == account.Code)
        {
            return;
        }

        await rules.EnsureUniqueCodeAsync(account.OrganizationId, code, account.Id, cancellationToken);
        var facts = await activity.GetAsync(account.OrganizationId, [account.Id], cancellationToken);
        if (facts.TryGetValue(account.Id, out var fact) && fact.HasPostings)
        {
            throw new ConflictException(ChartErrors.CodeLocked, "The account code cannot change after the first posting.");
        }
    }
}

public static class SetLedgerAccountStatusHandler
{
    public static async Task<LedgerAccountDto> Handle(
        SetLedgerAccountStatus command, FinancialEntityGuard guard, ChartRules rules, IAccountActivityChecker activity,
        IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var account = await rules.AccountAsync(company.Id, command.Id, cancellationToken);
        rules.ExpectVersion(account, account.RowVersion, command.RowVersion);
        var group = await rules.GroupAsync(company.Id, account.GroupId, cancellationToken);
        if (account.Active == command.Active)
        {
            return LedgerAccountEvents.ToDto(account, group);
        }

        await CheckTransitionAsync(account, group, command.Active, activity, cancellationToken);
        account.SetActive(command.Active);
        var action = command.Active ? "accounts.coa.account-reactivated" : "accounts.coa.account-deactivated";
        await publisher.PublishAsync(new LedgerAccountStatusChangedV1(account.Id, OrganizationStatusValues.From(account.Active)) { OrganizationId = account.OrganizationId });
        await audit.RecordAsync(ChartAudit.Entry(action, $"Ledger account {account.Code} {(command.Active ? "reactivated" : "deactivated")}.", "LedgerAccount", account.Id,
            new Dictionary<string, object?> { ["active"] = !command.Active }, new Dictionary<string, object?> { ["active"] = command.Active }), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return LedgerAccountEvents.ToDto(account, group);
    }

    private static async Task CheckTransitionAsync(LedgerAccount account, AccountGroup group, bool activate, IAccountActivityChecker activity, CancellationToken cancellationToken)
    {
        if (activate)
        {
            if (!group.Active)
            {
                throw new ConflictException(ChartErrors.ParentInactive, "The account's group is inactive; reactivate it first.");
            }

            return;
        }

        if (account.IsOpeningDifference || account.IsRetainedEarnings)
        {
            throw new ConflictException(AccountFlags.FlagInUse, "The account carries the opening balance difference or retained earnings flag; remove the flag before deactivating it.");
        }

        var facts = await activity.GetAsync(account.OrganizationId, [account.Id], cancellationToken);
        if (facts.TryGetValue(account.Id, out var fact) && (!fact.BalanceIsZero || fact.PendingJournalCount > 0))
        {
            throw new ConflictException(ChartErrors.AccountInUse, "The account has a balance or pending journals; it cannot be deactivated yet.");
        }
    }
}

/// <summary>Events, DTOs and shared lookups of ledger accounts.</summary>
public static class LedgerAccountEvents
{
    public static LedgerAccountCreatedV1 Created(LedgerAccount account) =>
        new(account.Id, account.GroupId, account.Code, account.Name, account.AccountTypeCode, account.NormalBalance,
            account.StatementClassificationCode, account.CashFlowCategory, account.ControlKind, account.IsPostingAllowed)
        { OrganizationId = account.OrganizationId };

    public static LedgerAccountDto ToDto(LedgerAccount account, AccountGroup group) =>
        new(account.Id, account.GroupId, group.Code, group.Name, account.AccountTypeCode, account.Code, account.Name, account.Description,
            account.NormalBalance, account.IsContra, account.StatementClassificationCode, account.CashFlowCategory, account.IsPostingAllowed,
            account.ControlKind, account.CurrencyCode, account.SortOrder, account.Active, account.RowVersion, account.IsOpeningDifference, account.IsRetainedEarnings);

    /// <summary>The company's base currency (accounts are in the base currency in 2A, D10).</summary>
    public static string BaseCurrency(AccountingOrganization company) =>
        company.BaseCurrencyCode ?? throw ChartErrors.Invalid(ChartErrors.NoBaseCurrency, "organizationId", "The company has no base currency; set it in Organisations first.");

    public static async Task<AccountGroup> ActiveGroupAsync(ChartRules rules, Guid organizationId, Guid groupId, CancellationToken cancellationToken)
    {
        var group = await rules.GroupAsync(organizationId, groupId, cancellationToken);
        return group.Active ? group : throw new ConflictException(ChartErrors.ParentInactive, "The group is inactive; reactivate it first.");
    }
}
