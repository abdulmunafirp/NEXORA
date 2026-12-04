using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.Contracts.IntegrationEvents.Accounting;
using Nexora.Reporting.Application.Companies;
using Nexora.Reporting.Application.Ledger;
using Nexora.Reporting.Domain.Ledger;

namespace Nexora.Reporting.Application.Projections;

/// <summary>
/// Applies <see cref="LedgerEntriesPostedV1"/> (C2 plan §2.1). One transaction per message holding the company's shared
/// lock: the GL rows not stored yet are inserted and – in the same statement – only those rows are added to the period
/// balances and counters; the processed-event mark and any sync request commit in the same transaction. A redelivered
/// message, a re-chunked journal or a row the rebuild already loaded therefore never counts twice, and the message is
/// acknowledged only after the commit. Ledger events of a company the store does not know yet are stored, not dropped
/// (the company is registered and loaded later; the load merges these rows exactly).
/// </summary>
public static class LedgerEntriesPostedHandler
{
    public const string ConsumerName = "reporting.ledger-entries-posted";

    public static async Task Handle(
        LedgerEntriesPostedV1 posted, IReportingStore store, ILedgerProjectionWriter writer, IProcessedEventStore processed, IUnitOfWork unitOfWork,
        TimeProvider time, CancellationToken cancellationToken)
    {
        if (posted.OrganizationId is not { } companyId || await processed.HasBeenProcessedAsync(posted.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        var company = await store.TrackCompanyAsync(companyId, cancellationToken);
        var journalClass = JournalClasses.Of(posted.JournalType, posted.ReversalOfJournalType);
        var rows = posted.Lines.Select(l => new LedgerRow(
            l.GlEntryId, l.UnitId, l.LedgerAccountId, posted.PeriodId, posted.YearId, posted.JournalId, posted.JournalNumber, posted.JournalType, journalClass,
            posted.JournalDate, l.LineNo, posted.HeaderUnitId, l.PartyId, l.DocumentRef, l.Description, l.BaseDebit, l.BaseCredit, posted.ReversalOfJournalId,
            posted.SourceModule, posted.SourceDocumentType, posted.SourceDocumentId, posted.PostedAt, posted.PostedByUserId,
            posted.Narration, posted.VoucherMode, posted.BankAccountId, posted.CounterBankAccountId, posted.InstrumentNo, posted.InstrumentDate, posted.Payee, posted.PartyId)).ToList();

        // Reference facts the rows point to but the store lacks: stored anyway (ids suffice); the sync worker fills them in.
        if (await store.GetPeriodAsync(posted.PeriodId, cancellationToken) is null)
        {
            company.RequestCalendarSync(time.GetUtcNow());
        }

        if (await store.CountKnownAccountsAsync(rows.Select(r => r.LedgerAccountId).Distinct().ToList(), cancellationToken) < rows.Select(r => r.LedgerAccountId).Distinct().Count())
        {
            company.RequestChartSync(time.GetUtcNow());
        }

        await using var scope = await writer.BeginAsync(companyId, cancellationToken);
        await scope.InsertLinesAsync(companyId, rows, posted.OccurredAt, cancellationToken);
        processed.MarkProcessed(posted.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
    }
}

/// <summary>
/// Applies <see cref="OpenItemChangedV1"/> (C2 plan §2.2): the newest version wins – a duplicate, a delayed retry or an
/// older state arriving late is ignored, whatever the delivery order.
/// </summary>
public static class OpenItemChangedHandler
{
    public const string ConsumerName = "reporting.open-item-changed";

    public static async Task Handle(
        OpenItemChangedV1 changed, IReportingStore store, ILedgerProjectionWriter writer, IProcessedEventStore processed, IUnitOfWork unitOfWork,
        CancellationToken cancellationToken)
    {
        if (changed.OrganizationId is not { } companyId || await processed.HasBeenProcessedAsync(changed.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        await store.TrackCompanyAsync(companyId, cancellationToken);
        await using var scope = await writer.BeginAsync(companyId, cancellationToken);
        await scope.UpsertOpenItemAsync(companyId, OpenItemRow.From(changed), cancellationToken);
        processed.MarkProcessed(changed.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
    }
}

/// <summary>
/// C5 (E-C5-1): applies <see cref="AllocationChangedV1"/> – the newest version wins (1 created, 2 reversed), so duplicates and
/// late deliveries are harmless; held back by a rebuild swap like the other ledger consumers (shared company lock).
/// </summary>
public static class AllocationChangedHandler
{
    public const string ConsumerName = "reporting.allocation-changed";

    public static async Task Handle(
        AllocationChangedV1 changed, IReportingStore store, ILedgerProjectionWriter writer, IProcessedEventStore processed, IUnitOfWork unitOfWork,
        CancellationToken cancellationToken)
    {
        if (changed.OrganizationId is not { } companyId || await processed.HasBeenProcessedAsync(changed.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        await store.TrackCompanyAsync(companyId, cancellationToken);
        await using var scope = await writer.BeginAsync(companyId, cancellationToken);
        await scope.UpsertAllocationAsync(companyId, AllocationRow.From(changed), cancellationToken);
        processed.MarkProcessed(changed.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
    }
}
