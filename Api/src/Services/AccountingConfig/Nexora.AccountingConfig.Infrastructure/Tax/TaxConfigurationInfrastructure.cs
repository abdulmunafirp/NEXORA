using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.AccountingConfig.Application;
using Nexora.AccountingConfig.Application.Tax;
using Nexora.AccountingConfig.Domain.Organizations;
using Nexora.AccountingConfig.Domain.Tax;
using Nexora.AccountingConfig.Infrastructure.Persistence;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;

namespace Nexora.AccountingConfig.Infrastructure.Tax;

// ---- Mappings (Phase4_Database_Design.md §5.3–§5.6) -----------------------------------------------------------------------
// Raw SQL in the migration TaxConfiguration: ux_tax_codes_code_ci (lower(code)), ex_tax_registrations_no_overlap (gist),
// tax_rate_versions_guard (trigger).

internal sealed class TaxRegistrationConfiguration : IEntityTypeConfiguration<TaxRegistration>
{
    public void Configure(EntityTypeBuilder<TaxRegistration> builder)
    {
        builder.ToTable("tax_registrations", t =>
        {
            t.HasCheckConstraint("ck_tax_registrations_gstin_format", "gstin ~ '^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$'");
            t.HasCheckConstraint("ck_tax_registrations_type", "registration_type IN ('Regular','Composition')");
            t.HasCheckConstraint("ck_tax_registrations_dates", "effective_to IS NULL OR effective_to >= effective_from");
        });
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.HasOne<AccountingOrganization>().WithMany().HasForeignKey(r => r.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AccountingOrganization>().WithMany().HasForeignKey(r => r.UnitId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<TaxRegion>().WithMany().HasForeignKey(r => r.RegionId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(r => r.Gstin).HasMaxLength(15).IsRequired();
        builder.Property(r => r.RegistrationType).HasMaxLength(20).IsRequired().HasDefaultValue(TaxRegistrationTypes.Regular).HasSentinel(TaxRegistrationTypes.Regular);
        builder.Property(r => r.LegalName).HasMaxLength(TaxRegistration.NameMaxLength).IsRequired();
        builder.Property(r => r.TradeName).HasMaxLength(TaxRegistration.NameMaxLength);
        builder.Property(r => r.Active).HasDefaultValue(true).HasSentinel(true);
        builder.Property(r => r.RowVersion).IsRowVersion();
        builder.HasIndex(r => new { r.OrganizationId, r.Gstin }).IsUnique().HasFilter("active").HasDatabaseName("ux_tax_registrations_gstin_active");
        builder.HasIndex(r => new { r.OrganizationId, r.UnitId }).HasDatabaseName("ix_tax_registrations_organization_id_unit_id");
        TaxAuditColumns.Map(builder);
    }
}

internal sealed class TaxCodeConfiguration : IEntityTypeConfiguration<TaxCode>
{
    public void Configure(EntityTypeBuilder<TaxCode> builder)
    {
        builder.ToTable("tax_codes", t =>
        {
            t.HasCheckConstraint("ck_tax_codes_kind", "kind IN ('Goods','Service')");
            t.HasCheckConstraint("ck_tax_codes_treatment", "treatment IN ('Taxable','Exempt','NilRated','NonGst')");
        });
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.HasOne<AccountingOrganization>().WithMany().HasForeignKey(c => c.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(c => c.Code).HasMaxLength(TaxCode.CodeMaxLength).IsRequired();
        builder.Property(c => c.Name).HasMaxLength(TaxCode.NameMaxLength).IsRequired();
        builder.Property(c => c.Kind).HasMaxLength(10).IsRequired();
        builder.Property(c => c.Treatment).HasMaxLength(10).IsRequired().HasDefaultValue(TaxTreatments.Taxable).HasSentinel(TaxTreatments.Taxable);
        builder.Property(c => c.Active).HasDefaultValue(true).HasSentinel(true);
        builder.Property(c => c.RowVersion).IsRowVersion();
        builder.Ignore(c => c.IsTaxable);
        // Rate versions belong to their code: removing a future version from the collection deletes its row (the guard trigger
        // refuses versions in effect). Codes themselves are never deleted.
        builder.HasMany(c => c.Rates).WithOne().HasForeignKey(r => r.TaxCodeId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(c => c.Rates).HasField("_rates").UsePropertyAccessMode(PropertyAccessMode.Field);
        TaxAuditColumns.Map(builder);
    }
}

internal sealed class TaxRateVersionConfiguration : IEntityTypeConfiguration<TaxRateVersion>
{
    public void Configure(EntityTypeBuilder<TaxRateVersion> builder)
    {
        builder.ToTable("tax_rate_versions", t =>
        {
            t.HasCheckConstraint("ck_tax_rate_versions_rate", "rate_percent BETWEEN 0 AND 100");
            t.HasCheckConstraint("ck_tax_rate_versions_cess", "cess_percent IS NULL OR cess_percent BETWEEN 0 AND 100");
        });
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.RatePercent).HasColumnType("numeric(7,4)");
        builder.Property(r => r.CessPercent).HasColumnType("numeric(7,4)");
        builder.Property(r => r.CreatedAt).IsRequired();
        builder.Property(r => r.CreatedBy).HasMaxLength(100);
        builder.Ignore(r => r.ModifiedAt);
        builder.Ignore(r => r.ModifiedBy);
        builder.HasIndex(r => new { r.TaxCodeId, r.EffectiveFrom }).IsUnique().HasDatabaseName("ux_tax_rate_versions_code_date");
    }
}

internal sealed class HsnCodeConfiguration : IEntityTypeConfiguration<HsnCode>
{
    public void Configure(EntityTypeBuilder<HsnCode> builder)
    {
        builder.ToTable("hsn_codes", t =>
        {
            t.HasCheckConstraint("ck_hsn_codes_code", "code ~ '^[0-9]{4,8}$'");
            t.HasCheckConstraint("ck_hsn_codes_kind", "kind IN ('HSN','SAC') AND (kind <> 'SAC' OR code LIKE '99%')");
        });
        builder.HasKey(h => h.Id);
        builder.Property(h => h.Id).ValueGeneratedNever();
        builder.HasOne<AccountingOrganization>().WithMany().HasForeignKey(h => h.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<TaxCode>().WithMany().HasForeignKey(h => h.DefaultTaxCodeId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(h => h.Code).HasMaxLength(8).IsRequired();
        builder.Property(h => h.Kind).HasMaxLength(3).IsRequired();
        builder.Property(h => h.Description).HasMaxLength(HsnCode.DescriptionMaxLength).IsRequired();
        builder.Property(h => h.Active).HasDefaultValue(true).HasSentinel(true);
        builder.Property(h => h.RowVersion).IsRowVersion();
        builder.HasIndex(h => new { h.OrganizationId, h.Code }).IsUnique().HasDatabaseName("ux_hsn_codes_code");
        TaxAuditColumns.Map(builder);
    }
}

internal sealed class TaxCodeUsageConfiguration : IEntityTypeConfiguration<TaxCodeUsage>
{
    public void Configure(EntityTypeBuilder<TaxCodeUsage> builder)
    {
        builder.ToTable("tax_code_usages");
        builder.HasKey(u => u.CategoryId);
        builder.Property(u => u.CategoryId).ValueGeneratedNever();
        builder.HasOne<AccountingOrganization>().WithMany().HasForeignKey(u => u.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(u => u.HsnCode).HasMaxLength(8);
        builder.Property(u => u.OccurredAt).IsRequired();
        builder.HasIndex(u => new { u.OrganizationId, u.HsnCode }).HasFilter("active").HasDatabaseName("ix_tax_code_usages_org_hsn");
        builder.HasIndex(u => new { u.OrganizationId, u.TaxCodeId }).HasFilter("active").HasDatabaseName("ix_tax_code_usages_org_code");
    }
}

internal static class TaxAuditColumns
{
    public static void Map<T>(EntityTypeBuilder<T> builder)
        where T : class, Nexora.BuildingBlocks.Domain.IAuditableEntity
    {
        builder.Property(e => e.CreatedAt).IsRequired();
        builder.Property(e => e.CreatedBy).HasMaxLength(100);
        builder.Property(e => e.ModifiedBy).HasMaxLength(100);
    }
}

// ---- Repository, settings, cache, template ---------------------------------------------------------------------------------

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class TaxRepository(AccountingConfigDbContext context) : ITaxRepository
{
    public async Task<IReadOnlyList<TaxRegistration>> ListRegistrationsAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.TaxRegistrations.AsNoTracking().Where(r => r.OrganizationId == organizationId).ToListAsync(cancellationToken);

    public Task<TaxRegistration?> GetRegistrationAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.TaxRegistrations.FirstOrDefaultAsync(r => r.OrganizationId == organizationId && r.Id == id, cancellationToken);

    public void Add(TaxRegistration registration) => context.TaxRegistrations.Add(registration);

    public async Task<IReadOnlyList<TaxCode>> ListCodesAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.TaxCodes.AsNoTracking().Include(c => c.Rates).Where(c => c.OrganizationId == organizationId).ToListAsync(cancellationToken);

    public Task<TaxCode?> GetCodeAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.TaxCodes.Include(c => c.Rates).FirstOrDefaultAsync(c => c.OrganizationId == organizationId && c.Id == id, cancellationToken);

    public void Add(TaxCode code) => context.TaxCodes.Add(code);

    public async Task<IReadOnlyList<HsnCode>> ListHsnAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.HsnCodes.AsNoTracking().Where(h => h.OrganizationId == organizationId).ToListAsync(cancellationToken);

    public Task<HsnCode?> GetHsnAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.HsnCodes.FirstOrDefaultAsync(h => h.OrganizationId == organizationId && h.Id == id, cancellationToken);

    public void Add(HsnCode hsn) => context.HsnCodes.Add(hsn);

    public Task<TaxCodeUsage?> GetUsageAsync(Guid categoryId, CancellationToken cancellationToken) =>
        context.TaxCodeUsages.FirstOrDefaultAsync(u => u.CategoryId == categoryId, cancellationToken);

    public void Add(TaxCodeUsage usage) => context.TaxCodeUsages.Add(usage);

    public Task<bool> IsTaxCodeUsedByCategoryAsync(Guid organizationId, Guid taxCodeId, CancellationToken cancellationToken) =>
        context.TaxCodeUsages.AnyAsync(u => u.OrganizationId == organizationId && u.Active && u.TaxCodeId == taxCodeId, cancellationToken);

    public Task<bool> IsHsnUsedByCategoryAsync(Guid organizationId, string hsnCode, CancellationToken cancellationToken) =>
        context.TaxCodeUsages.AnyAsync(u => u.OrganizationId == organizationId && u.Active && u.HsnCode == hsnCode, cancellationToken);

    public async Task<IReadOnlyList<TaxRegion>> ListRegionsAsync(string countryCode, CancellationToken cancellationToken) =>
        await context.TaxRegions.AsNoTracking().Where(r => r.CountryCode == countryCode).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<TaxUnit>> GetUnitsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await context.Organizations.AsNoTracking().Where(o => ids.Contains(o.Id))
            .Select(o => new TaxUnit(o.Id, o.ParentId, o.Code, o.Name, o.IsFinancialEntity, o.Active)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<TaxUnit>> ListUnitsAsync(CancellationToken cancellationToken) =>
        await context.Organizations.AsNoTracking().Select(o => new TaxUnit(o.Id, o.ParentId, o.Code, o.Name, o.IsFinancialEntity, o.Active)).ToListAsync(cancellationToken);

    public void ExpectVersion(object entity, uint rowVersion) => context.Entry(entity).Property("RowVersion").OriginalValue = rowVersion;

    /// <summary>Transaction-local <c>nexora.business_date</c>, read by <c>acctcfg.guard_tax_rate_version()</c> (migration RateGuardBusinessDate).</summary>
    public async Task<ITaxRateTransaction> BeginRateChangeAsync(DateOnly businessDate, CancellationToken cancellationToken)
    {
        var transaction = context.Database.CurrentTransaction is null ? await context.Database.BeginTransactionAsync(cancellationToken) : null;
        var value = businessDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        await context.Database.ExecuteSqlAsync($"SELECT set_config('nexora.business_date', {value}, true)", cancellationToken);
        return new EfTaxRateTransaction(context, transaction);
    }
}

internal sealed class EfTaxRateTransaction(AccountingConfigDbContext context, Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction? transaction) : ITaxRateTransaction
{
    public async Task CommitAsync(CancellationToken cancellationToken)
    {
        if (transaction is not null && context.Database.CurrentTransaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
    }

    public ValueTask DisposeAsync() => transaction?.DisposeAsync() ?? ValueTask.CompletedTask;
}

/// <summary>
/// <see cref="ITaxSettings"/> over <see cref="ISettingsProvider"/>, resolved from the request's services (factory-registered
/// gRPC client, like <c>RequestChartSettings</c>). The company's today comes from <c>general.time-zone</c> (T1): an unknown
/// zone falls back to UTC.
/// </summary>
public sealed class RequestTaxSettings(IHttpContextAccessor httpContextAccessor, TimeProvider timeProvider) : ITaxSettings
{
    public const string TimeZoneKey = "general.time-zone";

    public async Task<DateOnly> TodayAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var zone = Text(await ReadAsync(organizationId, TimeZoneKey, cancellationToken));
        var now = timeProvider.GetUtcNow();
        if (!string.IsNullOrWhiteSpace(zone) && zone != "UTC" && TimeZoneInfo.TryFindSystemTimeZoneById(zone, out var info))
        {
            now = TimeZoneInfo.ConvertTime(now, info);
        }

        return DateOnly.FromDateTime(now.DateTime);
    }

    public async Task<string> RoundingLevelAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var level = Text(await ReadAsync(organizationId, AccountingConfigSettingCatalog.TaxRoundingLevelKey, cancellationToken));
        return level is not null && TaxRoundingLevels.All.Contains(level) ? level : TaxRoundingLevels.Document;
    }

    private static string? Text(string? json)
    {
        try
        {
            return json is null ? null : JsonSerializer.Deserialize<string>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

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
            throw new DependencyUnavailableException("The tax settings could not be read (Configuration service unavailable). Please try again shortly.", ex);
        }
    }
}

/// <summary>
/// <see cref="ITaxCache"/> over the service's Redis cache (key <c>tax:{org}</c>, TTL <c>Tax:CacheMinutes</c>). Every Redis
/// failure or timeout is logged and treated as a miss: the database stays the source (T3).
/// </summary>
public sealed partial class TaxRedisCache(ICacheService cache, IOptions<TaxOptions> options, ILogger<TaxRedisCache> logger) : ITaxCache
{
    public async Task<TaxConfigurationSnapshot?> GetAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        try
        {
            return await cache.GetAsync<TaxConfigurationSnapshot>(Key(organizationId), cancellationToken).WaitAsync(Timeout, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogCacheFailed(logger, "read", ex.GetType().Name);
            return null;
        }
    }

    public async Task SetAsync(Guid organizationId, TaxConfigurationSnapshot snapshot, CancellationToken cancellationToken)
    {
        try
        {
            await cache.SetAsync(Key(organizationId), snapshot, TimeSpan.FromMinutes(options.Value.CacheMinutes), cancellationToken).WaitAsync(Timeout, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogCacheFailed(logger, "write", ex.GetType().Name);
        }
    }

    public async Task RemoveAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        try
        {
            await cache.RemoveAsync(Key(organizationId), cancellationToken).WaitAsync(Timeout, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // The entry expires after Tax:CacheMinutes at the latest.
            LogCacheFailed(logger, "remove", ex.GetType().Name);
        }
    }

    private TimeSpan Timeout => TimeSpan.FromMilliseconds(options.Value.CacheTimeoutMilliseconds);

    private static string Key(Guid organizationId) => $"tax:{organizationId}";

    [LoggerMessage(Level = LogLevel.Warning, Message = "Tax configuration cache {Operation} failed ({Error}); the database is used.")]
    private static partial void LogCacheFailed(ILogger logger, string operation, string error);
}

/// <summary>A template file: <c>{ "codes": [ … ], "hsnCodes": [ … ] }</c> (TaxConfiguration.md §1.3 / §1.4 – data, to be confirmed by the accountant).</summary>
public sealed record TaxTemplateFile(IReadOnlyList<TaxTemplateFileCode>? Codes, IReadOnlyList<TaxTemplateFileHsn>? HsnCodes);

public sealed record TaxTemplateFileCode(string? Code, string? Name, string? Kind, string? Treatment, DateOnly? EffectiveFrom, decimal? RatePercent, decimal? CessPercent);

public sealed record TaxTemplateFileHsn(string? Code, string? Kind, string? Description, string? TaxCode);

/// <summary>Reads the template files of <c>Tax:TemplateFiles</c> on every apply (small files; a corrected file needs no restart).</summary>
public sealed class JsonTaxTemplateSource(IOptions<TaxOptions> options) : ITaxTemplateSource
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<TaxTemplate> GetAsync(CancellationToken cancellationToken)
    {
        var codes = new List<TaxTemplateCode>();
        var hsn = new List<TaxTemplateHsn>();
        foreach (var file in options.Value.TemplateFiles)
        {
            var path = Path.IsPathRooted(file) ? file : Path.Combine(AppContext.BaseDirectory, file);
            TaxTemplateFile? content;
            try
            {
                await using var stream = File.OpenRead(path);
                content = await JsonSerializer.DeserializeAsync<TaxTemplateFile>(stream, Json, cancellationToken);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                throw new InvalidOperationException($"The GST template file {file} could not be read.", ex);
            }

            foreach (var c in content?.Codes ?? [])
            {
                if (string.IsNullOrWhiteSpace(c.Code) || string.IsNullOrWhiteSpace(c.Name) || c.Kind is null || c.EffectiveFrom is null || c.RatePercent is null)
                {
                    throw new InvalidOperationException($"The GST template file {file} has an incomplete tax code entry.");
                }

                codes.Add(new TaxTemplateCode(c.Code.Trim(), c.Name.Trim(), c.Kind, c.Treatment ?? TaxTreatments.Taxable, c.EffectiveFrom.Value, c.RatePercent.Value, c.CessPercent));
            }

            foreach (var h in content?.HsnCodes ?? [])
            {
                if (string.IsNullOrWhiteSpace(h.Code) || h.Kind is null || string.IsNullOrWhiteSpace(h.Description) || string.IsNullOrWhiteSpace(h.TaxCode))
                {
                    throw new InvalidOperationException($"The GST template file {file} has an incomplete HSN / SAC entry.");
                }

                hsn.Add(new TaxTemplateHsn(h.Code.Trim(), h.Kind, h.Description.Trim(), h.TaxCode.Trim()));
            }
        }

        return codes.Count > 0 ? new TaxTemplate(codes, hsn) : throw new InvalidOperationException("No GST template file contains tax codes.");
    }
}
