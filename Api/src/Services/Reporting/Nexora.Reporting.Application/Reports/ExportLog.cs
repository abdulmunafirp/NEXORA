using FluentValidation;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Reporting.Application.Companies;

namespace Nexora.Reporting.Application.Reports;

/// <summary>
/// C6 (Phase3_C6_Task_Plan.md §2.4, §3.1, W8, W9): the report viewer asks before it produces a CSV or PDF file (or opens the
/// print view). The family's export (CSV) or print (PDF / print) permission is checked here – one endpoint for every report –
/// through the permission guard (same decision, 403 audit and 503 as <c>[HasPermission]</c>); the branches of the report's
/// parameters must be in the caller's scope (fail closed); the row count is limited by the interactive cap and, for PDF /
/// print, by <c>reports.pdf.max-rows</c>. An allowed export is audited (<c>reports.exported</c> / <c>reports.printed</c>, category Report).
/// </summary>
public sealed record LogReportExport(string Report, string? Format, IReadOnlyDictionary<string, string?>? Parameters, int RowCount, IReadOnlyList<Guid>? UnitIds);

/// <summary>The answer: allowed, and the PDF line limit the viewer applies.</summary>
public sealed record ReportExportDto(bool Allowed, int PdfMaxRows);

/// <summary>The company's PDF line limit (setting <c>reports.pdf.max-rows</c>; default when it cannot be read).</summary>
public interface IReportExportSettings
{
    Task<int> PdfMaxRowsAsync(Guid companyId, CancellationToken cancellationToken);
}

public static class ReportExportFormats
{
    public const string Csv = "csv";
    public const string Pdf = "pdf";
    public const string Print = "print";

    public static bool IsValid(string? format) => format is Csv or Pdf or Print;
}

/// <summary>Report keys of the viewer and their permission families (P3-Q9).</summary>
public static class ReportFamilies
{
    private static readonly IReadOnlyDictionary<string, string> Family = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["trial-balance"] = "statements", ["profit-and-loss"] = "statements", ["balance-sheet"] = "statements", ["cash-flow"] = "statements",
        ["general-ledger"] = "ledger", ["account-ledger"] = "ledger",
        ["journal-register"] = "registers", ["voucher-register"] = "registers", ["transaction-summary"] = "registers",
        ["receivable-ageing"] = "receivables", ["receivable-statement"] = "receivables",
        ["payable-ageing"] = "payables", ["payable-statement"] = "payables",
        // C12a (OperationalReports.md §4.1).
        ["sales-register"] = "sales", ["order-book"] = "sales", ["purchase-register"] = "purchases", ["gst-summary"] = "gst",
        // C12b.
        ["stock-summary"] = "stock", ["stock-ledger"] = "stock", ["board-rate-history"] = "stock", ["karigar-metal"] = "purchases",
    };

    public static string? Of(string report) => Family.GetValueOrDefault(report);

    /// <summary><c>reports.{family}.export</c> for CSV, <c>reports.{family}.print</c> for PDF and print.</summary>
    public static string Permission(string family, string format) => $"reports.{family}.{(format == ReportExportFormats.Csv ? "export" : "print")}";
}

public static class ExportErrors
{
    public const string FormatInvalid = "report.format_invalid";
    public const string ExportTooLarge = "report.export_too_large";
    public const string PdfTooLarge = "report.pdf_too_large";
}

public sealed class LogReportExportValidator : AbstractValidator<LogReportExport>
{
    public LogReportExportValidator()
    {
        RuleFor(c => c.Format).Must(ReportExportFormats.IsValid).WithErrorCode(ExportErrors.FormatInvalid).WithMessage("Format is csv, pdf or print.");
        RuleFor(c => c.RowCount).GreaterThanOrEqualTo(0);
        RuleFor(c => c.Parameters).Must(p => p is null || (p.Count <= 40 && p.All(kv => kv.Key.Length <= 50 && (kv.Value?.Length ?? 0) <= 500)))
            .WithMessage("At most 40 parameters of up to 500 characters.");
    }
}

public static class LogReportExportHandler
{
    public static async Task<ReportExportDto> Handle(
        LogReportExport command, ReportingCompanyGuard guard, IDataScope dataScope, IPermissionGuard permissions, IReportExportSettings settings,
        IOptions<ReportingOptions> options, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var family = ReportFamilies.Of(command.Report) ?? throw new NotFoundException("Report", command.Report);
        var format = command.Format!;
        await permissions.EnsureAsync(ReportFamilies.Permission(family, format), cancellationToken);

        var (_, company) = await guard.ActiveCompanyAsync(cancellationToken);
        ReportScope.Resolve(dataScope, company.OrganizationId, command.UnitIds); // 403 for foreign branches (fail closed)

        var cap = options.Value.InteractiveMaxRows;
        if (command.RowCount > cap)
        {
            throw ReportErrors.Invalid("rowCount", ExportErrors.ExportTooLarge, $"On-screen exports are limited to {cap} lines; use a background export for more.");
        }

        var pdfMaxRows = await settings.PdfMaxRowsAsync(company.OrganizationId, cancellationToken);
        if (format != ReportExportFormats.Csv && command.RowCount > pdfMaxRows)
        {
            throw ReportErrors.Invalid("rowCount", ExportErrors.PdfTooLarge, $"PDF and print are limited to {pdfMaxRows} lines; export CSV instead.");
        }

        await audit.RecordAsync(new AuditEntry
        {
            Category = AuditCategories.Report,
            Action = format == ReportExportFormats.Csv ? "reports.exported" : "reports.printed",
            Summary = $"Report {command.Report} {(format == ReportExportFormats.Csv ? "exported as CSV" : format == ReportExportFormats.Pdf ? "exported as PDF" : "printed")} ({command.RowCount} lines).",
            EntityType = "Report",
            EntityId = command.Report,
            OrganizationId = company.OrganizationId,
            NewValues = new Dictionary<string, object?>
            {
                ["format"] = format,
                ["rowCount"] = command.RowCount,
                ["unitIds"] = command.UnitIds,
                ["parameters"] = command.Parameters,
            },
        }, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new ReportExportDto(true, pdfMaxRows);
    }
}
