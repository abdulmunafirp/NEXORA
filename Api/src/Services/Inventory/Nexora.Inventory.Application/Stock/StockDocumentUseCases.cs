using FluentValidation;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Numbering;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents.Accounting;
using Nexora.Contracts.IntegrationEvents.Inventory;
using Nexora.Contracts.IntegrationEvents.Workflow;
using Nexora.Inventory.Application.Organizations;
using Nexora.Inventory.Application.Reporting;
using Nexora.Inventory.Domain.Masters;
using Nexora.Inventory.Domain.Organizations;
using Nexora.Inventory.Domain.Stock;

namespace Nexora.Inventory.Application.Stock;

// ---- Requests ---------------------------------------------------------------------------------------------------------

/// <summary>
/// A line as entered. <c>Kind</c> <c>Piece</c> / <c>Lot</c> says what an In line creates (a piece has a description); Out lines
/// name a piece (id or tag no.) or a lot and its gross weight.
/// </summary>
public sealed record StockLineInput(
    string? Kind, string? Direction, Guid? PieceId, string? TagNo, Guid? LotId, Guid? CategoryId, Guid? DesignId, Guid? PurityId, string? Description, string? StoneDetails,
    decimal? PurityPercent, decimal? GrossWeight, decimal? StoneWeight, string? Huid, decimal? CostMetal, decimal? CostMaking, decimal? CostStone, decimal? CostHallmark,
    decimal? CostValue, Guid? LocationId);

public sealed record StockDocumentInput(
    Guid? UnitId, DateOnly? DocumentDate, string? Reason, string? Note, Guid? TargetLocationId, Guid? SourceLocationId, Guid? SourceLotId, IReadOnlyList<StockLineInput>? Lines);

public sealed record CreateStockDocument(string DocumentType, StockDocumentInput Document);

public sealed record UpdateStockDocument(string DocumentType, Guid Id, StockDocumentInput Document, uint RowVersion);

public sealed record CancelStockDocument(string DocumentType, Guid Id, uint RowVersion);

/// <summary>Weights, values (with <c>inventory.cost.view</c>) and melt loss of a document as entered; nothing is saved.</summary>
public sealed record PreviewStockDocument(string DocumentType, StockDocumentInput Document);

/// <summary>Receipt / tagging: post; adjustment / melt: submit for approval; transfer: dispatch.</summary>
public sealed record PostStockDocument(string DocumentType, Guid Id, uint RowVersion);

public sealed record ReceiveStockTransfer(Guid Id, uint RowVersion);

public sealed record ScanCount(Guid Id, string TagNo);

public sealed record CountLot(Guid Id, Guid LotId, decimal CountedGrossWeight);

public sealed record CloseCount(Guid Id, uint RowVersion);

public sealed record SetPieceHuid(Guid PieceId, string? Huid, DateOnly? HallmarkedOn, uint RowVersion);

public sealed record StockPreviewDto(IReadOnlyList<StockPreviewLineDto> Lines, decimal? TotalValue, MeltOutcomeDto? Melt);

public sealed record StockPreviewLineDto(int LineNo, string Direction, string Kind, Guid? PieceId, Guid? LotId, string? Code, Guid CategoryId, string CategoryCode, decimal GrossWeight,
    decimal NetWeight, decimal FineWeight, decimal? Value);

public sealed record MeltOutcomeDto(decimal InputFine, decimal OutputFine, decimal LossFine, decimal? InputValue, decimal? LossValue, decimal? OutputValue);

public sealed record CountScanResultDto(string Result, string TagNo, Guid? PieceId, string? Message);

public sealed record CountCloseResultDto(StockDocumentDto Count, Guid? AdjustmentId, IReadOnlyList<string> Missing, IReadOnlyList<string> Misplaced, int LotVariances);

public sealed class StockDocumentInputValidator : AbstractValidator<StockDocumentInput>
{
    public StockDocumentInputValidator()
    {
        RuleFor(d => d.Lines).Must(l => l is null || l.Count <= StockDocument.MaxLines).WithErrorCode(StockErrors.LineInvalid).WithMessage($"A document has at most {StockDocument.MaxLines} lines.");
        RuleFor(d => d.Reason).MaximumLength(StockDocument.TextMaxLength);
        RuleFor(d => d.Note).MaximumLength(StockDocument.TextMaxLength);
        RuleForEach(d => d.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.Kind).Must(k => k is null or StockEngine.PieceKind or StockEngine.LotKind).WithErrorCode(StockErrors.LineInvalid).WithMessage("Kind is Piece or Lot.");
            line.RuleFor(l => l.Description).MaximumLength(StockPiece.DescriptionMaxLength);
            line.RuleFor(l => l.StoneDetails).MaximumLength(StockPiece.StoneDetailsMaxLength);
            line.RuleFor(l => l.TagNo).MaximumLength(30);
        });
    }
}

public sealed class CreateStockDocumentValidator : AbstractValidator<CreateStockDocument>
{
    public CreateStockDocumentValidator() => RuleFor(c => c.Document).NotNull().SetValidator(new StockDocumentInputValidator());
}

public sealed class UpdateStockDocumentValidator : AbstractValidator<UpdateStockDocument>
{
    public UpdateStockDocumentValidator() => RuleFor(c => c.Document).NotNull().SetValidator(new StockDocumentInputValidator());
}

public sealed class PreviewStockDocumentValidator : AbstractValidator<PreviewStockDocument>
{
    public PreviewStockDocumentValidator() => RuleFor(c => c.Document).NotNull().SetValidator(new StockDocumentInputValidator());
}

