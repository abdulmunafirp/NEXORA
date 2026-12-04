using Nexora.BuildingBlocks.Domain;

namespace Nexora.Reporting.Domain.Layouts;

/// <summary>Statement kinds (FinancialReports.md §1.1.1); C3 accepts BS and PL, CF arrives with C4.</summary>
public static class LayoutKinds
{
    public const string BalanceSheet = "BS";
    public const string ProfitAndLoss = "PL";
    public const string CashFlow = "CF";

    public static IReadOnlyList<string> All { get; } = [BalanceSheet, ProfitAndLoss, CashFlow];

    /// <summary>Kinds the layout APIs accept (CF since C4).</summary>
    public static IReadOnlyList<string> Supported { get; } = [BalanceSheet, ProfitAndLoss, CashFlow];

    /// <summary>
    /// Account types a statement of this kind places on its lines (coverage, <c>UNCLASSIFIED</c>). A cash flow places the
    /// balance-sheet accounts (its cash and <c>None</c> categories excluded by the evaluator); profit is its own line.
    /// </summary>
    public static IReadOnlyList<string> AccountTypes(string kind) =>
        kind == ProfitAndLoss ? ["INCOME", "EXPENSE"] : ["ASSET", "LIABILITY", "EQUITY"];
}

/// <summary>Cash-flow sections of a <c>CF</c> layout's <c>Accounts</c> lines (FinancialReports.md §1.5, C4).</summary>
public static class CashFlowSections
{
    public const string Operating = "Operating";
    public const string Investing = "Investing";
    public const string Financing = "Financing";

    public static IReadOnlyList<string> All { get; } = [Operating, Investing, Financing];
}

public static class LayoutStandards
{
    public const string Ifrs = "IFRS";
    public const string IndAs = "IND_AS";

    public static IReadOnlyList<string> All { get; } = [Ifrs, IndAs];
}

/// <summary>Line kinds (§1.1.1). <c>Heading</c> is a caption only (X1); <c>NetProfit</c> / <c>CashMovement</c> are CF only (C4).</summary>
public static class LineKinds
{
    public const string Heading = "Heading";
    public const string Accounts = "Accounts";
    public const string Total = "Total";
    public const string CurrentProfit = "CurrentProfit";
    public const string Check = "Check";
    public const string NetProfit = "NetProfit";
    public const string CashMovement = "CashMovement";

    public static IReadOnlyList<string> All { get; } = [Heading, Accounts, Total, CurrentProfit, Check, NetProfit, CashMovement];

    public static IReadOnlyList<string> AllowedFor(string kind) => kind switch
    {
        LayoutKinds.BalanceSheet => [Heading, Accounts, Total, CurrentProfit, Check],
        LayoutKinds.ProfitAndLoss => [Heading, Accounts, Total],
        _ => [Heading, Accounts, Total, Check, NetProfit, CashMovement],
    };
}

public static class LineSigns
{
    /// <summary>Debit − credit.</summary>
    public const string AsIs = "AsIs";

    /// <summary>Credit − debit (income, liability and equity lines print positive).</summary>
    public const string Reverse = "Reverse";

    public static IReadOnlyList<string> All { get; } = [AsIs, Reverse];
}

/// <summary>The content of one line, as entered (parent by code).</summary>
public sealed record LayoutLineSpec(
    string Code, string? ParentCode, int SortOrder, string LineKind, string Label, IReadOnlyList<string>? ClassificationCodes, IReadOnlyList<Guid>? AccountGroupIds,
    IReadOnlyList<Guid>? AccountIds, IReadOnlyList<Guid>? ExcludeAccountIds, IReadOnlyList<string>? CashFlowCategories, string Sign, string? Formula,
    string? CashFlowSection, bool NonCash, bool ShowWhenZero, bool? Contra = null);

/// <summary>
/// A statement layout (FinancialReports.md §1.1): a standard template (no company) or a company copy. Lines are replaced as a
/// whole (validated before); the row version guards concurrent edits.
/// </summary>
public sealed class StatementLayout : AuditableAggregateRoot<Guid>
{
    public const int NameMaxLength = 200;

    private readonly List<StatementLayoutLine> _lines = [];

    private StatementLayout()
    {
    }

    /// <summary>Company; null = standard template.</summary>
    public Guid? OrganizationId { get; private set; }

    public string StatementKind { get; private set; } = LayoutKinds.BalanceSheet;

    public string StandardCode { get; private set; } = LayoutStandards.Ifrs;

    public string Name { get; private set; } = string.Empty;

    public int Version { get; private set; } = 1;

    public Guid? SourceLayoutId { get; private set; }

    public bool Active { get; private set; } = true;

    public uint RowVersion { get; private set; }

    public IReadOnlyList<StatementLayoutLine> Lines => _lines;

    public bool IsStandard => OrganizationId is null;

