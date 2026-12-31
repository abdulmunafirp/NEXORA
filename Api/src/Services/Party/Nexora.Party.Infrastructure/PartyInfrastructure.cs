using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Grpc.Core;
using Grpc.Net.ClientFactory;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Infrastructure;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.BuildingBlocks.Infrastructure.Settings;
using Nexora.BuildingBlocks.Messaging;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.Contracts.Protos.Accounts.V1;
using Nexora.Contracts.Protos.UserAdmin.V1;
using Nexora.Party.Application;
using Nexora.Party.Application.Kyc;
using Nexora.Party.Application.Lookup;
using Nexora.Party.Application.Migration;
using Nexora.Party.Application.Organizations;
using Nexora.Party.Application.Parties;
using Nexora.Party.Domain.Kyc;
using Nexora.Party.Domain.Organizations;
using Nexora.Party.Infrastructure.Persistence;
using AccountFacts = Nexora.Party.Application.AccountFacts;

namespace Nexora.Party.Infrastructure;

/// <summary>Party service settings (section <c>Party</c>).</summary>
public sealed class PartyOptions
{
    public const string SectionName = "Party";

    /// <summary>gRPC address of User Administration (<c>OrganizationService</c>).</summary>
    public string? OrganizationServiceAddress { get; set; }

    /// <summary>gRPC address of Accounting Configuration (<c>AccountLookup</c>, <c>TaxService</c>).</summary>
    public string? AccountingConfigAddress { get; set; }

    /// <summary>gRPC address of the Accounting Engine (<c>PartyMigration</c>, <c>PartyUsage</c>).</summary>
    public string? EngineAddress { get; set; }

    public int CallTimeoutSeconds { get; set; } = 5;

    /// <summary>Seconds after start-up before the automatic migration run (K6); 0 = no automatic run.</summary>
    public int MigrationStartupDelaySeconds { get; set; } = 15;

    /// <summary>Minutes the tax regions are cached.</summary>
    public int TaxRegionCacheMinutes { get; set; } = 60;
}

/// <summary>
/// gRPC calls with the Party service's own token (P2B-Q17): the Party service asks Accounting Configuration and the Engine
/// for facts on its own authority (PartyMaster.md §1.1 step 2). Clients come from the gRPC client factory, so these adapters
/// are plain singletons Wolverine can inject. An unanswered call is a 503 <c>dependency_unavailable</c>.
/// </summary>
public abstract class ServiceGrpcCaller(GrpcClientFactory clients, IServiceTokenProvider tokens, IOptions<PartyOptions> options)
{
    protected async Task<TReply> CallAsync<TClient, TReply>(string what, Func<TClient, Metadata, DateTime, Task<TReply>> call, CancellationToken cancellationToken)
        where TClient : class
    {
        var client = clients.CreateClient<TClient>(typeof(TClient).Name);
        var headers = new Metadata { { "Authorization", $"Bearer {await tokens.GetTokenAsync(cancellationToken)}" } };
        try
        {
            return await call(client, headers, DateTime.UtcNow.AddSeconds(Options.CallTimeoutSeconds));
        }
        catch (RpcException ex) when (ex.StatusCode is not (StatusCode.NotFound or StatusCode.InvalidArgument))
        {
            throw new DependencyUnavailableException($"{what} could not be checked (the answer was {ex.StatusCode}). Nothing was saved; please try again shortly.", ex);
        }
    }

    protected PartyOptions Options => options.Value;

    protected static Guid? Id(string? value) => Guid.TryParse(value, out var id) ? id : null;
}