// ---- Shared -----------------------------------------------------------------------------------------------------------

/// <summary>Maps stock rules to answers: input rules 400, state rules 409, no financial year 422 (StockManagement.md).</summary>
public static class StockFailures
{
    public static async Task<T> RunAsync<T>(Func<Task<T>> body)
    {
        ArgumentNullException.ThrowIfNull(body);
        try
        {
            return await body();
        }
        catch (DomainException ex) when (ex.Code.StartsWith("stock.", StringComparison.Ordinal))
        {
            throw Translate(ex);
        }
    }

    public static Exception Translate(DomainException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return StockErrors.Conflicts.Contains(exception.Code)
            ? new ConflictException(exception.Code, exception.Message)
            : InventoryValidation.From(exception, FieldOf(exception.Code));
    }

    /// <summary>The request field a domain rule is about, so the App shows the message next to it.</summary>
    private static string FieldOf(string code) => code switch
    {
        StockErrors.ReasonRequired => "reason",
        StockErrors.HuidInvalid => "huid",
        _ => "lines",
    };
}

/// <summary>Audit entries of stock documents (category <c>Transaction</c>; no cost values).</summary>
public static class StockAudit
{
    public static AuditEntry Entry(string action, string summary, string entityType, Guid id, IReadOnlyDictionary<string, object?>? previous, IReadOnlyDictionary<string, object?>? current) => new()
    {
        Category = AuditCategories.Transaction,
        Action = action,
        Summary = summary,
        EntityType = entityType,
        EntityId = id.ToString(),
        PreviousValues = previous,
        NewValues = current,
    };

    public static AuditEntry Document(string action, StockDocument d, StockRunResult? run, string? extra = null) => Entry(
        action, $"{d.DocumentType} {d.Number ?? d.DraftRef} {action[(action.LastIndexOf('.') + 1)..]}{extra}.", "StockDocument", d.Id, null, new Dictionary<string, object?>
        {
            ["documentType"] = d.DocumentType,
            ["number"] = d.Number,
            ["status"] = d.Status,
            ["documentDate"] = InventoryFormat.Date(d.DocumentDate),
            ["unitId"] = d.OrganizationUnitId,
            ["lines"] = d.Lines.Count,
            ["items"] = run?.Lines.Select(l => l.Code).Where(c => c is not null).Take(50).ToList(),
            ["fineWeight"] = run is null ? null : InventoryFormat.Number(run.Lines.Sum(l => l.FineWeight)),
        });
}

