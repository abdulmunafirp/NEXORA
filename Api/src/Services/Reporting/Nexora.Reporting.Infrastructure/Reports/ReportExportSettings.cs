using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.Reporting.Application;
using Nexora.Reporting.Application.Reports;

namespace Nexora.Reporting.Infrastructure.Reports;

/// <summary>
/// C6: <c>reports.pdf.max-rows</c> of the company through the cached settings provider; the default (5 000) when unset,
/// unreadable or when neither the cache nor the Configuration service can answer – an export is never refused for that.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class ReportExportSettings(IHttpContextAccessor httpContextAccessor) : IReportExportSettings
{
    public async Task<int> PdfMaxRowsAsync(Guid companyId, CancellationToken cancellationToken)
    {
        if (httpContextAccessor.HttpContext?.RequestServices.GetService<ISettingsProvider>() is not { } provider)
        {
            return ReportingSettingCatalog.DefaultPdfMaxRows;
        }

        try
        {
            var values = await provider.GetAsync(companyId, [ReportingSettingCatalog.PdfMaxRowsKey], cancellationToken);
            return values.TryGetValue(ReportingSettingCatalog.PdfMaxRowsKey, out var value) && int.TryParse(value.ValueJson, out var rows) && rows > 0
                ? rows
                : ReportingSettingCatalog.DefaultPdfMaxRows;
        }
        catch (InvalidOperationException)
        {
            return ReportingSettingCatalog.DefaultPdfMaxRows;
        }
    }
}
