using Nexora.Contracts.IntegrationEvents.Authorization;
using Nexora.Contracts.IntegrationEvents.Configuration;

namespace Nexora.Reporting.Application;

/// <summary>Permission keys of the Reporting service (Phase3_Overview.md §4.5). Report families: C3 (statements, ledgers, layouts), C5 (registers, receivables, payables); export / print with C6.</summary>
public static class ReportingPermissions
{
    public const string ProjectionView = "reports.projection.view";
    public const string ProjectionRebuild = "reports.projection.rebuild";

    // C3 (FinancialReports.md §1.8): report families and statement layouts. Export / print keys arrive with C6.
    public const string StatementsView = "reports.statements.view";
    public const string LedgerView = "reports.ledger.view";
    public const string LayoutView = "reports.layout.view";
    public const string LayoutConfigure = "reports.layout.configure";

    // C5 (RegistersAndSubledgerReports.md §1.6, Z10): register and sub-ledger families, view only (export / print with C6).
    public const string RegistersView = "reports.registers.view";
    public const string ReceivablesView = "reports.receivables.view";
    public const string PayablesView = "reports.payables.view";

    // C6 (P3-Q9, W8): export (CSV) and print (PDF / print) per family, checked by the export-log endpoint.
    public const string StatementsExport = "reports.statements.export";
    public const string StatementsPrint = "reports.statements.print";
    public const string LedgerExport = "reports.ledger.export";
    public const string LedgerPrint = "reports.ledger.print";
    public const string RegistersExport = "reports.registers.export";
    public const string RegistersPrint = "reports.registers.print";
    public const string ReceivablesExport = "reports.receivables.export";
    public const string ReceivablesPrint = "reports.receivables.print";
    public const string PayablesExport = "reports.payables.export";
    public const string PayablesPrint = "reports.payables.print";

    // C11 (ManagementDashboard.md §2.2, K3): opens the dashboard; every widget also needs its report's view key.
    public const string DashboardView = "reports.dashboard.view";

    /// <summary>The permissions this service enforces (published to User Administration at startup).</summary>
    public static IReadOnlyList<PermissionDeclaration> Catalog { get; } =
    [
        new(ProjectionView, "View the reporting data status: load state, data freshness, reconciliation and rebuild results."),
        new(ProjectionRebuild, "Rebuild a company's reporting data from the Accounting Engine and run a reconciliation on demand."),
        new(StatementsView, "View the Trial Balance, Profit and Loss and Balance Sheet of the active company (limited to the user's branches)."),
        new(LedgerView, "View the General Ledger and account ledgers of the active company (limited to the user's branches)."),
        new(LayoutView, "View the statement layouts in use and their validation result."),
        new(LayoutConfigure, "Customise, edit and reset the company's statement layouts (needs access to the whole company)."),
        new(RegistersView, "View the journal register, voucher register and transaction summaries of the active company (limited to the user's branches)."),
        new(ReceivablesView, "View receivable ageing and customer statements of the active company (limited to the user's branches)."),
        new(PayablesView, "View payable ageing and supplier statements of the active company (limited to the user's branches)."),
        new(StatementsExport, "Export the Trial Balance, Profit and Loss, Balance Sheet and Cash Flow as CSV (audited)."),
        new(StatementsPrint, "Print or save as PDF the Trial Balance, Profit and Loss, Balance Sheet and Cash Flow (audited)."),
        new(LedgerExport, "Export the General Ledger and account ledgers as CSV (audited)."),
        new(LedgerPrint, "Print or save as PDF the General Ledger and account ledgers (audited)."),
        new(RegistersExport, "Export the journal register, voucher register and transaction summaries as CSV (audited)."),
        new(RegistersPrint, "Print or save as PDF the journal register, voucher register and transaction summaries (audited)."),
        new(ReceivablesExport, "Export receivable ageing and customer statements as CSV (audited)."),
        new(ReceivablesPrint, "Print or save as PDF receivable ageing and customer statements (audited)."),
        new(PayablesExport, "Export payable ageing and supplier statements as CSV (audited)."),
        new(PayablesPrint, "Print or save as PDF payable ageing and supplier statements (audited)."),
        new(DashboardView, "View the management dashboard of the active company (each widget also needs the view permission of the report it summarises; limited to the user's branches)."),
    ];
}

/// <summary>Business settings declared by the Reporting service (Phase3_Overview.md §4.6).</summary>
public static class ReportingSettingCatalog
{
    public const string ServiceName = "nexora-reporting";
    public const string FreshnessWarnSecondsKey = "reports.freshness.warn-seconds";

    /// <summary>C3: the accounting standard whose statement layouts a company uses until it customises its own (X4).</summary>
    public const string StatementStandardKey = "reports.statement.standard";

    /// <summary>C5 (P3-Q8): the date open items are aged from – DueDate (default) or DocumentDate.</summary>
    public const string AgeingBasisKey = "reports.ageing.basis";

    /// <summary>C5 (P3-Q8): ascending day limits of the ageing buckets, e.g. "30,60,90,120".</summary>
    public const string AgeingBucketsKey = "reports.ageing.buckets";

    public const string DefaultAgeingBuckets = "30,60,90,120";

    /// <summary>C6 (W9): the most lines a report may have for PDF / print (CSV up to the interactive cap).</summary>
    public const string PdfMaxRowsKey = "reports.pdf.max-rows";

    public const int DefaultPdfMaxRows = 5000;

    public static IReadOnlyList<SettingDeclaration> Definitions { get; } =
    [
        new(FreshnessWarnSecondsKey, "Integer", "120", """{"min":10,"max":86400}""", true, false,
            "Reports warn that their data is not current when postings have waited longer than this many seconds to reach the reporting store (10-86400)."),
        new(StatementStandardKey, "Enum", "\"IFRS\"", """{"values":["IFRS","IND_AS"]}""", true, true,
            "Accounting standard of the statement layouts (IFRS or IND_AS) a company uses until it customises its own layouts."),
        new(AgeingBasisKey, "Enum", "\"DueDate\"", """{"values":["DueDate","DocumentDate"]}""", true, true,
            "Date the receivable and payable ageing counts days from: the due date (default; an item without one uses its document date) or the document date."),
        new(AgeingBucketsKey, "String", "\"30,60,90,120\"", """{"regex":"^[1-9][0-9]{0,3}(,[1-9][0-9]{0,3}){0,7}$"}""", true, true,
            "Ageing bucket limits in days, ascending and separated by commas (1-8 values, e.g. 30,60,90,120): Not due, 1-30, 31-60, ... and above the last."),
        new(PdfMaxRowsKey, "Integer", "5000", """{"min":100,"max":20000}""", true, true,
            "The most report lines offered as PDF or print (100-20000); larger reports are exported as CSV."),
    ];
}