/// <summary>
/// Posting of a document inside one transaction (task plan §2.2): year from <c>PeriodService</c> (before the transaction), gapless
/// number, engine run, lines fixed and flushed while the document is still a draft, then status, events and audit in one save.
/// Used by requests and by the Workflow answer consumer.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class StockPostingCore(
    IStockRepository stock, StockEngine engine, InventoryOrganizationResolver organizations, IFinancialYears years, IStockSettings settings,
    IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, TimeProvider clock)
{
    public IStockRepository Stock => stock;

    public StockEngine Engine => engine;

    public IStockSettings Settings => settings;

    public TimeProvider Clock => clock;

    public async Task<InventoryOrganization> UnitAsync(StockDocument document, CancellationToken cancellationToken) =>
        await organizations.FindAsync(document.OrganizationUnitId, cancellationToken) ?? throw new NotFoundException("Organisation", document.OrganizationUnitId);

    /// <summary>The year of the document date: 422 <c>period.not_found</c> when none, 503 when Accounting Configuration is down.</summary>
    public async Task<FinancialYearFacts> YearAsync(StockDocument document, CancellationToken cancellationToken) =>
        await years.ForDateAsync(document.OrganizationId, document.DocumentDate, cancellationToken)
        ?? throw new DomainException(StockErrors.PeriodNotFound, $"No financial year covers {InventoryFormat.Date(document.DocumentDate)}.");

    /// <summary>Posts (or dispatches / closes) the document; the caller holds no transaction.</summary>
    public async Task<StockRunResult> PostAsync(StockDocument document, string status, string actor, string auditAction, CancellationToken cancellationToken,
        Func<StockRunResult, Task>? beforeSave = null, KarigarContext? karigar = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        var unit = await UnitAsync(document, cancellationToken);
        var companySettings = await settings.GetAsync(document.OrganizationId, cancellationToken);
        var year = await YearAsync(document, cancellationToken);
        var at = clock.GetUtcNow();
        await using var transaction = await stock.BeginTransactionAsync(cancellationToken);
        document.AssignNumber(await NumberAsync(document, unit, year, companySettings, cancellationToken));
        var run = document.DocumentType == StockDocumentTypes.Count
            ? new StockRunResult([], 0, null, [])
            : await engine.RunAsync(document, unit, companySettings, StockRunMode.Post, actor, at, cancellationToken, karigar);

        // Lines and new items are written while the document is still a draft (the line guard refuses changes after posting).
        await stock.FlushAsync(cancellationToken);
        foreach (var movement in run.Movements)
        {
            stock.Add(movement);
        }

        var accounting = AccountingEvent(document, run);
        document.Post(status, run.TotalValue, actor, at, accounting is not null);
        if (accounting is { } e)
        {
            stock.Add(StockAccountingEvent.Published(e.EventId, document, e.Code, at));
            await e.Publish(publisher);
        }

        if (run.Movements.Count > 0)
        {
            await publisher.PublishAsync(await RecordedAsync(stock, document, run, document.OrganizationUnitId, cancellationToken));
        }

        if (beforeSave is not null)
        {
            await beforeSave(run);
        }

        await audit.RecordAsync(StockAudit.Document(auditAction, document, run) with { UserId = actor, OrganizationId = document.OrganizationId }, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return run;
    }

    /// <summary>The gapless number (company + type (+ branch) + financial year).</summary>
    private async Task<string> NumberAsync(StockDocument document, InventoryOrganization unit, FinancialYearFacts year, StockSettings companySettings, CancellationToken cancellationToken)
    {
        var format = companySettings.DocumentFormats[document.DocumentType];
        var scope = DocumentNumber.IsPerBranch(format) ? unit.Id : document.OrganizationId;
        var value = await stock.NextDocumentValueAsync(document.OrganizationId, document.DocumentType, scope, year.YearId, cancellationToken);
        return DocumentNumber.Format(format, new DocumentNumberContext(document.DocumentType, year.YearCode, year.StartDate, year.EndDate, document.DocumentDate, unit.Code, value));
    }

    /// <summary>
    /// <see cref="StockMovementRecordedV1"/> of the run's movements (C12b: the Reporting record – <see cref="InventoryReportingSnapshots"/>, the
    /// same builder as the reporting feed).
    /// </summary>
    public static async Task<StockMovementRecordedV1> RecordedAsync(IStockRepository stock, StockDocument document, StockRunResult run, Guid unitId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stock);
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(run);
        var (pieces, lots) = InventoryReportingSnapshots.Items(run.Movements);
        var facts = await stock.ItemFactsAsync(document.OrganizationId, pieces, lots, cancellationToken);
        var lines = run.Lines.GroupBy(l => l.LineNo).ToDictionary(g => g.Key, g => (g.First().CategoryId, g.First().PurityId));
        return InventoryReportingSnapshots.ForMovements(document.OrganizationId, document.Id, document.DocumentType, document.Number ?? document.DraftRef, unitId,
            document.DocumentDate, run.Movements, facts, lines);
    }

    private sealed record PendingAccountingEvent(Guid EventId, string Code, Func<IIntegrationEventPublisher, ValueTask> Publish);

    /// <summary>
    /// <c>STOCK_ADJUSTMENT_POSTED</c> (Increase / Decrease per item category) or <c>METAL_LOSS_POSTED</c> (InputCost per input category,
    /// OutputCost, MeltLoss); zero lines are left out, a zero event is not published (W3, StockManagement.md §1.12).
    /// </summary>
    private static PendingAccountingEvent? AccountingEvent(StockDocument d, StockRunResult run)
    {
        List<AccountingComponentLine> lines = d.DocumentType switch
        {
            StockDocumentTypes.Adjustment => run.Lines.GroupBy(l => (Component: l.Direction == LineDirections.In ? "Increase" : "Decrease", l.CategoryCode))
                .Select(g => new AccountingComponentLine(g.Key.Component, StockMath.Money(g.Sum(l => l.Value)), g.Key.CategoryCode)).ToList(),
            StockDocumentTypes.Melt when run.Melt is { } melt => run.Lines.Where(l => l.Direction == LineDirections.Out).GroupBy(l => l.CategoryCode)
                .Select(g => new AccountingComponentLine("InputCost", StockMath.Money(g.Sum(l => l.Value)), g.Key))
                .Concat(run.Lines.Where(l => l.Direction == LineDirections.In).Select(l => new AccountingComponentLine("OutputCost", StockMath.Money(melt.OutputValue), l.CategoryCode)))
                .Append(new AccountingComponentLine("MeltLoss", StockMath.Money(melt.LossValue), null))
                .ToList(),
            StockDocumentTypes.Sale => run.Lines.GroupBy(l => l.CategoryCode)
                .SelectMany(g => new[] { new AccountingComponentLine("CostOfSales", StockMath.Money(g.Sum(l => l.Value)), g.Key), new AccountingComponentLine("InventoryIssued", StockMath.Money(g.Sum(l => l.Value)), g.Key) })
                .ToList(),
            StockDocumentTypes.SaleReturn => run.Lines.GroupBy(l => l.CategoryCode)
                .SelectMany(g => new[]
                {
                    new AccountingComponentLine("InventoryReturned", StockMath.Money(g.Sum(l => l.Value)), g.Key),
                    new AccountingComponentLine("CostOfSalesReversed", StockMath.Money(g.Sum(l => l.Value)), g.Key),
                })
                .ToList(),
            _ => [],
        };
        lines = lines.Where(l => l.Amount > 0).ToList();
        if (lines.Count == 0)
        {
            return null;
        }

        var documentType = d.DocumentType switch
        {
            StockDocumentTypes.Melt => "Melt",
            StockDocumentTypes.Sale => "StockSale",
            StockDocumentTypes.SaleReturn => "StockSaleReturn",
            _ => "StockAdjustment",
        };
        var document = new AccountingSourceDocument(d.OrganizationUnitId, "Inventory", documentType, d.Id.ToString(), d.Number!, d.DocumentDate, d.Reason ?? d.Note, null, null, null, null);
        if (d.DocumentType == StockDocumentTypes.Sale)
        {
            // Cost of sales of an invoice's pieces (SalesInvoices.md §4.2, C9 M24): its own journal, idempotent by event id.
            var sale = new StockIssuedForSaleV1(document, lines) { OrganizationId = d.OrganizationId };
            return new PendingAccountingEvent(sale.EventId, "STOCK_ISSUED_FOR_SALE", p => p.PublishAsync(sale));
        }

        if (d.DocumentType == StockDocumentTypes.SaleReturn)
        {
            // Cost-of-sales reversal of a credit note's pieces (SalesReturnsAndReceipts.md §5.4, C10 N21): its own journal, idempotent by event id.
            var returned = new StockReturnedFromSaleV1(document, lines) { OrganizationId = d.OrganizationId };
            return new PendingAccountingEvent(returned.EventId, "STOCK_RETURNED_FROM_SALE", p => p.PublishAsync(returned));
        }

        if (d.DocumentType == StockDocumentTypes.Melt)
        {
            var melt = new MetalLossPostedV1(document, lines) { OrganizationId = d.OrganizationId };
            return new PendingAccountingEvent(melt.EventId, "METAL_LOSS_POSTED", p => p.PublishAsync(melt));
        }

        var adjustment = new StockAdjustmentPostedV1(document, lines) { OrganizationId = d.OrganizationId };
        return new PendingAccountingEvent(adjustment.EventId, "STOCK_ADJUSTMENT_POSTED", p => p.PublishAsync(adjustment));
    }
}

