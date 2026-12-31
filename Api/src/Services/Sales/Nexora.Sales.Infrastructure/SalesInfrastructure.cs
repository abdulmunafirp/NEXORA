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
using Nexora.Sales.Application;
using Nexora.Sales.Application.Controls;
using Nexora.Sales.Application.Invoices;
using Nexora.Sales.Application.Orders;
using Nexora.Sales.Application.Organizations;
using Nexora.Sales.Application.Pricing;
using Nexora.Sales.Application.Receipts;
using Nexora.Sales.Application.Returns;
using Nexora.Sales.Domain.Orders;
using Nexora.Sales.Domain.Organizations;
using Nexora.Sales.Domain.Returns;
using Nexora.Sales.Infrastructure.Persistence;

namespace Nexora.Sales.Infrastructure;

/// <summary>Sales service settings (section <c>Sales</c>).</summary>
public sealed class SalesOptions
{
    public const string SectionName = "Sales";

    /// <summary>gRPC address of User Administration (<c>OrganizationService</c>).</summary>
    public string? OrganizationServiceAddress { get; set; }

    /// <summary>gRPC address of Accounting Configuration (<c>TaxService</c>, <c>PeriodService</c>).</summary>
    public string? AccountingConfigAddress { get; set; }

    /// <summary>gRPC address of the Party service (<c>PartyLookup</c>).</summary>
    public string? PartyAddress { get; set; }

    /// <summary>gRPC address of the Inventory service (<c>CategoryLookup</c>, <c>RateService</c>).</summary>
    public string? InventoryAddress { get; set; }

    /// <summary>gRPC address of the Accounting Engine (<c>BankAccountLookup</c>; C8b advances and refunds).</summary>
    public string? EngineAddress { get; set; }

    public int CallTimeoutSeconds { get; set; } = 5;

    /// <summary>Development-only test seams (<c>Sales:Testing:*</c>); refused outside Development at startup.</summary>
    public SalesTestingOptions Testing { get; set; } = new();
}

/// <summary>
/// G3-C10b TC-C10b-5: <c>Sales:Testing:ClockOffsetDays</c> moves the Sales <b>business date</b> ("today" of every date rule – return window,
/// period, booking and invoice dates) by whole days: forward so the runtime tests can let a window close, back (at most one year) so
/// <c>tools/demo-data</c> can enter a sales history through the normal use cases. Timestamps, tokens, audit times
/// and messaging keep the real clock. 0 (default) = off; Development only (Reporting:Testing:* pattern).
/// </summary>
public sealed class SalesTestingOptions
{
    public const int MaxClockOffsetDays = 3650;

    public const int MinClockOffsetDays = -366;

    public int ClockOffsetDays { get; set; }
}

/// <summary>
/// gRPC calls with the Sales service's own token (P2B-Q17). Clients come from the gRPC client factory, so these adapters are plain
/// singletons Wolverine can inject. A callee rule (<c>FailedPrecondition</c> "code: message") is a 422 with its code; an unanswered
/// call is a 503 <c>dependency_unavailable</c>.
/// </summary>
public abstract class ServiceGrpcCaller(GrpcClientFactory clients, IServiceTokenProvider tokens, IOptions<SalesOptions> options)
{
    protected SalesOptions Options => options.Value;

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

    protected static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    protected static decimal? Number(string? value) => SalesFormat.Decimal(value);

