using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.AccountingConfig.Application.Tax;
using Nexora.AccountingConfig.Domain.Tax;
using Nexora.AccountingConfig.Infrastructure.Persistence;
using Nexora.BuildingBlocks.Domain;
using Nexora.BuildingBlocks.Infrastructure.Persistence;

namespace Nexora.AccountingConfig.Infrastructure.Tax;

/// <summary>Tax settings (section <c>Tax</c>).</summary>
public sealed class TaxOptions
{
    public const string SectionName = "Tax";

    /// <summary>Region files seeded at start-up, relative to the application folder (TaxConfiguration.md §1.1).</summary>
    public IReadOnlyList<string> RegionFiles { get; set; } = ["Tax/gst-state-codes.json"];

    /// <summary>GST template files copied by <c>apply-template</c> (TaxConfiguration.md §1.3 / §1.4; Phase4_C2_Task_Plan.md T2).</summary>
    public IReadOnlyList<string> TemplateFiles { get; set; } = ["Tax/gst-template-in.json"];

    /// <summary>Time to live of a company's cached tax configuration (T3; 1-1440).</summary>
    public int CacheMinutes { get; set; } = 10;

    /// <summary>Longest wait for Redis before the database is read instead (50-10000).</summary>
    public int CacheTimeoutMilliseconds { get; set; } = 500;
}

/// <summary>
/// <c>tax_regions</c> (Phase4_Database_Design.md §5.2). The unique index on (<c>country_code</c>, <c>code</c>) and the
/// checks are EF-managed; the table is global (no organisation).
/// </summary>
internal sealed class TaxRegionConfiguration : IEntityTypeConfiguration<TaxRegion>
{
    public void Configure(EntityTypeBuilder<TaxRegion> builder)
    {
        builder.ToTable("tax_regions", t =>
        {
            t.HasCheckConstraint("ck_tax_regions_code_in", "country_code <> 'IN' OR code ~ '^[0-9]{2}$'");
            t.HasCheckConstraint("ck_tax_regions_component", "intra_state_component IN ('SGST','UTGST')");
        });
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.CountryCode).HasMaxLength(2).IsFixedLength().IsRequired();
        builder.Property(r => r.Code).HasMaxLength(TaxRegion.CodeMaxLength).IsRequired();
        builder.Property(r => r.Name).HasMaxLength(TaxRegion.NameMaxLength).IsRequired();
        builder.Property(r => r.IntraStateComponent).HasMaxLength(10).IsRequired().HasDefaultValue(IntraStateComponents.Sgst).HasSentinel(IntraStateComponents.Sgst);
        builder.Property(r => r.Active).HasDefaultValue(true).HasSentinel(true);
        builder.Property(r => r.CreatedAt).IsRequired();
        builder.Property(r => r.RowVersion).IsRowVersion();
        builder.HasIndex(r => new { r.CountryCode, r.Code }).IsUnique().HasDatabaseName("ux_tax_regions_country_code");
    }
}

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class TaxRegionRepository(AccountingConfigDbContext context) : ITaxRegionRepository
{
    public async Task<IReadOnlyList<TaxRegion>> ListAsync(string countryCode, CancellationToken cancellationToken) =>
        await context.TaxRegions.AsNoTracking().Where(r => r.CountryCode == countryCode).ToListAsync(cancellationToken);
}

/// <summary>A region file: <c>{ "countryCode": "IN", "regions": [ { code, name, intraStateComponent, active } ] }</c>.</summary>
public sealed record TaxRegionFile(string? CountryCode, IReadOnlyList<TaxRegionEntry>? Regions);

public sealed record TaxRegionEntry(string? Code, string? Name, string? IntraStateComponent, bool? Active);

/// <summary>
/// Seeds the tax regions after the migrations (owner connection): upsert by country + code; a code of the country that is
/// no longer in its file is set inactive, never deleted. An unreadable file or an invalid entry is logged and skipped, so a
/// bad data file never stops the service.
/// </summary>
public sealed partial class TaxRegionSeeder(IOptions<TaxOptions> options, TimeProvider timeProvider, ILogger<TaxRegionSeeder> logger) : IDataSeeder<AccountingConfigDbContext>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public int Order => 20;

    public async Task SeedAsync(AccountingConfigDbContext context, CancellationToken cancellationToken)
    {
        foreach (var file in options.Value.RegionFiles)
        {
            var path = Path.IsPathRooted(file) ? file : Path.Combine(AppContext.BaseDirectory, file);
            TaxRegionFile? content;
            try
            {
                await using var stream = File.OpenRead(path);
                content = await JsonSerializer.DeserializeAsync<TaxRegionFile>(stream, Json, cancellationToken);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                LogFileFailed(logger, file, ex);
                continue;
            }

            var country = (content?.CountryCode ?? string.Empty).Trim().ToUpperInvariant();
            if (country.Length != 2 || content?.Regions is not { Count: > 0 } entries)
            {
                LogFileInvalid(logger, file);
                continue;
            }

            await ApplyAsync(context, country, entries, file, cancellationToken);
        }
    }

    private async Task ApplyAsync(AccountingConfigDbContext context, string country, IReadOnlyList<TaxRegionEntry> entries, string file, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var existing = await context.TaxRegions.Where(r => r.CountryCode == country).ToDictionaryAsync(r => r.Code, StringComparer.Ordinal, cancellationToken);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int added = 0, changed = 0, retired = 0;
        foreach (var entry in entries)
        {
            var code = (entry.Code ?? string.Empty).Trim();
            if (!seen.Add(code))
            {
                LogEntrySkipped(logger, file, code, "the code appears more than once");
                continue;
            }

            try
            {
                if (existing.TryGetValue(code, out var region))
                {
                    changed += region.UpdateFromSeed(entry.Name ?? string.Empty, entry.IntraStateComponent ?? IntraStateComponents.Sgst, entry.Active ?? true, now) ? 1 : 0;
                }
                else if (country != "IN" || (code.Length == 2 && code.All(char.IsAsciiDigit)))
                {
                    context.TaxRegions.Add(TaxRegion.Create(country, code, entry.Name ?? string.Empty, entry.IntraStateComponent ?? IntraStateComponents.Sgst, entry.Active ?? true, now));
                    added++;
                }
                else
                {
                    LogEntrySkipped(logger, file, code, "Indian codes are two digits");
                }
            }
            catch (DomainException ex)
            {
                LogEntrySkipped(logger, file, code, ex.Message);
            }
        }

        foreach (var region in existing.Values.Where(r => !seen.Contains(r.Code)))
        {
            retired += region.Retire(now) ? 1 : 0;
        }

        await context.SaveChangesAsync(cancellationToken);
        LogSeeded(logger, country, added, changed, retired, file);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Tax regions of {Country} seeded from {File}: {Added} added, {Changed} changed, {Retired} set inactive.")]
    private static partial void LogSeeded(ILogger logger, string country, int added, int changed, int retired, string file);

    [LoggerMessage(Level = LogLevel.Error, Message = "Tax region file {File} could not be read.")]
    private static partial void LogFileFailed(ILogger logger, string file, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Tax region file {File} skipped: a two-letter countryCode and at least one region are required.")]
    private static partial void LogFileInvalid(ILogger logger, string file);

    [LoggerMessage(Level = LogLevel.Error, Message = "Tax region {Code} in {File} skipped: {Problem}.")]
    private static partial void LogEntrySkipped(ILogger logger, string file, string code, string problem);
}
