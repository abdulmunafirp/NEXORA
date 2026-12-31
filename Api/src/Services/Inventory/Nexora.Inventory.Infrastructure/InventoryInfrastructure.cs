using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Grpc.Core;
using Grpc.Net.ClientFactory;
using Microsoft.AspNetCore.Http;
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
using Nexora.Contracts.Protos.Accounts.V1;
using Nexora.Contracts.Protos.Parties.V1;
using Nexora.Contracts.Protos.UserAdmin.V1;
using Nexora.Inventory.Application;
using Nexora.Inventory.Application.Masters;
using Nexora.Inventory.Application.Organizations;
using Nexora.Inventory.Application.Rates;
using Nexora.Inventory.Application.Stock;
using Nexora.Inventory.Domain.Masters;
using Nexora.Inventory.Domain.Organizations;
using Nexora.Inventory.Domain.Stock;
using Nexora.Inventory.Infrastructure.Persistence;

namespace Nexora.Inventory.Infrastructure;

/// <summary>Inventory service settings (section <c>Inventory</c>; the rate clock tolerance is bound to <see cref="InventoryRateOptions"/>).</summary>
public sealed class InventoryOptions
{
    public const string SectionName = "Inventory";

    /// <summary>gRPC address of User Administration (<c>OrganizationService</c>).</summary>
    public string? OrganizationServiceAddress { get; set; }

    /// <summary>gRPC address of Accounting Configuration (<c>TaxService</c>).</summary>
    public string? AccountingConfigAddress { get; set; }

    /// <summary>gRPC address of the Party service (<c>PartyLookup</c>).</summary>
    public string? PartyAddress { get; set; }

    public int CallTimeoutSeconds { get; set; } = 5;

    /// <summary>Seconds a company's tax codes are kept in process (task plan §2.4).</summary>
    public int TaxCatalogCacheSeconds { get; set; } = 30;

    /// <summary>Minutes a day's active rates stay in Redis (removed after every activation).</summary>
    public int RateCacheMinutes { get; set; } = 60;
}

/// <summary>
/// gRPC calls with the Inventory service's own token (P2B-Q17). Clients come from the gRPC client factory, so these adapters
/// are plain singletons Wolverine can inject. An unanswered call is a 503 <c>dependency_unavailable</c>.
/// </summary>
public abstract class ServiceGrpcCaller(GrpcClientFactory clients, IServiceTokenProvider tokens, IOptions<InventoryOptions> options)
{
    protected InventoryOptions Options => options.Value;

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

    protected static Guid? Id(string? value) => Guid.TryParse(value, out var id) ? id : null;
}

public sealed class GrpcOrganizationDirectory(GrpcClientFactory clients, IServiceTokenProvider tokens, IOptions<InventoryOptions> options)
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

/// <summary>The company's tax codes and HSN / SAC codes (<c>TaxService.GetCodes</c>), kept in process for a few seconds.</summary>
public sealed class GrpcTaxCatalog(GrpcClientFactory clients, IServiceTokenProvider tokens, IOptions<InventoryOptions> options, TimeProvider clock)
    : ServiceGrpcCaller(clients, tokens, options), ITaxCatalog
{
    private readonly ConcurrentDictionary<Guid, (DateTimeOffset Until, TaxCatalogFacts Facts)> cache = new();

    public async Task<TaxCatalogFacts> GetAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (cache.TryGetValue(organizationId, out var entry) && entry.Until > now)
        {
            return entry.Facts;
        }

        var reply = await CallAsync<TaxService.TaxServiceClient, GetTaxCodesReply>("The company's tax codes (Accounting Configuration)",
            (c, h, d) => c.GetCodesAsync(new GetTaxCodesRequest { OrganizationId = organizationId.ToString() }, h, d, cancellationToken).ResponseAsync, cancellationToken);
        var facts = new TaxCatalogFacts(
            reply.Codes.Select(c => new TaxCodeFacts(Guid.Parse(c.Id), c.Code, c.Kind, c.Active)).ToList(),
            reply.HsnCodes.Select(h => new HsnFacts(h.Code, h.Kind, h.Active)).ToList());
        cache[organizationId] = (now.AddSeconds(Options.TaxCatalogCacheSeconds), facts);
        return facts;
    }

    public void Invalidate(Guid organizationId) => cache.TryRemove(organizationId, out _);
}

