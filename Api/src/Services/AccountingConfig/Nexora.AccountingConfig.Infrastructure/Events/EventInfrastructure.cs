using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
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
using Nexora.BuildingBlocks.Application.Abstractions;

namespace Nexora.AccountingConfig.Infrastructure.Events;

/// <summary>Event catalogue settings (section <c>Events</c>).</summary>
public sealed class EventOptions
{
    public const string SectionName = "Events";

    /// <summary>Definition files loaded at start-up, relative to the application folder (AccountingEventMapping.md §1.1).</summary>
    public IReadOnlyList<string> DefinitionFiles { get; set; } = ["Events/accounting-events.json"];
}

/// <summary>Event definitions; the lists are stored as jsonb.</summary>
internal sealed class AccountingEventDefinitionConfiguration : IEntityTypeConfiguration<AccountingEventDefinition>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public void Configure(EntityTypeBuilder<AccountingEventDefinition> builder)
    {
        builder.ToTable("accounting_event_definitions", t => t.HasCheckConstraint("ck_accounting_event_definitions_policy", "posting_policy IN ('AutoPost','DraftForReview')"));
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).ValueGeneratedNever();
        builder.Property(d => d.Code).HasMaxLength(AccountingEventDefinition.CodeMaxLength).IsRequired();
        builder.Property(d => d.Name).HasMaxLength(200).IsRequired();
        builder.Property(d => d.SourceModule).HasMaxLength(50).IsRequired();
        builder.Property(d => d.Description).HasMaxLength(1000);
        builder.Property(d => d.PostingPolicy).HasMaxLength(20).IsRequired();
        AsJson<EventComponent>(builder.Property(d => d.Components));
        AsJson<string>(builder.Property(d => d.Dimensions));
        AsJson<string>(builder.Property(d => d.AccountRoles));
        builder.HasIndex(d => new { d.Code, d.Version }).IsUnique().HasDatabaseName("ux_accounting_event_definitions_code_version");
        builder.HasIndex(d => d.Code).IsUnique().HasFilter("active").HasDatabaseName("ux_accounting_event_definitions_active_code");
    }

    private static void AsJson<T>(PropertyBuilder<IReadOnlyList<T>> property) =>
        property.HasColumnType("jsonb").IsRequired()
            .HasConversion(v => JsonSerializer.Serialize(v, Json), v => JsonSerializer.Deserialize<List<T>>(v, Json) ?? new List<T>(),
                new ValueComparer<IReadOnlyList<T>>((a, b) => JsonSerializer.Serialize(a, Json) == JsonSerializer.Serialize(b, Json), v => JsonSerializer.Serialize(v, Json).GetHashCode(StringComparison.Ordinal), v => v.ToList()));
}

/// <summary>Mapping rules (one active rule per slot is enforced by the application; no unique index because conditions are nullable).</summary>
internal sealed class AccountingEventMappingConfiguration : IEntityTypeConfiguration<AccountingEventMapping>
{
    public void Configure(EntityTypeBuilder<AccountingEventMapping> builder)
    {
        builder.ToTable("accounting_event_mappings", t =>
        {
            t.HasCheckConstraint("ck_accounting_event_mappings_source", "(account_source = 'Fixed') = (ledger_account_id IS NOT NULL) AND (account_source = 'Role') = (account_role IS NOT NULL)");
            t.HasCheckConstraint("ck_accounting_event_mappings_side", "side IN ('Dr','Cr')");
        });
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever();
        builder.HasOne<AccountingOrganization>().WithMany().HasForeignKey(m => m.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<LedgerAccount>().WithMany().HasForeignKey(m => m.LedgerAccountId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(m => m.EventCode).HasMaxLength(AccountingEventDefinition.CodeMaxLength).IsRequired();
        builder.Property(m => m.Component).HasMaxLength(40).IsRequired();
        builder.Property(m => m.Side).HasMaxLength(2).IsRequired();
        builder.Property(m => m.AccountSource).HasMaxLength(10).IsRequired();
        builder.Property(m => m.AccountRole).HasMaxLength(30);
        builder.Property(m => m.PartyCategory).HasMaxLength(AccountingEventMapping.DimensionMaxLength);
        builder.Property(m => m.PaymentMethod).HasMaxLength(AccountingEventMapping.DimensionMaxLength);
        builder.Property(m => m.ItemCategory).HasMaxLength(AccountingEventMapping.DimensionMaxLength);
        builder.Property(m => m.Active).HasDefaultValue(true).HasSentinel(true);
        builder.Property(m => m.RowVersion).IsRowVersion();
        builder.HasIndex(m => new { m.OrganizationId, m.EventCode });
        builder.Property(m => m.CreatedAt).IsRequired();
        builder.Property(m => m.CreatedBy).HasMaxLength(100);
        builder.Property(m => m.ModifiedBy).HasMaxLength(100);
    }
}

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class EventMappingRepository(AccountingConfigDbContext context) : IEventMappingRepository
{
    public async Task<IReadOnlyList<AccountingEventDefinition>> ListVersionsAsync(string code, CancellationToken cancellationToken) =>
        await context.Set<AccountingEventDefinition>().Where(d => d.Code == code).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<AccountingEventDefinition>> ListActiveDefinitionsAsync(CancellationToken cancellationToken) =>
        await context.Set<AccountingEventDefinition>().AsNoTracking().Where(d => d.Active).ToListAsync(cancellationToken);

    public Task<AccountingEventDefinition?> GetActiveDefinitionAsync(string code, CancellationToken cancellationToken) =>
        context.Set<AccountingEventDefinition>().AsNoTracking().FirstOrDefaultAsync(d => d.Code == code && d.Active, cancellationToken);

    public void Add(AccountingEventDefinition definition) => context.Set<AccountingEventDefinition>().Add(definition);

    public async Task<IReadOnlyList<AccountingEventMapping>> ListMappingsAsync(Guid organizationId, string? eventCode, CancellationToken cancellationToken) =>
        await context.Set<AccountingEventMapping>().AsNoTracking().Where(m => m.OrganizationId == organizationId && (eventCode == null || m.EventCode == eventCode)).ToListAsync(cancellationToken);

    public Task<AccountingEventMapping?> GetMappingAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.Set<AccountingEventMapping>().FirstOrDefaultAsync(m => m.OrganizationId == organizationId && m.Id == id, cancellationToken);

    public void Add(AccountingEventMapping mapping) => context.Set<AccountingEventMapping>().Add(mapping);

    public void ExpectVersion(AccountingEventMapping mapping, uint rowVersion) => context.Entry(mapping).Property(nameof(AccountingEventMapping.RowVersion)).OriginalValue = rowVersion;
}

/// <summary>A definition file: <c>{ "events": [ { code, version, name, sourceModule, description, components, dimensions, accountRoles, postingPolicy } ] }</c>.</summary>
public sealed record EventDefinitionFile(IReadOnlyList<EventDefinitionEntry>? Events);

public sealed record EventDefinitionEntry(
    string? Code, int Version, string? Name, string? SourceModule, string? Description, IReadOnlyList<EventComponent>? Components,
    IReadOnlyList<string>? Dimensions, IReadOnlyList<string>? AccountRoles, string? PostingPolicy);

/// <summary>
/// Loads the definition files after start-up (migrations have run): an unchanged code + version is skipped, a new version
/// is added and older versions retired, an invalid file or entry is logged and skipped (never fatal).
/// </summary>
public sealed partial class EventDefinitionLoader(IServiceScopeFactory scopeFactory, IHostApplicationLifetime lifetime, IOptions<EventOptions> options, TimeProvider timeProvider, ILogger<EventDefinitionLoader> logger)
    : BackgroundService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] Policies = ["AutoPost", "DraftForReview"];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using (lifetime.ApplicationStarted.Register(() => started.TrySetResult()))
            {
                await started.Task.WaitAsync(stoppingToken);
            }

