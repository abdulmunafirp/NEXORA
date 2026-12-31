using Grpc.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Nexora.AccountingConfig.Application.Calendar;
using Nexora.AccountingConfig.Application.Chart;
using Nexora.AccountingConfig.Application.Events;
using Nexora.AccountingConfig.Application.Organizations;
using Nexora.AccountingConfig.Application.Tax;
using Nexora.AccountingConfig.Domain.Organizations;
using Nexora.AccountingConfig.Infrastructure.Chart;
using Nexora.AccountingConfig.Infrastructure.Events;
using Nexora.AccountingConfig.Infrastructure.Persistence;
using Nexora.AccountingConfig.Infrastructure.Tax;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Infrastructure;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.BuildingBlocks.Infrastructure.Settings;
using Nexora.BuildingBlocks.Infrastructure.Users;
using Nexora.BuildingBlocks.Messaging;
using Nexora.Contracts.Protos.Accounts.V1;
using Nexora.Contracts.Protos.UserAdmin.V1;

namespace Nexora.AccountingConfig.Infrastructure;

/// <summary>Accounting Configuration service settings (section <c>AccountingConfig</c>).</summary>
public sealed class AccountingConfigOptions
{
    public const string SectionName = "AccountingConfig";

    /// <summary>gRPC address of User Administration's <c>OrganizationService</c>.</summary>
    public string? OrganizationServiceAddress { get; set; }

    /// <summary>gRPC address of the Accounting Engine (<c>PostingStatus</c>).</summary>
    public string? EngineAddress { get; set; }

    /// <summary>Deadline of a gRPC call in seconds (Phase2A_Overview.md §3.1).</summary>
    public int CallTimeoutSeconds { get; set; } = 5;
}

/// <summary>
/// The Accounting Engine's <c>PostingStatus</c> with the caller's bearer token (FinancialPeriods.md §1.3, ChartOfAccounts.md
/// §1.4). The client comes from the request's services (factory-registered). An unanswered call is a 503
/// <c>dependency_unavailable</c>; nothing changes in that case.
/// </summary>
public sealed class GrpcPostingStatus(IHttpContextAccessor httpContextAccessor, IOptions<AccountingConfigOptions> options) : IAccountActivityChecker, IPendingJournalChecker
{
    public async Task<IReadOnlyDictionary<Guid, AccountActivity>> GetAsync(Guid organizationId, IReadOnlyCollection<Guid> accountIds, CancellationToken cancellationToken)
    {
        var result = new Dictionary<Guid, AccountActivity>();
        foreach (var accountId in accountIds.Distinct())
        {
            var reply = await CallAsync("The account activity", (c, h, d) => c.GetAccountActivityAsync(
                new GetAccountActivityRequest { OrganizationId = organizationId.ToString(), AccountId = accountId.ToString() }, h, d, cancellationToken).ResponseAsync);
            result[accountId] = new AccountActivity(reply.HasPostings, reply.BalanceIsZero, reply.PendingJournalCount);
        }

        return result;
    }

    public async Task<PendingJournals> GetPendingAsync(Guid organizationId, Guid periodId, CancellationToken cancellationToken)
    {
        var reply = await CallAsync("The pending journals", (c, h, d) => c.GetPendingForPeriodAsync(
            new GetPendingForPeriodRequest { OrganizationId = organizationId.ToString(), PeriodId = periodId.ToString() }, h, d, cancellationToken).ResponseAsync);
        return new PendingJournals(reply.Submitted, reply.UnderApproval, reply.Approved, reply.OpenExceptions);
    }

