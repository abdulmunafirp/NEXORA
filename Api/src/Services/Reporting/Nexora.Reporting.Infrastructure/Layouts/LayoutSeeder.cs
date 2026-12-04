using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.Reporting.Application.Companies;
using Nexora.Reporting.Application.Layouts;
using Nexora.Reporting.Domain.Layouts;
using Nexora.Reporting.Infrastructure.Persistence;

namespace Nexora.Reporting.Infrastructure.Layouts;

/// <summary>A standard layout seed file (FinancialReports.md §1.1.2, §1.1.6): one standard, its BS and PL layouts.</summary>
public sealed record LayoutSeedFile(string Standard, IReadOnlyList<LayoutSeedLayout> Layouts);

public sealed record LayoutSeedLayout(string Kind, string Name, int Version, IReadOnlyList<LayoutLineInput> Lines);

/// <summary>
/// Loads the standard layout files after start-up (migrations have run), like the chart templates of Accounting
/// Configuration. Failures are logged, never fatal; deployments add a standard or a new version by adding files to
/// <see cref="ReportingOptions.LayoutFiles"/> – no code change.
/// </summary>
public sealed partial class LayoutSeedLoader(
    IServiceScopeFactory scopeFactory, IHostApplicationLifetime lifetime, IOptions<ReportingOptions> options, ILogger<LayoutSeedLoader> logger) : BackgroundService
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

            foreach (var file in options.Value.LayoutFiles)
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
            var seed = await JsonSerializer.DeserializeAsync<LayoutSeedFile>(stream, Json, cancellationToken) ?? throw new JsonException("The file is empty.");
            foreach (var layout in seed.Layouts ?? [])
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<LayoutSeeder>().SeedAsync(seed.Standard, layout, file, cancellationToken);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or DbUpdateException)
        {
            LogLoadFailed(logger, file, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Statement layout file {File} could not be loaded.")]
    private static partial void LogLoadFailed(ILogger logger, string file, Exception exception);
}

/// <summary>
/// Installs one standard layout: skipped when the standard + kind + version exists; validated with the standard-layout rules
/// (classifications only) before it is added; a concurrent start-up that inserted it first is not an error
/// (<c>ux_statement_layouts_standard</c>).
/// </summary>
public sealed partial class LayoutSeeder(ReportingDbContext context, IReportingStore store, ILogger<LayoutSeeder> logger)
{
    public async Task SeedAsync(string standard, LayoutSeedLayout seed, string file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(seed);
        var kind = seed.Kind?.ToUpperInvariant() ?? string.Empty;
        if (!LayoutStandards.All.Contains(standard) || !LayoutKinds.Supported.Contains(kind) || seed.Version < 1 || string.IsNullOrWhiteSpace(seed.Name))
        {
            LogInvalid(logger, file, standard, kind, seed.Version, "unknown standard or kind, version below 1 or no name");
            return;
        }

        if (await Exists(standard, kind, seed.Version, cancellationToken))
        {
            return;
        }

        var specs = (seed.Lines ?? []).Select(l => l.ToSpec()).ToList();
        var validation = LayoutRules.Validate(kind, isStandard: true, specs, await store.ListClassificationsAsync(cancellationToken), [], []);
        if (!validation.Valid)
        {
            LogInvalid(logger, file, standard, kind, seed.Version, string.Join("; ", validation.Errors.Select(e => $"{e.Code} {e.LineCode}: {e.Message}")));
            return;
        }

        context.StatementLayouts.Add(StatementLayout.Standard(kind, standard, seed.Name.Trim(), seed.Version, specs));
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            LogInstalled(logger, standard, kind, seed.Version, specs.Count);
        }
        catch (DbUpdateException)
        {
            context.ChangeTracker.Clear();
            if (!await Exists(standard, kind, seed.Version, cancellationToken))
            {
                throw;
            }

            // Another instance installed it at the same moment.
        }
    }

    private Task<bool> Exists(string standard, string kind, int version, CancellationToken cancellationToken) =>
        context.StatementLayouts.AsNoTracking().AnyAsync(l => l.OrganizationId == null && l.StandardCode == standard && l.StatementKind == kind && l.Version == version, cancellationToken);

    [LoggerMessage(Level = LogLevel.Information, Message = "Standard statement layout {Standard} {Kind} version {Version} installed ({Lines} lines).")]
    private static partial void LogInstalled(ILogger logger, string standard, string kind, int version, int lines);

    [LoggerMessage(Level = LogLevel.Error, Message = "Statement layout file {File}: {Standard} {Kind} version {Version} not installed – {Reason}.")]
    private static partial void LogInvalid(ILogger logger, string file, string standard, string kind, int version, string reason);
}
