using System.Globalization;
using Grpc.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Nexora.AccountingEngine.Application;
using Nexora.AccountingEngine.Application.Journals;
using Nexora.AccountingEngine.Application.Ledger;
using Nexora.AccountingEngine.Application.Posting;
using Nexora.AccountingEngine.Application.Organizations;
using Nexora.AccountingEngine.Application.AutoPosting;
using Nexora.AccountingEngine.Application.Banking;
using Nexora.AccountingEngine.Application.Opening;
using Nexora.AccountingEngine.Application.Parties;
using Nexora.AccountingEngine.Application.Vouchers;
using Nexora.AccountingEngine.Application.YearClose;
using Nexora.AccountingEngine.Domain.Journals;
using Nexora.AccountingEngine.Domain.Organizations;
using Nexora.AccountingEngine.Infrastructure.Persistence;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Infrastructure;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.BuildingBlocks.Infrastructure.Settings;
using Nexora.BuildingBlocks.Infrastructure.Users;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Messaging;
using Nexora.BuildingBlocks.Messaging.Outbox;
using Nexora.Contracts.Protos.Accounts.V1;
using Nexora.Contracts.Protos.UserAdmin.V1;

namespace Nexora.AccountingEngine.Infrastructure;

/// <summary>Accounting Engine settings (section <c>AccountingEngine</c>).</summary>
public sealed class AccountingEngineOptions
{
    public const string SectionName = "AccountingEngine";

    /// <summary>gRPC address of User Administration's <c>OrganizationService</c>.</summary>
    public string? OrganizationServiceAddress { get; set; }

    /// <summary>gRPC address of Accounting Configuration (<c>AccountLookup</c>, <c>PeriodService</c>).</summary>
    public string? AccountingConfigAddress { get; set; }

    /// <summary>Deadline of a gRPC call in seconds (Phase2A_Overview.md §3.1).</summary>
    public int CallTimeoutSeconds { get; set; } = 5;
}

/// <summary>
/// gRPC calls with the caller's bearer token. Clients come from the request's services: they are registered by a factory,
/// which Wolverine's generated handler code cannot construct. An unanswered call is a 503 <c>dependency_unavailable</c>.
/// </summary>
public abstract class RequestGrpcCaller(IHttpContextAccessor httpContextAccessor, IOptions<AccountingEngineOptions> options, ConsumerScope consumerScope)
{
    /// <summary>
    /// With a user request: the request's client and the user's token. Without one (message consumers, P2B-Q17): the
    /// client from the consumer's scope and the Engine's service token.
    /// </summary>
    protected async Task<TReply> CallAsync<TClient, TReply>(string what, Func<TClient, Metadata, DateTime, Task<TReply>> call)
        where TClient : class
    {
        var context = httpContextAccessor.HttpContext;
        var client = (context?.RequestServices ?? consumerScope.Required).GetRequiredService<TClient>();
        var authorization = context is not null
            ? context.Request.Headers.Authorization.ToString()
            : $"Bearer {await consumerScope.Required.GetRequiredService<IServiceTokenProvider>().GetTokenAsync(CancellationToken.None)}";
        var headers = new Metadata { { "Authorization", authorization } };
        try
        {
            return await call(client, headers, DateTime.UtcNow.AddSeconds(options.Value.CallTimeoutSeconds));
        }
        catch (RpcException ex) when (ex.StatusCode is not (StatusCode.NotFound or StatusCode.PermissionDenied or StatusCode.InvalidArgument))
        {
            throw new DependencyUnavailableException($"{what} could not be checked (the answer was {ex.StatusCode}). Your draft is saved; please try again shortly.", ex);
        }
    }
}

