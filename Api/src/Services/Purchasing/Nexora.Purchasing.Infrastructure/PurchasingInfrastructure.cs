using System.Globalization;
using System.Text.Json;
using Grpc.Core;
using Grpc.Net.ClientFactory;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Infrastructure;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.BuildingBlocks.Infrastructure.Settings;
using Nexora.BuildingBlocks.Messaging;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.Contracts.Protos.Accounts.V1;
using Nexora.Contracts.Protos.Inventory.V1;
using Nexora.Contracts.Protos.Parties.V1;
using Nexora.Contracts.Protos.UserAdmin.V1;
using Nexora.Purchasing.Application;
using Nexora.Purchasing.Application.Bills;
using Nexora.Purchasing.Application.JobWork;
using Nexora.Purchasing.Application.Organizations;
using Nexora.Purchasing.Application.Payments;
using Nexora.Purchasing.Application.Returns;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.Organizations;
using Nexora.Purchasing.Domain.Payments;
using Nexora.Purchasing.Infrastructure.Persistence;

namespace Nexora.Purchasing.Infrastructure;

/// <summary>Purchasing service settings (section <c>Purchasing</c>).</summary>
public sealed class PurchasingOptions
{
    public const string SectionName = "Purchasing";

    /// <summary>gRPC address of User Administration (<c>OrganizationService</c>).</summary>
    public string? OrganizationServiceAddress { get; set; }

    /// <summary>gRPC address of Accounting Configuration (<c>TaxService</c>, <c>PeriodService</c>).</summary>
    public string? AccountingConfigAddress { get; set; }

    /// <summary>gRPC address of the Party service (<c>PartyLookup</c>).</summary>
    public string? PartyAddress { get; set; }

    /// <summary>gRPC address of the Inventory service (<c>CategoryLookup</c>, <c>RateService</c>, <c>StockService</c>).</summary>
    public string? InventoryAddress { get; set; }

    /// <summary>gRPC address of the Accounting Engine (<c>OpenItems</c>, <c>BankAccountLookup</c>).</summary>
    public string? EngineAddress { get; set; }

    public int CallTimeoutSeconds { get; set; } = 5;
}

/// <summary>
/// gRPC calls with the Purchasing service's own token (P2B-Q17). Clients come from the gRPC client factory, so these adapters are
/// plain singletons Wolverine can inject. An unanswered call is a 503 <c>dependency_unavailable</c>.
/// </summary>
public abstract class ServiceGrpcCaller(GrpcClientFactory clients, IServiceTokenProvider tokens, IOptions<PurchasingOptions> options)
{
    protected PurchasingOptions Options => options.Value;

    protected async Task<TReply> CallAsync<TClient, TReply>(string what, Func<TClient, Metadata, DateTime, Task<TReply>> call, CancellationToken cancellationToken)
        where TClient : class
    {
        var client = clients.CreateClient<TClient>(typeof(TClient).Name);
        var headers = new Metadata { { "Authorization", $"Bearer {await tokens.GetTokenAsync(cancellationToken)}" } };
        try
        {
            return await call(client, headers, DateTime.UtcNow.AddSeconds(Options.CallTimeoutSeconds));
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.FailedPrecondition)
        {
            // A business rule of the callee ("code: message", C2 AB-4 convention) is answered as 422 with its code.
            throw Rule(ex.Status.Detail, "dependency.rule");
        }
        catch (RpcException ex) when (ex.StatusCode is not (StatusCode.NotFound or StatusCode.InvalidArgument))
        {
            throw new DependencyUnavailableException($"{what} could not be checked (the answer was {ex.StatusCode}). Nothing was saved; please try again shortly.", ex);
        }
    }

