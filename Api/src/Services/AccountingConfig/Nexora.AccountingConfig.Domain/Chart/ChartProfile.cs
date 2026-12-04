using Nexora.BuildingBlocks.Domain;

namespace Nexora.AccountingConfig.Domain.Chart;

/// <summary>Accounting standards a chart can follow (ChartOfAccounts.md §1.5, next_step.md 2026-11-24).</summary>
public static class AccountingStandards
{
    public const string Ifrs = "IFRS";
    public const string IndAs = "IND_AS";

    public static IReadOnlyList<string> All { get; } = [Ifrs, IndAs];

    public static bool IsValid(string? code) => code is not null && All.Contains(code);

    public static string Name(string code) => code switch
    {
        Ifrs => "IFRS (International Financial Reporting Standards)",
        IndAs => "Ind AS (Indian Accounting Standards)",
        _ => code,
    };
}

/// <summary>How a company's accounting standard was recorded.</summary>
public static class ChartProfileSources
{
    /// <summary>A standard template was applied.</summary>
    public const string Template = "Template";

    /// <summary>The company started from scratch (or created its first root group by hand).</summary>
    public const string Manual = "Manual";

    /// <summary>Set later by an administrator for a chart built before standards were recorded (NS4-3).</summary>
    public const string Declared = "Declared";
}

/// <summary>
/// The accounting standard of one company's chart. Stored per company and never changed by the global default setting;
/// while the chart is still empty, applying a template or starting from scratch records it again.
/// </summary>
public sealed class CompanyChartProfile : AuditableAggregateRoot<Guid>, IOrganizationScoped
{
    private CompanyChartProfile()
    {
    }

    public Guid OrganizationId { get; private set; }

    public string AccountingStandard { get; private set; } = string.Empty;

    public string Source { get; private set; } = string.Empty;

    public string? TemplateCode { get; private set; }

    public int? TemplateVersion { get; private set; }

    public uint RowVersion { get; private set; }

    public static CompanyChartProfile Record(Guid organizationId, string accountingStandard, string source, string? templateCode = null, int? templateVersion = null)
    {
        EnsureStandard(accountingStandard);
        return new CompanyChartProfile
        {
            Id = organizationId,
            OrganizationId = organizationId,
            AccountingStandard = accountingStandard,
            Source = source,
            TemplateCode = templateCode,
            TemplateVersion = templateVersion,
        };
    }

    /// <summary>Records the standard again (only while the company's chart is empty – checked by the use case).</summary>
    public void Replace(string accountingStandard, string source, string? templateCode = null, int? templateVersion = null)
    {
        EnsureStandard(accountingStandard);
        AccountingStandard = accountingStandard;
        Source = source;
        TemplateCode = templateCode;
        TemplateVersion = templateVersion;
    }

    private static void EnsureStandard(string accountingStandard)
    {
        if (!AccountingStandards.IsValid(accountingStandard))
        {
            throw new ArgumentException($"Accounting standard must be one of {string.Join(", ", AccountingStandards.All)}.", nameof(accountingStandard));
        }
    }
}