public sealed class GrpcOrganizationDirectory(IHttpContextAccessor accessor, IOptions<AccountingEngineOptions> options, ConsumerScope consumerScope) : RequestGrpcCaller(accessor, options, consumerScope), IOrganizationDirectory
{
    public async Task<OrganizationSnapshot?> FindAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        try
        {
            var reply = await CallAsync<OrganizationService.OrganizationServiceClient, OrganizationReply>("The organisation",
                (c, h, d) => c.GetOrganizationAsync(new GetOrganizationRequest { OrganizationId = organizationId.ToString() }, h, d, cancellationToken).ResponseAsync);
            return ToSnapshot(reply);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<IReadOnlyList<OrganizationSnapshot>> DescendantsAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var reply = await CallAsync<OrganizationService.OrganizationServiceClient, GetDescendantsReply>("The branches",
            (c, h, d) => c.GetDescendantsAsync(new GetDescendantsRequest { OrganizationId = organizationId.ToString(), IncludeInactive = true }, h, d, cancellationToken).ResponseAsync);
        return reply.Units.Select(ToSnapshot).ToList();
    }

    private static OrganizationSnapshot ToSnapshot(OrganizationReply reply) =>
        new(Guid.Parse(reply.Id), Guid.TryParse(reply.ParentId, out var parent) ? parent : null, reply.Code, reply.Name,
            reply.IsFinancialEntity, string.IsNullOrWhiteSpace(reply.BaseCurrencyCode) ? null : reply.BaseCurrencyCode,
            string.IsNullOrWhiteSpace(reply.Path) ? null : reply.Path, reply.Active);
}

public sealed class GrpcChartLookup(IHttpContextAccessor accessor, IOptions<AccountingEngineOptions> options, ConsumerScope consumerScope) : RequestGrpcCaller(accessor, options, consumerScope), IChartLookup, IChartReader
{
    public async Task<IReadOnlyDictionary<Guid, Application.Journals.AccountFacts>> GetAccountsAsync(Guid organizationId, IReadOnlyCollection<Guid> accountIds, CancellationToken cancellationToken)
    {
        var request = new GetAccountsRequest { OrganizationId = organizationId.ToString() };
        request.AccountIds.AddRange(accountIds.Select(id => id.ToString()));
        var reply = await CallAsync<AccountLookup.AccountLookupClient, GetAccountsReply>("The accounts",
            (c, h, d) => c.GetAccountsAsync(request, h, d, cancellationToken).ResponseAsync);
        return reply.Accounts.Select(a => new Application.Journals.AccountFacts(Guid.Parse(a.Id), a.Found, a.Code, a.Name, a.Active, a.IsPostingAllowed, a.AccountTypeCode,
            a.NormalBalance, string.IsNullOrEmpty(a.ControlKind) ? null : a.ControlKind, a.CurrencyCode, a.IsOpeningDifference, a.IsRetainedEarnings)).ToDictionary(a => a.Id);
    }

    public async Task<FlaggedAccounts> GetFlaggedAccountsAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var reply = await CallAsync<AccountLookup.AccountLookupClient, GetFlaggedAccountsReply>("The flagged accounts",
            (c, h, d) => c.GetFlaggedAccountsAsync(new GetFlaggedAccountsRequest { OrganizationId = organizationId.ToString() }, h, d, cancellationToken).ResponseAsync);
        return new FlaggedAccounts(Guid.TryParse(reply.OpeningDifferenceAccountId, out var opening) ? opening : null, Guid.TryParse(reply.RetainedEarningsAccountId, out var retained) ? retained : null);
    }

    public async Task<IReadOnlyList<PostableAccountDto>> GetPostableAccountsAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var reply = await CallAsync<AccountLookup.AccountLookupClient, GetChartReply>("The accounts",
            (c, h, d) => c.GetChartAsync(new GetChartRequest { OrganizationId = organizationId.ToString() }, h, d, cancellationToken).ResponseAsync);
        return reply.Accounts.Where(a => a.Active && a.IsPostingAllowed)
            .Select(a => new PostableAccountDto(Guid.Parse(a.Id), a.Code, a.Name, a.AccountTypeCode, a.NormalBalance, string.IsNullOrEmpty(a.ControlKind) ? null : a.ControlKind))
            .OrderBy(a => a.Code, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<ChartSnapshot> GetChartAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var reply = await CallAsync<AccountLookup.AccountLookupClient, GetChartReply>("The chart of accounts",
            (c, h, d) => c.GetChartAsync(new GetChartRequest { OrganizationId = organizationId.ToString() }, h, d, cancellationToken).ResponseAsync);
        return new ChartSnapshot(
            reply.Groups.Select(g => new ChartGroupFacts(Guid.Parse(g.Id), Guid.TryParse(g.ParentId, out var parent) ? parent : null, g.Code, g.Name, g.AccountTypeCode, g.Path, g.Depth, g.Active)).ToList(),
            reply.Accounts.Select(a => new ChartAccountFacts(Guid.Parse(a.Id), Guid.Parse(a.GroupId), a.Code, a.Name, a.AccountTypeCode, a.NormalBalance, a.Active, a.IsOpeningDifference)).ToList());
    }
}

