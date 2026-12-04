using System.Text.RegularExpressions;

namespace Nexora.AccountingConfig.Domain.Chart;

/// <summary>The five fundamental account types (ChartOfAccounts.md §1.2, BaseWorkflow §2.2).</summary>
public static class AccountTypeCodes
{
    public const string Asset = "ASSET";
    public const string Liability = "LIABILITY";
    public const string Equity = "EQUITY";
    public const string Income = "INCOME";
    public const string Expense = "EXPENSE";

    public static IReadOnlyList<string> All { get; } = [Asset, Liability, Equity, Income, Expense];
}

/// <summary>Sides of a balance.</summary>
public static class NormalBalances
{
    public const string Debit = "Debit";
    public const string Credit = "Credit";

    public static string Opposite(string side) => side == Debit ? Credit : Debit;
}

/// <summary>Cash-flow categories of a ledger account (ChartOfAccounts.md §1.4).</summary>
public static class CashFlowCategories
{
    public const string Operating = "Operating";
    public const string Investing = "Investing";
    public const string Financing = "Financing";
    public const string Cash = "Cash";
    public const string None = "None";

    public static IReadOnlyList<string> All { get; } = [Operating, Investing, Financing, Cash, None];

    /// <summary>Default category for a new account of the type.</summary>
    public static string DefaultFor(string accountTypeCode) => accountTypeCode == AccountTypeCodes.Equity ? Financing : Operating;
}

/// <summary>Control-account kinds (P2A-Q9): manual journals allowed with a warning in 2A, sub-ledgers from 2B.</summary>
public static class ControlKinds
{
    public const string Cash = "Cash";
    public const string Bank = "Bank";
    public const string Receivable = "Receivable";
    public const string Payable = "Payable";

    public static IReadOnlyList<string> All { get; } = [Cash, Bank, Receivable, Payable];

    /// <summary>Cash and bank accounts must use the cash-flow category <see cref="CashFlowCategories.Cash"/>.</summary>
    public static bool RequiresCashCategory(string? kind) => kind is Cash or Bank;
}

/// <summary>Chart codes (Phase2A_Overview.md §4.1, P2A-Q3): letters, digits, '.', '-', '_'; 1-30; stored as typed.</summary>
public static partial class ChartCodes
{
    public const int MaxLength = 30;

    public static string Normalize(string? code) => (code ?? string.Empty).Trim();

    public static bool IsValid(string? code) => code is not null && CodePattern().IsMatch(code);

    [GeneratedRegex("^[A-Za-z0-9._-]{1,30}$")]
    private static partial Regex CodePattern();
}

/// <summary>A fundamental account type (seeded, read-only).</summary>
public sealed class AccountType
{
    private AccountType()
    {
    }

    public AccountType(string code, string name, string normalBalance, string statement, int sortOrder)
    {
        Code = code;
        Name = name;
        NormalBalance = normalBalance;
        Statement = statement;
        SortOrder = sortOrder;
    }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    /// <summary><see cref="NormalBalances.Debit"/> or <see cref="NormalBalances.Credit"/>.</summary>
    public string NormalBalance { get; private set; } = string.Empty;

    /// <summary><c>BS</c> (balance sheet) or <c>PL</c> (profit and loss).</summary>
    public string Statement { get; private set; } = string.Empty;

    public int SortOrder { get; private set; }
}

/// <summary>A financial-statement line family for accounts of one type (seeded, read-only in 2A).</summary>
public sealed class StatementClassification
{
    private StatementClassification()
    {
    }

    public StatementClassification(string code, string name, string accountTypeCode, int sortOrder)
    {
        Code = code;
        Name = name;
        AccountTypeCode = accountTypeCode;
        SortOrder = sortOrder;
    }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public string AccountTypeCode { get; private set; } = string.Empty;

    public int SortOrder { get; private set; }
}

/// <summary>Seed rows of the reference tables (migration <c>HasData</c>, every environment).</summary>
public static class ChartSeed
{
    public static IReadOnlyList<AccountType> AccountTypes { get; } =
    [
        new(AccountTypeCodes.Asset, "Asset", NormalBalances.Debit, "BS", 1),
        new(AccountTypeCodes.Liability, "Liability", NormalBalances.Credit, "BS", 2),
        new(AccountTypeCodes.Equity, "Equity", NormalBalances.Credit, "BS", 3),
        new(AccountTypeCodes.Income, "Income", NormalBalances.Credit, "PL", 4),
        new(AccountTypeCodes.Expense, "Expense", NormalBalances.Debit, "PL", 5),
    ];

    public static IReadOnlyList<StatementClassification> Classifications { get; } =
    [
        new("CURRENT_ASSET", "Current assets", AccountTypeCodes.Asset, 1),
        new("NON_CURRENT_ASSET", "Non-current assets", AccountTypeCodes.Asset, 2),
        new("CURRENT_LIABILITY", "Current liabilities", AccountTypeCodes.Liability, 3),
        new("NON_CURRENT_LIABILITY", "Non-current liabilities", AccountTypeCodes.Liability, 4),
        new("EQUITY", "Equity", AccountTypeCodes.Equity, 5),
        new("REVENUE", "Revenue", AccountTypeCodes.Income, 6),
        new("OTHER_INCOME", "Other income", AccountTypeCodes.Income, 7),
        new("COST_OF_SALES", "Cost of sales", AccountTypeCodes.Expense, 8),
        new("OPERATING_EXPENSE", "Operating expenses", AccountTypeCodes.Expense, 9),
        new("FINANCE_COST", "Finance costs", AccountTypeCodes.Expense, 10),
        new("TAX_EXPENSE", "Income tax expense", AccountTypeCodes.Expense, 11),
    ];
}
