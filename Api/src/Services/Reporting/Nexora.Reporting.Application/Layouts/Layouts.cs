using System.Text.RegularExpressions;
using FluentValidation.Results;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Reporting.Application.Companies;
using Nexora.Reporting.Application.Reports;
using Nexora.Reporting.Domain.Layouts;
using Nexora.Reporting.Domain.Reference;

namespace Nexora.Reporting.Application.Layouts;

/// <summary>Persistence of statement layouts.</summary>
public interface ILayoutStore
{
    Task<StatementLayout?> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<StatementLayout?> CompanyCopyAsync(Guid companyId, string kind, CancellationToken cancellationToken);

    /// <summary>The newest version of a standard layout; null while none is installed (G2 seeding).</summary>
    Task<StatementLayout?> StandardAsync(string standardCode, string kind, CancellationToken cancellationToken);

    void Add(StatementLayout layout);

    void Remove(StatementLayout layout);

    /// <summary>Marks the layout changed and checks the caller's row version (409 when it is stale).</summary>
    void MarkChanged(StatementLayout layout, uint rowVersion);
}

/// <summary>The company's statement standard (setting <c>reports.statement.standard</c>, X4); IFRS when not set.</summary>
public interface IStatementStandardSettings
{
    Task<string> StandardAsync(Guid companyId, CancellationToken cancellationToken);
}

/// <summary>Which accounts an <c>Accounts</c> line picks (§1.1.1 selector rule).</summary>
public static class LayoutSelector
{
    public static bool Picks(StatementLayoutLine line, ReportAccount account, IReadOnlyDictionary<Guid, ReportGroup> groups)
    {
        ArgumentNullException.ThrowIfNull(line);
        return Picks(line.LineKind, line.ClassificationCodes, line.CashFlowCategories, line.AccountGroupIds, line.AccountIds, line.ExcludeAccountIds, line.ContraFilter, account, groups);
    }

    public static bool Picks(LayoutLineSpec line, ReportAccount account, IReadOnlyDictionary<Guid, ReportGroup> groups)
    {
        ArgumentNullException.ThrowIfNull(line);
        return Picks(line.LineKind, line.ClassificationCodes, line.CashFlowCategories, line.AccountGroupIds, line.AccountIds, line.ExcludeAccountIds, line.Contra, account, groups);
    }

    private static bool Picks(
        string lineKind, IReadOnlyList<string>? classes, IReadOnlyList<string>? categories, IReadOnlyList<Guid>? groupIds, IReadOnlyList<Guid>? accountIds,
        IReadOnlyList<Guid>? excluded, bool? contra, ReportAccount account, IReadOnlyDictionary<Guid, ReportGroup> groups)
    {
        ArgumentNullException.ThrowIfNull(account);
        if (lineKind != LineKinds.Accounts || (excluded?.Contains(account.Id) ?? false) || (contra is { } c && account.IsContra != c))
        {
            return false;
        }

        if (classes is { Count: > 0 } && !classes.Contains(account.StatementClassificationCode, StringComparer.Ordinal))
        {
            return false;
        }

        if (categories is { Count: > 0 } && !categories.Contains(account.CashFlowCategory, StringComparer.Ordinal))
        {
            return false;
        }

        // Group selector: the account's group or any group below it (the group id is on the account group's path).
        var byGroup = groupIds is { Count: > 0 } && groups.TryGetValue(account.GroupId, out var group)
                      && groupIds.Any(g => group.Path.Contains($"/{g}/", StringComparison.Ordinal));
        var byAccount = accountIds?.Contains(account.Id) ?? false;
        var narrowed = groupIds is { Count: > 0 } || accountIds is { Count: > 0 };
        return !narrowed || byGroup || byAccount;
    }
}

public sealed record LayoutIssue(string Code, string? LineCode, string Message);

public sealed record LayoutValidationDto(bool Valid, IReadOnlyList<LayoutIssue> Errors, IReadOnlyList<LayoutIssue> Warnings);

