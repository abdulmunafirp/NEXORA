namespace Nexora.AccountingConfig.Domain.Chart;

/// <summary>Kinds of template lines.</summary>
public static class TemplateLineKinds
{
    public const string Group = "Group";
    public const string Account = "Account";
}

/// <summary>
/// A standard Chart of Accounts loaded from a JSON file at start-up (ChartOfAccounts.md §1.5, P2A-Q1). Reference data:
/// not auditable, never edited through the API; a new file version replaces the older one.
/// </summary>
public sealed class ChartTemplate
{
    private readonly List<ChartTemplateLine> lines = [];

    private ChartTemplate()
    {
    }

    public Guid Id { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public int Version { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string? Description { get; private set; }

    /// <summary>The standard the template follows (<see cref="AccountingStandards"/>).</summary>
    public string AccountingStandard { get; private set; } = AccountingStandards.Ifrs;

    public bool Active { get; private set; }

    public DateTimeOffset LoadedAt { get; private set; }

    public IReadOnlyList<ChartTemplateLine> Lines => lines;

    public static ChartTemplate Create(string code, int version, string name, string? description, string accountingStandard, IEnumerable<ChartTemplateLine> templateLines, DateTimeOffset loadedAt)
    {
        var template = new ChartTemplate
        {
            Id = Guid.CreateVersion7(),
            Code = code,
            Version = version,
            Name = name,
            Description = description,
            AccountingStandard = accountingStandard,
            Active = true,
            LoadedAt = loadedAt,
        };
        template.lines.AddRange(templateLines);
        return template;
    }

    /// <summary>A newer version of the same template was loaded.</summary>
    public void Retire() => Active = false;
}

/// <summary>One group or account of a template, in file order (parents before children).</summary>
public sealed class ChartTemplateLine
{
    private ChartTemplateLine()
    {
    }

    public ChartTemplateLine(int lineNo, string kind, string? parentCode, string? accountTypeCode, string code, string name, LedgerAccountDetails? account)
    {
        Id = Guid.CreateVersion7();
        LineNo = lineNo;
        Kind = kind;
        ParentCode = parentCode;
        AccountTypeCode = accountTypeCode;
        Code = code;
        Name = name;
        StatementClassificationCode = account?.StatementClassificationCode;
        CashFlowCategory = account?.CashFlowCategory;
        ControlKind = account?.ControlKind;
        IsContra = account?.IsContra ?? false;
        IsPostingAllowed = account?.IsPostingAllowed ?? true;
    }

    public Guid Id { get; private set; }

    public Guid TemplateId { get; private set; }

    public int LineNo { get; private set; }

    public string Kind { get; private set; } = string.Empty;

    public string? ParentCode { get; private set; }

    public string? AccountTypeCode { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public string? StatementClassificationCode { get; private set; }

    public string? CashFlowCategory { get; private set; }

    public string? ControlKind { get; private set; }

    public bool IsContra { get; private set; }

    public bool IsPostingAllowed { get; private set; }

    /// <summary>The account attributes of an account line (sort order = line number).</summary>
    public LedgerAccountDetails ToAccountDetails() =>
        new(Code, Name, null, IsContra, StatementClassificationCode ?? string.Empty, CashFlowCategory ?? CashFlowCategories.None, IsPostingAllowed, ControlKind, LineNo);
}
