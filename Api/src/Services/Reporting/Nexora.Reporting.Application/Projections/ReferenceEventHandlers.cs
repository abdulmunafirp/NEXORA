using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.Contracts.IntegrationEvents;
using Nexora.Contracts.IntegrationEvents.Accounting;
using Nexora.Contracts.IntegrationEvents.Organizations;
using Nexora.Reporting.Application.Companies;
using Nexora.Reporting.Domain.Reference;

namespace Nexora.Reporting.Application.Projections;

/// <summary>
/// Shared frame of the reference consumers (ReportingProjections.md §1.1): a message already handled by this consumer is
/// skipped (processed-event store, next to Wolverine's inbox); every row change keeps the newest facts
/// (<see cref="ProjectionRow"/>); missing facts become a sync request on the company, served by the sync worker. Handlers
/// never call other services, so a redelivery, a retry or an out-of-order message can never double-count or overwrite newer data.
/// </summary>
/// <remarks>
/// Public on purpose: Wolverine's generated handler code cannot reference internal types.
/// C2 follow-up X13 (Fix B): an event rejected as outdated by a row (its time older than the row's last applied change)
/// requests the matching re-read (chart, calendar or parties). Event times come from the source service's clock, re-read
/// stamps from Reporting's clock, so "older" does not prove the row already holds the event's facts; the re-read returns
/// the source's current state and the row converges. Organisation events have no re-read: an outdated organisation event
/// is skipped as before (organisations are also read on demand when unknown).
/// </remarks>
public sealed class ReferenceProjector(IReportingStore store, IProcessedEventStore processed, IUnitOfWork unitOfWork, TimeProvider time, ILogger<ReferenceProjector> logger)
{
    public IReportingStore Store => store;

    public DateTimeOffset Now => time.GetUtcNow();

