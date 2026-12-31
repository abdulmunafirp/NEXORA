using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.UserAdmin.Application.Authorization;
using Nexora.UserAdmin.Application.Organizations;
using Nexora.UserAdmin.Application.Setup;
using Nexora.UserAdmin.Application.Users;
using Wolverine;

namespace Nexora.UserAdmin.Infrastructure.Startup;

/// <summary>Initial administrator settings (section <c>Bootstrap</c>, UserManagement.md §1.5). No defaults for production.</summary>
public sealed class BootstrapOptions
{
    public const string SectionName = "Bootstrap";

    public string? AdminUsername { get; set; }

    public string? AdminEmail { get; set; }

    public string AdminFirstName { get; set; } = "System";

    public string AdminLastName { get; set; } = "Administrator";

    public string? AdminOrganizationCode { get; set; }

    public bool IsComplete =>
        !string.IsNullOrWhiteSpace(AdminUsername) && !string.IsNullOrWhiteSpace(AdminEmail) && !string.IsNullOrWhiteSpace(AdminOrganizationCode);
}

/// <summary>Identity provisioning settings (section <c>Provisioning</c>).</summary>
public sealed class ProvisioningOptions
{
    public const string SectionName = "Provisioning";

    /// <summary>How often users with a pending identity are announced again (minutes).</summary>
    public int RepublishIntervalMinutes { get; set; } = 10;
}

/// <summary>Development sample hierarchy settings (section <c>Seed</c>, OrganizationManagement.md §1.3).</summary>
public sealed class SampleSeedOptions
{
    public const string SectionName = "Seed";

    /// <summary>Base currency of the sample company; when empty the sample hierarchy is not seeded.</summary>
    public string? SampleBaseCurrency { get; set; }
}