public sealed class GrpcOrganizationDirectory(GrpcClientFactory clients, IServiceTokenProvider tokens, IOptions<PartyOptions> options)
    : ServiceGrpcCaller(clients, tokens, options), IOrganizationDirectory
{
    public async Task<OrganizationSnapshot?> FindAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        try
        {
            var reply = await CallAsync<OrganizationService.OrganizationServiceClient, OrganizationReply>("The organisation",
                (c, h, d) => c.GetOrganizationAsync(new GetOrganizationRequest { OrganizationId = organizationId.ToString() }, h, d, cancellationToken).ResponseAsync, cancellationToken);
            return new OrganizationSnapshot(Guid.Parse(reply.Id), Id(reply.ParentId), reply.Code, reply.Name, reply.IsFinancialEntity,
                string.IsNullOrWhiteSpace(reply.BaseCurrencyCode) ? null : reply.BaseCurrencyCode, string.IsNullOrWhiteSpace(reply.Path) ? null : reply.Path, reply.Active);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            return null;
        }
    }
}

public sealed class GrpcChartLookup(GrpcClientFactory clients, IServiceTokenProvider tokens, IOptions<PartyOptions> options) : ServiceGrpcCaller(clients, tokens, options), IChartLookup
{
    public async Task<IReadOnlyDictionary<Guid, AccountFacts>> GetAccountsAsync(Guid organizationId, IReadOnlyCollection<Guid> accountIds, CancellationToken cancellationToken)
    {
        if (accountIds.Count == 0)
        {
            return new Dictionary<Guid, AccountFacts>();
        }

        var request = new GetAccountsRequest { OrganizationId = organizationId.ToString() };
        request.AccountIds.AddRange(accountIds.Select(id => id.ToString()));
        var reply = await CallAsync<AccountLookup.AccountLookupClient, GetAccountsReply>("The control accounts",
            (c, h, d) => c.GetAccountsAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
        return reply.Accounts.Select(a => new AccountFacts(Guid.Parse(a.Id), a.Found, a.Code, a.Name, a.Active, a.IsPostingAllowed,
            string.IsNullOrEmpty(a.ControlKind) ? null : a.ControlKind)).ToDictionary(a => a.Id);
    }

    public async Task<IReadOnlyList<AccountFacts>> GetControlAccountsAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var reply = await CallAsync<AccountLookup.AccountLookupClient, GetChartReply>("The chart of accounts",
            (c, h, d) => c.GetChartAsync(new GetChartRequest { OrganizationId = organizationId.ToString() }, h, d, cancellationToken).ResponseAsync, cancellationToken);
        return reply.Accounts.Where(a => a.Active && a.IsPostingAllowed && a.ControlKind is "Receivable" or "Payable")
            .Select(a => new AccountFacts(Guid.Parse(a.Id), true, a.Code, a.Name, a.Active, a.IsPostingAllowed, a.ControlKind))
            .OrderBy(a => a.Code, StringComparer.OrdinalIgnoreCase).ToList();
    }
}

/// <summary>Tax regions from Accounting Configuration, cached in Redis (TaxConfiguration.md §1.1).</summary>
public sealed class GrpcTaxRegions(GrpcClientFactory clients, IServiceTokenProvider tokens, IOptions<PartyOptions> options, ICacheService cache)
    : ServiceGrpcCaller(clients, tokens, options), ITaxRegions
{
    private const string CacheKey = "tax-regions:IN";

    public async Task<IReadOnlyList<TaxRegionFacts>> GetAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (await cache.GetAsync<List<TaxRegionFacts>>(CacheKey, cancellationToken) is { Count: > 0 } cached)
            {
                return cached;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The cache is never the system of record: read through when Redis does not answer.
        }

        var reply = await CallAsync<TaxService.TaxServiceClient, GetTaxRegionsReply>("The tax regions",
            (c, h, d) => c.GetRegionsAsync(new GetTaxRegionsRequest { CountryCode = "IN" }, h, d, cancellationToken).ResponseAsync, cancellationToken);
        var regions = reply.Regions.Select(r => new TaxRegionFacts(r.Code, r.Name, r.IntraStateComponent, r.Active)).ToList();
        try
        {
            await cache.SetAsync(CacheKey, regions, TimeSpan.FromMinutes(Options.TaxRegionCacheMinutes), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Not cached this time; the next call reads again.
        }

        return regions;
    }
}

