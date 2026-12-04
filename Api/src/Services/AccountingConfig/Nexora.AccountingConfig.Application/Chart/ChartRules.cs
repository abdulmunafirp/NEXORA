using FluentValidation;
using FluentValidation.Results;
using Nexora.AccountingConfig.Domain.Chart;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;

namespace Nexora.AccountingConfig.Application.Chart;

/// <summary>Error codes of the Chart of Accounts (ChartOfAccounts.md).</summary>
public static class ChartErrors
{
    public const string CodeInvalid = "coa.code_invalid";
    public const string CodeExists = "coa.code_exists";
    public const string CodeLocked = "coa.code_locked";
    public const string AccountTypeInvalid = "coa.account_type_invalid";
    public const string MaxDepthExceeded = "coa.max_depth_exceeded";
    public const string ParentInactive = "coa.parent_inactive";
    public const string GroupHasActiveChildren = "coa.group_has_active_children";
    public const string ClassificationMismatch = "coa.classification_type_mismatch";
    public const string CashFlowInvalid = "coa.cash_flow_invalid";
    public const string ControlKindInvalid = "coa.control_kind_invalid";
    public const string CashControlCategory = "coa.cash_control_category";
    public const string GroupTypeMismatch = "coa.group_type_mismatch";
    public const string AccountInUse = "coa.account_in_use";
    public const string NotEmpty = "coa.not_empty";
    public const string StandardInvalid = "coa.standard_invalid";
    public const string StandardRecorded = "coa.standard_already_recorded";
    public const string NoBaseCurrency = "organization_no_base_currency";
    public const string ConcurrencyConflict = "concurrency_conflict";

    public static ValidationException Invalid(string code, string field, string message) =>
        new([new ValidationFailure(field, message) { ErrorCode = code }]);
}

/// <summary>
/// Chart settings of a company from the Configuration service (<c>accounts.coa.max-depth</c>). A port of its own: the
/// settings client is registered by a factory, which Wolverine's generated handler code cannot construct, so the
/// implementation resolves it from the request's services.
/// </summary>
public interface IChartSettings
{
    /// <exception cref="DependencyUnavailableException">The Configuration service could not answer.</exception>
    Task<int> MaxDepthAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>The global default standard (<c>accounts.coa.default-standard</c>); an unreadable value falls back to IFRS.</summary>
    /// <exception cref="DependencyUnavailableException">The Configuration service could not answer.</exception>
    Task<string> DefaultStandardAsync(Guid organizationId, CancellationToken cancellationToken);
}

