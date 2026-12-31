using Nexora.Contracts.IntegrationEvents.Authorization;
using Nexora.Contracts.IntegrationEvents.Configuration;

namespace Nexora.AccountingConfig.Application;

/// <summary>Permission keys of the Accounting Configuration service (Phase2A_Overview.md §4.5).</summary>
public static class AccountingConfigPermissions
{
    public const string CoaView = "accounts.coa.view";
    public const string CoaCreate = "accounts.coa.create";
    public const string CoaEdit = "accounts.coa.edit";
    public const string CoaDeactivate = "accounts.coa.deactivate";
    public const string CoaExport = "accounts.coa.export";
    public const string CoaApplyTemplate = "accounts.coa.apply-template";
    public const string YearView = "accounts.year.view";
    public const string YearCreate = "accounts.year.create";
    public const string PeriodOpen = "accounts.period.open";
    public const string PeriodClose = "accounts.period.close";
    public const string PeriodReopen = "accounts.period.reopen";
    public const string YearClose = "accounts.year.close";
    public const string YearReopen = "accounts.year.reopen";
    public const string EventView = "accounts.event.view";
    public const string EventConfigure = "accounts.event.configure";
    public const string EventSimulate = "accounts.event.simulate";
    public const string EventResolve = "accounts.event.resolve";
    public const string EventApplyTemplate = "accounts.event.apply-template";
    public const string TaxView = "accounts.tax.view";
    public const string TaxConfigure = "accounts.tax.configure";
    public const string TaxResolve = "accounts.tax.resolve";

    /// <summary>The permissions this service enforces (published to User Administration at startup).</summary>
    public static IReadOnlyList<PermissionDeclaration> Catalog { get; } =
    [
        new(CoaView, "View the Chart of Accounts (groups, ledger accounts, templates)."),
        new(CoaCreate, "Create account groups and ledger accounts."),
        new(CoaEdit, "Edit account groups and ledger accounts."),
        new(CoaDeactivate, "Deactivate and reactivate account groups and ledger accounts."),
        new(CoaExport, "Export the Chart of Accounts."),
        new(CoaApplyTemplate, "Apply the standard Chart of Accounts template to a company without accounts."),
        new(YearView, "View financial years, periods and their status history."),
        new(YearCreate, "Create financial years."),
        new(PeriodOpen, "Open future periods and undo a soft close."),
        new(PeriodClose, "Soft-close and close financial periods."),
        new(PeriodReopen, "Re-open closed financial periods (with a reason)."),
        new(YearClose, "Close a financial year (checklist, closing journal to Retained Earnings)."),
        new(YearReopen, "Re-open the latest closed financial year (with a reason); its closing journal is reversed."),
        new(EventView, "View the accounting event catalogue and the company's event mappings."),
        new(EventConfigure, "Create, edit, deactivate and reactivate event mapping rules."),
        new(EventSimulate, "Simulate how an accounting event would post (nothing is written)."),
        new(EventResolve, "Resolve accounting events to ledger lines (held by the Accounting Engine's service identity)."),
        new(EventApplyTemplate, "Apply a seeded mapping set (accounts and company-wide event mapping rules) to the company in one step."),
        new(TaxView, "View the tax configuration (GST states and territories, tax registrations, tax codes and rates, HSN / SAC codes) and preview a tax calculation."),
        new(TaxConfigure, "Maintain tax registrations (and reveal their GSTIN), tax codes and rate versions, HSN / SAC codes, and apply the GST template."),
        new(TaxResolve, "Resolve GST for documents through TaxService (held by the service identities of the Sales and Purchasing services)."),
    ];
}

/// <summary>Business settings declared by the Accounting Configuration service (Phase2A_Overview.md §4.6).</summary>
public static class AccountingConfigSettingCatalog
{
    public const string ServiceName = "nexora-acctcfg";
    public const string MaxDepthKey = "accounts.coa.max-depth";
    public const int DefaultMaxDepth = 6;
    public const string DefaultStandardKey = "accounts.coa.default-standard";
    public const string DefaultStandard = "IFRS";
    public const string TaxRoundingLevelKey = "tax.rounding.level";

    public static IReadOnlyList<SettingDeclaration> Definitions { get; } =
    [
        new(MaxDepthKey, "Integer", "6", """{"min":2,"max":10}""", true, true,
            "Maximum depth of the account group tree (root group = 1; 2-10)."),
        new(DefaultStandardKey, "Enum", "\"IFRS\"", """{"values":["IFRS","IND_AS"]}""", true, false,
            "Accounting standard pre-selected when a company sets up its Chart of Accounts (IFRS or IND_AS). Each company keeps the standard it chose; changing this default never changes existing companies."),
        new(TaxRoundingLevelKey, "Enum", "\"Document\"", """{"values":["Document","Line"]}""", true, true,
            "GST rounding (TaxConfiguration.md §1.5): Document rounds each tax component once per tax code and spreads it over the lines; Line rounds every line and adds them up."),
    ];
}