/// <summary>Usage from the Accounting Engine (<c>PartyUsage.Get</c>); Purchasing and Sales join in C5 / C8.</summary>
public sealed class GrpcPartyUsage(GrpcClientFactory clients, IServiceTokenProvider tokens, IOptions<PartyOptions> options) : ServiceGrpcCaller(clients, tokens, options), IPartyUsage
{
    public async Task<PartyUsageFacts> GetAsync(Guid organizationId, Guid partyId, CancellationToken cancellationToken)
    {
        var reply = await CallAsync<PartyUsage.PartyUsageClient, PartyUsageReply>("The party's use in the accounts",
            (c, h, d) => c.GetAsync(new PartyUsageRequest { OrganizationId = organizationId.ToString(), PartyId = partyId.ToString() }, h, d, cancellationToken).ResponseAsync,
            cancellationToken);
        return new PartyUsageFacts(reply.Used, reply.UsedAsCustomer, reply.UsedAsSupplier);
    }
}

/// <summary>The Engine side of the migration (<c>PartyMigration</c>, service token with <c>accounts.party.migrate</c>).</summary>
public sealed class GrpcPartyMigrationSource(GrpcClientFactory clients, IServiceTokenProvider tokens, IOptions<PartyOptions> options)
    : ServiceGrpcCaller(clients, tokens, options), IPartyMigrationSource
{
    public async Task<IReadOnlyList<(Guid OrganizationId, int PartyCount)>> ListCompaniesAsync(CancellationToken cancellationToken)
    {
        var reply = await CallAsync<PartyMigration.PartyMigrationClient, ListMigrationCompaniesReply>("The Engine's party companies",
            (c, h, d) => c.ListCompaniesAsync(new ListMigrationCompaniesRequest(), h, d, cancellationToken).ResponseAsync, cancellationToken);
        return reply.Companies.Select(c => (Guid.Parse(c.OrganizationId), c.PartyCount)).ToList();
    }

    public async Task<ExportPage> ExportAsync(Guid organizationId, Guid? afterId, int limit, CancellationToken cancellationToken)
    {
        var request = new ExportPartiesRequest { OrganizationId = organizationId.ToString(), AfterId = afterId?.ToString() ?? string.Empty, Limit = limit };
        var reply = await CallAsync<PartyMigration.PartyMigrationClient, ExportPartiesReply>("The Engine's parties",
            (c, h, d) => c.ExportAsync(request, h, d, cancellationToken).ResponseAsync, cancellationToken);
        return new ExportPage(reply.Parties.Select(p => new ExportedParty(
                Guid.Parse(p.Id), p.Code, p.Name, p.PartyType, Text(p.Category), Text(p.TaxId), Text(p.Email), Text(p.Phone), p.CreditDays, p.Active,
                p.ControlAccounts.Select(a => new ExportedControlAccount(a.ControlKind, Guid.Parse(a.LedgerAccountId), a.IsDefault, a.SortOrder)).ToList(),
                p.Addresses.Select(a => new ExportedAddress(a.AddressTypeCode, a.Line1, Text(a.Line2), Text(a.City), Text(a.Region), Text(a.PostalCode), Text(a.CountryCode))).ToList()))
            .ToList(), reply.HasMore, Id(reply.LastId), reply.Mode);
    }

    public async Task<SwitchResult> SwitchAsync(Guid organizationId, string checksum, IReadOnlyDictionary<Guid, string> rowHashes, CancellationToken cancellationToken)
    {
        var request = new SwitchPartyMasterRequest { OrganizationId = organizationId.ToString(), Checksum = checksum };
        request.Rows.AddRange(rowHashes.Select(r => new PartyRowHash { PartyId = r.Key.ToString(), Hash = r.Value }));
        var reply = await CallAsync<PartyMigration.PartyMigrationClient, SwitchPartyMasterReply>("The Engine switch",
            (c, h, d) => c.SwitchAsync(request, h, d.AddSeconds(25), cancellationToken).ResponseAsync, cancellationToken);
        return new SwitchResult(reply.Result, reply.ChangedIds.Select(Guid.Parse).ToList(), reply.MissingIds.Select(Guid.Parse).ToList(),
            reply.ExtraIds.Select(Guid.Parse).ToList(), reply.EngineCount);
    }

    private static string? Text(string value) => string.IsNullOrEmpty(value) ? null : value;
}

