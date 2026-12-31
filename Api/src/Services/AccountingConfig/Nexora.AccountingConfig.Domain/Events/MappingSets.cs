using Nexora.BuildingBlocks.Domain;

namespace Nexora.AccountingConfig.Domain.Events;

/// <summary>
/// A seeded mapping set (OperationalAccountingEvents.md §2): accounts and company-wide mapping rules for one chart standard,
/// loaded from a data file at start-up. Reference data: never edited through the API; every version stays available.
/// </summary>
public sealed class MappingSetTemplate
{
    public const int CodeMaxLength = 60;

    private readonly List<MappingSetTemplateAccount> accounts = [];
    private readonly List<MappingSetTemplateRule> rules = [];

    private MappingSetTemplate()
    {
    }

    public Guid Id { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public int Version { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string? Description { get; private set; }

    /// <summary>The accounting standard the company's chart must follow (<c>IND_AS</c>).</summary>
    public string AccountingStandard { get; private set; } = string.Empty;

    /// <summary>The chart template the set is written for (information: account codes and groups come from it).</summary>
    public string ChartTemplateCode { get; private set; } = string.Empty;

    public DateTimeOffset LoadedAt { get; private set; }

    public IReadOnlyList<MappingSetTemplateAccount> Accounts => accounts;

    public IReadOnlyList<MappingSetTemplateRule> Rules => rules;

    public static MappingSetTemplate Create(string code, int version, string name, string? description, string accountingStandard, string chartTemplateCode,
        IEnumerable<MappingSetTemplateAccount> templateAccounts, IEnumerable<MappingSetTemplateRule> templateRules, DateTimeOffset loadedAt)
    {
        var template = new MappingSetTemplate
        {
            Id = Guid.CreateVersion7(),
            Code = code,
            Version = version,
            Name = name,
            Description = description,
            AccountingStandard = accountingStandard,
            ChartTemplateCode = chartTemplateCode,
            LoadedAt = loadedAt,
        };
        template.accounts.AddRange(templateAccounts);
        template.rules.AddRange(templateRules);
        return template;
    }
}

/// <summary>An account the set uses: expected in the chart (<see cref="IsNew"/> false) or created when its code is free.</summary>
public sealed class MappingSetTemplateAccount
{
    private MappingSetTemplateAccount()
    {
    }

    public MappingSetTemplateAccount(int lineNo, string code, string name, string groupCode, string accountTypeCode, string? statementClassificationCode, bool isNew)
    {
        Id = Guid.CreateVersion7();
        LineNo = lineNo;
        Code = code;
        Name = name;
        GroupCode = groupCode;
        AccountTypeCode = accountTypeCode;
        StatementClassificationCode = statementClassificationCode;
        IsNew = isNew;
    }

    public Guid Id { get; private set; }

    public Guid TemplateId { get; private set; }

    public int LineNo { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    /// <summary>The parent group code in the chart standard (where a new account is created).</summary>
    public string GroupCode { get; private set; } = string.Empty;

    /// <summary>The account type an existing account with the code must have.</summary>
    public string AccountTypeCode { get; private set; } = string.Empty;

    /// <summary>Statement classification of a created account (required for new accounts).</summary>
    public string? StatementClassificationCode { get; private set; }

    public bool IsNew { get; private set; }
}

/// <summary>A company-wide rule of the set: a fixed account (by code) or a role for one event component and side.</summary>
public sealed class MappingSetTemplateRule
{
    private MappingSetTemplateRule()
    {
    }

    public MappingSetTemplateRule(int lineNo, string eventCode, string component, string side, string accountSource, string? accountCode, string? accountRole)
    {
        Id = Guid.CreateVersion7();
        LineNo = lineNo;
        EventCode = eventCode;
        Component = component;
        Side = side;
        AccountSource = accountSource;
        AccountCode = accountCode;
        AccountRole = accountRole;
    }

    public Guid Id { get; private set; }

    public Guid TemplateId { get; private set; }

    public int LineNo { get; private set; }

    public string EventCode { get; private set; } = string.Empty;

    public string Component { get; private set; } = string.Empty;

    public string Side { get; private set; } = MappingSides.Debit;

    public string AccountSource { get; private set; } = AccountSources.Fixed;

    public string? AccountCode { get; private set; }

    public string? AccountRole { get; private set; }

    /// <summary>The target as shown on the preview: the account code or the role name.</summary>
    public string Target => AccountSource == AccountSources.Fixed ? AccountCode ?? string.Empty : AccountRole ?? string.Empty;
}

/// <summary>
/// One application of a mapping set to a company (append-only, OperationalAccountingEvents.md MS-R5 / MS-R6). The audit columns
/// record who applied it and when.
/// </summary>
public sealed class MappingSetApplication : AuditableAggregateRoot<Guid>, IOrganizationScoped
{
    private MappingSetApplication()
    {
    }

    public Guid OrganizationId { get; private set; }

    public Guid TemplateId { get; private set; }

    public string TemplateCode { get; private set; } = string.Empty;

    public int TemplateVersion { get; private set; }

    public int AccountsCreated { get; private set; }

    public int AccountsUsed { get; private set; }

    public int RulesAdded { get; private set; }

    public int RulesKept { get; private set; }

    /// <summary>JSON with the ids of the created accounts and the added rules.</summary>
    public string Summary { get; private set; } = "{}";

    public static MappingSetApplication Record(Guid organizationId, MappingSetTemplate template, int accountsCreated, int accountsUsed, int rulesAdded, int rulesKept, string summary)
    {
        ArgumentNullException.ThrowIfNull(template);
        return new MappingSetApplication
        {
            Id = Guid.CreateVersion7(),
            OrganizationId = organizationId,
            TemplateId = template.Id,
            TemplateCode = template.Code,
            TemplateVersion = template.Version,
            AccountsCreated = accountsCreated,
            AccountsUsed = accountsUsed,
            RulesAdded = rulesAdded,
            RulesKept = rulesKept,
            Summary = summary,
        };
    }
}