public sealed class GrpcPeriodLookup(IHttpContextAccessor accessor, IOptions<AccountingEngineOptions> options, ConsumerScope consumerScope) : RequestGrpcCaller(accessor, options, consumerScope), IPeriodLookup, IPeriodReader
{
    public async Task<PeriodFacts?> GetPeriodForDateAsync(Guid organizationId, DateOnly date, CancellationToken cancellationToken)
    {
        var request = new GetPeriodForDateRequest { OrganizationId = organizationId.ToString(), Date = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
        var reply = await CallAsync<PeriodService.PeriodServiceClient, PeriodReply>("The financial period",
            (c, h, d) => c.GetPeriodForDateAsync(request, h, d, cancellationToken).ResponseAsync);
        return reply.Found ? new PeriodFacts(Guid.Parse(reply.PeriodId), Guid.Parse(reply.YearId), reply.YearCode, reply.Number, reply.Name, reply.Status,
            DateOnly.ParseExact(reply.StartDate, "yyyy-MM-dd", CultureInfo.InvariantCulture), DateOnly.ParseExact(reply.EndDate, "yyyy-MM-dd", CultureInfo.InvariantCulture)) : null;
    }
    public async Task<IReadOnlyList<LedgerPeriod>> ListAsync(Guid organizationId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var request = new ListPeriodsRequest { OrganizationId = organizationId.ToString(), From = from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), To = to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
        var reply = await CallAsync<PeriodService.PeriodServiceClient, ListPeriodsReply>("The financial periods", (c, h, d) => c.ListPeriodsAsync(request, h, d, cancellationToken).ResponseAsync);
        return reply.Periods.Where(p => p.Found).Select(ToPeriod).ToList();
    }

    public async Task<LedgerPeriod?> GetAsync(Guid organizationId, Guid periodId, CancellationToken cancellationToken)
    {
        try
        {
            var request = new GetPeriodRequest { OrganizationId = organizationId.ToString(), PeriodId = periodId.ToString() };
            var reply = await CallAsync<PeriodService.PeriodServiceClient, PeriodReply>("The financial period", (c, h, d) => c.GetPeriodAsync(request, h, d, cancellationToken).ResponseAsync);
            return reply.Found ? ToPeriod(reply) : null;
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            return null;
        }
    }

    private static LedgerPeriod ToPeriod(PeriodReply p) => new(Guid.Parse(p.PeriodId), Guid.Parse(p.YearId), p.YearCode, p.Number, p.Name,
        DateOnly.ParseExact(p.StartDate, "yyyy-MM-dd", CultureInfo.InvariantCulture), DateOnly.ParseExact(p.EndDate, "yyyy-MM-dd", CultureInfo.InvariantCulture), p.Status);
}

/// <summary>
/// <see cref="IApprovalPolicy"/> over <see cref="ISettingsProvider"/> (Redis layers, Configuration gRPC fallback with the
/// caller's token), resolved from the request's services because its gRPC client is factory-registered. Organisation →
/// global → default (false); an unreadable value means "not required".
/// </summary>
public sealed class RequestApprovalPolicy(IHttpContextAccessor httpContextAccessor) : IApprovalPolicy
{
    public async Task<bool> ApprovalRequiredWithoutRuleAsync(Guid organizationId, string journalType, CancellationToken cancellationToken)
    {
        var services = httpContextAccessor.HttpContext?.RequestServices ?? throw new ForbiddenAccessException("No authenticated request.");
        var key = Journal.VoucherTypes.Contains(journalType) ? EngineSettingCatalog.VoucherApprovalRequiredKey : EngineSettingCatalog.ApprovalRequiredKey;
        try
        {
            var values = await services.GetRequiredService<ISettingsProvider>().GetAsync(organizationId, [key], cancellationToken);
            return values.TryGetValue(key, out var value) && bool.TryParse(value.ValueJson, out var required) && required;
        }
        catch (InvalidOperationException ex)
        {
            throw new DependencyUnavailableException("The approval settings could not be read (Configuration service unavailable). Your draft is saved; please try again shortly.", ex);
        }
    }
}

/// <summary>
/// <see cref="IPostingSettings"/> over <see cref="ISettingsProvider"/> (organisation → global → default), resolved from the
/// request's services because its gRPC client is factory-registered.
/// </summary>
public sealed class RequestPostingSettings(IHttpContextAccessor httpContextAccessor, ConsumerScope consumerScope) : IPostingSettings
{
    public const string JournalFormatKey = "numbering.journal.format";
    private static readonly string[] Keys =
        [JournalFormatKey, EngineSettingCatalog.ReversalNumberFormatKey, EngineSettingCatalog.ReversalDefaultDateKey, EngineSettingCatalog.ManualLinesKey, EngineSettingCatalog.VoucherNumberFormatKey, EngineSettingCatalog.AllocationAutoSuggestKey];