/// <summary>
/// <see cref="IPartySettings"/> over <see cref="ISettingsProvider"/> (organisation → global → default), resolved from the
/// request's services because its gRPC client is factory-registered.
/// </summary>
public sealed class RequestPartySettings(IHttpContextAccessor httpContextAccessor) : IPartySettings
{
    private static readonly string[] Keys =
        [PartySettingCatalog.CodeModeKey, PartySettingCatalog.CustomerFormatKey, PartySettingCatalog.SupplierFormatKey, PartySettingCatalog.GstinRequiredKey, PartySettingCatalog.KycIndependentKey];

    public async Task<PartySettings> GetAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var services = httpContextAccessor.HttpContext?.RequestServices ?? throw new ForbiddenAccessException("No authenticated request.");
        try
        {
            var values = await services.GetRequiredService<ISettingsProvider>().GetAsync(organizationId, Keys, cancellationToken);
            return new PartySettings(Text(values, PartySettingCatalog.CodeModeKey, "Auto"), Text(values, PartySettingCatalog.CustomerFormatKey, "C-{SEQ:5}"),
                Text(values, PartySettingCatalog.SupplierFormatKey, "S-{SEQ:5}"), Flag(values, PartySettingCatalog.GstinRequiredKey, true),
                Flag(values, PartySettingCatalog.KycIndependentKey, false));
        }
        catch (InvalidOperationException ex)
        {
            throw new DependencyUnavailableException("The party settings could not be read (Configuration service unavailable). Nothing was saved; please try again shortly.", ex);
        }
    }

    private static bool Flag(IReadOnlyDictionary<string, EffectiveSettingValue> values, string key, bool fallback) =>
        values.TryGetValue(key, out var value) ? value.ValueJson.Trim() switch { "true" => true, "false" => false, _ => fallback } : fallback;

    private static string Text(IReadOnlyDictionary<string, EffectiveSettingValue> values, string key, string fallback)
    {
        if (!values.TryGetValue(key, out var value))
        {
            return fallback;
        }

        try
        {
            return JsonSerializer.Deserialize<string>(value.ValueJson) is { Length: > 0 } text ? text : fallback;
        }
        catch (JsonException)
        {
            return fallback;
        }
    }
}

/// <summary>Non-throwing permission check of the request's user (no audit record: nothing is refused).</summary>
public sealed class RequestPermissionProbe(IHttpContextAccessor httpContextAccessor) : IPermissionProbe
{
    public async Task<bool> HasAsync(string permission, CancellationToken cancellationToken)
    {
        var context = httpContextAccessor.HttpContext;
        if (context is null)
        {
            return false;
        }

        var evaluator = context.RequestServices.GetRequiredService<IPermissionEvaluator>();
        return await evaluator.EvaluateAsync(context.User, permission, cancellationToken) == PermissionDecision.Granted;
    }
}

/// <summary>KYC document types from <c>Seed/kyc-document-types.json</c> (idempotent upsert by id; never deleted).</summary>
public sealed class KycDocumentTypeSeeder : IDataSeeder<PartyDbContext>
{
    public int Order => 10;