    /// <summary>A standard template (start-up seeder, after G2).</summary>
    public static StatementLayout Standard(string kind, string standardCode, string name, int version, IEnumerable<LayoutLineSpec> lines)
    {
        var layout = new StatementLayout { Id = Guid.CreateVersion7(), StatementKind = kind, StandardCode = standardCode, Name = name, Version = version };
        layout.ReplaceLines(lines);
        return layout;
    }

    /// <summary>The company's own copy of this standard (customise).</summary>
    public StatementLayout CopyFor(Guid companyId)
    {
        if (!IsStandard)
        {
            throw new InvalidOperationException("Only a standard layout is copied.");
        }

        var copy = new StatementLayout
        {
            Id = Guid.CreateVersion7(), OrganizationId = companyId, StatementKind = StatementKind, StandardCode = StandardCode, Name = Name, Version = Version, SourceLayoutId = Id,
        };
        copy.ReplaceLines(Specs());
        return copy;
    }

    /// <summary>Replaces every line (parents resolved by code within this layout). Validation happens before.</summary>
    public void ReplaceLines(IEnumerable<LayoutLineSpec> specs)
    {
        var list = specs.ToList();
        var ids = list.ToDictionary(s => s.Code, _ => Guid.CreateVersion7(), StringComparer.Ordinal);
        _lines.Clear();
        _lines.AddRange(list.Select(s => StatementLayoutLine.From(Id, ids[s.Code], s.ParentCode is { } p && ids.TryGetValue(p, out var parent) ? parent : null, s)));
    }

    /// <summary>The lines as specs (parents by code).</summary>
    public IReadOnlyList<LayoutLineSpec> Specs()
    {
        var codes = _lines.ToDictionary(l => l.Id, l => l.Code);
        return _lines.OrderBy(l => l.SortOrder).ThenBy(l => l.Code, StringComparer.Ordinal)
            .Select(l => l.ToSpec(l.ParentLineId is { } p && codes.TryGetValue(p, out var code) ? code : null)).ToList();
    }
}

/// <summary>One line of a layout; the parent belongs to the same layout (composite foreign key).</summary>
public sealed class StatementLayoutLine
{
    public const int CodeMaxLength = 50;
    public const int LabelMaxLength = 200;
    public const int FormulaMaxLength = 1000;

    private StatementLayoutLine()
    {
    }

    public Guid Id { get; private set; }
    public Guid LayoutId { get; private set; }
    public Guid? ParentLineId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public int SortOrder { get; private set; }
    public string LineKind { get; private set; } = LineKinds.Heading;
    public string Label { get; private set; } = string.Empty;
    public string[]? ClassificationCodes { get; private set; }
    public Guid[]? AccountGroupIds { get; private set; }
    public Guid[]? AccountIds { get; private set; }
    public Guid[]? ExcludeAccountIds { get; private set; }
    public string[]? CashFlowCategories { get; private set; }
    public string Sign { get; private set; } = LineSigns.AsIs;
    public string? Formula { get; private set; }
    public string? CashFlowSection { get; private set; }
    public bool NonCash { get; private set; }
    public bool ShowWhenZero { get; private set; } = true;

    /// <summary>C4 (Y1): selector on the account's contra flag – true = contra accounts only, false = no contra accounts, null = any.</summary>
    public bool? ContraFilter { get; private set; }

    internal static StatementLayoutLine From(Guid layoutId, Guid id, Guid? parentId, LayoutLineSpec s) => new()
    {
        Id = id, LayoutId = layoutId, ParentLineId = parentId, Code = s.Code, SortOrder = s.SortOrder, LineKind = s.LineKind, Label = s.Label,
        ClassificationCodes = Empty(s.ClassificationCodes), AccountGroupIds = Empty(s.AccountGroupIds), AccountIds = Empty(s.AccountIds),
        ExcludeAccountIds = Empty(s.ExcludeAccountIds), CashFlowCategories = Empty(s.CashFlowCategories), Sign = s.Sign,
        Formula = string.IsNullOrWhiteSpace(s.Formula) ? null : s.Formula.Trim(), CashFlowSection = string.IsNullOrWhiteSpace(s.CashFlowSection) ? null : s.CashFlowSection, NonCash = s.NonCash, ShowWhenZero = s.ShowWhenZero, ContraFilter = s.Contra,
    };

    internal LayoutLineSpec ToSpec(string? parentCode) => new(
        Code, parentCode, SortOrder, LineKind, Label, ClassificationCodes, AccountGroupIds, AccountIds, ExcludeAccountIds, CashFlowCategories, Sign, Formula, CashFlowSection, NonCash, ShowWhenZero, ContraFilter);

    private static T[]? Empty<T>(IReadOnlyList<T>? values) => values is null || values.Count == 0 ? null : [.. values];
}
