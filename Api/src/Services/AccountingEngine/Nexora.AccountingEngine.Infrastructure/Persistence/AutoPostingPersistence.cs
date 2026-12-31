using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.AccountingEngine.Application.AutoPosting;
using Nexora.AccountingEngine.Domain.AutoPosting;
using Nexora.AccountingEngine.Domain.Journals;
using Nexora.AccountingEngine.Domain.Organizations;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.Contracts.Protos.Accounts.V1;

namespace Nexora.AccountingEngine.Infrastructure.Persistence;

/// <summary>Idempotency rows of accounting events (primary key = the event id).</summary>
internal sealed class ProcessedAccountingEventConfiguration : IEntityTypeConfiguration<ProcessedAccountingEvent>
{
    public void Configure(EntityTypeBuilder<ProcessedAccountingEvent> builder)
    {
        builder.ToTable("processed_accounting_events", t => t.HasCheckConstraint("ck_processed_accounting_events_outcome", "outcome IN ('Posted','Exception')"));
        builder.HasKey(p => p.SourceEventId);
        builder.Property(p => p.SourceEventId).ValueGeneratedNever();
        builder.HasOne<AccountingOrganization>().WithMany().HasForeignKey(p => p.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Journal>().WithMany().HasForeignKey(p => p.JournalId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(p => p.EventCode).HasMaxLength(60).IsRequired();
        builder.Property(p => p.SourceModule).HasMaxLength(50).IsRequired();
        builder.Property(p => p.SourceDocumentType).HasMaxLength(50).IsRequired();
        builder.Property(p => p.SourceDocumentId).HasMaxLength(100).IsRequired();
        builder.Property(p => p.Outcome).HasMaxLength(20).IsRequired();
        builder.HasIndex(p => new { p.OrganizationId, p.SourceDocumentId });
    }
}

/// <summary>Posting exceptions: one Open exception per source event (<c>ux_posting_exceptions_open_event</c>).</summary>
internal sealed class PostingExceptionConfiguration : IEntityTypeConfiguration<PostingException>
{
    public void Configure(EntityTypeBuilder<PostingException> builder)
    {
        builder.ToTable("posting_exceptions", t => t.HasCheckConstraint("ck_posting_exceptions_status", "status IN ('Open','Reprocessed','Discarded')"));
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.HasOne<AccountingOrganization>().WithMany().HasForeignKey(e => e.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProcessedAccountingEvent>().WithMany().HasForeignKey(e => e.SourceEventId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Journal>().WithMany().HasForeignKey(e => e.JournalId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(e => e.EventCode).HasMaxLength(60).IsRequired();
        builder.Property(e => e.SourceDocumentId).HasMaxLength(100).IsRequired();
        builder.Property(e => e.Payload).HasColumnType("jsonb").IsRequired();
        builder.Property(e => e.ReasonCode).HasMaxLength(50).IsRequired();
        builder.Property(e => e.Message).HasMaxLength(PostingException.MessageMaxLength).IsRequired();
        builder.Property(e => e.Status).HasMaxLength(20).IsRequired();
        builder.Property(e => e.ResolvedBy).HasMaxLength(100);
        builder.Property(e => e.DiscardReason).HasMaxLength(PostingException.ReasonMaxLength);
        builder.Property(e => e.RowVersion).IsRowVersion();
        builder.HasIndex(e => e.SourceEventId).IsUnique().HasFilter("status = 'Open'").HasDatabaseName("ux_posting_exceptions_open_event");
        builder.HasIndex(e => new { e.OrganizationId, e.Status, e.DocumentDate });
        builder.Property(e => e.CreatedAt).IsRequired();
        builder.Property(e => e.CreatedBy).HasMaxLength(100);
        builder.Property(e => e.ModifiedBy).HasMaxLength(100);
    }
}

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class AutoPostingRepository(AccountingEngineDbContext context) : IAutoPostingRepository
{
    public Task<ProcessedAccountingEvent?> GetProcessedAsync(Guid eventId, CancellationToken cancellationToken) =>
        context.Set<ProcessedAccountingEvent>().FirstOrDefaultAsync(p => p.SourceEventId == eventId, cancellationToken);

    public void Add(ProcessedAccountingEvent processed) => context.Set<ProcessedAccountingEvent>().Add(processed);

    public void Add(PostingException exception) => context.Set<PostingException>().Add(exception);

    public Task<PostingException?> GetOpenForEventAsync(Guid eventId, CancellationToken cancellationToken) =>
        context.Set<PostingException>().IgnoreDataScope().FirstOrDefaultAsync(e => e.SourceEventId == eventId && e.Status == ExceptionStatuses.Open, cancellationToken);

    public Task<PostingException?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.Set<PostingException>().FirstOrDefaultAsync(e => e.OrganizationId == organizationId && e.Id == id, cancellationToken);

    public async Task<IReadOnlyList<PostingException>> GetManyAsync(Guid organizationId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await context.Set<PostingException>().Where(e => e.OrganizationId == organizationId && ids.Contains(e.Id)).ToListAsync(cancellationToken);

    public async Task<PagedResult<PostingException>> SearchAsync(ExceptionSearch search, CancellationToken cancellationToken)
    {
        var query = context.Set<PostingException>().AsNoTracking().Where(e => e.OrganizationId == search.OrganizationId
            && (search.Status == null || e.Status == search.Status) && (search.EventCode == null || e.EventCode == search.EventCode) && (search.Reason == null || e.ReasonCode == search.Reason));
        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderByDescending(e => e.CreatedAt).Skip((search.PageNumber - 1) * search.PageSize).Take(search.PageSize).ToListAsync(cancellationToken);
        return new PagedResult<PostingException>(items, search.PageNumber, search.PageSize, total);
    }

    public Task<int> CountOpenAsync(Guid organizationId, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        context.Set<PostingException>().IgnoreDataScope().CountAsync(e => e.OrganizationId == organizationId && e.Status == ExceptionStatuses.Open && e.DocumentDate >= from && e.DocumentDate <= to, cancellationToken);

    /// <summary>Posted events without a journal, Auto journals without a processed event, several Auto journals per document, stale open exceptions.</summary>
    public async Task<IReadOnlyList<ReconciliationFinding>> ReconcileAsync(Guid? organizationId, DateOnly from, DateOnly to, DateTimeOffset staleBefore, CancellationToken cancellationToken)
    {
        var events = context.Set<ProcessedAccountingEvent>().AsNoTracking().Where(p => (organizationId == null || p.OrganizationId == organizationId) && p.DocumentDate >= from && p.DocumentDate <= to);
        var autos = context.Journals.IgnoreDataScope().AsNoTracking().Where(j => j.JournalType == JournalTypes.Auto && (organizationId == null || j.OrganizationId == organizationId) && j.JournalDate >= from && j.JournalDate <= to);
        var findings = new List<ReconciliationFinding>();
        findings.AddRange((await events.Where(p => p.Outcome == ProcessingOutcomes.Posted && !autos.Any(j => j.Id == p.JournalId)).ToListAsync(cancellationToken))
            .Select(p => new ReconciliationFinding(p.OrganizationId, "posted_without_journal", p.SourceEventId, p.SourceDocumentId, p.JournalId, "The event is marked Posted but its journal is missing.")));
        findings.AddRange((await autos.Where(j => j.SourceEventId != null && !context.Set<ProcessedAccountingEvent>().Any(p => p.SourceEventId == j.SourceEventId)).ToListAsync(cancellationToken))
            .Select(j => new ReconciliationFinding(j.OrganizationId, "journal_without_event", j.SourceEventId, j.SourceDocumentId, j.Id, $"Automatic journal {j.Number} has no processed event.")));
        findings.AddRange((await autos.Where(j => j.Status == JournalStatuses.Posted && j.SourceDocumentId != null).GroupBy(j => new { j.OrganizationId, j.SourceModule, j.SourceDocumentType, j.SourceDocumentId })
            .Where(g => g.Count() > 1).Select(g => new { g.Key.OrganizationId, g.Key.SourceDocumentId, Count = g.Count() }).ToListAsync(cancellationToken))
            .Select(g => new ReconciliationFinding(g.OrganizationId, "duplicate_document", null, g.SourceDocumentId, null, $"{g.Count} posted automatic journals for one source document.")));
        findings.AddRange((await context.Set<PostingException>().IgnoreDataScope().AsNoTracking().Where(e => (organizationId == null || e.OrganizationId == organizationId) && e.Status == ExceptionStatuses.Open && e.CreatedAt < staleBefore)
            .ToListAsync(cancellationToken)).Select(e => new ReconciliationFinding(e.OrganizationId, "stale_exception", e.SourceEventId, e.SourceDocumentId, null, $"Exception {e.ReasonCode} has been open since {e.CreatedAt:yyyy-MM-dd HH:mm}.")));
        return findings;
    }
}

/// <summary><c>MappingResolver.Resolve</c> through gRPC: the user's token in a request, the Engine's service token in consumers (P2B-Q17).</summary>
public sealed class GrpcEventMappingResolver(IHttpContextAccessor accessor, IOptions<AccountingEngineOptions> options, ConsumerScope consumerScope)
    : RequestGrpcCaller(accessor, options, consumerScope), IEventMappingResolver
{
    public async Task<EventResolution> ResolveAsync(AccountingEventPayload payload, CancellationToken cancellationToken)
    {
        var request = new ResolveRequest
        {
            OrganizationId = payload.OrganizationId.ToString(), EventCode = payload.EventCode, BranchId = payload.Document.OrganizationUnitId.ToString(),
            PartyCategory = string.Empty, PaymentMethod = payload.Document.PaymentMethod ?? string.Empty,
        };
        request.Components.AddRange(payload.Amounts().Select(c => new EventAmount { Code = c.Component, Amount = c.Amount.ToString(CultureInfo.InvariantCulture), ItemCategory = c.ItemCategory ?? string.Empty }));
        var reply = await CallAsync<MappingResolver.MappingResolverClient, ResolveReply>("The accounting event mapping", (c, h, d) => c.ResolveAsync(request, h, d, cancellationToken).ResponseAsync);
        var lines = reply.Lines.Select(l => new ResolvedEventLine(l.Component, l.Side, decimal.Parse(l.Amount, CultureInfo.InvariantCulture), l.AccountSource,
            Guid.TryParse(l.LedgerAccountId, out var account) ? account : null, string.IsNullOrEmpty(l.AccountRole) ? null : l.AccountRole, l.AccountActive, l.AccountPostingAllowed,
            string.IsNullOrEmpty(l.ControlKind) ? null : l.ControlKind, string.IsNullOrEmpty(l.ItemCategory) ? null : l.ItemCategory)).ToList();
        return new EventResolution(reply.EventKnown, lines, string.IsNullOrEmpty(reply.Problem) ? null : reply.Problem, string.IsNullOrEmpty(reply.Message) ? null : reply.Message);
    }
}

/// <summary>The reconciliation job (AccountingEventMapping.md §1.6): logs the differences of all companies at <c>Posting:ReconciliationIntervalMinutes</c>.</summary>
public sealed partial class PostingReconciliationJob(IServiceScopeFactory scopes, IOptions<AutoPostingOptions> options, TimeProvider timeProvider, ILogger<PostingReconciliationJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var minutes = options.Value.ReconciliationIntervalMinutes;
        if (minutes <= 0)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(minutes), timeProvider);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            await RunOnceAsync(stoppingToken);
        }
    }

    private async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            using var system = scope.ServiceProvider.GetRequiredService<IDataScope>().IgnoreDataScope("posting reconciliation job: every company");
            var now = timeProvider.GetUtcNow();
            var today = DateOnly.FromDateTime(now.UtcDateTime);
            var findings = await scope.ServiceProvider.GetRequiredService<IAutoPostingRepository>().ReconcileAsync(null, today.AddDays(-30), today, now.AddHours(-options.Value.ExceptionAgeWarningHours), cancellationToken);
            foreach (var f in findings)
            {
                LogFinding(logger, f.OrganizationId, f.Kind, f.SourceDocumentId ?? string.Empty, f.Message);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogFailed(logger, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Posting reconciliation: {Kind} in company {OrganizationId} (document {DocumentId}): {Message}")]
    private static partial void LogFinding(ILogger logger, Guid organizationId, string kind, string documentId, string message);

    [LoggerMessage(Level = LogLevel.Error, Message = "The posting reconciliation job failed.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