    public async Task SeedAsync(PartyDbContext context, CancellationToken cancellationToken)
    {
        var assembly = typeof(KycDocumentTypeSeeder).Assembly;
        var name = assembly.GetManifestResourceNames().Single(n => n.EndsWith("kyc-document-types.json", StringComparison.Ordinal));
        await using var stream = assembly.GetManifestResourceStream(name)!;
        var rows = await JsonSerializer.DeserializeAsync<List<KycSeedRow>>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web), cancellationToken) ?? [];
        var existing = await context.KycDocumentTypes.ToDictionaryAsync(t => t.Id, cancellationToken);
        using (SystemActor.Enter("system:party-seed"))
        {
            foreach (var row in rows)
            {
                if (existing.TryGetValue(row.Id, out var type))
                {
                    type.UpdateFromSeed(row.Name, row.NumberPattern, row.StoreFullNumber);
                }
                else
                {
                    context.KycDocumentTypes.Add(new KycDocumentType(row.Id, row.Code, row.Name, row.NumberPattern, row.StoreFullNumber));
                }
            }

            await context.SaveChangesAsync(cancellationToken);
        }
    }

    private sealed record KycSeedRow(Guid Id, string Code, string Name, string NumberPattern, bool StoreFullNumber);
}

/// <summary>
/// The automatic migration run after start-up (K6): every company the Engine still holds is imported and switched once.
/// Failures are recorded on the company and logged; the next start or a manual run retries.
/// </summary>
public sealed partial class PartyMigrationJob(IServiceScopeFactory scopes, IOptions<PartyOptions> options, ILogger<PartyMigrationJob> logger) : BackgroundService
{
    public const string Actor = "system:party-migration";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var delay = options.Value.MigrationStartupDelaySeconds;
        if (delay <= 0)
        {
            return;
        }

        await Task.Delay(TimeSpan.FromSeconds(delay), stoppingToken);
        for (var attempt = 1; attempt <= 5 && !stoppingToken.IsCancellationRequested; attempt++)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                using (SystemActor.Enter(Actor))
                {
                    var touched = await scope.ServiceProvider.GetRequiredService<PartyMigrationRunner>().RunAsync(null, Actor, stoppingToken);
                    LogRun(logger, touched.Count);
                }

                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, attempt, ex);
                await Task.Delay(TimeSpan.FromSeconds(30 * attempt), stoppingToken);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Party migration start-up run finished ({Companies} companies held by the Engine).")]
    private static partial void LogRun(ILogger logger, int companies);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Party migration start-up run failed (attempt {Attempt}); retrying.")]
    private static partial void LogFailed(ILogger logger, int attempt, Exception exception);
}