// ---- Use cases --------------------------------------------------------------------------------------------------------

/// <summary>Drafts, previews, posting, transfer receipt, counts and HUIDs of stock documents (StockManagement.md §1.5–§1.11).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class StockDocumentService(
    CompanyGuard guard, InventoryOrganizationResolver organizations, StockPostingCore core, StockQueryService queries, IInventorySettings inventorySettings,
    IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, ICurrentUser currentUser, IDataScope dataScope)
{
    private IStockRepository Stock => core.Stock;

    private string Actor => currentUser.UserId ?? "unknown";

    public Task<StockDocumentDto> CreateAsync(CreateStockDocument command, CancellationToken cancellationToken) => StockFailures.RunAsync(async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var (unit, facts, lines) = await DraftAsync(company, command.DocumentType, command.Document, cancellationToken);
        var document = StockDocument.Draft(company.Id, unit.Id, command.DocumentType, facts, lines);
        Stock.Add(document);
        await audit.RecordAsync(StockAudit.Document($"inventory.{Noun(command.DocumentType)}.created", document, null), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DocumentAsync(company, document, cancellationToken);
    });

    public Task<StockDocumentDto> UpdateAsync(UpdateStockDocument command, CancellationToken cancellationToken) => StockFailures.RunAsync(async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var document = await RequireAsync(company, command.DocumentType, command.Id, command.RowVersion, cancellationToken);
        var (unit, facts, lines) = await DraftAsync(company, command.DocumentType, command.Document with { UnitId = document.OrganizationUnitId }, cancellationToken);
        if (unit.Id != document.OrganizationUnitId)
        {
            throw InventoryValidation.Invalid(InventoryErrors.UnitInvalid, "unitId", "The branch of a document does not change.");
        }

        document.Apply(facts, lines);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DocumentAsync(company, document, cancellationToken);
    });

    public Task<StockDocumentDto> CancelAsync(CancelStockDocument command, CancellationToken cancellationToken) => StockFailures.RunAsync(async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var document = await RequireAsync(company, command.DocumentType, command.Id, command.RowVersion, cancellationToken);
        document.Cancel();
        await audit.RecordAsync(StockAudit.Document($"inventory.{Noun(command.DocumentType)}.cancelled", document, null), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DocumentAsync(company, document, cancellationToken);
    });

    public Task<StockPreviewDto> PreviewAsync(PreviewStockDocument command, CancellationToken cancellationToken) => StockFailures.RunAsync(async () =>
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (unit, facts, lines) = await DraftAsync(company, command.DocumentType, command.Document, cancellationToken);
        var document = StockDocument.Draft(company.Id, unit.Id, command.DocumentType, facts, lines);
        var companySettings = await core.Settings.GetAsync(company.Id, cancellationToken);
        try
        {
            var run = await core.Engine.RunAsync(document, unit, companySettings, StockRunMode.Preview, Actor, core.Clock.GetUtcNow(), cancellationToken);
            return ToPreview(run, await queries.CanSeeCostAsync(cancellationToken));
        }
        finally
        {
            Stock.DiscardItemChanges();
        }
    });

    /// <summary>Receipt / tagging → Posted; transfer → Posted (within the branch) or Dispatched; adjustment / melt → Submitted (Workflow).</summary>
    public Task<StockDocumentDto> PostAsync(PostStockDocument command, CancellationToken cancellationToken) => StockFailures.RunAsync(async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var document = await RequireAsync(company, command.DocumentType, command.Id, command.RowVersion, cancellationToken);
        document.EnsureStatus(StockDocumentStatuses.Draft);
        if (document.DocumentType is StockDocumentTypes.Adjustment or StockDocumentTypes.Melt)
        {
            await SubmitAsync(company, document, cancellationToken);
        }
        else
        {
            var status = StockDocumentStatuses.Posted;
            var action = $"inventory.{Noun(document.DocumentType)}.posted";
            if (document.DocumentType == StockDocumentTypes.Transfer)
            {
                var between = document.TargetUnitId is { } targetUnit && targetUnit != document.OrganizationUnitId;
                status = between ? StockDocumentStatuses.Dispatched : StockDocumentStatuses.Posted;
                action = between ? "inventory.transfer.dispatched" : "inventory.transfer.posted";
            }

            await core.PostAsync(document, status, Actor, action, cancellationToken);
        }

        return await queries.DocumentAsync(company, document, cancellationToken);
    });

    /// <summary>The target branch receives a dispatched transfer (its users see it once dispatched).</summary>
    public Task<StockDocumentDto> ReceiveAsync(ReceiveStockTransfer command, CancellationToken cancellationToken) => StockFailures.RunAsync(async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var document = await queries.IncomingAsync(company, command.Id, cancellationToken) ?? throw new NotFoundException("Transfer", command.Id);
        ExpectVersion(document, command.RowVersion);
        document.EnsureStatus(StockDocumentStatuses.Dispatched);
        var target = await organizations.FindAsync(document.TargetUnitId!.Value, cancellationToken) ?? throw new NotFoundException("Organisation", document.TargetUnitId!.Value);
        var companySettings = await core.Settings.GetAsync(company.Id, cancellationToken);
        using (dataScope.IgnoreDataScope("stock transfer receipt by the target branch (checked against the user's units)"))
        {
            await using var transaction = await Stock.BeginTransactionAsync(cancellationToken);
            var run = await core.Engine.ReceiveAsync(document, target, companySettings, Actor, core.Clock.GetUtcNow(), cancellationToken);
            foreach (var movement in run.Movements)
            {
                Stock.Add(movement);
            }

            document.Receive(Actor, core.Clock.GetUtcNow());
            await publisher.PublishAsync(await StockPostingCore.RecordedAsync(Stock, document, run, target.Id, cancellationToken));
            await audit.RecordAsync(StockAudit.Document("inventory.transfer.received", document, run), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return await queries.DocumentAsync(company, document, cancellationToken);
    });

    public Task<CountScanResultDto> ScanAsync(ScanCount command, CancellationToken cancellationToken) => StockFailures.RunAsync(async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var count = await RequireAsync(company, StockDocumentTypes.Count, command.Id, null, cancellationToken);
        var tag = command.TagNo?.Trim() ?? string.Empty;
        var piece = (await Stock.GetPiecesByTagAsync(company.Id, [tag], anyScope: true, cancellationToken)).FirstOrDefault();
        if (piece is null)
        {
            return new CountScanResultDto("Unknown", tag, null, $"Tag {tag} is not a piece of the company.");
        }

        count.Count(piece.Id, null, null);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        var misplaced = piece.LocationId != count.SourceLocationId || piece.IsGone;
        return new CountScanResultDto(misplaced ? "Misplaced" : "Found", piece.TagNo, piece.Id,
            misplaced ? $"Piece {piece.TagNo} belongs to another location or is {piece.Status}; move it with a transfer." : null);
    });

    public Task<StockDocumentDto> CountLotAsync(CountLot command, CancellationToken cancellationToken) => StockFailures.RunAsync(async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var count = await RequireAsync(company, StockDocumentTypes.Count, command.Id, null, cancellationToken);
        var lot = (await Stock.GetLotsAsync(company.Id, [command.LotId], anyScope: false, cancellationToken)).FirstOrDefault();
        if (lot is null || lot.LocationId != count.SourceLocationId || lot.Status != LotStatuses.Open)
        {
            throw InventoryValidation.Invalid(StockErrors.LotInvalid, "lotId", "Count an open lot of the counted location.");
        }

        count.Count(null, lot.Id, command.CountedGrossWeight);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DocumentAsync(company, count, cancellationToken);
    });

    /// <summary>
    /// Compares the count with the stock at closing (W13): expected pieces not scanned → Out lines, counted lot weights ≠ open weight →
    /// In / Out lines; the variance lines become a draft adjustment linked to the count. Misplaced pieces are listed, not adjusted.
    /// </summary>
    public Task<CountCloseResultDto> CloseCountAsync(CloseCount command, CancellationToken cancellationToken) => StockFailures.RunAsync(async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var count = await RequireAsync(company, StockDocumentTypes.Count, command.Id, command.RowVersion, cancellationToken);
        count.EnsureStatus(StockDocumentStatuses.Open);
        var locationId = count.SourceLocationId!.Value;
        var expected = (await Stock.PiecesAtLocationAsync(locationId, cancellationToken)).Where(p => !p.IsGone && p.Status != PieceStatuses.InTransit).ToList();
        var scanned = count.Lines.Where(l => l.PieceId is not null).Select(l => l.PieceId!.Value).ToHashSet();
        var scannedPieces = await Stock.GetPiecesAsync(company.Id, scanned, anyScope: true, cancellationToken);
        var missing = expected.Where(p => !scanned.Contains(p.Id)).ToList();
        var misplaced = scannedPieces.Where(p => p.LocationId != locationId || p.IsGone).Select(p => p.TagNo).ToList();
        var lots = (await Stock.GetLotsAsync(company.Id, count.Lines.Where(l => l.LotId is not null).Select(l => l.LotId!.Value).ToList(), anyScope: true, cancellationToken)).ToDictionary(l => l.Id);
        var variance = new List<StockLineFacts>();
        variance.AddRange(missing.Select(p => Out(p.Id, null, null)));
        foreach (var line in count.Lines.Where(l => l.LotId is not null && l.CountedGrossWeight is not null))
        {
            if (lots.GetValueOrDefault(line.LotId!.Value) is not { Status: LotStatuses.Open } lot || line.CountedGrossWeight == lot.OpenGrossWeight)
            {
                continue;
            }

            var difference = line.CountedGrossWeight!.Value - lot.OpenGrossWeight;
            variance.Add(difference < 0 ? Out(null, lot.Id, -difference) : Out(null, lot.Id, difference) with { Direction = LineDirections.In });
        }

        Guid? adjustmentId = null;
        await core.PostAsync(count, StockDocumentStatuses.Closed, Actor, "inventory.count.closed", cancellationToken, async _ =>
        {
            if (variance.Count > 0)
            {
                var adjustment = StockDocument.Draft(company.Id, count.OrganizationUnitId, StockDocumentTypes.Adjustment,
                    new StockDocumentFacts(count.DocumentDate, $"Stock count {count.Number}", null, null, null, null, null), variance, count.Id);
                Stock.Add(adjustment);
                adjustmentId = adjustment.Id;
            }

            await Task.CompletedTask;
        });
        return new CountCloseResultDto(await queries.DocumentAsync(company, count, cancellationToken), adjustmentId, missing.Select(p => p.TagNo).ToList(), misplaced,
            variance.Count(v => v.LotId is not null));
    });

    public Task<StockPieceDto> SetHuidAsync(SetPieceHuid command, CancellationToken cancellationToken) => StockFailures.RunAsync(async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var piece = (await Stock.GetPiecesAsync(company.Id, [command.PieceId], anyScope: false, cancellationToken)).FirstOrDefault() ?? throw new NotFoundException("Piece", command.PieceId);
        if (piece.RowVersion != command.RowVersion)
        {
            throw new ConflictException("concurrency_conflict", "The piece was changed by someone else. Reload it and try again.");
        }

        Stock.ExpectVersion(piece, command.RowVersion);
        var before = new Dictionary<string, object?> { ["huid"] = piece.Huid, ["hallmarkedOn"] = piece.HallmarkedOn is { } h ? InventoryFormat.Date(h) : null };
        piece.SetHuid(command.Huid, command.HallmarkedOn);
        if (piece.Huid is { } huid && await Stock.HuidExistsAsync(company.Id, huid, piece.Id, cancellationToken))
        {
            throw new ConflictException(StockErrors.HuidDuplicate, $"HUID {huid} is already on another piece of the company.");
        }

        await audit.RecordAsync(StockAudit.Entry("inventory.piece.huid-changed", $"HUID of piece {piece.TagNo} changed.", "StockPiece", piece.Id, before,
            new Dictionary<string, object?> { ["huid"] = piece.Huid, ["hallmarkedOn"] = piece.HallmarkedOn is { } h2 ? InventoryFormat.Date(h2) : null }), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return (await queries.PiecesAsync(company, [piece], cancellationToken))[0];
    });

    // ---- Helpers --------------------------------------------------------------------------------------------------------

    /// <summary>Values the adjustment / melt, sets it Submitted and asks Workflow (W11: no rule → approved automatically).</summary>
    private async Task SubmitAsync(InventoryOrganization company, StockDocument document, CancellationToken cancellationToken)
    {
        var unit = await core.UnitAsync(document, cancellationToken);
        var companySettings = await core.Settings.GetAsync(company.Id, cancellationToken);
        StockRunResult run;
        try
        {
            run = await core.Engine.RunAsync(document, unit, companySettings, StockRunMode.Value, Actor, core.Clock.GetUtcNow(), cancellationToken);
        }
        finally
        {
            Stock.DiscardItemChanges();
        }

        var total = document.DocumentType == StockDocumentTypes.Melt && run.Melt is { } melt ? melt.InputValue : run.Lines.Sum(l => l.Value);
        var submissionId = Guid.CreateVersion7();
        document.Submit(submissionId, StockMath.Money(total));
        var currency = company.BaseCurrencyCode ?? throw InventoryValidation.Invalid(StockErrors.LineInvalid, "organizationId", "The company has no base currency; approvals need one.");
        var type = document.DocumentType == StockDocumentTypes.Melt ? InventoryApprovalTypes.Melt : InventoryApprovalTypes.Adjustment;
        var initiator = Guid.TryParse(currentUser.UserId, out var userId) ? userId : Guid.Empty;
        await publisher.PublishAsync(new ApprovalRequestedV1(
            submissionId, type, document.Id, unit.Id, InventoryOrganizationResolver.PathIds(unit), document.TotalValue, currency, initiator, ApprovalRequiredWithoutRule: false,
            new ApprovalSummary($"{document.DraftRef} {(type == InventoryApprovalTypes.Melt ? "melt" : "adjustment")}", document.DocumentDate,
                document.Reason ?? document.Note ?? document.DocumentType, document.Lines.Count))
        {
            OrganizationId = company.Id,
        });
        await audit.RecordAsync(StockAudit.Document($"inventory.{Noun(document.DocumentType)}.submitted", document, run), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private async Task<StockDocument> RequireAsync(InventoryOrganization company, string type, Guid id, uint? rowVersion, CancellationToken cancellationToken)
    {
        var document = await Stock.GetDocumentAsync(company.Id, id, anyScope: false, cancellationToken);
        if (document is null || document.DocumentType != type)
        {
            throw new NotFoundException(type, id);
        }

        if (rowVersion is { } version)
        {
            ExpectVersion(document, version);
        }

        return document;
    }

    private void ExpectVersion(StockDocument document, uint rowVersion)
    {
        if (document.RowVersion != rowVersion)
        {
            throw new ConflictException("concurrency_conflict", "The document was changed by someone else. Reload it and try again.");
        }

        Stock.ExpectVersion(document, rowVersion);
    }

    /// <summary>Header and lines of a draft: the branch (company or a unit below it), the date (default: today), pieces by tag no.</summary>
    private async Task<(InventoryOrganization Unit, StockDocumentFacts Facts, IReadOnlyList<StockLineFacts> Lines)> DraftAsync(
        InventoryOrganization company, string type, StockDocumentInput input, CancellationToken cancellationToken)
    {
        // Karigar documents and settlements come only from Purchasing's job-work documents (KarigarJobWork.md §1.3, §2.1).
        if (!StockDocumentTypes.All.Contains(type) || StockDocumentTypes.IsFromOtherService(type))
        {
            throw new NotFoundException("Document type", type);
        }

        Guid? unitId = input.UnitId;
        if (type == StockDocumentTypes.Count)
        {
            var location = input.SourceLocationId is { } l ? (await core.Engine.MastersAsync(company.Id, cancellationToken)).Locations.GetValueOrDefault(l) : null;
            if (location is not { Active: true } || location.Type is LocationTypes.InTransit)
            {
                throw InventoryValidation.Invalid(StockErrors.LocationInvalid, "sourceLocationId", "Choose an active location of the branch.");
            }

            if (await Stock.OpenCountExistsAsync(location.Id, null, cancellationToken))
            {
                throw new ConflictException(StockErrors.CountOpen, "The location already has an open stock count.");
            }

            unitId = location.OrganizationUnitId;
        }

        var unit = await organizations.RequireUnitAsync(company, unitId ?? Guid.Empty, "unitId", cancellationToken);
        var date = input.DocumentDate ?? (await inventorySettings.GetAsync(company.Id, cancellationToken)).LocalDate(core.Clock.GetUtcNow());
        var tags = (input.Lines ?? []).Where(l => l.PieceId is null && !string.IsNullOrWhiteSpace(l.TagNo)).Select(l => l.TagNo!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var byTag = tags.Count == 0
            ? new Dictionary<string, StockPiece>(StringComparer.OrdinalIgnoreCase)
            : (await Stock.GetPiecesByTagAsync(company.Id, tags, anyScope: false, cancellationToken)).ToDictionary(p => p.TagNo, StringComparer.OrdinalIgnoreCase);
        var lines = new List<StockLineFacts>();
        var no = 0;
        foreach (var l in input.Lines ?? [])
        {
            no++;
            var pieceId = l.PieceId ?? (l.TagNo is { } tag && !string.IsNullOrWhiteSpace(tag)
                ? byTag.GetValueOrDefault(tag.Trim())?.Id ?? throw InventoryValidation.Invalid(StockErrors.LineInvalid, $"lines[{no - 1}].tagNo", $"Line {no}: tag {tag} is not a piece of your branches.")
                : null);
            var direction = l.Direction ?? DefaultDirection(type);
            var description = l.Kind == StockEngine.LotKind ? null : l.Description;
            if (direction == LineDirections.In && pieceId is null && l.LotId is null && l.Kind == StockEngine.PieceKind && string.IsNullOrWhiteSpace(description))
            {
                throw InventoryValidation.Invalid(StockErrors.LineInvalid, $"lines[{no - 1}].description", $"Line {no}: a piece needs a description.");
            }

            lines.Add(new StockLineFacts(direction, pieceId, l.LotId, l.CategoryId, l.DesignId, null, l.PurityId, description, l.StoneDetails, l.PurityPercent, l.GrossWeight, l.StoneWeight,
                l.Huid, l.CostMetal, l.CostMaking, l.CostStone, l.CostHallmark, l.CostValue, l.LocationId));
        }

        await RequireKnownAsync(company, lines, input.SourceLotId, cancellationToken);

        // The target branch of a transfer is the branch of its target location (its users receive it once dispatched).
        Guid? targetUnitId = null;
        if (type == StockDocumentTypes.Transfer && input.TargetLocationId is { } targetLocationId)
        {
            targetUnitId = (await core.Engine.MastersAsync(company.Id, cancellationToken)).Locations.GetValueOrDefault(targetLocationId)?.OrganizationUnitId
                ?? throw InventoryValidation.Invalid(StockErrors.LocationInvalid, "targetLocationId", "Choose an active location of this company.");
        }

        return (unit, new StockDocumentFacts(date, input.Reason, input.Note, targetUnitId, input.TargetLocationId, input.SourceLocationId, input.SourceLotId), lines);
    }

    /// <summary>
    /// Pieces and lots named by a draft exist in the company and in the user's branches: an unknown id is a 400 on its
    /// line, never a foreign-key failure on save. Whether they may move is checked by the preview and the posting.
    /// </summary>
    private async Task RequireKnownAsync(InventoryOrganization company, IReadOnlyList<StockLineFacts> lines, Guid? sourceLotId, CancellationToken cancellationToken)
    {
        var pieceIds = lines.Where(l => l.PieceId is not null).Select(l => l.PieceId!.Value).Distinct().ToList();
        var lotIds = lines.Where(l => l.LotId is not null).Select(l => l.LotId!.Value).Append(sourceLotId ?? Guid.Empty).Where(id => id != Guid.Empty).Distinct().ToList();
        var pieces = pieceIds.Count == 0 ? [] : (await Stock.GetPiecesAsync(company.Id, pieceIds, anyScope: false, cancellationToken)).Select(p => p.Id).ToHashSet();
        var lots = lotIds.Count == 0 ? [] : (await Stock.GetLotsAsync(company.Id, lotIds, anyScope: false, cancellationToken)).Select(l => l.Id).ToHashSet();
        if (sourceLotId is { } source && !lots.Contains(source))
        {
            throw InventoryValidation.Invalid(StockErrors.LotInvalid, "sourceLotId", "Choose an open untagged jewellery lot (specific cost) of this branch.");
        }

        var masters = await core.Engine.MastersAsync(company.Id, cancellationToken);
        var designIds = lines.Where(l => l.DesignId is not null).Select(l => l.DesignId!.Value).Distinct().ToList();
        var designs = designIds.Count == 0 ? new Dictionary<Guid, string>() : await core.Engine.DesignCodesAsync(company.Id, designIds, cancellationToken);
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var unknown = line switch
            {
                { CategoryId: { } c } when !masters.Categories.ContainsKey(c) => "categoryId",
                { PurityId: { } u } when !masters.Purities.ContainsKey(u) => "purityId",
                { LocationId: { } o } when !masters.Locations.ContainsKey(o) => "locationId",
                { DesignId: { } g } when !designs.ContainsKey(g) => "designId",
                _ => null,
            };
            if (unknown is not null)
            {
                throw InventoryValidation.Invalid(StockErrors.LineInvalid, $"lines[{i}].{unknown}", $"Line {i + 1}: the chosen master record is not known in this company.");
            }
        }

        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].PieceId is { } p && !pieces.Contains(p))
            {
                throw InventoryValidation.Invalid(StockErrors.LineInvalid, $"lines[{i}].pieceId", $"Line {i + 1}: the piece is not known in your branches.");
            }

            if (lines[i].LotId is { } l && !lots.Contains(l))
            {
                throw InventoryValidation.Invalid(StockErrors.LineInvalid, $"lines[{i}].lotId", $"Line {i + 1}: the lot is not known in your branches.");
            }
        }
    }

    private static string DefaultDirection(string type) => type is StockDocumentTypes.Transfer ? LineDirections.Out : LineDirections.In;

    private static StockLineFacts Out(Guid? pieceId, Guid? lotId, decimal? gross) =>
        new(LineDirections.Out, pieceId, lotId, null, null, null, null, null, null, null, gross, null, null, null, null, null, null, null, null);

    public static string Noun(string type) => type switch
    {
        StockDocumentTypes.Receipt => "receipt",
        StockDocumentTypes.Tagging => "tagging",
        StockDocumentTypes.Transfer => "transfer",
        StockDocumentTypes.Adjustment => "adjustment",
        StockDocumentTypes.Melt => "melt",
        StockDocumentTypes.PurchaseReturn => "purchase-return",
        StockDocumentTypes.KarigarIssue => "karigar-issue",
        StockDocumentTypes.KarigarReturn => "karigar-return",
        StockDocumentTypes.KarigarReceipt => "karigar-receipt",
        StockDocumentTypes.MetalSettlement => "metal-settlement",
        StockDocumentTypes.Sale => "sale",
        StockDocumentTypes.SaleReturn => "sale-return",
        StockDocumentTypes.OldGoldReceipt => "old-gold-receipt",
        StockDocumentTypes.CustomerMetalIssue => "customer-metal-issue",
        _ => "count",
    };

    private static StockPreviewDto ToPreview(StockRunResult run, bool cost)
    {
        return new StockPreviewDto(
            run.Lines.Select(l => new StockPreviewLineDto(l.LineNo, l.Direction, l.Kind, l.PieceId, l.LotId, l.Code, l.CategoryId, l.CategoryCode, l.GrossWeight, l.NetWeight, l.FineWeight,
                cost ? l.Value : null)).ToList(),
            cost ? run.TotalValue : null,
            run.Melt is { } m ? new MeltOutcomeDto(m.InputFine, m.OutputFine, m.LossFine, cost ? m.InputValue : null, cost ? m.LossValue : null, cost ? m.OutputValue : null) : null);
    }
}