    public async Task<PostingSettings> GetAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        // Without a request (message consumers) the consumer's scope; the settings provider then uses the service token (P2B-Q17).
        var services = httpContextAccessor.HttpContext?.RequestServices ?? consumerScope.Required;
        try
        {
            var values = await services.GetRequiredService<ISettingsProvider>().GetAsync(organizationId, Keys, cancellationToken);
            return new PostingSettings(Text(values, JournalFormatKey, "JV-{FY}-{SEQ:6}"), Text(values, EngineSettingCatalog.ReversalNumberFormatKey, "RV-{FY}-{SEQ:6}"),
                Text(values, EngineSettingCatalog.ReversalDefaultDateKey, "original"), Text(values, EngineSettingCatalog.ManualLinesKey, "Block") != "Warn",
                Text(values, EngineSettingCatalog.VoucherNumberFormatKey, "{TYPE}-{FY}-{SEQ:6}"), Flag(values, EngineSettingCatalog.AllocationAutoSuggestKey, true));
        }
        catch (InvalidOperationException ex)
        {
            throw new DependencyUnavailableException("The numbering settings could not be read (Configuration service unavailable). Nothing was posted; please try again shortly.", ex);
        }
    }

    /// <summary>A Boolean setting (JSON <c>true</c> / <c>false</c>); anything else gives <paramref name="fallback"/>.</summary>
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
            return System.Text.Json.JsonSerializer.Deserialize<string>(value.ValueJson) is { Length: > 0 } text ? text : fallback;
        }
        catch (System.Text.Json.JsonException)
        {
            return fallback;
        }
    }
}

/// <summary>Unit codes and names from the organisation projection.</summary>
public sealed class ProjectionUnitDirectory(AccountingEngineDbContext context) : IUnitDirectory
{
    public async Task<IReadOnlyDictionary<Guid, (string Code, string Name)>> NamesAsync(IReadOnlyCollection<Guid> unitIds, CancellationToken cancellationToken) =>
        await context.Organizations.AsNoTracking().Where(o => unitIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => (o.Code, o.Name), cancellationToken);
}

