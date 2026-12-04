using Nexora.BuildingBlocks.Domain;

namespace Nexora.AccountingConfig.Domain.Chart;

/// <summary>The editable attributes of a ledger account (create and update).</summary>
/// <param name="Code">Account code as typed.</param>
/// <param name="Name">Display name.</param>
/// <param name="Description">Usage notes.</param>
/// <param name="IsContra">Normal balance is the opposite of the type's.</param>
/// <param name="StatementClassificationCode">Statement line family (must belong to the type).</param>
/// <param name="CashFlowCategory">One of <see cref="CashFlowCategories"/>.</param>
/// <param name="IsPostingAllowed">May receive postings.</param>
/// <param name="ControlKind">One of <see cref="ControlKinds"/>, or null.</param>
/// <param name="SortOrder">Order within the group.</param>
public sealed record LedgerAccountDetails(
    string Code,
    string Name,
    string? Description,
    bool IsContra,
    string StatementClassificationCode,
    string CashFlowCategory,
    bool IsPostingAllowed,
    string? ControlKind,
    int SortOrder);

/// <summary>
/// A leaf of the chart that receives postings (ChartOfAccounts.md §1.4). The type comes from the group; the normal
/// balance from the type, or its opposite for a contra account. Never deleted once created: deactivated instead.
/// </summary>
public sealed class LedgerAccount : AuditableAggregateRoot<Guid>, IOrganizationScoped
{
    public const int NameMaxLength = 200;
    public const int DescriptionMaxLength = 1000;

    private LedgerAccount()
    {
    }

    public Guid OrganizationId { get; private set; }

    public Guid GroupId { get; private set; }

    public string AccountTypeCode { get; private set; } = string.Empty;

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public string? Description { get; private set; }

    public string NormalBalance { get; private set; } = string.Empty;

    public bool IsContra { get; private set; }

    public string StatementClassificationCode { get; private set; } = string.Empty;

    public string CashFlowCategory { get; private set; } = string.Empty;

    public bool IsPostingAllowed { get; private set; }

    public string? ControlKind { get; private set; }

    /// <summary>Account currency: the company's base currency in 2A.</summary>
    public string CurrencyCode { get; private set; } = string.Empty;

    public int SortOrder { get; private set; }

    public bool Active { get; private set; }

    /// <summary>Receives the opening-balance difference (one per company, OpeningBalances.md §1.1).</summary>
    public bool IsOpeningDifference { get; private set; }

    /// <summary>Receives the year-end result (one per company, YearEndClosing.md).</summary>
    public bool IsRetainedEarnings { get; private set; }

    public uint RowVersion { get; private set; }

    /// <summary>Whether the account may carry the flags: active, posting allowed, no control kind; opening difference on Equity / Liability, retained earnings on Equity.</summary>
    public string? FlagProblem(bool openingDifference, bool retainedEarnings)
    {
        if (!openingDifference && !retainedEarnings)
        {
            return null;
        }

        if (!Active || !IsPostingAllowed || ControlKind is not null)
        {
            return "Only an active, posting-allowed account without control kind can carry this flag.";
        }

        if (openingDifference && AccountTypeCode is not ("EQUITY" or "LIABILITY"))
        {
            return "The opening balance difference account must be an Equity or Liability account.";
        }

        return retainedEarnings && AccountTypeCode != "EQUITY" ? "The retained earnings account must be an Equity account." : null;
    }

    public void SetFlags(bool openingDifference, bool retainedEarnings)
    {
        if (FlagProblem(openingDifference, retainedEarnings) is { } problem)
        {
            throw new DomainException("coa.flag_invalid", problem);
        }

        IsOpeningDifference = openingDifference;
        IsRetainedEarnings = retainedEarnings;
    }

    public static LedgerAccount Create(AccountGroup group, AccountType type, LedgerAccountDetails details, string currencyCode)
    {
        ArgumentNullException.ThrowIfNull(group);
        var account = new LedgerAccount
        {
            Id = Guid.CreateVersion7(),
            OrganizationId = group.OrganizationId,
            CurrencyCode = currencyCode.Trim().ToUpperInvariant(),
            Active = true,
        };
        account.Apply(group, type, details);
        return account;
    }

    /// <summary>Applies the editable attributes; <paramref name="group"/> may be another group of the same type.</summary>
    public void Apply(AccountGroup group, AccountType type, LedgerAccountDetails details)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(details);
        GroupId = group.Id;
        AccountTypeCode = group.AccountTypeCode;
        Code = ChartCodes.Normalize(details.Code);
        Name = details.Name.Trim();
        Description = string.IsNullOrWhiteSpace(details.Description) ? null : details.Description.Trim();
        IsContra = details.IsContra;
        NormalBalance = details.IsContra ? NormalBalances.Opposite(type.NormalBalance) : type.NormalBalance;
        StatementClassificationCode = details.StatementClassificationCode;
        CashFlowCategory = details.CashFlowCategory;
        IsPostingAllowed = details.IsPostingAllowed;
        ControlKind = string.IsNullOrWhiteSpace(details.ControlKind) ? null : details.ControlKind;
        SortOrder = details.SortOrder;
    }

    public void SetActive(bool active) => Active = active;
}