/// <summary>A party of the company (<c>PartyLookup.Get</c>, service token with <c>parties.party.lookup</c>).</summary>
public sealed class GrpcPartyFacts(GrpcClientFactory clients, IServiceTokenProvider tokens, IOptions<InventoryOptions> options)
    : ServiceGrpcCaller(clients, tokens, options), IPartyFacts
{
    public async Task<PartyFacts> GetAsync(Guid organizationId, Guid partyId, CancellationToken cancellationToken)
    {
        try
        {
            var reply = await CallAsync<PartyLookup.PartyLookupClient, PartyInfo>("The party (Party service)",
                (c, h, d) => c.GetAsync(new GetPartyRequest { OrganizationId = organizationId.ToString(), PartyId = partyId.ToString() }, h, d, cancellationToken).ResponseAsync,
                cancellationToken);
            return new PartyFacts(partyId, true, reply.Name, reply.PartyType, string.IsNullOrEmpty(reply.SupplierType) ? null : reply.SupplierType, reply.Active);
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.NotFound or StatusCode.InvalidArgument)
        {
            return new PartyFacts(partyId, false, string.Empty, string.Empty, null, false);
        }
    }
}

/// <summary>
/// <see cref="IInventorySettings"/> over <see cref="ISettingsProvider"/> (organisation → global → default), resolved from the
/// request's services because its gRPC client is factory-registered. An unknown time zone falls back to UTC (as Accounting
/// Configuration); invalid values fall back to the catalogue defaults.
/// </summary>
public sealed class RequestInventorySettings(IHttpContextAccessor httpContextAccessor) : IInventorySettings
{
    private static readonly string[] Keys =
        [InventorySettingCatalog.DesignFormatKey, InventorySettingCatalog.RateRoundingKey, InventorySettingCatalog.RateApprovalKey, InventorySettingCatalog.TimeZoneKey];

    public async Task<InventorySettings> GetAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var services = httpContextAccessor.HttpContext?.RequestServices ?? throw new ForbiddenAccessException("No authenticated request.");
        IReadOnlyDictionary<string, EffectiveSettingValue> values;
        try
        {
            values = await services.GetRequiredService<ISettingsProvider>().GetAsync(organizationId, Keys, cancellationToken);
        }
        catch (Exception ex) when (ex is InvalidOperationException or RpcException)
        {
            throw new DependencyUnavailableException("The inventory settings could not be read (Configuration service unavailable). Nothing was saved; please try again shortly.", ex);
        }

        var rounding = Number(values, InventorySettingCatalog.RateRoundingKey) is decimal step and > 0 ? step : InventorySettingCatalog.DefaultRateRounding;
        var zone = Text(values, InventorySettingCatalog.TimeZoneKey);
        var timeZone = !string.IsNullOrWhiteSpace(zone) && zone != "UTC" && TimeZoneInfo.TryFindSystemTimeZoneById(zone, out var info) ? info : TimeZoneInfo.Utc;
        return new InventorySettings(
            Text(values, InventorySettingCatalog.DesignFormatKey) is { Length: > 0 } format ? format : InventorySettingCatalog.DefaultDesignFormat,
            rounding,
            Flag(values, InventorySettingCatalog.RateApprovalKey),
            timeZone);
    }

    private static string? Text(IReadOnlyDictionary<string, EffectiveSettingValue> values, string key)
    {
        if (!values.TryGetValue(key, out var value))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<string>(value.ValueJson);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static decimal? Number(IReadOnlyDictionary<string, EffectiveSettingValue> values, string key) =>
        values.TryGetValue(key, out var value) && decimal.TryParse(value.ValueJson.Trim().Trim('"'), NumberStyles.Number, CultureInfo.InvariantCulture, out var number) ? number : null;

    private static bool Flag(IReadOnlyDictionary<string, EffectiveSettingValue> values, string key) =>
        values.TryGetValue(key, out var value) && value.ValueJson.Trim() == "true";
}