public static class DependencyInjection
{
    /// <summary>
    /// Registers the Engine database (runtime role; migrations as owner through <c>ConnectionStrings:DatabaseOwner</c>),
    /// Redis (permission cache), gRPC clients (User Administration incl. user names, Accounting Configuration) and the use-case services.
    /// Call before <c>AddNexoraMessaging</c>.
    /// </summary>
    public static IHostApplicationBuilder AddAccountingEngineInfrastructure(this IHostApplicationBuilder builder)
    {
        builder.AddNexoraDbContext<AccountingEngineDbContext>();
        builder.AddNexoraRedisCache();
        builder.AddNexoraSettingsProvider();
        builder.AddNexoraUserNames();
        var options = builder.Configuration.GetSection(AccountingEngineOptions.SectionName);
        builder.Services.AddOptions<AccountingEngineOptions>().Bind(options);
        builder.Services.AddOptions<JournalOptions>().Bind(builder.Configuration.GetSection(JournalOptions.SectionName));
        builder.Services.AddOptions<VoucherOptions>().Bind(builder.Configuration.GetSection(VoucherOptions.SectionName));
        builder.Services.AddOptions<AllocationOptions>().Bind(builder.Configuration.GetSection(AllocationOptions.SectionName));
        builder.Services.AddOptions<OpeningOptions>().Bind(builder.Configuration.GetSection(OpeningOptions.SectionName));
        builder.Services.AddOptions<AutoPostingOptions>().Bind(builder.Configuration.GetSection(AutoPostingOptions.SectionName));
        builder.Services.AddOptions<LedgerFeedOptions>().Bind(builder.Configuration.GetSection(LedgerFeedOptions.SectionName))
            .Validate(o => o.ChunkSize is >= 1 and <= 5000 && o.MaxPageSize is >= 1 and <= 20000, "LedgerFeed: ChunkSize 1-5000, MaxPageSize 1-20000.");
        var settings = options.Get<AccountingEngineOptions>();
        builder.Services.AddGrpcClient<OrganizationService.OrganizationServiceClient>(c => c.Address = RequiredUri(settings?.OrganizationServiceAddress, nameof(AccountingEngineOptions.OrganizationServiceAddress)));
        var accountingConfig = RequiredUri(settings?.AccountingConfigAddress, nameof(AccountingEngineOptions.AccountingConfigAddress));
        builder.Services.AddGrpcClient<AccountLookup.AccountLookupClient>(c => c.Address = accountingConfig);
        builder.Services.AddGrpcClient<PeriodService.PeriodServiceClient>(c => c.Address = accountingConfig);
        builder.Services.AddGrpcClient<MappingResolver.MappingResolverClient>(c => c.Address = accountingConfig);
        UniqueViolations.Register("ux_journals_draft_number", "journal.draft_number_conflict", "The draft number is already in use; please try again.");
        UniqueViolations.Register("ux_parties_code_ci", PartyErrors.CodeExists, "The party code is already used in this company (codes are compared ignoring case).");
        UniqueViolations.Register("ux_bank_accounts_ledger_account", BankAccountErrors.LedgerAccountTaken, "The ledger account already has a bank / cash account.");
        UniqueViolations.Register("ux_bank_accounts_name_ci", "bank_account.name_exists", "A bank / cash account with this name already exists in this company.");
        UniqueViolations.Register("ux_bank_reconciliations_one_draft", ReconciliationErrors.DraftExists, "The bank account already has a draft reconciliation.");
        UniqueViolations.Register("ux_bank_reconciliation_items_gl_entry", ReconciliationErrors.RowCleared, "A ticked GL row is already cleared by another reconciliation.");
        UniqueViolations.Register("ux_journals_opening_per_company", OpeningErrors.Exists, "The company already has an opening journal.");
        UniqueViolations.Register("ux_journals_number", PostingErrors.NumberConflict, "The accounting number already exists (the numbering format must contain {FY} or {YYYY}); nothing was posted.");
        AddServices(builder.Services);
        return builder;
    }