    /// <summary>Runs <paramref name="apply"/> once per event and consumer, then commits.</summary>
    public async Task RunAsync(IIntegrationEvent message, string consumer, Func<Task> apply, CancellationToken cancellationToken)
    {
        if (await processed.HasBeenProcessedAsync(message.EventId, consumer, cancellationToken))
        {
            return;
        }

        await apply();
        processed.MarkProcessed(message.EventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Runs <paramref name="apply"/> for the company the accounting event belongs to (its <c>OrganizationId</c>); the company
    /// row is created on first sight, which makes the sync worker load it. An event without a company is logged and skipped.
    /// </summary>
    /// <remarks>
    /// X13 Plan 2: the company row is locked first (<see cref="IReportingStore.LockCompanyForEventAsync"/>), then reference rows
    /// are changed – the sync worker's lock order (company row, then reference rows) – so an event and a running re-read can
    /// never deadlock. Events of one company are applied one after another; companies stay parallel.
    /// </remarks>
    public async Task RunForCompanyAsync(IIntegrationEvent message, string consumer, Func<Guid, Task> apply, CancellationToken cancellationToken)
    {
        if (message.OrganizationId is not { } companyId)
        {
            await RunAsync(message, consumer, () =>
            {
                LogNoCompany(logger, message.GetType().Name, message.EventId);
                return Task.CompletedTask;
            }, cancellationToken);
            return;
        }

        if (await processed.HasBeenProcessedAsync(message.EventId, consumer, cancellationToken))
        {
            return;
        }

        await using var scope = await store.LockCompanyForEventAsync(companyId, cancellationToken);
        await apply(companyId);
        processed.MarkProcessed(message.EventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await scope.CompleteAsync(cancellationToken);
    }

    /// <summary>
    /// X13 Plan 3: runs an organisation event. The unit's company (itself or its nearest financial-entity ancestor with a
    /// reporting row) is locked first – the sync worker's order – and when <paramref name="apply"/> returns false (event
    /// rejected as outdated by a row, or a new unit whose path is unknown), that company's organisation re-read is requested. A unit without a known company is
    /// applied without a lock (no company row to wait for), as before.
    /// </summary>
    public async Task RunForOrganizationAsync(IIntegrationEvent message, string consumer, Guid unitId, Func<Task<bool>> apply, CancellationToken cancellationToken)
    {
        if (await processed.HasBeenProcessedAsync(message.EventId, consumer, cancellationToken))
        {
            return;
        }

        var companyId = await store.FindCompanyOfUnitAsync(unitId, cancellationToken);
        ICompanyLockScope? scope = companyId is { } locked ? await store.LockCompanyForEventAsync(locked, cancellationToken) : null;
        try
        {
            if (!await apply() && companyId is { } company)
            {
                (await store.TrackCompanyAsync(company, cancellationToken)).RequestOrganizationSync(Now);
            }

            processed.MarkProcessed(message.EventId, consumer);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            if (scope is not null)
            {
                await scope.CompleteAsync(cancellationToken);
            }
        }
        finally
        {
            if (scope is not null)
            {
                await scope.DisposeAsync();
            }
        }
    }

    /// <summary>Records a chart re-read for the company (served by the sync worker).</summary>
    public async Task RequestChartSyncAsync(Guid companyId, CancellationToken cancellationToken) =>
        (await store.TrackCompanyAsync(companyId, cancellationToken)).RequestChartSync(Now);

    public async Task RequestCalendarSyncAsync(Guid companyId, CancellationToken cancellationToken) =>
        (await store.TrackCompanyAsync(companyId, cancellationToken)).RequestCalendarSync(Now);

    public async Task RequestPartySyncAsync(Guid companyId, CancellationToken cancellationToken) =>
        (await store.TrackCompanyAsync(companyId, cancellationToken)).RequestPartySync(Now);

    private static void LogNoCompany(ILogger logger, string type, Guid eventId) =>
        logger.LogWarning("{EventType} {EventId} has no organisation id; the reporting store skipped it.", type, eventId);
}

// ---- Organisations (User Administration) --------------------------------------------------------------------------------

public static class OrganizationCreatedHandler
{
    public const string ConsumerName = "reporting.organization-created";

    public static Task Handle(OrganizationCreatedV1 created, ReferenceProjector consumer, CancellationToken cancellationToken) =>
        consumer.RunForOrganizationAsync(created, ConsumerName, created.ParentId ?? created.UnitId, async () =>
        {
            var path = created.ParentId is { } parentId
                ? (await consumer.Store.GetOrganizationAsync(parentId, cancellationToken))?.ChildPath(created.UnitId)
                : $"/{created.UnitId}/";
            var facts = new OrganizationFacts(created.UnitId, created.ParentId, created.TypeCode, created.Code, created.Name, created.IsFinancialEntity, created.BaseCurrencyCode, path, Active: true);
            if (await consumer.Store.GetOrganizationAsync(created.UnitId, cancellationToken) is { } known)
            {
                return known.Apply(facts, created.OccurredAt) && path is not null;
            }

            consumer.Store.Add(ReportingOrganization.From(facts, created.OccurredAt));

            // X13 Plan 3: without the parent's path the unit has none – the company's organisation re-read fills it.
            return path is not null;
        }, cancellationToken);
}

public static class OrganizationUpdatedHandler
{
    public const string ConsumerName = "reporting.organization-updated";

    /// <summary>Unknown units are skipped: they are read on demand at their first request.</summary>
    public static Task Handle(OrganizationUpdatedV1 updated, ReferenceProjector consumer, CancellationToken cancellationToken) =>
        consumer.RunForOrganizationAsync(updated, ConsumerName, updated.UnitId, async () =>
            (await consumer.Store.GetOrganizationAsync(updated.UnitId, cancellationToken))?.ApplyDetails(updated.Code, updated.Name, updated.BaseCurrencyCode, updated.OccurredAt) ?? true,
            cancellationToken);
}

public static class OrganizationStatusChangedHandler
{
    public const string ConsumerName = "reporting.organization-status";

    public static Task Handle(OrganizationStatusChangedV1 changed, ReferenceProjector consumer, CancellationToken cancellationToken) =>
        consumer.RunForOrganizationAsync(changed, ConsumerName, changed.UnitId, async () =>
            (await consumer.Store.GetOrganizationAsync(changed.UnitId, cancellationToken))?.ApplyStatus(changed.Status == OrganizationStatusValues.Active, changed.OccurredAt) ?? true,
            cancellationToken);
}

// ---- Chart (Accounting Configuration) -----------------------------------------------------------------------------------

public static class AccountGroupChangedHandler
{
    public const string ConsumerName = "reporting.account-group-changed";

    /// <summary>The event has no path / depth: the group is stored with what it carries and a chart re-read fills the rest.</summary>
    public static Task Handle(AccountGroupChangedV1 changed, ReferenceProjector consumer, CancellationToken cancellationToken) =>
        consumer.RunForCompanyAsync(changed, ConsumerName, async companyId =>
        {
            var facts = new GroupFacts(changed.GroupId, companyId, changed.ParentId, changed.Code, changed.Name, changed.AccountTypeCode, Path: null, Depth: null, changed.Active);
            var applied = true;
            if (await consumer.Store.GetGroupAsync(changed.GroupId, cancellationToken) is { } known)
            {
                applied = known.Apply(facts, changed.OccurredAt);
            }
            else
            {
                consumer.Store.Add(ReportingAccountGroup.From(facts, changed.OccurredAt));
            }

            if (!applied || changed.Change != AccountGroupChanges.StatusChanged)
            {
                await consumer.RequestChartSyncAsync(companyId, cancellationToken);
            }
        }, cancellationToken);
}

public static class LedgerAccountCreatedHandler
{
    public const string ConsumerName = "reporting.ledger-account-created";

    /// <summary>The event lacks the contra flag and the Phase 2B flags: stored now, completed by a chart re-read.</summary>
    public static Task Handle(LedgerAccountCreatedV1 created, ReferenceProjector consumer, CancellationToken cancellationToken) =>
        consumer.RunForCompanyAsync(created, ConsumerName, async companyId =>
        {
            var facts = new AccountFacts(created.AccountId, companyId, created.GroupId, created.Code, created.Name, created.AccountTypeCode, created.NormalBalance,
                created.StatementClassificationCode, created.CashFlowCategory, created.ControlKind, IsContra: false, created.IsPostingAllowed,
                IsOpeningDifference: false, IsRetainedEarnings: false, Active: true);
            if (await consumer.Store.GetAccountAsync(created.AccountId, cancellationToken) is { } known)
            {
                known.Apply(facts, created.OccurredAt);
            }
            else
            {
                consumer.Store.Add(ReportingAccount.From(facts, created.OccurredAt));
            }

            await consumer.RequestChartSyncAsync(companyId, cancellationToken);
        }, cancellationToken);
}

public static class LedgerAccountUpdatedHandler
{
    public const string ConsumerName = "reporting.ledger-account-updated";

    /// <summary>Fields the event carries or the store does not project.</summary>
    private static readonly HashSet<string> NameFields = new(StringComparer.OrdinalIgnoreCase) { "code", "name", "description" };

    /// <summary>Code and name come with the event; any other changed field (classification, flags, group …) triggers a chart re-read.</summary>
    public static Task Handle(LedgerAccountUpdatedV1 updated, ReferenceProjector consumer, CancellationToken cancellationToken) =>
        consumer.RunForCompanyAsync(updated, ConsumerName, async companyId =>
        {
            var known = await consumer.Store.GetAccountAsync(updated.AccountId, cancellationToken);
            var applied = known?.ApplyNames(updated.Code, updated.Name, updated.OccurredAt) ?? false;
            if (!applied || updated.ChangedFields.Any(f => !NameFields.Contains(f)))
            {
                await consumer.RequestChartSyncAsync(companyId, cancellationToken);
            }
        }, cancellationToken);
}

public static class LedgerAccountStatusChangedHandler
{
    public const string ConsumerName = "reporting.ledger-account-status";

    public static Task Handle(LedgerAccountStatusChangedV1 changed, ReferenceProjector consumer, CancellationToken cancellationToken) =>
        consumer.RunForCompanyAsync(changed, ConsumerName, async companyId =>
        {
            if (await consumer.Store.GetAccountAsync(changed.AccountId, cancellationToken) is not { } known
                || !known.ApplyStatus(changed.Status == "Active", changed.OccurredAt))
            {
                await consumer.RequestChartSyncAsync(companyId, cancellationToken);
            }
        }, cancellationToken);
}

// ---- Calendar (Accounting Configuration) --------------------------------------------------------------------------------

public static class FinancialYearCreatedHandler
{
    public const string ConsumerName = "reporting.financial-year-created";

    /// <summary>The year's periods are created with it: a calendar re-read loads them with their names.</summary>
    public static Task Handle(FinancialYearCreatedV1 created, ReferenceProjector consumer, CancellationToken cancellationToken) =>
        consumer.RunForCompanyAsync(created, ConsumerName, async companyId =>
        {
            var facts = new YearFacts(created.YearId, companyId, created.Code, created.StartDate, created.EndDate, Status: null);
            if (await consumer.Store.GetYearAsync(created.YearId, cancellationToken) is { } known)
            {
                known.Apply(facts, created.OccurredAt);
            }
            else
            {
                consumer.Store.Add(ReportingYear.From(facts, created.OccurredAt));
            }

            await consumer.RequestCalendarSyncAsync(companyId, cancellationToken);
        }, cancellationToken);
}

public static class FinancialYearStatusChangedHandler
{
    public const string ConsumerName = "reporting.financial-year-status";

    public static Task Handle(FinancialYearStatusChangedV1 changed, ReferenceProjector consumer, CancellationToken cancellationToken) =>
        consumer.RunForCompanyAsync(changed, ConsumerName, async companyId =>
        {
            if (await consumer.Store.GetYearAsync(changed.YearId, cancellationToken) is not { } known
                || !known.ApplyStatus(changed.ToStatus, changed.OccurredAt))
            {
                await consumer.RequestCalendarSyncAsync(companyId, cancellationToken);
            }
        }, cancellationToken);
}

public static class FinancialPeriodStatusChangedHandler
{
    public const string ConsumerName = "reporting.financial-period-status";

    /// <summary>The period is upserted (its name is kept or filled by the calendar re-read when it is new).</summary>
    public static Task Handle(FinancialPeriodStatusChangedV1 changed, ReferenceProjector consumer, CancellationToken cancellationToken) =>
        consumer.RunForCompanyAsync(changed, ConsumerName, async companyId =>
        {
            var facts = new PeriodFacts(changed.PeriodId, companyId, changed.YearId, changed.Number, Name: null, changed.StartDate, changed.EndDate, changed.ToStatus);
            if (await consumer.Store.GetPeriodAsync(changed.PeriodId, cancellationToken) is { } known)
            {
                if (!known.Apply(facts, changed.OccurredAt))
                {
                    await consumer.RequestCalendarSyncAsync(companyId, cancellationToken);
                }
            }
            else
            {
                consumer.Store.Add(ReportingPeriod.From(facts, changed.OccurredAt));
                await consumer.RequestCalendarSyncAsync(companyId, cancellationToken);
            }
        }, cancellationToken);
}

// ---- Parties (Accounting Engine) ----------------------------------------------------------------------------------------

public static class PartyCreatedHandler
{
    public const string ConsumerName = "reporting.party-created";

    public static Task Handle(PartyCreatedV1 created, ReferenceProjector consumer, CancellationToken cancellationToken) =>
        consumer.RunForCompanyAsync(created, ConsumerName, async companyId =>
        {
            var facts = new PartyFacts(created.PartyId, companyId, created.PartyType, created.Code, created.Name, created.Category, Active: true);
            if (await consumer.Store.GetPartyAsync(created.PartyId, cancellationToken) is { } known)
            {
                if (!known.Apply(facts, created.OccurredAt))
                {
                    await consumer.RequestPartySyncAsync(companyId, cancellationToken);
                }
            }
            else
            {
                consumer.Store.Add(ReportingParty.From(facts, created.OccurredAt));
            }
        }, cancellationToken);
}

public static class PartyUpdatedHandler
{
    public const string ConsumerName = "reporting.party-updated";

    /// <summary>Projected party fields the event does not carry (contact details and tax id are not projected).</summary>
    private static readonly HashSet<string> SyncFields = new(StringComparer.OrdinalIgnoreCase) { "partyType", "category" };

    /// <summary>Code and name come with the event; a changed type or category triggers a parties re-read.</summary>
    public static Task Handle(PartyUpdatedV1 updated, ReferenceProjector consumer, CancellationToken cancellationToken) =>
        consumer.RunForCompanyAsync(updated, ConsumerName, async companyId =>
        {
            var known = await consumer.Store.GetPartyAsync(updated.PartyId, cancellationToken);
            var applied = known?.ApplyNames(updated.Code, updated.Name, updated.OccurredAt) ?? false;
            if (!applied || updated.ChangedFields.Any(SyncFields.Contains))
            {
                await consumer.RequestPartySyncAsync(companyId, cancellationToken);
            }
        }, cancellationToken);
}

public static class PartyStatusChangedHandler
{
    public const string ConsumerName = "reporting.party-status";

    public static Task Handle(PartyStatusChangedV1 changed, ReferenceProjector consumer, CancellationToken cancellationToken) =>
        consumer.RunForCompanyAsync(changed, ConsumerName, async companyId =>
        {
            if (await consumer.Store.GetPartyAsync(changed.PartyId, cancellationToken) is not { } known
                || !known.ApplyStatus(changed.Active, changed.OccurredAt))
            {
                await consumer.RequestPartySyncAsync(companyId, cancellationToken);
            }
        }, cancellationToken);
}
