using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.AccountingConfig.Application.Events;
using Nexora.AccountingConfig.Domain.Chart;
using Nexora.AccountingConfig.Domain.Events;
using Nexora.AccountingConfig.Domain.Organizations;
using Nexora.AccountingConfig.Infrastructure.Persistence;

namespace Nexora.AccountingConfig.Infrastructure.Events;

/// <summary>Mapping-set settings (section <c>MappingSets</c>).</summary>
public sealed class MappingSetOptions
{
    public const string SectionName = "MappingSets";

    /// <summary>Mapping-set files loaded at start-up, relative to the application folder (OperationalAccountingEvents.md §2.1).</summary>
    public IReadOnlyList<string> TemplateFiles { get; set; } = ["Templates/mapping-jewellery-retail-ind-as.json", "Templates/mapping-jewellery-retail-ind-as-v2.json", "Templates/mapping-jewellery-retail-ind-as-v3.json"];
}

internal sealed class MappingSetTemplateConfiguration : IEntityTypeConfiguration<MappingSetTemplate>
{
    public void Configure(EntityTypeBuilder<MappingSetTemplate> builder)
    {
        builder.ToTable("mapping_set_templates", t => t.HasCheckConstraint("ck_mapping_set_templates_version", "version > 0"));
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.Code).HasMaxLength(MappingSetTemplate.CodeMaxLength).IsRequired();
        builder.Property(t => t.Name).HasMaxLength(200).IsRequired();
        builder.Property(t => t.Description).HasMaxLength(1000);
        builder.Property(t => t.AccountingStandard).HasMaxLength(20).IsRequired();
        builder.Property(t => t.ChartTemplateCode).HasMaxLength(ChartCodes.MaxLength).IsRequired();
        builder.HasIndex(t => new { t.Code, t.Version }).IsUnique().HasDatabaseName("ux_mapping_set_templates_code_version");
        builder.HasMany(t => t.Accounts).WithOne().HasForeignKey(a => a.TemplateId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(t => t.Accounts).HasField("accounts").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasMany(t => t.Rules).WithOne().HasForeignKey(r => r.TemplateId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(t => t.Rules).HasField("rules").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class MappingSetTemplateAccountConfiguration : IEntityTypeConfiguration<MappingSetTemplateAccount>
{
    public void Configure(EntityTypeBuilder<MappingSetTemplateAccount> builder)
    {
        builder.ToTable("mapping_set_template_accounts");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.Code).HasMaxLength(ChartCodes.MaxLength).IsRequired();
        builder.Property(a => a.Name).HasMaxLength(LedgerAccount.NameMaxLength).IsRequired();
        builder.Property(a => a.GroupCode).HasMaxLength(ChartCodes.MaxLength).IsRequired();
        builder.Property(a => a.AccountTypeCode).HasMaxLength(20).IsRequired();
        builder.Property(a => a.StatementClassificationCode).HasMaxLength(50);
        builder.HasIndex(a => new { a.TemplateId, a.Code }).IsUnique().HasDatabaseName("ux_mapping_set_template_accounts_code");
    }
}

internal sealed class MappingSetTemplateRuleConfiguration : IEntityTypeConfiguration<MappingSetTemplateRule>
{
    public void Configure(EntityTypeBuilder<MappingSetTemplateRule> builder)
    {
        builder.ToTable("mapping_set_template_rules", t =>
        {
            t.HasCheckConstraint("ck_mapping_set_template_rules_side", "side IN ('Dr','Cr')");
            t.HasCheckConstraint("ck_mapping_set_template_rules_source", "(account_source = 'Fixed') = (account_code IS NOT NULL) AND (account_source = 'Role') = (account_role IS NOT NULL)");
        });
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.EventCode).HasMaxLength(AccountingEventDefinition.CodeMaxLength).IsRequired();
        builder.Property(r => r.Component).HasMaxLength(40).IsRequired();
        builder.Property(r => r.Side).HasMaxLength(2).IsRequired();
        builder.Property(r => r.AccountSource).HasMaxLength(10).IsRequired();
        builder.Property(r => r.AccountCode).HasMaxLength(ChartCodes.MaxLength);
        builder.Property(r => r.AccountRole).HasMaxLength(30);
        builder.Ignore(r => r.Target);
        builder.HasIndex(r => new { r.TemplateId, r.EventCode, r.Component, r.Side }).IsUnique().HasDatabaseName("ux_mapping_set_template_rules_slot");
    }
}

/// <summary>Applications of mapping sets (append-only; trigger <c>company_mapping_set_applications_guard</c> in the migration).</summary>
internal sealed class MappingSetApplicationConfiguration : IEntityTypeConfiguration<MappingSetApplication>
{
    public void Configure(EntityTypeBuilder<MappingSetApplication> builder)
    {
        builder.ToTable("company_mapping_set_applications", t => t.HasCheckConstraint("ck_company_mapping_set_applications_counts",
            "accounts_created >= 0 AND accounts_used >= 0 AND rules_added >= 0 AND rules_kept >= 0"));
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.HasOne<AccountingOrganization>().WithMany().HasForeignKey(a => a.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<MappingSetTemplate>().WithMany().HasForeignKey(a => a.TemplateId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(a => a.TemplateCode).HasMaxLength(MappingSetTemplate.CodeMaxLength).IsRequired();
        builder.Property(a => a.Summary).HasColumnType("jsonb").IsRequired();
        builder.HasIndex(a => new { a.OrganizationId, a.CreatedAt }).HasDatabaseName("ix_company_mapping_set_applications_org");
        builder.Property(a => a.CreatedAt).IsRequired();
        builder.Property(a => a.CreatedBy).HasMaxLength(100);
        builder.Property(a => a.ModifiedBy).HasMaxLength(100);
    }
}

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class MappingSetRepository(AccountingConfigDbContext context) : IMappingSetRepository
{
    public async Task<IReadOnlyList<MappingSetTemplate>> ListTemplatesAsync(CancellationToken cancellationToken) =>
        await context.Set<MappingSetTemplate>().AsNoTracking().Include(t => t.Accounts).Include(t => t.Rules).AsSplitQuery().ToListAsync(cancellationToken);

    public async Task<MappingSetTemplate?> GetTemplateAsync(string code, int? version, CancellationToken cancellationToken)
    {
        var lowered = code.ToLowerInvariant();
        return await context.Set<MappingSetTemplate>().AsNoTracking().Include(t => t.Accounts).Include(t => t.Rules).AsSplitQuery()
            .Where(t => t.Code.ToLower() == lowered && (version == null || t.Version == version))
            .OrderByDescending(t => t.Version).FirstOrDefaultAsync(cancellationToken);
    }

    public Task<bool> TemplateExistsAsync(string code, int version, CancellationToken cancellationToken)
    {
        var lowered = code.ToLowerInvariant();
        return context.Set<MappingSetTemplate>().AnyAsync(t => t.Code.ToLower() == lowered && t.Version == version, cancellationToken);
    }

    public void Add(MappingSetTemplate template) => context.Set<MappingSetTemplate>().Add(template);

    public async Task<IReadOnlyList<MappingSetApplication>> ListApplicationsAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.Set<MappingSetApplication>().AsNoTracking().Where(a => a.OrganizationId == organizationId).ToListAsync(cancellationToken);

    public void Add(MappingSetApplication application) => context.Set<MappingSetApplication>().Add(application);
}

/// <summary>
/// Loads the mapping-set files after start-up (migrations have run) and registers them; failures are logged, never fatal.
/// Deployments add sets by adding files to <see cref="MappingSetOptions.TemplateFiles"/>; no code change.
/// </summary>
public sealed partial class MappingSetTemplateLoader(
    IServiceScopeFactory scopeFactory,
    IHostApplicationLifetime lifetime,
    IOptions<MappingSetOptions> options,
    ILogger<MappingSetTemplateLoader> logger) : BackgroundService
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
            var content = await JsonSerializer.DeserializeAsync<MappingSetFile>(stream, Json, cancellationToken) ?? throw new JsonException("The file is empty.");
            await using var scope = scopeFactory.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<MappingSetTemplateRegistrar>().RegisterAsync(content, file, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or DbUpdateException)
        {
            LogLoadFailed(logger, file, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Mapping-set file {File} could not be loaded.")]
    private static partial void LogLoadFailed(ILogger logger, string file, Exception exception);
}
