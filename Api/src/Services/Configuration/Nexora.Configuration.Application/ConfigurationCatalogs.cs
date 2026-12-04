using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Nexora.Contracts.IntegrationEvents.Authorization;
using Nexora.Contracts.IntegrationEvents.Configuration;

namespace Nexora.Configuration.Application;

/// <summary>Permission keys of the Configuration service (ConfigurationSettings.md §1.3).</summary>
public static class ConfigurationPermissions
{
    public const string View = "config.setting.view";
    public const string Configure = "config.setting.configure";
    public const string ConfigureGlobal = "config.setting.configure-global";
    public const string Export = "config.setting.export";

    /// <summary>The permissions this service enforces (published to User Administration at startup).</summary>
    public static IReadOnlyList<PermissionDeclaration> Catalog { get; } =
    [
        new(View, "View business settings and their effective values."),
        new(Export, "Export business settings to CSV or PDF."),
        new(Configure, "Change business settings of your organisation."),
        new(ConfigureGlobal, "Change global business settings (all organisations)."),
    ];
}

/// <summary>
/// Settings owned by the Configuration service until their modules exist (ConfigurationSettings.md §1.1 step 3),
/// registered in-process at startup. Numbering keys only store formats (gapless sequences: Phase 2, D11).
/// </summary>
public static class ConfigurationSettingCatalog
{
    public const string ServiceName = "nexora-config";

    public static IReadOnlyList<SettingDeclaration> Definitions { get; } =
    [
        new("general.date-format", "Enum", "\"dd/MM/yyyy\"", """{"values":["dd/MM/yyyy","MM/dd/yyyy","yyyy-MM-dd"]}""", true, true,
            "Date format shown to users."),
        new("general.time-zone", "String", "\"UTC\"", """{"format":"iana-time-zone"}""", true, true,
            "Time zone of the organisation (IANA name, e.g. Asia/Dubai)."),
        new("security.login-history-retention-days", "Integer", "365", """{"min":30,"max":3650}""", true, false,
            "Days that login history is kept (30-3650)."),
        new("numbering.journal.format", "NumberingFormat", "\"JV-{FY}-{SEQ:6}\"", null, false, true,
            "Number format of journal vouchers. Tokens: {TYPE} {FY} {YYYY} {MM} {BRANCH} and exactly one {SEQ:n} (n = 3-10)."),
        new("numbering.voucher.format", "NumberingFormat", "\"{TYPE}-{FY}-{SEQ:6}\"", """{"requiredTokens":["TYPE"]}""", false, true,
            "Number format of vouchers (receipt RCV, payment PAY, contra CON, opening OB, closing CL, automatic AJ – each type keeps its own sequence). Must contain {TYPE}. Tokens: {TYPE} {FY} {YYYY} {MM} {BRANCH} and exactly one {SEQ:n} (n = 3-10)."),
    ];

    /// <summary>SHA-256 (hex) of the declarations, sorted by key (unchanged catalogues are ignored, S5-Q4).</summary>
    public static string Hash(IEnumerable<SettingDeclaration> definitions) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(definitions.OrderBy(d => d.Key, StringComparer.Ordinal))))).ToLowerInvariant();
}