    private async Task<TReply> CallAsync<TReply>(string what, Func<PostingStatus.PostingStatusClient, Metadata, DateTime, Task<TReply>> call)
    {
        var context = httpContextAccessor.HttpContext ?? throw new ForbiddenAccessException("No authenticated request.");
        var client = context.RequestServices.GetRequiredService<PostingStatus.PostingStatusClient>();
        var headers = new Metadata { { "Authorization", context.Request.Headers.Authorization.ToString() } };
        try
        {
            return await call(client, headers, DateTime.UtcNow.AddSeconds(options.Value.CallTimeoutSeconds));
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.PermissionDenied)
        {
            throw new ForbiddenAccessException(ex.Status.Detail);
        }
        catch (RpcException ex)
        {
            throw new DependencyUnavailableException($"{what} could not be checked (the Accounting Engine answered {ex.StatusCode}). Nothing was changed; please try again shortly.", ex);
        }
    }
}

/// <summary>
/// Organisation facts from User Administration's gRPC <c>OrganizationService</c> with the caller's bearer token. The client
/// comes from the request's services: gRPC clients are registered by a factory, which Wolverine's generated handler code
/// cannot construct. An unanswered call is a 503 <c>dependency_unavailable</c>.
/// </summary>
public sealed class GrpcOrganizationDirectory(IHttpContextAccessor httpContextAccessor, IOptions<AccountingConfigOptions> options) : IOrganizationDirectory
{
    public async Task<OrganizationSnapshot?> FindAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var context = httpContextAccessor.HttpContext ?? throw new ForbiddenAccessException("No authenticated request.");
        var client = context.RequestServices.GetRequiredService<OrganizationService.OrganizationServiceClient>();
        try
        {
            var reply = await client.GetOrganizationAsync(
                new GetOrganizationRequest { OrganizationId = organizationId.ToString() },
                new Metadata { { "Authorization", context.Request.Headers.Authorization.ToString() } },
                DateTime.UtcNow.AddSeconds(options.Value.CallTimeoutSeconds),
                cancellationToken);
            return ToSnapshot(reply);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            return null;
        }
        catch (RpcException ex)
        {
            throw new DependencyUnavailableException($"The organisation could not be read (User Administration answered {ex.StatusCode}). Please try again shortly.", ex);
        }
    }

    private static OrganizationSnapshot ToSnapshot(OrganizationReply reply) => new(
        Guid.Parse(reply.Id),
        Guid.TryParse(reply.ParentId, out var parentId) ? parentId : null,
        reply.Code,
        reply.Name,
        reply.IsFinancialEntity,
        string.IsNullOrWhiteSpace(reply.BaseCurrencyCode) ? null : reply.BaseCurrencyCode,
        string.IsNullOrWhiteSpace(reply.Path) ? null : reply.Path,
        reply.Active);
}

