using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.AccountingConfig.Application;
using Nexora.AccountingConfig.Application.Calendar;
using Nexora.AccountingConfig.Application.Chart;
using Nexora.AccountingConfig.Domain.Chart;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Infrastructure.Persistence;

namespace Nexora.AccountingConfig.Infrastructure.Chart;

/// <summary>Chart settings (section <c>Chart</c>).</summary>
public sealed class ChartOptions
{
    public const string SectionName = "Chart";

    /// <summary>Template files loaded at start-up, relative to the application folder (ChartOfAccounts.md §1.5).</summary>
    public IReadOnlyList<string> TemplateFiles { get; set; } = ["Templates/standard-ifrs.json", "Templates/standard-ind-as.json"];
}

/// <summary>
/// Loads the template files after start-up (migrations have run) and registers them; failures are logged, never fatal.
/// Deployments add templates by adding files to <see cref="ChartOptions.TemplateFiles"/>; no code change.
/// </summary>
public sealed partial class ChartTemplateLoader(
    IServiceScopeFactory scopeFactory,
    IHostApplicationLifetime lifetime,
    IOptions<ChartOptions> options,
    ILogger<ChartTemplateLoader> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using (lifetime.ApplicationStarted.Register(() => started.TrySetResult()))
            {
                await started.Task.WaitAsync(stoppingToken);
            }

            foreach (var file in options.Value.TemplateFiles)
            {
                await LoadAsync(file, stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Host shutdown.
        }
    }

    private async Task LoadAsync(string file, CancellationToken cancellationToken)
    {
        var path = Path.IsPathRooted(file) ? file : Path.Combine(AppContext.BaseDirectory, file);
        try
        {
            await using var stream = File.OpenRead(path);
            var template = await JsonSerializer.DeserializeAsync<ChartTemplateFile>(stream, Json, cancellationToken)
                ?? throw new JsonException("The file is empty.");
            await using var scope = scopeFactory.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ChartTemplateRegistrar>().RegisterAsync(template, file, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            LogLoadFailed(logger, file, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Chart of Accounts template file {File} could not be loaded.")]
    private static partial void LogLoadFailed(ILogger logger, string file, Exception exception);
}

/// <summary>
/// <see cref="IChartSettings"/> over <see cref="ISettingsProvider"/> (Redis layers, Configuration gRPC fallback),
/// resolved from the request's services because its gRPC client is factory-registered (Phase 0 "Adding a new service").
/// Organisation → global → default; an unreadable value falls back to the default.
/// </summary>
public sealed class RequestChartSettings(IHttpContextAccessor httpContextAccessor) : IChartSettings
{
    public async Task<int> MaxDepthAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var value = await ReadAsync(organizationId, AccountingConfigSettingCatalog.MaxDepthKey, cancellationToken);
        return int.TryParse(value, out var depth) ? depth : AccountingConfigSettingCatalog.DefaultMaxDepth;
    }

    public async Task<string> DefaultStandardAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var value = await ReadAsync(organizationId, AccountingConfigSettingCatalog.DefaultStandardKey, cancellationToken);
        try
        {
            var standard = value is null ? null : JsonSerializer.Deserialize<string>(value);
            return AccountingStandards.IsValid(standard) ? standard! : AccountingConfigSettingCatalog.DefaultStandard;
        }
        catch (JsonException)
        {
            return AccountingConfigSettingCatalog.DefaultStandard;
        }
    }

    /// <returns>The effective value JSON, or null when the key is unknown.</returns>
    private async Task<string?> ReadAsync(Guid organizationId, string key, CancellationToken cancellationToken)
    {
        var services = httpContextAccessor.HttpContext?.RequestServices ?? throw new ForbiddenAccessException("No authenticated request.");
        try
        {
            var values = await services.GetRequiredService<ISettingsProvider>().GetAsync(organizationId, [key], cancellationToken);
            return values.TryGetValue(key, out var value) ? value.ValueJson : null;
        }
        catch (InvalidOperationException ex)
        {
            throw new DependencyUnavailableException("The Chart of Accounts settings could not be read (Configuration service unavailable). Please try again shortly.", ex);
        }
    }
}

/// <summary>Error codes of the unique indexes / exclusion constraints of the Accounting Configuration database (see <see cref="UniqueViolations"/>).</summary>
internal static class AccountingConfigUniqueConstraints
{
    public static void Register()
    {
        const string code = "The code is already used by a group or account of this company (codes are compared ignoring case).";
        UniqueViolations.Register("ux_account_groups_code_ci", ChartErrors.CodeExists, code);
        UniqueViolations.Register("ux_ledger_accounts_code_ci", ChartErrors.CodeExists, code);
        UniqueViolations.Register("ux_ledger_accounts_opening_difference", AccountFlags.FlagTaken, "Another account is already the opening balance difference account.");
        UniqueViolations.Register("ux_ledger_accounts_retained_earnings", AccountFlags.FlagTaken, "Another account is already the retained earnings account.");
        UniqueViolations.Register("ux_financial_years_code_ci", CalendarErrors.YearCodeExists, "The year code is already used by this company (codes are compared ignoring case).");
        const string contiguous = "Financial years of a company are contiguous and never overlap.";
        UniqueViolations.Register("ix_financial_years_organization_id_start_date", CalendarErrors.YearNotContiguous, contiguous);
        UniqueViolations.Register("ex_financial_years_no_overlap", CalendarErrors.YearNotContiguous, contiguous);

        // Tax configuration (Phase 4 C2): the same codes as the application's own checks.
        UniqueViolations.Register("ex_tax_registrations_no_overlap", Application.Tax.TaxErrors.RegistrationOverlap, "The unit already has an active registration for these dates.");
        UniqueViolations.Register("ux_tax_registrations_gstin_active", Application.Tax.TaxErrors.GstinDuplicate, "Another active registration of this company has this GSTIN.");
        UniqueViolations.Register("ux_tax_codes_code_ci", Application.Tax.TaxErrors.CodeDuplicate, "The tax code is already used by this company (codes are compared ignoring case).");
        UniqueViolations.Register("ux_tax_rate_versions_code_date", Application.Tax.TaxErrors.RateDuplicate, "The tax code already has a rate version with this effective-from date.");
        UniqueViolations.Register("ux_hsn_codes_code", Application.Tax.TaxErrors.HsnDuplicate, "The HSN / SAC code is already used by this company.");
    }
}