/// <summary>Validation of a layout (FinancialReports.md §1.1.3); errors refuse a save, warnings are shown.</summary>
public static partial class LayoutRules
{
    public const string Unclassified = "UNCLASSIFIED";
    public const int MaxDepth = 6;
    public const string CashCategory = "Cash";
    public const string NoneCategory = "None";
    private static readonly string[] CashFlowCategories = [CashCategory, "Operating", "Investing", "Financing", NoneCategory];
    private static readonly string[] ProfitTypes = ["INCOME", "EXPENSE"];

    /// <summary>
    /// C4: the accounts a cash flow places on its lines – balance-sheet accounts except the <c>Cash</c> category (their
    /// movement is the cash movement) and the <c>None</c> category (asserted to have no cash effect; listed in a note).
    /// </summary>
    public static bool CashFlowPlaced(ReportAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);
        return LayoutKinds.AccountTypes(LayoutKinds.CashFlow).Contains(account.AccountTypeCode) && account.CashFlowCategory is not (CashCategory or NoneCategory);
    }

    public static LayoutValidationDto Validate(
        string kind, bool isStandard, IReadOnlyList<LayoutLineSpec> lines, IReadOnlyList<StatementClassification> classifications, IReadOnlyList<ReportAccount> accounts,
        IReadOnlyList<ReportGroup> groups)
    {
        var errors = new List<LayoutIssue>();
        var warnings = new List<LayoutIssue>();
        var codes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var l in lines)
        {
            if (!CodePattern().IsMatch(l.Code) || l.Code == Unclassified || !codes.Add(l.Code))
            {
                errors.Add(new("layout.code_invalid", l.Code, $"Line code '{l.Code}' must be unique, start with a capital letter, use A-Z, 0-9 and _ (max 50) and not be {Unclassified}."));
            }

            if (!LineKinds.AllowedFor(kind).Contains(l.LineKind) || !LineSigns.All.Contains(l.Sign) || string.IsNullOrWhiteSpace(l.Label) || l.Label.Length > StatementLayoutLine.LabelMaxLength)
            {
                errors.Add(new("layout.kind_invalid", l.Code, $"Line {l.Code}: kind '{l.LineKind}' is not allowed in a {kind} layout, or the sign / label is invalid."));
            }
        }

        TreeRules(lines, errors);
        SelectorRules(kind, isStandard, lines, classifications, accounts, groups, errors);
        FormulaRules(lines, codes, errors);
        if (kind == LayoutKinds.BalanceSheet && (lines.Count(l => l.LineKind == LineKinds.Check) != 1 || lines.Count(l => l.LineKind == LineKinds.CurrentProfit) != 1))
        {
            errors.Add(new("layout.check_missing", null, "A balance sheet needs exactly one Check line and one CurrentProfit line."));
        }

        if (kind == LayoutKinds.CashFlow
            && (lines.Count(l => l.LineKind == LineKinds.Check) != 1 || lines.Count(l => l.LineKind == LineKinds.NetProfit) != 1 || lines.Count(l => l.LineKind == LineKinds.CashMovement) != 1))
        {
            errors.Add(new("layout.check_missing", null, "A cash flow needs exactly one NetProfit, one CashMovement and one Check line."));
        }

        CoverageRules(kind, lines, accounts, groups, errors, warnings);
        return new LayoutValidationDto(errors.Count == 0, errors, warnings);
    }

    /// <summary>A 400 with every error of the result.</summary>
    public static FluentValidation.ValidationException ToException(LayoutValidationDto result) =>
        new(result.Errors.Select(e => new ValidationFailure(e.LineCode ?? "lines", e.Message) { ErrorCode = e.Code }));

    private static void TreeRules(IReadOnlyList<LayoutLineSpec> lines, List<LayoutIssue> errors)
    {
        var byCode = lines.GroupBy(l => l.Code, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var l in lines)
        {
            var depth = 1;
            var seen = new HashSet<string>(StringComparer.Ordinal) { l.Code };
            for (var parent = l.ParentCode; parent is not null; depth++)
            {
                if (!byCode.TryGetValue(parent, out var p) || !seen.Add(parent) || depth >= MaxDepth)
                {
                    errors.Add(new("layout.tree_invalid", l.Code, $"Line {l.Code}: the parent '{parent}' does not exist in this layout, forms a cycle, or the tree is deeper than {MaxDepth}."));
                    break;
                }

                parent = p.ParentCode;
            }
        }
    }

    private static void SelectorRules(
        string kind, bool isStandard, IReadOnlyList<LayoutLineSpec> lines, IReadOnlyList<StatementClassification> classifications, IReadOnlyList<ReportAccount> accounts,
        IReadOnlyList<ReportGroup> groups, List<LayoutIssue> errors)
    {
        var types = LayoutKinds.AccountTypes(kind);
        var cashFlow = kind == LayoutKinds.CashFlow;
        var allowedClasses = classifications.Where(c => types.Contains(c.AccountTypeCode)).Select(c => c.Code).ToHashSet(StringComparer.Ordinal);
        var profitClasses = classifications.Where(c => ProfitTypes.Contains(c.AccountTypeCode)).Select(c => c.Code).ToHashSet(StringComparer.Ordinal);
        var accountIds = accounts.Select(a => a.Id).ToHashSet();
        var groupIds = groups.Select(g => g.Id).ToHashSet();
        foreach (var l in lines)
        {
            var hasSelector = (l.ClassificationCodes?.Count ?? 0) + (l.AccountGroupIds?.Count ?? 0) + (l.AccountIds?.Count ?? 0) > 0;
            var narrow = (l.AccountGroupIds?.Count ?? 0) + (l.AccountIds?.Count ?? 0) + (l.ExcludeAccountIds?.Count ?? 0) > 0;

            // C4: CF Accounts lines carry a section (non-cash lines: Operating) and may not name the Cash / None categories;
            // only non-cash lines may select income / expense classifications. Other kinds and statements have neither.
            var sectionOk = cashFlow && l.LineKind == LineKinds.Accounts
                ? l.CashFlowSection is { } section && CashFlowSections.All.Contains(section) && (!l.NonCash || section == CashFlowSections.Operating)
                : l.CashFlowSection is null && !l.NonCash;
            var bad = l.LineKind == LineKinds.Accounts
                ? !hasSelector
                  || (l.ClassificationCodes ?? []).Any(c => !allowedClasses.Contains(c) && !(cashFlow && l.NonCash && profitClasses.Contains(c)))
                  || (l.CashFlowCategories ?? []).Any(c => !CashFlowCategories.Contains(c, StringComparer.Ordinal) || (cashFlow && c is CashCategory or NoneCategory))
                  || (isStandard && narrow)
                  || (l.AccountGroupIds ?? []).Any(g => !groupIds.Contains(g))
                  || (l.AccountIds ?? []).Concat(l.ExcludeAccountIds ?? []).Any(a => !accountIds.Contains(a))
                  || !sectionOk
                : hasSelector || narrow || l.Contra is not null || !sectionOk || (l.CashFlowCategories?.Count ?? 0) > 0;
            if (bad)
            {
                errors.Add(new("layout.selector_invalid", l.Code, $"Line {l.Code}: an Accounts line needs a selector of classifications of the statement's account types ({string.Join(", ", types)}), valid cash-flow categories and existing groups / accounts (company layouts only); in a cash flow it needs a section (Operating / Investing / Financing; non-cash lines Operating), may not name the Cash or None categories, and only non-cash lines may select income or expense; other kinds have no selector."));
            }
        }
    }

    private static void FormulaRules(IReadOnlyList<LayoutLineSpec> lines, HashSet<string> codes, List<LayoutIssue> errors)
    {
        var references = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var l in lines)
        {
            var needs = l.LineKind is LineKinds.Total or LineKinds.Check;
            if (!needs)
            {
                if (!string.IsNullOrWhiteSpace(l.Formula))
                {
                    errors.Add(new("layout.formula_invalid", l.Code, $"Line {l.Code}: only Total and Check lines have a formula."));
                }

                continue;
            }

            if (string.IsNullOrWhiteSpace(l.Formula) || !FormulaPattern().IsMatch(l.Formula))
            {
                errors.Add(new("layout.formula_invalid", l.Code, $"Line {l.Code}: the formula must be terms like '+CODE -CODE'."));
                continue;
            }

            var terms = TermPattern().Matches(l.Formula).Select(m => m.Groups[2].Value).ToList();
            var unknown = terms.Where(t => t != Unclassified && !codes.Contains(t)).ToList();
            if (unknown.Count > 0)
            {
                errors.Add(new("layout.formula_invalid", l.Code, $"Line {l.Code}: the formula references unknown line codes {string.Join(", ", unknown)}."));
            }

            references[l.Code] = terms.Where(t => t != Unclassified).ToList();
        }

        foreach (var code in references.Keys)
        {
            if (Reaches(code, code, references, []))
            {
                errors.Add(new("layout.formula_invalid", code, $"Line {code}: the formulas form a cycle."));
            }
        }
    }

    private static bool Reaches(string from, string target, Dictionary<string, List<string>> references, HashSet<string> visited)
    {
        foreach (var next in references.GetValueOrDefault(from) ?? [])
        {
            if (next == target || (visited.Add(next) && Reaches(next, target, references, visited)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Every account of the statement's types must land on at most one line (else error); none = Unclassified warning.</summary>
    private static void CoverageRules(string kind, IReadOnlyList<LayoutLineSpec> lines, IReadOnlyList<ReportAccount> accounts, IReadOnlyList<ReportGroup> groups, List<LayoutIssue> errors, List<LayoutIssue> warnings)
    {
        var types = LayoutKinds.AccountTypes(kind);
        var cashFlow = kind == LayoutKinds.CashFlow;
        var groupMap = groups.ToDictionary(g => g.Id);
        var accountLines = lines.Where(l => l.LineKind == LineKinds.Accounts).ToList();
        var unclassified = new List<string>();
        foreach (var account in accounts.Where(a => cashFlow ? LayoutRules.CashFlowPlaced(a) || ProfitTypes.Contains(a.AccountTypeCode) : types.Contains(a.AccountTypeCode)))
        {
            // A cash flow places balance-sheet non-cash accounts on any Accounts line, income / expense only on non-cash lines.
            var profit = cashFlow && ProfitTypes.Contains(account.AccountTypeCode);
            var picked = accountLines.Where(l => (!profit || l.NonCash) && LayoutSelector.Picks(l, account, groupMap)).Select(l => l.Code).ToList();
            if (picked.Count > 1)
            {
                errors.Add(new("layout.account_ambiguous", picked[0], $"Account {account.Code} ({account.Name}) is picked by more than one line: {string.Join(", ", picked)}."));
            }
            else if (picked.Count == 0 && account.Active && !profit)
            {
                unclassified.Add(account.Code);
            }
        }

        if (unclassified.Count > 0)
        {
            warnings.Add(new("layout.unclassified_accounts", Unclassified, $"{unclassified.Count} account(s) are on no line and appear on the Unclassified line: {string.Join(", ", unclassified.Take(20))}{(unclassified.Count > 20 ? " …" : string.Empty)}."));
        }
    }

    [GeneratedRegex("^[A-Z][A-Z0-9_]{0,49}$")]
    private static partial Regex CodePattern();

    [GeneratedRegex(@"^\s*([+-]\s*[A-Z][A-Z0-9_]*\s*)+$")]
    private static partial Regex FormulaPattern();

    [GeneratedRegex(@"([+-])\s*([A-Z][A-Z0-9_]*)")]
    private static partial Regex TermPattern();
}