public static class DependencyInjection
{
    /// <summary>
    /// Registers the Party database (runtime role; migrations as owner through <c>ConnectionStrings:DatabaseOwner</c>), Redis,
    /// settings, the gRPC clients (service token) and the use-case services. Call before <c>AddNexoraMessaging</c>.
    /// </summary>
    public static IHostApplicationBuilder AddPartyInfrastructure(this IHostApplicationBuilder builder)
    {
        var section = builder.Configuration.GetSection(PartyOptions.SectionName);
        var settings = section.Get<PartyOptions>() ?? new PartyOptions();
        builder.Services.AddOptions<PartyOptions>().Bind(section)
            .Validate(o => o.CallTimeoutSeconds is >= 1 and <= 120 && o.MigrationStartupDelaySeconds is >= 0 and <= 3600 && o.TaxRegionCacheMinutes is >= 1 and <= 1440,
                "Party: CallTimeoutSeconds 1-120, MigrationStartupDelaySeconds 0-3600, TaxRegionCacheMinutes 1-1440.")
            .ValidateOnStart();
        builder.AddNexoraDbContext<PartyDbContext>();
        builder.AddNexoraRedisCache();
        builder.AddNexoraSettingsProvider();
        builder.Services.AddHttpContextAccessor();
        builder.Services.TryAddSingletonTimeProvider();

        var organizationService = RequiredUri(settings.OrganizationServiceAddress, nameof(PartyOptions.OrganizationServiceAddress));
        var accountingConfig = RequiredUri(settings.AccountingConfigAddress, nameof(PartyOptions.AccountingConfigAddress));
        var engine = RequiredUri(settings.EngineAddress, nameof(PartyOptions.EngineAddress));
        builder.Services.AddGrpcClient<OrganizationService.OrganizationServiceClient>(typeof(OrganizationService.OrganizationServiceClient).Name, c => c.Address = organizationService);
        builder.Services.AddGrpcClient<AccountLookup.AccountLookupClient>(typeof(AccountLookup.AccountLookupClient).Name, c => c.Address = accountingConfig);
        builder.Services.AddGrpcClient<TaxService.TaxServiceClient>(typeof(TaxService.TaxServiceClient).Name, c => c.Address = accountingConfig);
        builder.Services.AddGrpcClient<PartyUsage.PartyUsageClient>(typeof(PartyUsage.PartyUsageClient).Name, c => c.Address = engine);
        builder.Services.AddGrpcClient<PartyMigration.PartyMigrationClient>(typeof(PartyMigration.PartyMigrationClient).Name, c => c.Address = engine);

        UniqueViolations.Register("ux_parties_code_ci", PartyErrors.CodeDuplicate, "The party code is already used in this company (codes are compared ignoring case).");
        UniqueViolations.Register("ux_parties_gstin_active", PartyErrors.GstinDuplicate, "Another active party of this company has the same GSTIN.");
        UniqueViolations.Register("ux_parties_walk_in", PartyErrors.WalkInExists, "The company or branch already has a walk-in customer.");
        UniqueViolations.Register("ux_party_kyc_active_type", "party.kyc_duplicate", "The party already has an active KYC record of this type; try again.");

        // Plain type registrations (no factory lambdas): Wolverine's generated handler code constructs these directly.
        var services = builder.Services;
        services.AddScoped<IPartyOrganizationRepository, PartyOrganizationRepository>();
        services.AddScoped<IPartyRepository, PartyRepository>();
        services.AddScoped<IKycRepository, KycRepository>();
        services.AddScoped<IPartyMigrationRepository, PartyMigrationRepository>();
        services.AddSingleton<IOrganizationDirectory, GrpcOrganizationDirectory>();
        services.AddSingleton<IChartLookup, GrpcChartLookup>();
        services.AddSingleton<ITaxRegions, GrpcTaxRegions>();
        services.AddSingleton<IPartyUsage, GrpcPartyUsage>();
        services.AddSingleton<IPartyMigrationSource, GrpcPartyMigrationSource>();
        services.AddScoped<IPartySettings, RequestPartySettings>();
        services.AddScoped<IPermissionProbe, RequestPermissionProbe>();
        services.AddScoped<PartyOrganizationResolver>();
        services.AddScoped<CompanyGuard>();
        services.AddScoped<PartyMasterOwnership>();
        services.AddScoped<PartyRules>();
        services.AddScoped<PartyReader>();
        services.AddScoped<PartyListAccess>();
        services.AddScoped<KycAccess>();
        services.AddScoped<PartyLookupService>();
        services.AddScoped<PartyMigrationRunner>();
        services.AddScoped<IDataSeeder<PartyDbContext>, KycDocumentTypeSeeder>();
        services.AddHostedService<PartyMigrationJob>();
        return builder;
    }

    private static void TryAddSingletonTimeProvider(this IServiceCollection services)
    {
        if (services.All(d => d.ServiceType != typeof(TimeProvider)))
        {
            services.AddSingleton(TimeProvider.System);
        }
    }

    private static Uri RequiredUri(string? value, string name) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) ? uri : throw new InvalidOperationException($"'{PartyOptions.SectionName}:{name}' must be configured.");
}