public static class StockDocumentHandler
{
    public static Task<StockDocumentDto> Handle(CreateStockDocument command, StockDocumentService service, CancellationToken cancellationToken) => service.CreateAsync(command, cancellationToken);

    public static Task<StockDocumentDto> Handle(UpdateStockDocument command, StockDocumentService service, CancellationToken cancellationToken) => service.UpdateAsync(command, cancellationToken);

    public static Task<StockDocumentDto> Handle(CancelStockDocument command, StockDocumentService service, CancellationToken cancellationToken) => service.CancelAsync(command, cancellationToken);

    public static Task<StockPreviewDto> Handle(PreviewStockDocument command, StockDocumentService service, CancellationToken cancellationToken) => service.PreviewAsync(command, cancellationToken);

    public static Task<StockDocumentDto> Handle(PostStockDocument command, StockDocumentService service, CancellationToken cancellationToken) => service.PostAsync(command, cancellationToken);

    public static Task<StockDocumentDto> Handle(ReceiveStockTransfer command, StockDocumentService service, CancellationToken cancellationToken) => service.ReceiveAsync(command, cancellationToken);

    public static Task<CountScanResultDto> Handle(ScanCount command, StockDocumentService service, CancellationToken cancellationToken) => service.ScanAsync(command, cancellationToken);

    public static Task<StockDocumentDto> Handle(CountLot command, StockDocumentService service, CancellationToken cancellationToken) => service.CountLotAsync(command, cancellationToken);

    public static Task<CountCloseResultDto> Handle(CloseCount command, StockDocumentService service, CancellationToken cancellationToken) => service.CloseCountAsync(command, cancellationToken);

    public static Task<StockPieceDto> Handle(SetPieceHuid command, StockDocumentService service, CancellationToken cancellationToken) => service.SetHuidAsync(command, cancellationToken);
}