    protected static string Instant(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
}

public sealed class GrpcOrganizationDirectory(GrpcClientFactory clients, IServiceTokenProvider tokens, IOptions<SalesOptions> options)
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

/// <summary>The financial year of a date (<c>PeriodService.GetPeriodForDate</c>, <c>accounts.year.view</c>). No year → null; no answer → 503.</summary>
public sealed class GrpcFinancialYears(GrpcClientFactory clients, IServiceTokenProvider tokens, IOptions<SalesOptions> options)
    : ServiceGrpcCaller(clients, tokens, options), IFinancialYears
{
    public async Task<FinancialYearFacts?> ForDateAsync(Guid organizationId, DateOnly date, CancellationToken cancellationToken)
    {
        PeriodReply reply;
        try
        {
            reply = await CallAsync<PeriodService.PeriodServiceClient, PeriodReply>("The financial year (Accounting Configuration)",
                (c, h, d) => c.GetPeriodForDateAsync(
                    new GetPeriodForDateRequest { OrganizationId = organizationId.ToString(), Date = SalesFormat.Date(date) }, h, d, cancellationToken).ResponseAsync,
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
/// <see cref="ISalesSettings"/> over <see cref="ISettingsProvider"/> (organisation → global → default). Invalid values fall back to the
/// catalogue defaults; an unknown time zone falls back to UTC.
/// </summary>
public sealed class ServiceSalesSettings(IHttpContextAccessor httpContextAccessor, IServiceScopeFactory scopes, IOptions<SalesOptions> options) : ISalesSettings
{
    private readonly int testDayOffset = options.Value.Testing.ClockOffsetDays;

    private static readonly string[] Keys =
    [
        SalesSettingCatalog.OrderFormatKey, SalesSettingCatalog.AdvanceFormatKey, SalesSettingCatalog.SuggestedAdvanceKey, SalesSettingCatalog.RateLockToleranceKey, SalesSettingCatalog.RoundOffKey,
        SalesSettingCatalog.TimeZoneKey, SalesSettingCatalog.InvoiceFormatKey, SalesSettingCatalog.MaxDiscountKey, SalesSettingCatalog.RateOverrideToleranceKey,
        SalesSettingCatalog.ReceiptFormatKey, SalesSettingCatalog.RefundFormatKey, SalesSettingCatalog.CreditLimitActionKey, SalesSettingCatalog.KycThresholdKey,
        SalesSettingCatalog.CashLimitKey, SalesSettingCatalog.ReturnFormatKey, SalesSettingCatalog.ReturnMaxDaysKey, SalesSettingCatalog.OldGoldFormatKey,
        SalesSettingCatalog.OldGoldDeductionKey, SalesSettingCatalog.OldGoldCashPayoutLimitKey, SalesSettingCatalog.OldGoldReturnFormatKey,
    ];

    public async Task<SalesSettings> GetAsync(Guid organizationId, CancellationToken cancellationToken)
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
            throw new DependencyUnavailableException("The sales settings could not be read (Configuration service unavailable). Nothing was saved; please try again shortly.", ex);
        }

        var zone = Text(values, SalesSettingCatalog.TimeZoneKey);
        var timeZone = !string.IsNullOrWhiteSpace(zone) && zone != "UTC" && TimeZoneInfo.TryFindSystemTimeZoneById(zone, out var info) ? info : TimeZoneInfo.Utc;
        return new SalesSettings(
            Text(values, SalesSettingCatalog.OrderFormatKey) is { Length: > 0 } format ? format : SalesSettingCatalog.DefaultOrderFormat,
            Text(values, SalesSettingCatalog.AdvanceFormatKey) is { Length: > 0 } advanceFormat ? advanceFormat : SalesSettingCatalog.DefaultAdvanceFormat,
            Number(values, SalesSettingCatalog.SuggestedAdvanceKey) is decimal advance && advance is >= 0 and <= 100 ? advance : SalesSettingCatalog.DefaultSuggestedAdvancePercent,
            Number(values, SalesSettingCatalog.RateLockToleranceKey) is decimal tolerance && tolerance is >= 0 and <= 50 ? tolerance : SalesSettingCatalog.DefaultRateLockTolerancePercent,
            values.TryGetValue(SalesSettingCatalog.RoundOffKey, out var flag) ? flag.ValueJson.Trim() == "true" : SalesSettingCatalog.DefaultRoundOff,
            timeZone,
            Text(values, SalesSettingCatalog.InvoiceFormatKey) is { Length: > 0 } invoiceFormat ? invoiceFormat : SalesSettingCatalog.DefaultInvoiceFormat,
            Number(values, SalesSettingCatalog.MaxDiscountKey) is decimal discount && discount is >= 0 and <= 100 ? discount : SalesSettingCatalog.DefaultMaxDiscountPercent,
            Number(values, SalesSettingCatalog.RateOverrideToleranceKey) is decimal overrideTolerance && overrideTolerance is >= 0 and <= 100
                ? overrideTolerance
                : SalesSettingCatalog.DefaultRateOverrideTolerancePercent,
            Text(values, SalesSettingCatalog.ReceiptFormatKey) is { Length: > 0 } receiptFormat ? receiptFormat : SalesSettingCatalog.DefaultReceiptFormat,
            Text(values, SalesSettingCatalog.RefundFormatKey) is { Length: > 0 } refundFormat ? refundFormat : SalesSettingCatalog.DefaultRefundFormat,
            Text(values, SalesSettingCatalog.CreditLimitActionKey) is { } action && CreditLimitActions.All.Contains(action) ? action : SalesSettingCatalog.DefaultCreditLimitAction,
            Number(values, SalesSettingCatalog.KycThresholdKey) is decimal kyc && kyc >= 0 ? kyc : SalesSettingCatalog.DefaultKycThreshold,
            Number(values, SalesSettingCatalog.CashLimitKey) is decimal cash && cash >= 0 ? cash : SalesSettingCatalog.DefaultCashLimit,
            Text(values, SalesSettingCatalog.ReturnFormatKey) is { Length: > 0 } returnFormat ? returnFormat : SalesSettingCatalog.DefaultReturnFormat,
            Number(values, SalesSettingCatalog.ReturnMaxDaysKey) is decimal days && days is >= 0 and <= 3650 && decimal.Truncate(days) == days
                ? (int)days
                : SalesSettingCatalog.DefaultReturnMaxDays,
            Text(values, SalesSettingCatalog.OldGoldFormatKey) is { Length: > 0 } oldGoldFormat ? oldGoldFormat : SalesSettingCatalog.DefaultOldGoldFormat,
            Number(values, SalesSettingCatalog.OldGoldDeductionKey) is decimal deduction && deduction is >= 0 and <= 30 ? deduction : SalesSettingCatalog.DefaultOldGoldDeductionPercent,
            Number(values, SalesSettingCatalog.OldGoldCashPayoutLimitKey) is decimal payout && payout >= 0 ? payout : SalesSettingCatalog.DefaultOldGoldCashPayoutLimit,
            testDayOffset,
            Text(values, SalesSettingCatalog.OldGoldReturnFormatKey) is { Length: > 0 } returnOldGoldFormat ? returnOldGoldFormat : SalesSettingCatalog.DefaultOldGoldReturnFormat);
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
    /// TC-C10b-5: <c>Sales:Testing:ClockOffsetDays</c> is a Development-only test seam (Reporting:Testing:* pattern). Any other environment
    /// refuses to start when it is set – called first in <c>Program</c>, before anything else is configured.
    /// </summary>
    public static IHostApplicationBuilder EnsureSalesTestSeamsAllowed(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var testing = builder.Configuration.GetSection($"{SalesOptions.SectionName}:Testing").Get<SalesTestingOptions>() ?? new SalesTestingOptions();
        if (testing.ClockOffsetDays != 0 && !builder.Environment.IsDevelopment())
        {
            throw new InvalidOperationException("Sales:Testing:ClockOffsetDays is a Development-only test setting and must be 0 outside the Development environment.");
        }

        if (testing.ClockOffsetDays is < SalesTestingOptions.MinClockOffsetDays or > SalesTestingOptions.MaxClockOffsetDays)
        {
            throw new InvalidOperationException($"Sales:Testing:ClockOffsetDays must be between {SalesTestingOptions.MinClockOffsetDays} and {SalesTestingOptions.MaxClockOffsetDays}.");
        }

        return builder;
    }

    /// <summary>
    /// Registers the Sales database (runtime role; migrations as owner through <c>ConnectionStrings:DatabaseOwner</c>), Redis, settings,
    /// the gRPC clients (service token) and the use-case services. Call before <c>AddNexoraMessaging</c>.
    /// </summary>
    public static IHostApplicationBuilder AddSalesInfrastructure(this IHostApplicationBuilder builder)
    {
        builder.EnsureSalesTestSeamsAllowed();
        var section = builder.Configuration.GetSection(SalesOptions.SectionName);
        var settings = section.Get<SalesOptions>() ?? new SalesOptions();
        builder.Services.AddOptions<SalesOptions>().Bind(section)
            .Validate(o => o.CallTimeoutSeconds is >= 1 and <= 120, "Sales: CallTimeoutSeconds 1-120.")
            .ValidateOnStart();
        builder.AddNexoraDbContext<SalesDbContext>();
        builder.AddNexoraRedisCache();
        builder.AddNexoraSettingsProvider();
        builder.Services.AddHttpContextAccessor();
        if (builder.Services.All(d => d.ServiceType != typeof(TimeProvider)))
        {
            builder.Services.AddSingleton(TimeProvider.System);
        }

        var organizationService = RequiredUri(settings.OrganizationServiceAddress, nameof(SalesOptions.OrganizationServiceAddress));
        var accountingConfig = RequiredUri(settings.AccountingConfigAddress, nameof(SalesOptions.AccountingConfigAddress));
        var party = RequiredUri(settings.PartyAddress, nameof(SalesOptions.PartyAddress));
        var inventory = RequiredUri(settings.InventoryAddress, nameof(SalesOptions.InventoryAddress));
        var engine = RequiredUri(settings.EngineAddress, nameof(SalesOptions.EngineAddress));
        builder.Services.AddGrpcClient<OrganizationService.OrganizationServiceClient>(typeof(OrganizationService.OrganizationServiceClient).Name, c => c.Address = organizationService);
        builder.Services.AddGrpcClient<TaxService.TaxServiceClient>(typeof(TaxService.TaxServiceClient).Name, c => c.Address = accountingConfig);
        builder.Services.AddGrpcClient<PeriodService.PeriodServiceClient>(typeof(PeriodService.PeriodServiceClient).Name, c => c.Address = accountingConfig);
        builder.Services.AddGrpcClient<PartyLookup.PartyLookupClient>(typeof(PartyLookup.PartyLookupClient).Name, c => c.Address = party);
        builder.Services.AddGrpcClient<CategoryLookup.CategoryLookupClient>(typeof(CategoryLookup.CategoryLookupClient).Name, c => c.Address = inventory);
        builder.Services.AddGrpcClient<RateService.RateServiceClient>(typeof(RateService.RateServiceClient).Name, c => c.Address = inventory);
        builder.Services.AddGrpcClient<StockService.StockServiceClient>(typeof(StockService.StockServiceClient).Name, c => c.Address = inventory);
        builder.Services.AddGrpcClient<BankAccountLookup.BankAccountLookupClient>(typeof(BankAccountLookup.BankAccountLookupClient).Name, c => c.Address = engine);
        builder.Services.AddGrpcClient<OpenItems.OpenItemsClient>(typeof(OpenItems.OpenItemsClient).Name, c => c.Address = engine);

        RegisterUniqueIndexes();

        // Plain type registrations (no factory lambdas): Wolverine's generated handler code constructs these directly.
        var services = builder.Services;
        services.AddScoped<ISalesOrganizationRepository, SalesOrganizationRepository>();
        services.AddScoped<IOrderRepository, OrderRepository>();
        services.AddScoped<IInvoiceRepository, InvoiceRepository>();
        services.AddScoped<ICustomerMoneyRepository, CustomerMoneyRepository>();
        services.AddScoped<ISalesReturnRepository, SalesReturnRepository>();
        services.AddScoped<Nexora.Sales.Application.OldGold.IOldGoldRepository, OldGoldRepository>();

        // C11b (E-C11-4): accounting source events and stock legs for the Reporting reconciliation (gRPC, service token only).
        services.AddScoped<Nexora.BuildingBlocks.Application.Accounting.IAccountingSourceReader, SalesAccountingSourceReader>();

        // C12a (E-C12-2): the reporting feed and the unit of work that publishes the document and order snapshots in each commit.
        services.AddScoped<Nexora.BuildingBlocks.Application.Reporting.IReportingFeedReader, Reporting.SalesReportingFeedReader>();
        services.AddScoped<Nexora.BuildingBlocks.Messaging.Outbox.EfOutboxUnitOfWork<SalesDbContext>>();
        services.AddScoped<Nexora.BuildingBlocks.Application.Abstractions.IUnitOfWork, Reporting.SalesSnapshotUnitOfWork>();
        services.AddScoped<ISalesControlData, SalesControlData>();
        services.AddSingleton<IIsolatedAudit, IsolatedAudit>();
        services.AddScoped<IDocumentSequences, DocumentSequenceStore>();
        services.AddSingleton<IOrganizationDirectory, GrpcOrganizationDirectory>();
        services.AddSingleton<IFinancialYears, GrpcFinancialYears>();
        services.AddSingleton<ISalesSettings, ServiceSalesSettings>();
        services.AddScoped<IPermissionProbe, RequestPermissionProbe>();
        services.AddSingleton<IPartyDirectory, GrpcPartyDirectory>();
        services.AddSingleton<IInventoryCatalogue, GrpcInventoryCatalogue>();
        services.AddSingleton<ITaxResolver, GrpcTaxResolver>();
        services.AddSingleton<IStockReservations, GrpcStockReservations>();
        services.AddSingleton<IBankAccounts, GrpcBankAccounts>();
        services.AddSingleton<IOpenAdvances, GrpcOpenAdvances>();
        services.AddSingleton<ICustomerLedger, GrpcCustomerLedger>();
        services.AddScoped<SalesOrganizationResolver>();
        services.AddScoped<CompanyGuard>();
        services.AddScoped<PricingCore>();
        services.AddScoped<PricePreviewService>();
        services.AddScoped<SalesOrderQueryService>();
        services.AddScoped<SalesOrderService>();
        services.AddScoped<OrderPhotoAnswers>();
        services.AddScoped<SalesOrderAdvanceService>();
        services.AddScoped<SalesOrderCancellationService>();
        services.AddScoped<SalesOrderAnswers>();
        services.AddScoped<SalesInvoicePricing>();
        services.AddScoped<SalesInvoicePosting>();
        services.AddScoped<SalesInvoiceQueryService>();
        services.AddScoped<SalesInvoiceService>();
        services.AddScoped<SalesInvoiceAnswers>();
        services.AddScoped<SalesControls>();
        services.AddScoped<SalesInvoiceControls>();
        services.AddScoped<CustomerMoneyPreparation>();
        services.AddScoped<CustomerMoneyPosting>();
        services.AddScoped<CustomerMoneyQueryService>();
        services.AddScoped<CustomerMoneyService>();
        services.AddScoped<CustomerMoneyAnswers>();
        services.AddScoped<SalesReturnPreparation>();
        services.AddScoped<SalesReturnPosting>();
        services.AddScoped<SalesReturnQueryService>();
        services.AddScoped<SalesReturnService>();
        services.AddScoped<SalesReturnAnswers>();
        services.AddScoped<Nexora.Sales.Application.OldGold.OldGoldPreparation>();
        services.AddScoped<Nexora.Sales.Application.OldGold.OldGoldControls>();
        services.AddScoped<Nexora.Sales.Application.OldGold.OldGoldPosting>();
        services.AddScoped<Nexora.Sales.Application.OldGold.OldGoldQueryService>();
        services.AddScoped<Nexora.Sales.Application.OldGold.OldGoldService>();
        services.AddScoped<Nexora.Sales.Application.OldGold.OldGoldAnswers>();
        services.AddScoped<Nexora.Sales.Application.OldGold.OldGoldReturnPreparation>();
        services.AddScoped<Nexora.Sales.Application.OldGold.OldGoldReturnPosting>();
        services.AddScoped<Nexora.Sales.Application.OldGold.OldGoldReturnQueryService>();
        services.AddScoped<Nexora.Sales.Application.OldGold.OldGoldReturnService>();
        services.AddScoped<Nexora.Sales.Application.OldGold.OldGoldReturnAnswers>();
        return builder;
    }

    private static void RegisterUniqueIndexes()
    {
        UniqueViolations.Register("ux_sales_orders_number", SalesErrors.StatusInvalid, "The order number is already used; please try again.");
        UniqueViolations.Register("ux_sales_orders_draft_ref", SalesErrors.StatusInvalid, "The draft reference is already used; please try again.");
        UniqueViolations.Register("ux_sales_order_rate_locks_purity", SalesErrors.StatusInvalid, "The rate of this karat is already locked for the order.");
        UniqueViolations.Register("ux_sales_order_advances_number", SalesErrors.StatusInvalid, "The advance receipt number is already used; please try again.");
        UniqueViolations.Register("ux_sales_invoices_number", SalesErrors.StatusInvalid, "The invoice number is already used; please try again.");
        UniqueViolations.Register("ux_customer_receipts_number", SalesErrors.StatusInvalid, "The receipt number is already used; please try again.");
        UniqueViolations.Register("ux_customer_refunds_number", SalesErrors.StatusInvalid, "The refund number is already used; please try again.");
        UniqueViolations.Register("ux_sales_returns_number", SalesErrors.StatusInvalid, "The credit note number is already used; please try again.");
        UniqueViolations.Register("ux_sales_return_lines_invoice_line", SalesReturnErrors.LineReturned, "A piece is already on another return of the invoice.");
        UniqueViolations.Register("ux_customer_receipt_allocations_item", Nexora.Sales.Domain.Receipts.CustomerMoneyErrors.ReceiptAllocationInvalid,
            "A document is allocated once per receipt.");
        UniqueViolations.Register("ux_customer_refund_allocations_item", Nexora.Sales.Domain.Receipts.CustomerMoneyErrors.RefundAllocationInvalid,
            "An item is refunded once per refund.");
    }

    private static Uri RequiredUri(string? value, string name) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) ? uri : throw new InvalidOperationException($"'{SalesOptions.SectionName}:{name}' must be configured.");
}