    // Plain type registrations (no factory lambdas): Wolverine's generated handler code constructs these directly.
    private static void AddServices(IServiceCollection services)
    {
        services.AddScoped<IAccountingOrganizationRepository, AccountingOrganizationRepository>();
        services.AddScoped<IOrganizationDirectory, GrpcOrganizationDirectory>();
        services.AddScoped<AccountingOrganizationResolver>();
        services.AddScoped<FinancialEntityGuard>();
        services.AddScoped<IJournalRepository, JournalRepository>();
        services.AddScoped<IChartLookup, GrpcChartLookup>();
        services.AddScoped<IPeriodLookup, GrpcPeriodLookup>();
        services.AddScoped<IApprovalPolicy, RequestApprovalPolicy>();
        services.AddScoped<JournalApprovalRequests>();
        services.AddScoped<JournalApprovalAnswers>();
        services.AddScoped<IPostingSettings, RequestPostingSettings>();
        services.AddScoped<IPostingStore, PostingStore>();
        services.AddScoped<PostingRoutine>();
        services.AddScoped<IChartReader, GrpcChartLookup>();
        services.AddScoped<IPeriodReader, GrpcPeriodLookup>();
        services.AddScoped<ILedgerReader, LedgerReader>();
        services.AddScoped<LedgerWorkspace>();
        services.AddScoped<TrialBalanceBuilder>();
        services.AddScoped<IUnitDirectory, ProjectionUnitDirectory>();
        services.AddScoped<JournalWorkspace>();
        services.AddScoped<JournalReader>();
        // Phase 3 C9: attachment counts from the Document service's events.
        services.AddScoped<IAttachmentCountStore, AttachmentCountStore>();
        services.AddScoped<AttachmentCountUpdater>();
        services.AddScoped<IPartyRepository, PartyRepository>();
        services.AddScoped<IOpenItemRepository, OpenItemRepository>();
        services.AddScoped<PartyRules>();
        services.AddScoped<IPartyMasterStore, PartyMasterStore>();
        services.AddScoped<PartyMasterGuard>();
        services.AddScoped<PartyReader>();
        services.AddScoped<OpenItemWriter>();
        services.AddScoped<IBankAccountRepository, BankAccountRepository>();
        services.AddScoped<BankAccountRules>();
        services.AddScoped<IBankReconciliationRepository, BankReconciliationRepository>();
        services.AddScoped<ReconciliationRules>();
        services.AddScoped<IAllocationRepository, AllocationRepository>();
        services.AddScoped<AllocationRules>();
        services.AddScoped<VoucherAllocations>();
        services.AddScoped<EventAllocations>();
        services.AddScoped<OpeningRules>();
        services.AddScoped<IAutoPostingRepository, AutoPostingRepository>();
        services.AddScoped<IEventMappingResolver, GrpcEventMappingResolver>();
        services.AddScoped<AutoPostingPipeline>();
        services.AddScoped<ConsumerScope>();
        // Singletons: Wolverine injects them as built, so their own scopes (IServiceScopeFactory) need no service location.
        services.AddSingleton<AccountingEventConsumer>();
        services.AddSingleton<ExceptionReprocessor>();
        services.AddScoped<PostingExceptionReader>();
        services.AddHostedService<PostingReconciliationJob>();
        services.AddScoped<IYearCloseRepository, YearCloseRepository>();
        services.AddScoped<YearClosing>();
        services.AddSingleton<YearCloseService>();
        services.AddScoped<VoucherBuilder>();
        services.AddScoped<VoucherReader>();

        // Reporting feed (Phase 3, ReportingProjections.md §1.2): open-item change events are added by the Engine's unit of
        // work at every commit, so no code path that touches open items can forget them; the ledger feed gRPC reads.
        services.AddScoped<OpenItemChangeFeed>();
        services.AddScoped<EfOutboxUnitOfWork<AccountingEngineDbContext>>();
        services.Replace(ServiceDescriptor.Scoped<IUnitOfWork, EngineUnitOfWork>());
        services.AddScoped<ILedgerFeedReader, LedgerFeedReader>();
    }

    private static Uri RequiredUri(string? value, string name) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) ? uri : throw new InvalidOperationException($"'{AccountingEngineOptions.SectionName}:{name}' must be configured.");
}
