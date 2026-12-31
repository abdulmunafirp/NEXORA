using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.Contracts.IntegrationEvents.Inventory;
using Nexora.Contracts.IntegrationEvents.Purchasing;
using Nexora.Reporting.Application.Companies;
using Nexora.Reporting.Application.OperationalData;
using Nexora.Reporting.Domain.Operational;

namespace Nexora.Reporting.Application.Projections;

// C12b consumers (OperationalReports.md §1.4, task plan §4 S6): the same transaction pattern as the C12a consumers – processed check,
// company tracked, shared operational lock, set-based write, newest event time kept, processed mark and commit together. Consumers key on
// the record ids and never call other services; an unknown reference (category, location, metal, purity) requests the Inventory
// reference re-read, done by the run worker. Author: admin@nexroa.com · © 2026 NEXORA.

/// <summary>C12b: applies <see cref="StockMovementRecordedV1"/> – the movements of one stock document (immutable).</summary>
public static class StockMovementRecordedHandler
{
    public const string ConsumerName = "reporting.stock-movement-recorded";

    public static async Task Handle(
        StockMovementRecordedV1 recorded, IReportingStore store, IOperationalProjectionWriter writer, IProcessedEventStore processed, IUnitOfWork unitOfWork,
        CancellationToken cancellationToken)
    {
        if (recorded.OrganizationId is not { } companyId || await processed.HasBeenProcessedAsync(recorded.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        await store.TrackCompanyAsync(companyId, cancellationToken);
        await using var scope = await writer.BeginAsync(companyId, false, cancellationToken);
        if (await scope.UpsertStockMovementsAsync(companyId, recorded, null, cancellationToken))
        {
            await scope.RequestResyncAsync(companyId, OperationalRecordKinds.InventoryReference, recorded.OccurredAt, cancellationToken);
        }

        await scope.TouchAsync(companyId, recorded.OccurredAt, cancellationToken);
        processed.MarkProcessed(recorded.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
    }
}

/// <summary>C12b: applies <see cref="KarigarMetalEntriesRecordedV1"/> – the karigar metal ledger entries of one Purchasing document.</summary>
public static class KarigarMetalEntriesRecordedHandler
{
    public const string ConsumerName = "reporting.karigar-metal-entries-recorded";

    public static async Task Handle(
        KarigarMetalEntriesRecordedV1 recorded, IReportingStore store, IOperationalProjectionWriter writer, IProcessedEventStore processed, IUnitOfWork unitOfWork,
        CancellationToken cancellationToken)
    {
        if (recorded.OrganizationId is not { } companyId || await processed.HasBeenProcessedAsync(recorded.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        await store.TrackCompanyAsync(companyId, cancellationToken);
        await using var scope = await writer.BeginAsync(companyId, false, cancellationToken);
        await scope.UpsertKarigarEntriesAsync(companyId, recorded, null, cancellationToken);
        await scope.TouchAsync(companyId, recorded.OccurredAt, cancellationToken);
        processed.MarkProcessed(recorded.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
    }
}

/// <summary>C12b: applies <see cref="BoardRateChangedV1"/> – a rate that became active (a pending rate is never published).</summary>
public static class BoardRateChangedHandler
{
    public const string ConsumerName = "reporting.board-rate-changed";

    public static async Task Handle(
        BoardRateChangedV1 changed, IReportingStore store, IOperationalProjectionWriter writer, IProcessedEventStore processed, IUnitOfWork unitOfWork,
        CancellationToken cancellationToken)
    {
        if (changed.OrganizationId is not { } companyId || await processed.HasBeenProcessedAsync(changed.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        await store.TrackCompanyAsync(companyId, cancellationToken);
        await using var scope = await writer.BeginAsync(companyId, false, cancellationToken);
        await scope.UpsertBoardRateAsync(companyId, changed, null, cancellationToken);
        await scope.TouchAsync(companyId, changed.OccurredAt, cancellationToken);
        processed.MarkProcessed(changed.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
    }
}

/// <summary>
/// C12b: applies <see cref="ItemCategoryChangedV1"/> to the category copy (code, kind, HSN, active – newest wins) and requests the Inventory
/// reference re-read, which brings the name and the main category (the event carries neither).
/// </summary>
public static class ItemCategoryChangedReportingHandler
{
    public const string ConsumerName = "reporting.item-category-changed";

    public static async Task Handle(
        ItemCategoryChangedV1 changed, IReportingStore store, IOperationalProjectionWriter writer, IProcessedEventStore processed, IUnitOfWork unitOfWork,
        CancellationToken cancellationToken)
    {
        if (changed.OrganizationId is not { } companyId || await processed.HasBeenProcessedAsync(changed.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        await store.TrackCompanyAsync(companyId, cancellationToken);
        await using var scope = await writer.BeginAsync(companyId, false, cancellationToken);
        await scope.ApplyCategoryChangeAsync(companyId, changed, cancellationToken);
        await scope.RequestResyncAsync(companyId, OperationalRecordKinds.InventoryReference, changed.OccurredAt, cancellationToken);
        processed.MarkProcessed(changed.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
    }
}

/// <summary>
/// A renamed or re-ordered main category (InventoryMasters.md §1.10): the Inventory reference re-read brings the new values to every item
/// category of it.
/// </summary>
public static class MainCategoryChangedReportingHandler
{
    public const string ConsumerName = "reporting.main-category-changed";

    public static async Task Handle(
        MainCategoryChangedV1 changed, IReportingStore store, IOperationalProjectionWriter writer, IProcessedEventStore processed, IUnitOfWork unitOfWork,
        CancellationToken cancellationToken)
    {
        if (changed.OrganizationId is not { } companyId || await processed.HasBeenProcessedAsync(changed.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        await store.TrackCompanyAsync(companyId, cancellationToken);
        await using var scope = await writer.BeginAsync(companyId, false, cancellationToken);
        await scope.RequestResyncAsync(companyId, OperationalRecordKinds.InventoryReference, changed.OccurredAt, cancellationToken);
        processed.MarkProcessed(changed.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
    }
}
