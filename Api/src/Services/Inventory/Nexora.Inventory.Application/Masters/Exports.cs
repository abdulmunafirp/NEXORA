using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Inventory.Application.Rates;

namespace Nexora.Inventory.Application.Masters;

public sealed record ExportCategories;

public sealed record ExportDesigns(string? Search);

public sealed record ExportRateHistory(Guid? MetalId, Guid? PurityId, DateOnly? From, DateOnly? To);

/// <summary>List exports (shared list conventions): up to <c>Export:MaxRows</c>, audited <c>Configuration</c>.</summary>
public static class InventoryExportHandler
{
    public static async Task<ExportResult<CategoryDto>> Handle(
        ExportCategories query, CategoryService service, IAuditPublisher audit, IUnitOfWork unitOfWork, IOptions<ExportOptions> options, CancellationToken cancellationToken)
    {
        var result = ExportResult<CategoryDto>.FromList(await service.ListAsync(cancellationToken), options.Value.MaxRows);
        await RecordAsync(audit, unitOfWork, "inventory.category.exported", "ItemCategory", result, new Dictionary<string, object?>(), cancellationToken);
        return result;
    }

    public static async Task<ExportResult<DesignDto>> Handle(
        ExportDesigns query, DesignService service, IAuditPublisher audit, IUnitOfWork unitOfWork, IOptions<ExportOptions> options, CancellationToken cancellationToken)
    {
        var maxRows = options.Value.MaxRows;
        var rows = await service.ListAsync(new ListDesigns(query.Search, false, Math.Min(maxRows, ListDesignsValidator.MaxLimit)), cancellationToken);
        var result = ExportResult<DesignDto>.FromList(rows, maxRows);
        await RecordAsync(audit, unitOfWork, "inventory.design.exported", "Design", result, new Dictionary<string, object?> { ["search"] = query.Search }, cancellationToken);
        return result;
    }

    public static async Task<ExportResult<BoardRateDto>> Handle(
        ExportRateHistory query, RateEntryService service, IAuditPublisher audit, IUnitOfWork unitOfWork, IOptions<ExportOptions> options, CancellationToken cancellationToken)
    {
        var maxRows = options.Value.MaxRows;
        var rows = await service.HistoryAsync(new ListRateHistory(query.MetalId, query.PurityId, query.From, query.To, Math.Min(maxRows, ListRateHistoryValidator.MaxLimit)), cancellationToken);
        var result = ExportResult<BoardRateDto>.FromList(rows, maxRows);
        var filters = new Dictionary<string, object?>
        {
            ["metalId"] = query.MetalId,
            ["purityId"] = query.PurityId,
            ["from"] = query.From is { } from ? InventoryFormat.Date(from) : null,
            ["to"] = query.To is { } to ? InventoryFormat.Date(to) : null,
        };
        await RecordAsync(audit, unitOfWork, "inventory.rate.exported", "BoardRate", result, filters, cancellationToken);
        return result;
    }

    private static async Task RecordAsync<T>(
        IAuditPublisher audit, IUnitOfWork unitOfWork, string action, string entityType, ExportResult<T> result, IReadOnlyDictionary<string, object?> filters,
        CancellationToken cancellationToken)
    {
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.Configuration, action, entityType, result, filters), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}