    /// <summary>A "code: message" status detail as a 422 rule (the callee's code is kept).</summary>
    protected static Nexora.BuildingBlocks.Domain.DomainException Rule(string detail, string fallbackCode)
    {
        var colon = detail.IndexOf(": ", StringComparison.Ordinal);
        return colon > 0 && !detail[..colon].Contains(' ', StringComparison.Ordinal)
            ? new Nexora.BuildingBlocks.Domain.DomainException(detail[..colon], detail[(colon + 2)..])
            : new Nexora.BuildingBlocks.Domain.DomainException(fallbackCode, detail);
    }

    protected static Guid? Id(string? value) => Guid.TryParse(value, out var id) ? id : null;

    protected static DateOnly? Date(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
}

public sealed class GrpcOrganizationDirectory(GrpcClientFactory clients, IServiceTokenProvider tokens, IOptions<PurchasingOptions> options)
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

/// <summary>
/// The financial year and period of a date (<c>PeriodService.GetPeriodForDate</c>, service token with <c>accounts.year.view</c>). No
/// year → null (the caller answers 422 <c>period.not_found</c>); no answer → 503.
/// </summary>
public sealed class GrpcFinancialYears(GrpcClientFactory clients, IServiceTokenProvider tokens, IOptions<PurchasingOptions> options)
    : ServiceGrpcCaller(clients, tokens, options), IFinancialYears
{
    public async Task<FinancialYearFacts?> ForDateAsync(Guid organizationId, DateOnly date, CancellationToken cancellationToken)
    {
        PeriodReply reply;
        try
        {
            reply = await CallAsync<PeriodService.PeriodServiceClient, PeriodReply>("The financial year (Accounting Configuration)",
                (c, h, d) => c.GetPeriodForDateAsync(
                    new GetPeriodForDateRequest { OrganizationId = organizationId.ToString(), Date = PurchasingFormat.Date(date) }, h, d, cancellationToken).ResponseAsync,
                cancellationToken);
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.NotFound or StatusCode.InvalidArgument)
        {
            return null;
        }

        return reply.Found && Guid.TryParse(reply.YearId, out var yearId)
            ? new FinancialYearFacts(yearId, reply.YearCode, Date(reply.YearStartDate), Date(reply.YearEndDate), reply.Status)
            : null;
    }
}

/// <summary>
/// <see cref="IPurchasingSettings"/> over <see cref="ISettingsProvider"/> (organisation → global → default). In a request the
/// request's services are used; in message consumers a scope of its own (service token). Invalid values fall back to the catalogue
/// defaults; an unknown time zone falls back to UTC.
/// </summary>
public sealed class ServicePurchasingSettings(IHttpContextAccessor httpContextAccessor, IServiceScopeFactory scopes) : IPurchasingSettings
{
    private static readonly string[] Keys =
    [
        PurchasingSettingCatalog.BillFormatKey, PurchasingSettingCatalog.AttachmentRequiredKey, PurchasingSettingCatalog.MaxRoundOffKey,
        PurchasingSettingCatalog.TimeZoneKey, PurchasingSettingCatalog.PaymentFormatKey, PurchasingSettingCatalog.CashLimitKey, PurchasingSettingCatalog.MaxChequeDaysKey,
        PurchasingSettingCatalog.ReturnFormatKey, PurchasingSettingCatalog.JobOrderFormatKey, PurchasingSettingCatalog.MetalIssueFormatKey,
        PurchasingSettingCatalog.MetalReturnFormatKey, PurchasingSettingCatalog.JobReceiptFormatKey, PurchasingSettingCatalog.MetalSettlementFormatKey,
    ];