/// <summary>
/// The day's active rates in Redis (<c>{prefix}rates:{org}:{date}</c>, BoardRates.md §1.2). Never the system of record: a
/// Redis failure is logged and answered as a miss, so rates come from the database.
/// </summary>
public sealed partial class RedisRateCache(ICacheService cache, IOptions<InventoryOptions> options, ILogger<RedisRateCache> logger) : IRateCache
{
    public async Task<IReadOnlyList<CachedRate>?> GetAsync(Guid organizationId, DateOnly rateDate, CancellationToken cancellationToken)
    {
        try
        {
            return await cache.GetAsync<List<CachedRate>>(Key(organizationId, rateDate), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogUnavailable(logger, ex);
            return null;
        }
    }

    public async Task SetAsync(Guid organizationId, DateOnly rateDate, IReadOnlyList<CachedRate> rates, CancellationToken cancellationToken)
    {
        try
        {
            await cache.SetAsync(Key(organizationId, rateDate), rates.ToList(), TimeSpan.FromMinutes(options.Value.RateCacheMinutes), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogUnavailable(logger, ex);
        }
    }

    public async Task RemoveAsync(Guid organizationId, DateOnly rateDate, CancellationToken cancellationToken)
    {
        try
        {
            await cache.RemoveAsync(Key(organizationId, rateDate), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The entry expires on its own (RateCacheMinutes); until then a stale day could be served, so say so loudly.
            LogRemoveFailed(logger, organizationId, rateDate, ex);
        }
    }

    public static string Key(Guid organizationId, DateOnly rateDate) => $"rates:{organizationId}:{InventoryFormat.Date(rateDate)}";

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rate cache unavailable; rates are read from the database.")]
    private static partial void LogUnavailable(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Rate cache entry of {OrganizationId} / {RateDate} could not be removed after an activation.")]
    private static partial void LogRemoveFailed(ILogger logger, Guid organizationId, DateOnly rateDate, Exception exception);
}

/// <summary>The inventory template from the embedded data file <c>Seed/inventory-template-in.json</c>.</summary>
public sealed class EmbeddedInventoryTemplateSource : IInventoryTemplateSource
{
    public const string ResourceSuffix = "inventory-template-in.json";

    public async Task<InventoryTemplate> GetAsync(CancellationToken cancellationToken)
    {
        var assembly = typeof(EmbeddedInventoryTemplateSource).Assembly;
        var name = assembly.GetManifestResourceNames().Single(n => n.EndsWith(ResourceSuffix, StringComparison.Ordinal));
        await using var stream = assembly.GetManifestResourceStream(name)!;
        return await JsonSerializer.DeserializeAsync<InventoryTemplate>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web), cancellationToken)
            ?? throw new InvalidOperationException("The inventory template is empty.");
    }
}

public static class DependencyInjection
{
    /// <summary>
    /// Registers the Inventory database (runtime role; migrations as owner through <c>ConnectionStrings:DatabaseOwner</c>), Redis,
    /// settings, the gRPC clients (service token) and the use-case services. Call before <c>AddNexoraMessaging</c>.
    /// </summary>
    public static IHostApplicationBuilder AddInventoryInfrastructure(this IHostApplicationBuilder builder)
    {
        var section = builder.Configuration.GetSection(InventoryOptions.SectionName);
        var settings = section.Get<InventoryOptions>() ?? new InventoryOptions();
        builder.Services.AddOptions<InventoryOptions>().Bind(section)
            .Validate(o => o.CallTimeoutSeconds is >= 1 and <= 120 && o.TaxCatalogCacheSeconds is >= 0 and <= 3600 && o.RateCacheMinutes is >= 1 and <= 1440,
                "Inventory: CallTimeoutSeconds 1-120, TaxCatalogCacheSeconds 0-3600, RateCacheMinutes 1-1440.")
            .ValidateOnStart();
        builder.Services.AddOptions<InventoryRateOptions>().Bind(section)
            .Validate(o => o.RateClockToleranceSeconds is >= 0 and <= 600, "Inventory: RateClockToleranceSeconds 0-600.")
            .ValidateOnStart();
        builder.AddNexoraDbContext<InventoryDbContext>();
        builder.AddNexoraRedisCache();
        builder.AddNexoraSettingsProvider();
        builder.Services.AddHttpContextAccessor();
        if (builder.Services.All(d => d.ServiceType != typeof(TimeProvider)))
        {
            builder.Services.AddSingleton(TimeProvider.System);
        }

        var organizationService = RequiredUri(settings.OrganizationServiceAddress, nameof(InventoryOptions.OrganizationServiceAddress));
        var accountingConfig = RequiredUri(settings.AccountingConfigAddress, nameof(InventoryOptions.AccountingConfigAddress));
        var party = RequiredUri(settings.PartyAddress, nameof(InventoryOptions.PartyAddress));
        builder.Services.AddGrpcClient<OrganizationService.OrganizationServiceClient>(typeof(OrganizationService.OrganizationServiceClient).Name, c => c.Address = organizationService);
        builder.Services.AddGrpcClient<TaxService.TaxServiceClient>(typeof(TaxService.TaxServiceClient).Name, c => c.Address = accountingConfig);
        builder.Services.AddGrpcClient<PartyLookup.PartyLookupClient>(typeof(PartyLookup.PartyLookupClient).Name, c => c.Address = party);
        builder.Services.AddGrpcClient<PeriodService.PeriodServiceClient>(typeof(PeriodService.PeriodServiceClient).Name, c => c.Address = accountingConfig);
        builder.Services.AddOptions<StockOptions>().Bind(builder.Configuration.GetSection(StockOptions.SectionName))
            .Validate(o => o.ReservationExpiryIntervalSeconds is >= 5 and <= 3600 && o.ReservationExpiryBatchSize is >= 1 and <= 5000,
                "Inventory:Stock: ReservationExpiryIntervalSeconds 5-3600, ReservationExpiryBatchSize 1-5000.")
            .ValidateOnStart();
        builder.Services.AddHostedService<StockReservationExpiryJob>();

        RegisterUniqueIndexes();

        // Plain type registrations (no factory lambdas): Wolverine's generated handler code constructs these directly.
        var services = builder.Services;
        services.AddScoped<IInventoryOrganizationRepository, InventoryOrganizationRepository>();

        // C11b (E-C11-6): source events and stock value totals for the Reporting reconciliation (gRPC, service token only).
        services.AddScoped<Nexora.BuildingBlocks.Application.Accounting.IAccountingSourceReader, InventoryReconciliationReader>();
        services.AddScoped<Application.Reconciliation.IStockValuationReader, InventoryReconciliationReader>();
        services.AddScoped<Application.Reconciliation.StockValuationTotals>();

        // C12b (E-C12-4): the reporting feed (gRPC ReportingFeed, service token only).
        services.AddScoped<Nexora.BuildingBlocks.Application.Reporting.IReportingFeedReader, Reporting.InventoryReportingFeedReader>();
        services.AddScoped<IMasterRepository, MasterRepository>();
        services.AddScoped<ILocationRepository, LocationRepository>();
        services.AddScoped<IRateRepository, RateRepository>();
        services.AddSingleton<IOrganizationDirectory, GrpcOrganizationDirectory>();
        services.AddSingleton<ITaxCatalog, GrpcTaxCatalog>();
        services.AddSingleton<IPartyFacts, GrpcPartyFacts>();
        services.AddSingleton<IRateCache, RedisRateCache>();
        services.AddSingleton<IInventoryTemplateSource, EmbeddedInventoryTemplateSource>();
        services.AddScoped<IInventorySettings, RequestInventorySettings>();
        services.AddScoped<InventoryOrganizationResolver>();
        services.AddScoped<CompanyGuard>();
        services.AddScoped<MetalService>();
        services.AddScoped<MainCategoryService>();
        services.AddScoped<CategoryService>();
        services.AddScoped<DesignService>();
        services.AddScoped<LocationService>();
        services.AddScoped<TemplateService>();
        services.AddScoped<RateBook>();
        services.AddScoped<RateEntryService>();
        services.AddScoped<RateApprovalAnswers>();
        services.AddScoped<IStockRepository, StockRepository>();
        services.AddSingleton<IFinancialYears, GrpcFinancialYears>();
        services.AddSingleton<IStockSettings, ServiceStockSettings>();
        services.AddScoped<IPermissionProbe, RequestPermissionProbe>();
        services.AddScoped<StockEngine>();
        services.AddScoped<StockPostingCore>();
        services.AddScoped<StockQueryService>();
        services.AddScoped<StockDocumentService>();
        services.AddScoped<StockApprovalAnswers>();
        services.AddScoped<PurchaseReceipts>();
        services.AddScoped<PurchaseReturnIssues>();
        services.AddScoped<SaleIssues>();
        services.AddScoped<SaleReturns>();
        services.AddScoped<OldGoldReceipts>();
        services.AddScoped<CustomerMetalIssues>();
        services.AddScoped<JobWorkStock>();
        services.AddScoped<StockAccountingAnswers>();
        services.AddScoped<StockReservationService>();
        services.AddScoped<StockReservationExpiry>();
        return builder;
    }

    private static void RegisterUniqueIndexes()
    {
        const string ignoringCase = " (codes are compared ignoring case).";
        UniqueViolations.Register("ux_metals_code_ci", InventoryErrors.CodeDuplicate, "The metal code is already used in this company" + ignoringCase);
        UniqueViolations.Register("ux_purities_code_ci", InventoryErrors.CodeDuplicate, "The purity code is already used for this metal" + ignoringCase);
        UniqueViolations.Register("ux_purities_basis", InventoryErrors.BasisRequired, "The metal already has a rate-basis purity; try again.");
        UniqueViolations.Register("ux_main_categories_code_ci", InventoryErrors.CodeDuplicate, "The main category code is already used in this company" + ignoringCase);
        UniqueViolations.Register("ux_item_categories_code_ci", InventoryErrors.CodeDuplicate, "The category code is already used in this company" + ignoringCase);
        UniqueViolations.Register("ux_designs_code_ci", InventoryErrors.CodeDuplicate, "The design code is already used in this company" + ignoringCase);
        UniqueViolations.Register("ux_warehouses_code_ci", InventoryErrors.CodeDuplicate, "The warehouse code is already used in this company" + ignoringCase);
        UniqueViolations.Register("ux_locations_code_ci", InventoryErrors.CodeDuplicate, "The location code is already used in this warehouse" + ignoringCase);
        UniqueViolations.Register("ux_locations_karigar", InventoryErrors.LocationDuplicate, "The warehouse already has an active location for this karigar.");
        UniqueViolations.Register("ux_locations_transit", InventoryErrors.LocationDuplicate, "The warehouse already has its in-transit location.");
        UniqueViolations.Register("ux_rate_locks_owner", "rate.lock_exists", "The document already holds a lock for this purity.");
        UniqueViolations.Register("ux_stock_pieces_tag_ci", StockErrors.TagFormatInvalid, "The tag number is already used in this company" + ignoringCase);
        UniqueViolations.Register("ux_stock_lots_no_ci", StockErrors.TagFormatInvalid, "The lot number is already used in this company" + ignoringCase);
        UniqueViolations.Register("ux_stock_pieces_huid", StockErrors.HuidDuplicate, "The HUID is already on another piece of the company.");
        UniqueViolations.Register("ux_stock_documents_open_count", StockErrors.CountOpen, "The location already has an open stock count.");
        UniqueViolations.Register("ux_stock_reservations_active", StockErrors.PieceUnavailable, "The piece is reserved by another document.");
        UniqueViolations.Register("ux_stock_documents_number", StockErrors.StatusInvalid, "The document number is already used; please try again.");
    }

    private static Uri RequiredUri(string? value, string name) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) ? uri : throw new InvalidOperationException($"'{InventoryOptions.SectionName}:{name}' must be configured.");
}