/// <summary>Rules shared by the chart use cases that need other rows or settings.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class ChartRules(IChartRepository repository, IChartSettings settings)
{
    public async Task<AccountType> TypeAsync(string? code, CancellationToken cancellationToken) =>
        (await repository.ListAccountTypesAsync(cancellationToken)).FirstOrDefault(t => t.Code == code)
        ?? throw ChartErrors.Invalid(ChartErrors.AccountTypeInvalid, "accountTypeCode", $"Account type must be one of {string.Join(", ", AccountTypeCodes.All)}.");

    public async Task<AccountGroup> GroupAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        await repository.GetGroupAsync(organizationId, id, cancellationToken) ?? throw new NotFoundException("Account group", id);

    public async Task<LedgerAccount> AccountAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        await repository.GetAccountAsync(organizationId, id, cancellationToken) ?? throw new NotFoundException("Ledger account", id);

    public async Task EnsureUniqueCodeAsync(Guid organizationId, string code, Guid? exceptId, CancellationToken cancellationToken)
    {
        if (await repository.CodeExistsAsync(organizationId, code, exceptId, cancellationToken))
        {
            throw new ConflictException(ChartErrors.CodeExists, $"The code '{code}' is already used by a group or account of this company (codes are compared ignoring case).");
        }
    }

    public async Task EnsureDepthAsync(Guid organizationId, int depth, CancellationToken cancellationToken)
    {
        var max = await settings.MaxDepthAsync(organizationId, cancellationToken);
        if (depth > max)
        {
            throw ChartErrors.Invalid(ChartErrors.MaxDepthExceeded, "parentId", $"Account groups may be nested at most {max} levels deep (setting accounts.coa.max-depth).");
        }
    }

    /// <summary>Classification, cash-flow category and control kind of an account of <paramref name="type"/>; returns the details with defaults applied.</summary>
    public async Task<LedgerAccountDetails> CheckAccountDetailsAsync(AccountType type, LedgerAccountDetails details, CancellationToken cancellationToken)
    {
        var classification = (await repository.ListClassificationsAsync(cancellationToken)).FirstOrDefault(c => c.Code == details.StatementClassificationCode);
        if (classification is null || classification.AccountTypeCode != type.Code)
        {
            throw ChartErrors.Invalid(ChartErrors.ClassificationMismatch, "statementClassificationCode", $"The statement classification must be one of the {type.Name} classifications.");
        }

        var cashFlow = string.IsNullOrWhiteSpace(details.CashFlowCategory) ? CashFlowCategories.DefaultFor(type.Code) : details.CashFlowCategory;
        var control = string.IsNullOrWhiteSpace(details.ControlKind) ? null : details.ControlKind;
        CheckCategories(cashFlow, control);
        return details with { CashFlowCategory = cashFlow, ControlKind = control };
    }

    private static void CheckCategories(string cashFlow, string? control)
    {
        if (!CashFlowCategories.All.Contains(cashFlow))
        {
            throw ChartErrors.Invalid(ChartErrors.CashFlowInvalid, "cashFlowCategory", $"Cash-flow category must be one of {string.Join(", ", CashFlowCategories.All)}.");
        }

        if (control is not null && !ControlKinds.All.Contains(control))
        {
            throw ChartErrors.Invalid(ChartErrors.ControlKindInvalid, "controlKind", $"Control kind must be empty or one of {string.Join(", ", ControlKinds.All)}.");
        }

        if (ControlKinds.RequiresCashCategory(control) && cashFlow != CashFlowCategories.Cash)
        {
            throw ChartErrors.Invalid(ChartErrors.CashControlCategory, "cashFlowCategory", "Cash and bank control accounts must use the cash-flow category Cash.");
        }
    }

    /// <summary>The row version check of an edit: 409 when the client's version is stale.</summary>
    public void ExpectVersion(object entity, uint current, uint expected)
    {
        if (current != expected)
        {
            throw new ConflictException(ChartErrors.ConcurrencyConflict, "The record was changed by someone else. Reload it and try again.");
        }

        repository.ExpectVersion(entity, expected);
    }
}

/// <summary>Audit records of the Chart of Accounts (category <c>MasterData</c>).</summary>
public static class ChartAudit
{
    public static AuditEntry Entry(string action, string summary, string entityType, Guid id, IReadOnlyDictionary<string, object?>? previous, IReadOnlyDictionary<string, object?>? current) => new()
    {
        Category = AuditCategories.MasterData,
        Action = action,
        Summary = summary,
        EntityType = entityType,
        EntityId = id.ToString(),
        PreviousValues = previous,
        NewValues = current,
    };

    public static Dictionary<string, object?> Snapshot(AccountGroup group) => new()
    {
        ["code"] = group.Code,
        ["name"] = group.Name,
        ["parentId"] = group.ParentId,
        ["accountTypeCode"] = group.AccountTypeCode,
        ["sortOrder"] = group.SortOrder,
        ["active"] = group.Active,
    };

    public static Dictionary<string, object?> Snapshot(LedgerAccount account) => new()
    {
        ["code"] = account.Code,
        ["name"] = account.Name,
        ["description"] = account.Description,
        ["groupId"] = account.GroupId,
        ["accountTypeCode"] = account.AccountTypeCode,
        ["normalBalance"] = account.NormalBalance,
        ["isContra"] = account.IsContra,
        ["statementClassificationCode"] = account.StatementClassificationCode,
        ["cashFlowCategory"] = account.CashFlowCategory,
        ["isPostingAllowed"] = account.IsPostingAllowed,
        ["controlKind"] = account.ControlKind,
        ["currencyCode"] = account.CurrencyCode,
        ["sortOrder"] = account.SortOrder,
        ["active"] = account.Active,
        ["isOpeningDifference"] = account.IsOpeningDifference,
        ["isRetainedEarnings"] = account.IsRetainedEarnings,
    };
}