/// <summary>
/// Runs after the host (and Wolverine) has started, because these seeds publish integration events and audit records
/// through the outbox. Uses the same commands as the API, so every validation, event and audit rule applies.
/// <list type="number">
/// <item>Development only: the sample hierarchy (OrganizationManagement.md §1.3), idempotent by code.</item>
/// <item>Every environment: the bootstrap administrator (UserManagement.md §1.5), once.</item>
/// </list>
/// Concurrent replicas are safe: unique codes/usernames turn a race into a conflict, which is treated as "already seeded".
/// </summary>
public sealed partial class UserAdminStartupInitializer(
    IServiceScopeFactory scopeFactory,
    IHostApplicationLifetime lifetime,
    IHostEnvironment environment,
    IOptions<BootstrapOptions> bootstrap,
    IOptions<SetupAccountOptions> setupAccount,
    IOptions<SampleSeedOptions> sampleSeed,
    IOptions<ProvisioningOptions> provisioning,
    ILogger<UserAdminStartupInitializer> logger) : BackgroundService
{
    /// <summary>Codes of the Development sample hierarchy: code, type code, parent code, name.</summary>
    public static readonly (string Code, string Type, string? Parent, string Name)[] SampleUnits =
    [
        ("NEXORA-GROUP", "ENTERPRISE", null, "NEXORA Group"),
        ("NEXORA-HOLDINGS", "LEGAL_ENTITY", "NEXORA-GROUP", "NEXORA Holdings"),
        ("NEXORA-TRADING", "COMPANY", "NEXORA-HOLDINGS", "NEXORA Trading"),
        ("HQ", "BRANCH", "NEXORA-TRADING", "Head Office"),
        ("DXB", "BRANCH", "NEXORA-TRADING", "Dubai Branch"),
        ("FIN", "DEPARTMENT", "HQ", "Finance"),
        ("WH1", "WAREHOUSE", "DXB", "Main Warehouse"),
    ];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!await WaitForStartAsync(stoppingToken))
        {
            return;
        }

        try
        {
            if (environment.IsDevelopment())
            {
                await SeedSampleHierarchyAsync(stoppingToken);
            }

            // First-time setup (TemporarySetupAccount.md): both steps do nothing on an installation that already has
            // organisations or users, which includes every Development installation (sample hierarchy above).
            await RetireTemporarySetupAccountAsync(stoppingToken);
            await CreateTemporarySetupAccountAsync(stoppingToken);

            await SeedBootstrapAdministratorAsync(stoppingToken);
            await RegisterOwnCatalogueAsync(stoppingToken);
            await EnsureSystemAdministratorAsync(stoppingToken);
            await MoveReportScreensAsync(stoppingToken);
            await MovePartyMasterAsync(stoppingToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogInitializationFailed(logger, ex);
        }

        await RepublishPendingIdentitiesAsync(stoppingToken);
    }

    /// <summary>
    /// Re-announces users whose identity is still pending, now and then every
    /// <c>Provisioning:RepublishIntervalMinutes</c> (see <see cref="RepublishPendingIdentities"/>).
    /// </summary>
    private async Task RepublishPendingIdentitiesAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromMinutes(Math.Max(1, provisioning.Value.RepublishIntervalMinutes));
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await RepublishOnceAsync(stoppingToken);
                await Task.Delay(interval, stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Host shutdown.
        }
    }

    private async Task RepublishOnceAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var count = await scope.ServiceProvider.GetRequiredService<IMessageBus>()
                .InvokeAsync<int>(new RepublishPendingIdentities(), stoppingToken);
            if (count > 0)
            {
                LogPendingRepublished(logger, count);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogRepublishFailed(logger, ex);
        }
    }

    private async Task<bool> WaitForStartAsync(CancellationToken stoppingToken)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var onStarted = lifetime.ApplicationStarted.Register(() => started.TrySetResult());
        using var onStopping = stoppingToken.Register(() => started.TrySetCanceled(stoppingToken));
        try
        {
            await started.Task;
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private async Task SeedSampleHierarchyAsync(CancellationToken cancellationToken)
    {
        var currency = sampleSeed.Value.SampleBaseCurrency?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(currency))
        {
            LogSampleSkipped(logger);
            return;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IOrganizationRepository>();
        var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
        var types = (await repository.ListTypesAsync(cancellationToken)).ToDictionary(t => t.Code, StringComparer.OrdinalIgnoreCase);

        foreach (var (code, typeCode, parentCode, name) in SampleUnits)
        {
            if (await repository.UnitCodeExistsAsync(code, cancellationToken) || !types.TryGetValue(typeCode, out var type))
            {
                continue;
            }

            Guid? parentId = parentCode is null ? null : (await repository.GetUnitByCodeAsync(parentCode, cancellationToken))?.Id;
            if (parentCode is not null && parentId is null)
            {
                continue;
            }

            try
            {
                await bus.InvokeAsync<OrganizationUnitDto>(
                    new CreateOrganizationUnit(type.Id, parentId, code, name, BaseCurrencyCode: type.IsFinancialEntity ? currency : null),
                    cancellationToken);
                LogSampleUnitCreated(logger, code);
            }
            catch (ConflictException)
            {
                // Created concurrently by another replica, or another active root exists: leave as is.
            }
        }
    }

    /// <summary>
    /// Creates the temporary setup account on an empty installation, only when no configured bootstrap administrator
    /// is used (decision D2: <c>Bootstrap:AdminUsername</c> empty).
    /// </summary>
    private async Task CreateTemporarySetupAccountAsync(CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(bootstrap.Value.AdminUsername))
        {
            return;
        }

        var options = setupAccount.Value;
        await using var scope = scopeFactory.CreateAsyncScope();
        try
        {
            await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync<Guid?>(
                new CreateTemporarySetupAccount(options.SetupAccountUsername, options.SetupAccountEmail, options.SetupAccountFirstName, options.SetupAccountLastName),
                cancellationToken);
        }
        catch (ConflictException)
        {
            // Another replica created it at the same time.
        }
    }

    /// <summary>Removes the temporary setup account once a permanent System Administrator is ready (§3.1 E).</summary>
    private async Task RetireTemporarySetupAccountAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync<bool>(new RetireTemporarySetupAccount(), cancellationToken);
    }

    private async Task SeedBootstrapAdministratorAsync(CancellationToken cancellationToken)
    {
        var settings = bootstrap.Value;
        if (!settings.IsComplete)
        {
            if (environment.IsDevelopment())
            {
                LogBootstrapNotConfiguredDevelopment(logger);
            }
            else if (string.IsNullOrWhiteSpace(settings.AdminUsername))
            {
                // Decision D2: no configured bootstrap administrator; the temporary setup account handles first use.
                LogBootstrapViaSetupAccount(logger);
            }
            else
            {
                LogBootstrapNotConfigured(logger);
            }

            return;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
        try
        {
            var userId = await bus.InvokeAsync<Guid?>(
                new CreateBootstrapAdministrator(settings.AdminUsername!, settings.AdminEmail!, settings.AdminFirstName, settings.AdminLastName, settings.AdminOrganizationCode!),
                cancellationToken);
            if (userId is { } id)
            {
                LogBootstrapCreated(logger, settings.AdminUsername!, id);
            }
        }
        catch (ConflictException)
        {
            // Another replica created it at the same time.
        }
    }

    /// <summary>User Administration registers its own permission catalogue in-process (RolePermissionManagement.md §1.1 step 3).</summary>
    private async Task RegisterOwnCatalogueAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var catalogue = UserAdminPermissionCatalog.All;
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            string.Join('\n', catalogue.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}\t{p.Description}")))));
        await scope.ServiceProvider.GetRequiredService<IMessageBus>()
            .InvokeAsync<bool>(new RegisterPermissionCatalog(UserAdminPermissionCatalog.ServiceName, hash, catalogue), cancellationToken);
    }

    /// <summary>Grants System Administrator to the bootstrap administrator while nobody holds it (UserManagement.md §1.5).</summary>
    private async Task EnsureSystemAdministratorAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync<bool>(new EnsureSystemAdministratorHolder(), cancellationToken);
    }

    /// <summary>Phase 3 C6: the Trial Balance and General Ledger move to the Reports menu once; roles keep access (E-C6-2).</summary>
    private async Task MoveReportScreensAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync<int>(new MoveReportScreens(), cancellationToken);
    }

    /// <summary>Phase 4 C1: customers and suppliers move to Masters once; roles keep access (E-C1-5).</summary>
    private async Task MovePartyMasterAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync<int>(new MovePartyMaster(), cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Seed:SampleBaseCurrency is not set; the Development sample hierarchy is not seeded.")]
    private static partial void LogSampleSkipped(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Sample organisation unit {Code} created.")]
    private static partial void LogSampleUnitCreated(ILogger logger, string code);

    [LoggerMessage(Level = LogLevel.Error, Message = "Bootstrap:AdminUsername, Bootstrap:AdminEmail and Bootstrap:AdminOrganizationCode are required; the initial administrator is not created.")]
    private static partial void LogBootstrapNotConfigured(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Bootstrap:AdminUsername is not set; the initial administrator is not seeded from configuration (first-time setup uses the temporary setup account).")]
    private static partial void LogBootstrapViaSetupAccount(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Bootstrap settings are not configured; the initial administrator is not created.")]
    private static partial void LogBootstrapNotConfiguredDevelopment(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Bootstrap administrator {Username} created ({UserId}); Identity sets the initial temporary password.")]
    private static partial void LogBootstrapCreated(ILogger logger, string username, Guid userId);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Count} user(s) with a pending identity announced again to the Identity Service.")]
    private static partial void LogPendingRepublished(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Announcing users with a pending identity failed; retrying at the next interval.")]
    private static partial void LogRepublishFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "User Administration startup initialisation failed.")]
    private static partial void LogInitializationFailed(ILogger logger, Exception exception);
}