            foreach (var file in options.Value.DefinitionFiles)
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
            var content = await JsonSerializer.DeserializeAsync<EventDefinitionFile>(stream, Json, cancellationToken) ?? throw new JsonException("The file is empty.");
            await using var scope = scopeFactory.CreateAsyncScope();
            var repository = scope.ServiceProvider.GetRequiredService<IEventMappingRepository>();
            foreach (var entry in content.Events ?? [])
            {
                await RegisterAsync(repository, entry, file, cancellationToken);
            }

            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or DbUpdateException)
        {
            LogLoadFailed(logger, file, ex);
        }
    }

    private async Task RegisterAsync(IEventMappingRepository repository, EventDefinitionEntry entry, string file, CancellationToken cancellationToken)
    {
        if (Problem(entry) is { } problem)
        {
            LogEntrySkipped(logger, file, entry.Code ?? "(no code)", problem);
            return;
        }

        var versions = await repository.ListVersionsAsync(entry.Code!, cancellationToken);
        if (versions.Any(v => v.Version >= entry.Version))
        {
            return; // unchanged or older: keep what is loaded
        }

        versions.Where(v => v.Active).ToList().ForEach(v => v.Retire());
        repository.Add(AccountingEventDefinition.Load(entry.Code!, entry.Version, entry.Name!, entry.SourceModule!, entry.Description, entry.Components!,
            entry.Dimensions ?? [], entry.AccountRoles ?? [], entry.PostingPolicy ?? "AutoPost", timeProvider.GetUtcNow()));
        LogLoaded(logger, entry.Code!, entry.Version, file);
    }

    /// <summary>Why an entry is invalid, or null.</summary>
    private static string? Problem(EventDefinitionEntry e)
    {
        if (string.IsNullOrWhiteSpace(e.Code) || e.Code.Length > AccountingEventDefinition.CodeMaxLength || e.Version < 1 || string.IsNullOrWhiteSpace(e.Name) || string.IsNullOrWhiteSpace(e.SourceModule))
        {
            return "code, version (>= 1), name and sourceModule are required";
        }

        if (e.Components is not { Count: > 0 } || e.Components.Any(c => string.IsNullOrWhiteSpace(c.Code) || c.Sides is not { Count: > 0 } || c.Sides.Any(s => !MappingSides.All.Contains(s))))
        {
            return "at least one component with sides Dr / Cr is required";
        }

        return e.PostingPolicy is null || Policies.Contains(e.PostingPolicy) ? null : "postingPolicy must be AutoPost or DraftForReview";
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Accounting event {Code} version {Version} loaded from {File}.")]
    private static partial void LogLoaded(ILogger logger, string code, int version, string file);

    [LoggerMessage(Level = LogLevel.Error, Message = "Accounting event definition {Code} in {File} skipped: {Problem}.")]
    private static partial void LogEntrySkipped(ILogger logger, string file, string code, string problem);

    [LoggerMessage(Level = LogLevel.Error, Message = "Accounting event definition file {File} could not be loaded.")]
    private static partial void LogLoadFailed(ILogger logger, string file, Exception exception);
}
