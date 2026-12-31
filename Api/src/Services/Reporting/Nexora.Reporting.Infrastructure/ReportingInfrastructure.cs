using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Nexora.BuildingBlocks.Infrastructure;
using Nexora.BuildingBlocks.Messaging;
using Nexora.Contracts.Protos.Accounts.V1;
using Nexora.Contracts.Protos.Inventory.V1;
using Nexora.Contracts.Protos.Operations.V1;
using Nexora.Contracts.Protos.Purchasing.V1;
using Nexora.Contracts.Protos.UserAdmin.V1;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.BuildingBlocks.Infrastructure.Settings;
using Nexora.BuildingBlocks.Infrastructure.Users;
using Nexora.Reporting.Application.Companies;
using Nexora.Reporting.Application.Ledger;
using Nexora.Reporting.Application.Operational;
using Nexora.Reporting.Application.OperationalData;
using Nexora.Reporting.Application.Projections;
using Nexora.Reporting.Application.Runs;
using Nexora.Reporting.Application.Sync;
using Nexora.Reporting.Infrastructure.Persistence;
using Nexora.Reporting.Infrastructure.Projections;
using Nexora.Reporting.Infrastructure.Sync;

namespace Nexora.Reporting.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Registers the reporting store (migrations at startup), Redis (permission cache), the gRPC clients of User
    /// Administration, Accounting Configuration and the Accounting Engine, and the company sync worker. Call before
    /// <c>AddNexoraMessaging</c>.
    /// </summary>
    /// <summary>
    /// Q4: <c>Reporting:Testing:RebuildPauseSeconds</c> is a Development-only test seam (Sample harness pattern). Any other
    /// environment refuses to start when it is set – called first in <c>Program</c>, before anything else is configured.
    /// </summary>
    public static IHostApplicationBuilder EnsureReportingTestSeamsAllowed(this IHostApplicationBuilder builder)
    {
        var testing = builder.Configuration.GetSection($"{ReportingOptions.SectionName}:Testing").Get<ReportingTestingOptions>() ?? new ReportingTestingOptions();
        if (testing.RebuildPauseSeconds != 0 && !builder.Environment.IsDevelopment())
        {
            throw new InvalidOperationException("Reporting:Testing:RebuildPauseSeconds is a Development-only test setting and must be 0 outside the Development environment.");
        }

        if (testing.RebuildPauseSeconds is < 0 or > 600)
        {
            throw new InvalidOperationException("Reporting:Testing:RebuildPauseSeconds must be between 0 and 600.");
        }

        if (testing.RebuildHoldSeconds is < 1 or > 600)
        {
            throw new InvalidOperationException("Reporting:Testing:RebuildHoldSeconds must be between 1 and 600.");
        }

        // C2 follow-up X13: same rule for the re-read pause.
        if (testing.SyncPauseSeconds != 0 && !builder.Environment.IsDevelopment())
        {
            throw new InvalidOperationException("Reporting:Testing:SyncPauseSeconds is a Development-only test setting and must be 0 outside the Development environment.");
        }

        if (testing.SyncPauseSeconds is < 0 or > 600)
        {
            throw new InvalidOperationException("Reporting:Testing:SyncPauseSeconds must be between 0 and 600.");
        }

        // C12a (E-C12-11): same rule for the operational load pause.
        if (testing.OperationalLoadPauseSeconds != 0 && !builder.Environment.IsDevelopment())
        {
            throw new InvalidOperationException("Reporting:Testing:OperationalLoadPauseSeconds is a Development-only test setting and must be 0 outside the Development environment.");
        }

        if (testing.OperationalLoadPauseSeconds is < 0 or > 600)
        {
            throw new InvalidOperationException("Reporting:Testing:OperationalLoadPauseSeconds must be between 0 and 600.");
        }

        return builder;
    }

    public static IHostApplicationBuilder AddReportingInfrastructure(this IHostApplicationBuilder builder)
    {
        builder.EnsureReportingTestSeamsAllowed();
        builder.AddNexoraDbContext<ReportingDbContext>();
        builder.AddNexoraRedisCache();
        builder.AddNexoraSettingsProvider();
        builder.AddNexoraUserNames();
        UniqueViolations.Register("ux_rebuild_runs_running", ReportingRunErrors.RebuildRunning, "A rebuild of this company's reporting data is already running.");
        UniqueViolations.Register("ux_reconciliation_runs_running", ReportingRunErrors.ReconciliationRunning, "A reconciliation of this company is already running.");
        UniqueViolations.Register("ux_operational_reconciliation_runs_running", OperationalErrors.Running, "An operational reconciliation of this company is already running.");

        var section = builder.Configuration.GetSection(ReportingOptions.SectionName);
        builder.Services.AddOptions<ReportingOptions>().Bind(section)
            .Validate(o => o.CallTimeoutSeconds is >= 1 and <= 120 && o.SyncIntervalSeconds is >= 1 and <= 3600 && o.LoadRetrySeconds is >= 1 and <= 3600 && o.FeedPageSize is >= 1 and <= 5000
                           && o.RunPollSeconds is >= 1 and <= 600 && o.ReconciliationIntervalMinutes is >= 1 and <= 10080 && o.ReconciliationGraceSeconds is >= 0 and <= 3600
                           && o.ReconciliationMaxDifferences is >= 1 and <= 10000 && o.RunRetentionDays is >= 1 and <= 3650 && o.FreshnessProbeSeconds is >= 1 and <= 3600 && o.InteractiveMaxRows is >= 1 and <= 100000
                           && o.ScheduledReconciliationsPerPass is >= 1 and <= 100,
                "Reporting: CallTimeoutSeconds 1-120, SyncIntervalSeconds 1-3600, LoadRetrySeconds 1-3600, FeedPageSize 1-5000, RunPollSeconds 1-600, ReconciliationIntervalMinutes 1-10080, ReconciliationGraceSeconds 0-3600, ReconciliationMaxDifferences 1-10000, RunRetentionDays 1-3650, FreshnessProbeSeconds 1-3600, InteractiveMaxRows 1-100000, ScheduledReconciliationsPerPass 1-100.")
            .ValidateOnStart();
        var settings = section.Get<ReportingOptions>();
        var accountingConfig = RequiredUri(settings?.AccountingConfigAddress, nameof(ReportingOptions.AccountingConfigAddress));
        builder.Services.AddGrpcClient<OrganizationService.OrganizationServiceClient>(c => c.Address = RequiredUri(settings?.OrganizationServiceAddress, nameof(ReportingOptions.OrganizationServiceAddress)));
        builder.Services.AddGrpcClient<AccountLookup.AccountLookupClient>(c => c.Address = accountingConfig);
        builder.Services.AddGrpcClient<PeriodService.PeriodServiceClient>(c => c.Address = accountingConfig);
        builder.Services.AddGrpcClient<MappingResolver.MappingResolverClient>(c => c.Address = accountingConfig);
        // Balances of a large company exceed gRPC's 4 MB default answer size; pages are bounded by FeedPageSize.
        builder.Services.AddGrpcClient<LedgerFeed.LedgerFeedClient>(c => c.Address = RequiredUri(settings?.EngineAddress, nameof(ReportingOptions.EngineAddress)))
            .ConfigureChannel(o => o.MaxReceiveMessageSize = 64 * 1024 * 1024);

        builder.AddOperationalReconciliation(settings);
        builder.AddOperationalProjections(settings, accountingConfig);

        // Plain type registrations (no factory lambdas): Wolverine's generated handler code constructs these directly.
        builder.Services.AddScoped<IReportingStore, ReportingStore>();
        builder.Services.AddScoped<IOrganizationDirectory, GrpcOrganizationDirectory>();
        builder.Services.AddScoped<IOrganizationSource, GrpcServiceOrganizationSource>();
        builder.Services.AddScoped<ReportingCompanyGuard>();

        // C3 financial reports: snapshot session (D1), scope-enforcing SQL (D2), gate and builders.
        builder.Services.AddScoped<Application.Reports.IReportSessionFactory, Reports.ReportSessionFactory>();
        builder.Services.AddScoped<Application.Reports.IReportReader, Reports.SqlReportReader>();
        builder.Services.AddScoped<Application.Reports.ReportGate>();
        builder.Services.AddScoped<Application.Reports.LedgerReportBuilder>();
        builder.Services.AddScoped<Application.Layouts.ILayoutStore, LayoutStore>();
        builder.Services.AddScoped<Application.Layouts.IStatementStandardSettings, StatementStandardSettings>();
        builder.Services.AddScoped<Application.Layouts.LayoutWorkspace>();
        builder.Services.AddScoped<Application.Reports.StatementLayouts>();

        // C5: register and sub-ledger reports.
        builder.Services.AddScoped<Application.Reports.ISubledgerReader, Reports.SqlSubledgerReader>();
        builder.Services.AddScoped<Application.Reports.IAgeingSettings, Reports.AgeingSettingsProvider>();
        builder.Services.AddScoped<Application.Reports.SubledgerWorkspace>();
        builder.Services.AddOptions<Application.Reports.DashboardOptions>().Bind(builder.Configuration.GetSection(Application.Reports.DashboardOptions.SectionName))
            .Validate(o => o.IsValid(), $"'{Application.Reports.DashboardOptions.SectionName}' has invalid limits.").ValidateOnStart();
        builder.Services.AddScoped<Application.Reports.DashboardWorkspace>();

        // C6: export / print requests of the report viewer.
        builder.Services.AddScoped<Application.Reports.IReportExportSettings, Reports.ReportExportSettings>();
        builder.Services.AddScoped<Application.Reports.IReportFormReader, Reports.ReportFormReader>();
        builder.Services.AddScoped<ReferenceProjector>();

        // C2: ledger consumers, runs (rebuild / reconciliation), status.
        builder.Services.AddScoped<ILedgerProjectionWriter, LedgerProjectionWriter>();
        builder.Services.AddScoped<IProjectionRunStore, ProjectionRunStore>();
        builder.Services.AddScoped<IFreshnessSettings, RequestFreshnessSettings>();
        builder.Services.AddScoped<RunRequestRules>();

        // Workers (their own scopes; never used by message handlers).
        builder.Services.AddScoped<IAccountingSource, GrpcAccountingSource>();
        builder.Services.AddScoped<CompanySynchronizer>();
        builder.Services.AddScoped<RebuildRunner>();
        builder.Services.AddSingleton<IRebuildTestHold, RebuildTestHold>();
        builder.Services.AddScoped<ReconciliationRunner>();
        builder.Services.AddHostedService<CompanySyncWorker>();
        builder.Services.AddHostedService<ProjectionRunWorker>();
        builder.Services.AddHostedService<FreshnessWorker>();

        // C3 G2: standard statement layouts from the seed files (Reporting:LayoutFiles).
        builder.Services.AddScoped<Layouts.LayoutSeeder>();
        builder.Services.AddHostedService<Layouts.LayoutSeedLoader>();
        return builder;
    }

    /// <summary>
    /// C11b operational reconciliation (OperationalAccountingEvents.md §3.4, §4.3): options validated at start-up, named
    /// <c>AccountingSourceLedger</c> clients of Sales / Purchasing / Inventory plus <c>StockValuation</c> and <c>JobWorkLedger</c> for
    /// the configured addresses (a missing address fails a run as unavailable, so a deployment without them still starts).
    /// </summary>
    private static void AddOperationalReconciliation(this IHostApplicationBuilder builder, ReportingOptions? settings)
    {
        builder.Services.AddOptions<OperationalReconciliationOptions>().Bind(builder.Configuration.GetSection(OperationalReconciliationOptions.SectionName))
            .Validate(o => o.IsValid(), OperationalReconciliationOptions.ValidationMessage).ValidateOnStart();
        foreach (var (module, address) in new[] { (SourceModules.Sales, settings?.SalesAddress), (SourceModules.Purchasing, settings?.PurchasingAddress), (SourceModules.Inventory, settings?.InventoryAddress) })
        {
            if (!Uri.TryCreate(address, UriKind.Absolute, out var uri))
            {
                continue;
            }

            builder.Services.AddGrpcClient<AccountingSourceLedger.AccountingSourceLedgerClient>(GrpcOperationalSources.ClientName(module), c => c.Address = uri)
                .ConfigureChannel(o => o.MaxReceiveMessageSize = 64 * 1024 * 1024);
            if (module == SourceModules.Inventory)
            {
                builder.Services.AddGrpcClient<StockValuation.StockValuationClient>("stock-valuation", c => c.Address = uri);
            }

            if (module == SourceModules.Purchasing)
            {
                builder.Services.AddGrpcClient<JobWorkLedger.JobWorkLedgerClient>("job-work-ledger", c => c.Address = uri).ConfigureChannel(o => o.MaxReceiveMessageSize = 64 * 1024 * 1024);
            }

            if (module == SourceModules.Sales)
            {
                builder.Services.AddGrpcClient<Nexora.Contracts.Protos.Sales.V1.CustomerMetalLedger.CustomerMetalLedgerClient>("customer-metal-ledger", c => c.Address = uri);
            }
        }

        builder.Services.AddScoped<IOperationalSources, GrpcOperationalSources>();
        builder.Services.AddScoped<IOperationalRunStore, OperationalRunStore>();
        builder.Services.AddScoped<OperationalCompanyRules>();
        builder.Services.AddScoped<OperationalPassReader>();
        builder.Services.AddScoped<OperationalReconciliationRunner>();
    }

    /// <summary>
    /// C12a operational projections (OperationalReports.md §1, E-C12-5): options validated at start-up, the owners' <c>ReportingFeed</c> clients
    /// for the configured addresses (named <c>reporting-feed-sales</c> / <c>reporting-feed-purchasing</c>; a missing address fails a load as
    /// unavailable), <c>TaxService</c> for the tax-region names, the writer, loader and the report SQL.
    /// </summary>
    private static void AddOperationalProjections(this IHostApplicationBuilder builder, ReportingOptions? settings, Uri accountingConfig)
    {
        builder.Services.AddOptions<OperationalProjectionOptions>().Bind(builder.Configuration.GetSection(OperationalProjectionOptions.SectionName))
            .Validate(o => o.IsValid(), OperationalProjectionOptions.ValidationMessage).ValidateOnStart();
        UniqueViolations.Register("ux_rebuild_runs_operational_running", ReportingRunErrors.RebuildRunning, "A load or rebuild of this company's operational data is already running.");
        foreach (var (owner, address) in new[] { ("Sales", settings?.SalesAddress), ("Purchasing", settings?.PurchasingAddress), ("Inventory", settings?.InventoryAddress) })
        {
            if (Uri.TryCreate(address, UriKind.Absolute, out var uri))
            {
                builder.Services.AddGrpcClient<ReportingFeed.ReportingFeedClient>(GrpcOperationalFeeds.ClientName(owner), c => c.Address = uri)
                    .ConfigureChannel(o => o.MaxReceiveMessageSize = 64 * 1024 * 1024);
            }
        }

        builder.Services.AddGrpcClient<TaxService.TaxServiceClient>(c => c.Address = accountingConfig);
        builder.Services.AddScoped<IOperationalFeeds, GrpcOperationalFeeds>();
        builder.Services.AddScoped<IOperationalProjectionWriter, OperationalProjectionWriter>();
        builder.Services.AddScoped<OperationalLoader>();
        builder.Services.AddScoped<Application.Reports.IOperationalReportReader, Reports.SqlOperationalReportReader>();
        builder.Services.AddScoped<Application.Reports.OperationalReportGate>();
    }

    private static Uri RequiredUri(string? value, string name) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) ? uri : throw new InvalidOperationException($"'{ReportingOptions.SectionName}:{name}' must be configured.");
}