public static class DependencyInjection
{
    /// <summary>
    /// Registers the Accounting Configuration database (migrations at startup), Redis (permission cache), the repositories
    /// and the User Administration organisation client. Call before <c>AddNexoraMessaging</c>.
    /// </summary>
    public static IHostApplicationBuilder AddAccountingConfigInfrastructure(this IHostApplicationBuilder builder)
    {
        builder.AddNexoraDbContext<AccountingConfigDbContext>();
        builder.AddNexoraRedisCache();

        var section = builder.Configuration.GetSection(AccountingConfigOptions.SectionName);
        builder.Services.AddOptions<AccountingConfigOptions>().Bind(section);
        var address = section.Get<AccountingConfigOptions>()?.OrganizationServiceAddress;
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri))
        {
            throw new InvalidOperationException($"'{AccountingConfigOptions.SectionName}:OrganizationServiceAddress' must be configured.");
        }

        builder.Services.AddGrpcClient<OrganizationService.OrganizationServiceClient>(client => client.Address = uri);
        var engineAddress = section.Get<AccountingConfigOptions>()?.EngineAddress;
        if (!Uri.TryCreate(engineAddress, UriKind.Absolute, out var engineUri))
        {
            throw new InvalidOperationException($"'{AccountingConfigOptions.SectionName}:EngineAddress' must be configured.");
        }

        builder.Services.AddGrpcClient<PostingStatus.PostingStatusClient>(client => client.Address = engineUri);
        builder.AddNexoraSettingsProvider();
        builder.AddNexoraUserNames();
        builder.Services.AddOptions<ChartOptions>().Bind(builder.Configuration.GetSection(ChartOptions.SectionName));
        AccountingConfigUniqueConstraints.Register();

        // Plain type registrations (no factory lambdas): Wolverine's generated handler code constructs these directly.
        builder.Services.AddScoped<IAccountingOrganizationRepository, AccountingOrganizationRepository>();
        builder.Services.AddScoped<IOrganizationDirectory, GrpcOrganizationDirectory>();
        builder.Services.AddScoped<AccountingOrganizationResolver>();
        builder.Services.AddScoped<FinancialEntityGuard>();
        builder.Services.AddScoped<IChartRepository, ChartRepository>();
        builder.Services.AddScoped<IAccountActivityChecker, GrpcPostingStatus>();
        builder.Services.AddScoped<IChartSettings, RequestChartSettings>();
        builder.Services.AddScoped<ChartRules>();
        builder.Services.AddScoped<ChartTemplateRegistrar>();
        builder.Services.AddScoped<ChartProfileRecorder>();
        builder.Services.AddScoped<ChartProfileReader>();
        builder.Services.AddScoped<ICalendarRepository, CalendarRepository>();
        builder.Services.AddScoped<IPendingJournalChecker, GrpcPostingStatus>();
        builder.Services.AddHostedService<ChartTemplateLoader>();

        // Accounting events (Phase 2B C7): catalogue from files, mapping rules, EventResolver.
        builder.Services.AddOptions<EventOptions>().Bind(builder.Configuration.GetSection(EventOptions.SectionName));
        builder.Services.AddScoped<IEventMappingRepository, EventMappingRepository>();
        builder.Services.AddScoped<EventMappingRules>();
        builder.Services.AddScoped<EventResolver>();
        builder.Services.AddHostedService<EventDefinitionLoader>();

        // Mapping sets (Phase 4 C11a, OperationalAccountingEvents.md §2): seeded templates, preview and apply.
        builder.Services.AddOptions<MappingSetOptions>().Bind(builder.Configuration.GetSection(MappingSetOptions.SectionName));
        builder.Services.AddScoped<IMappingSetRepository, MappingSetRepository>();
        builder.Services.AddScoped<MappingSetTemplateRegistrar>();
        builder.Services.AddScoped<MappingSetPlanner>();
        builder.Services.AddScoped<MappingSetWriter>();
        builder.Services.AddHostedService<MappingSetTemplateLoader>();

        // Tax regions (Phase 4 C1, TaxConfiguration.md §1.1): seeded from the data file after the migrations.
        builder.Services.AddOptions<TaxOptions>().Bind(builder.Configuration.GetSection(TaxOptions.SectionName));
        builder.Services.AddScoped<ITaxRegionRepository, TaxRegionRepository>();
        builder.Services.AddScoped<IDataSeeder<AccountingConfigDbContext>, TaxRegionSeeder>();

        // Tax configuration (Phase 4 C2, TaxConfiguration.md §1.2–§1.6): registrations, codes, rates, HSN / SAC, Resolve.
        builder.Services.AddOptions<TaxOptions>()
            .Validate(o => o.CacheMinutes is >= 1 and <= 1440 && o.CacheTimeoutMilliseconds is >= 50 and <= 10000 && o.TemplateFiles.Count > 0,
                "Tax: CacheMinutes 1-1440, CacheTimeoutMilliseconds 50-10000, at least one TemplateFiles entry.")
            .ValidateOnStart();
        builder.Services.AddScoped<ITaxRepository, TaxRepository>();
        builder.Services.AddScoped<ITaxSettings, RequestTaxSettings>();
        builder.Services.AddScoped<ITaxCache, TaxRedisCache>();
        builder.Services.AddScoped<ITaxTemplateSource, JsonTaxTemplateSource>();
        builder.Services.AddScoped<TaxConfigurationReader>();
        builder.Services.AddScoped<TaxUnitChain>();
        builder.Services.AddScoped<TaxRegistrationRules>();
        builder.Services.AddScoped<TaxCodeRules>();
        return builder;
    }
}