    public async Task<PurchasingSettings> GetAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<string, EffectiveSettingValue> values;
        try
        {
            if (httpContextAccessor.HttpContext?.RequestServices is { } services)
            {
                values = await services.GetRequiredService<ISettingsProvider>().GetAsync(organizationId, Keys, cancellationToken);
            }
            else
            {
                await using var scope = scopes.CreateAsyncScope();
                values = await scope.ServiceProvider.GetRequiredService<ISettingsProvider>().GetAsync(organizationId, Keys, cancellationToken);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or RpcException)
        {
            throw new DependencyUnavailableException("The purchasing settings could not be read (Configuration service unavailable). Nothing was saved; please try again shortly.", ex);
        }

        var zone = Text(values, PurchasingSettingCatalog.TimeZoneKey);
        var timeZone = !string.IsNullOrWhiteSpace(zone) && zone != "UTC" && TimeZoneInfo.TryFindSystemTimeZoneById(zone, out var info) ? info : TimeZoneInfo.Utc;
        var maxRoundOff = Number(values, PurchasingSettingCatalog.MaxRoundOffKey) is decimal m && m is >= 0 and <= 10 ? m : PurchasingSettingCatalog.DefaultMaxRoundOff;
        var attachmentRequired = values.TryGetValue(PurchasingSettingCatalog.AttachmentRequiredKey, out var flag)
            ? flag.ValueJson.Trim() != "false"
            : PurchasingSettingCatalog.DefaultAttachmentRequired;
        return new PurchasingSettings(
            Text(values, PurchasingSettingCatalog.BillFormatKey) is { Length: > 0 } format ? format : PurchasingSettingCatalog.DefaultBillFormat,
            attachmentRequired,
            maxRoundOff,
            timeZone,
            Text(values, PurchasingSettingCatalog.PaymentFormatKey) is { Length: > 0 } paymentFormat ? paymentFormat : PurchasingSettingCatalog.DefaultPaymentFormat,
            Number(values, PurchasingSettingCatalog.CashLimitKey) is decimal limit && limit >= 0 ? limit : PurchasingSettingCatalog.DefaultCashLimit,
            Number(values, PurchasingSettingCatalog.MaxChequeDaysKey) is decimal days && days is >= 0 and <= 365 && days == decimal.Truncate(days) ? (int)days : PurchasingSettingCatalog.DefaultMaxChequeDays,
            Text(values, PurchasingSettingCatalog.ReturnFormatKey) is { Length: > 0 } returnFormat ? returnFormat : PurchasingSettingCatalog.DefaultReturnFormat,
            Text(values, PurchasingSettingCatalog.JobOrderFormatKey) is { Length: > 0 } jobOrderFormat ? jobOrderFormat : PurchasingSettingCatalog.DefaultJobOrderFormat,
            Text(values, PurchasingSettingCatalog.MetalIssueFormatKey) is { Length: > 0 } issueFormat ? issueFormat : PurchasingSettingCatalog.DefaultMetalIssueFormat,
            Text(values, PurchasingSettingCatalog.MetalReturnFormatKey) is { Length: > 0 } metalReturnFormat ? metalReturnFormat : PurchasingSettingCatalog.DefaultMetalReturnFormat,
            Text(values, PurchasingSettingCatalog.JobReceiptFormatKey) is { Length: > 0 } receiptFormat ? receiptFormat : PurchasingSettingCatalog.DefaultJobReceiptFormat,
            Text(values, PurchasingSettingCatalog.MetalSettlementFormatKey) is { Length: > 0 } settlementFormat ? settlementFormat : PurchasingSettingCatalog.DefaultMetalSettlementFormat);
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
}

/// <summary>Non-throwing permission check of the request's user (no audit record: nothing is refused); false without a request.</summary>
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

public static class DependencyInjection
{
    /// <summary>
    /// Registers the Purchasing database (runtime role; migrations as owner through <c>ConnectionStrings:DatabaseOwner</c>), Redis,
    /// settings, the gRPC clients (service token) and the use-case services. Call before <c>AddNexoraMessaging</c>.
    /// </summary>
    public static IHostApplicationBuilder AddPurchasingInfrastructure(this IHostApplicationBuilder builder)
    {
        var section = builder.Configuration.GetSection(PurchasingOptions.SectionName);
        var settings = section.Get<PurchasingOptions>() ?? new PurchasingOptions();
        builder.Services.AddOptions<PurchasingOptions>().Bind(section)
            .Validate(o => o.CallTimeoutSeconds is >= 1 and <= 120, "Purchasing: CallTimeoutSeconds 1-120.")
            .ValidateOnStart();
        builder.AddNexoraDbContext<PurchasingDbContext>();
        builder.AddNexoraRedisCache();
        builder.AddNexoraSettingsProvider();
        builder.Services.AddHttpContextAccessor();
        if (builder.Services.All(d => d.ServiceType != typeof(TimeProvider)))
        {
            builder.Services.AddSingleton(TimeProvider.System);
        }

        var organizationService = RequiredUri(settings.OrganizationServiceAddress, nameof(PurchasingOptions.OrganizationServiceAddress));
        var accountingConfig = RequiredUri(settings.AccountingConfigAddress, nameof(PurchasingOptions.AccountingConfigAddress));
        var party = RequiredUri(settings.PartyAddress, nameof(PurchasingOptions.PartyAddress));
        var inventory = RequiredUri(settings.InventoryAddress, nameof(PurchasingOptions.InventoryAddress));
        var engine = RequiredUri(settings.EngineAddress, nameof(PurchasingOptions.EngineAddress));
        builder.Services.AddGrpcClient<OrganizationService.OrganizationServiceClient>(typeof(OrganizationService.OrganizationServiceClient).Name, c => c.Address = organizationService);
        builder.Services.AddGrpcClient<TaxService.TaxServiceClient>(typeof(TaxService.TaxServiceClient).Name, c => c.Address = accountingConfig);
        builder.Services.AddGrpcClient<PeriodService.PeriodServiceClient>(typeof(PeriodService.PeriodServiceClient).Name, c => c.Address = accountingConfig);
        builder.Services.AddGrpcClient<PartyLookup.PartyLookupClient>(typeof(PartyLookup.PartyLookupClient).Name, c => c.Address = party);
        builder.Services.AddGrpcClient<CategoryLookup.CategoryLookupClient>(typeof(CategoryLookup.CategoryLookupClient).Name, c => c.Address = inventory);
        builder.Services.AddGrpcClient<RateService.RateServiceClient>(typeof(RateService.RateServiceClient).Name, c => c.Address = inventory);
        builder.Services.AddGrpcClient<StockService.StockServiceClient>(typeof(StockService.StockServiceClient).Name, c => c.Address = inventory);
        builder.Services.AddGrpcClient<OpenItems.OpenItemsClient>(typeof(OpenItems.OpenItemsClient).Name, c => c.Address = engine);
        builder.Services.AddGrpcClient<BankAccountLookup.BankAccountLookupClient>(typeof(BankAccountLookup.BankAccountLookupClient).Name, c => c.Address = engine);

        RegisterUniqueIndexes();

        // Plain type registrations (no factory lambdas): Wolverine's generated handler code constructs these directly.
        var services = builder.Services;
        services.AddScoped<IPurchasingOrganizationRepository, PurchasingOrganizationRepository>();
        services.AddScoped<IBillRepository, BillRepository>();

        // C11b (E-C11-5): source events, stock legs and job-work balances for the Reporting reconciliation (gRPC, service token only).
        services.AddScoped<Nexora.BuildingBlocks.Application.Accounting.IAccountingSourceReader, PurchasingAccountingSourceReader>();

        // C12a (E-C12-3): the reporting feed and the unit of work that publishes the document snapshots in each commit.
        services.AddScoped<Nexora.BuildingBlocks.Application.Reporting.IReportingFeedReader, Reporting.PurchasingReportingFeedReader>();
        services.AddScoped<Nexora.BuildingBlocks.Messaging.Outbox.EfOutboxUnitOfWork<PurchasingDbContext>>();
        services.AddScoped<Nexora.BuildingBlocks.Application.Abstractions.IUnitOfWork, Reporting.PurchasingSnapshotUnitOfWork>();
        services.AddScoped<Nexora.Purchasing.Application.JobWork.IJobWorkLedgerReader, PurchasingAccountingSourceReader>();
        services.AddScoped<IPaymentRepository, PaymentRepository>();
        services.AddScoped<IReturnRepository, ReturnRepository>();
        services.AddScoped<IJobWorkRepository, JobWorkRepository>();
        services.AddScoped<IDocumentSequences, DocumentSequenceStore>();
        services.AddSingleton<IOrganizationDirectory, GrpcOrganizationDirectory>();
        services.AddSingleton<IFinancialYears, GrpcFinancialYears>();
        services.AddSingleton<IPurchasingSettings, ServicePurchasingSettings>();
        services.AddScoped<IPermissionProbe, RequestPermissionProbe>();
        services.AddSingleton<IPartyDirectory, GrpcPartyDirectory>();
        services.AddSingleton<IInventoryCatalogue, GrpcInventoryCatalogue>();
        services.AddSingleton<ITaxResolver, GrpcTaxResolver>();
        services.AddSingleton<IPayablesDirectory, GrpcPayablesDirectory>();
        services.AddSingleton<IStockDirectory, GrpcStockDirectory>();
        services.AddScoped<PurchasingOrganizationResolver>();
        services.AddScoped<CompanyGuard>();
        services.AddScoped<BillDrafter>();
        services.AddScoped<BillQueryService>();
        services.AddScoped<BillService>();
        services.AddScoped<BillPosting>();
        services.AddScoped<BillApprovalAnswers>();
        services.AddScoped<BillAccountingAnswers>();
        services.AddScoped<BillAnswers>();
        services.AddScoped<PaymentDrafter>();
        services.AddScoped<PaymentQueryService>();
        services.AddScoped<PaymentService>();
        services.AddScoped<PaymentPosting>();
        services.AddScoped<PaymentApprovalAnswers>();
        services.AddScoped<ReturnDrafter>();
        services.AddScoped<ReturnQueryService>();
        services.AddScoped<ReturnService>();
        services.AddScoped<ReturnPosting>();
        services.AddScoped<ReturnApprovalAnswers>();
        services.AddScoped<ReturnStockAnswers>();
        services.AddScoped<JobWorkSupport>();
        services.AddScoped<JobOrderService>();
        services.AddScoped<SalesOrderJobOrders>();
        services.AddScoped<MetalDocumentDrafter>();
        services.AddScoped<MetalDocumentService>();
        services.AddScoped<JobReceiptDrafter>();
        services.AddScoped<JobReceiptService>();
        services.AddScoped<JobWorkStockAnswers>();
        services.AddScoped<MetalSettlementDrafter>();
        services.AddScoped<MetalSettlementService>();
        services.AddScoped<SettlementApprovalAnswers>();
        services.AddScoped<KarigarMetalQueryService>();
        services.AddScoped<JobWorkFormService>();
        return builder;
    }

    private static void RegisterUniqueIndexes()
    {
        UniqueViolations.Register("ux_purchase_bills_supplier_no", BillErrors.SupplierBillDuplicate,
            "The supplier's bill number is already recorded for this supplier in the financial year (compared ignoring case and spaces).");
        UniqueViolations.Register("ux_purchase_bills_number", BillErrors.StatusInvalid, "The bill number is already used; please try again.");
        UniqueViolations.Register("ux_supplier_payments_number", BillErrors.StatusInvalid, "The payment number is already used; please try again.");
        UniqueViolations.Register("ux_purchase_returns_number", BillErrors.StatusInvalid, "The return number is already used; please try again.");
        UniqueViolations.Register("ux_supplier_payment_allocations_ref", PaymentErrors.AllocationInvalid, "Each open item appears once on a payment.");
    }

    private static Uri RequiredUri(string? value, string name) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) ? uri : throw new InvalidOperationException($"'{PurchasingOptions.SectionName}:{name}' must be configured.");
}
