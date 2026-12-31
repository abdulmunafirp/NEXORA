using FluentValidation;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents.Purchasing;
using Nexora.Purchasing.Application.Bills;
using Nexora.Purchasing.Application.Organizations;
using Nexora.Purchasing.Domain;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.JobWork;
using Nexora.Purchasing.Domain.Organizations;
using Nexora.Purchasing.Domain.Returns;

namespace Nexora.Purchasing.Application.JobWork;

/// <summary>
/// A metal document line as entered: an issue names the lot and the gross weight taken; a return names category, karat, measured purity %,
/// gross weight and the receiving location.
/// </summary>
public sealed record MetalLineInput(Guid? LotId, Guid? CategoryId, Guid? PurityId, decimal? PurityPercent, decimal? GrossWeight, Guid? LocationId);

/// <summary>A metal issue or return as entered (KarigarJobWork.md §1.3); <c>DocumentDate</c> null = today.</summary>
public sealed record MetalDocumentInput(
    string? Kind, Guid? UnitId, Guid? PartyId, DateOnly? DocumentDate, Guid? JobOrderId, string? Note, IReadOnlyList<MetalLineInput>? Lines);

public sealed class MetalDocumentInputValidator : AbstractValidator<MetalDocumentInput>
{
    public MetalDocumentInputValidator()
    {
        RuleFor(d => d.Kind).Must(k => k is not null && MetalDocumentKinds.All.Contains(k)).WithErrorCode(JobWorkErrors.LineInvalid).WithMessage("The kind is Issue or Return.");
        RuleFor(d => d.UnitId).NotNull().WithErrorCode(BillErrors.UnitInvalid).WithMessage("Choose the branch.");
        RuleFor(d => d.PartyId).NotNull().WithErrorCode(JobWorkErrors.KarigarInvalid).WithMessage("Choose the karigar.");
        RuleFor(d => d.Note).MaximumLength(KarigarMetalDocument.NoteMaxLength);
        RuleFor(d => d.Lines).NotEmpty().WithErrorCode(JobWorkErrors.LineInvalid).WithMessage("Add at least one line.")
            .Must(l => l is null || l.Count <= KarigarMetalDocument.MaxLines).WithErrorCode(JobWorkErrors.LineInvalid)
            .WithMessage($"A metal document has at most {KarigarMetalDocument.MaxLines} lines.");
        RuleForEach(d => d.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.GrossWeight).Must(w => w is > 0 && BillMath.IsWeight(w.Value)).WithErrorCode(JobWorkErrors.LineInvalid)
                .WithMessage("The gross weight is above 0 grams with at most 3 decimals.");
            line.RuleFor(l => l.PurityPercent).Must(p => p is null or (> 0 and <= 100)).WithErrorCode(JobWorkErrors.LineInvalid)
                .WithMessage("The purity is above 0 and at most 100 %.");
        });
        RuleForEach(d => d.Lines).Must((d, l) => d.Kind != MetalDocumentKinds.Issue || l.LotId is not null).WithErrorCode(JobWorkErrors.LineInvalid)
            .WithMessage("An issue line takes metal of a lot.");
        RuleForEach(d => d.Lines).Must((d, l) => d.Kind != MetalDocumentKinds.Return || (l.CategoryId is not null && l.LocationId is not null))
            .WithErrorCode(JobWorkErrors.LineInvalid).WithMessage("A return line needs the category and the receiving location.");
    }
}

public sealed record CreateMetalDocument(MetalDocumentInput Document);

public sealed record UpdateMetalDocument(Guid Id, MetalDocumentInput Document, uint RowVersion);

public sealed record CancelMetalDocument(Guid Id, uint RowVersion);

public sealed record PostMetalDocument(Guid Id, uint RowVersion);

public sealed record RetryMetalDocumentStock(Guid Id, uint RowVersion);

public sealed record PreviewMetalDocument(MetalDocumentInput Document);

public sealed class CreateMetalDocumentValidator : AbstractValidator<CreateMetalDocument>
{
    public CreateMetalDocumentValidator() => RuleFor(c => c.Document).NotNull().SetValidator(new MetalDocumentInputValidator());
}

public sealed class UpdateMetalDocumentValidator : AbstractValidator<UpdateMetalDocument>
{
    public UpdateMetalDocumentValidator() => RuleFor(c => c.Document).NotNull().SetValidator(new MetalDocumentInputValidator());
}

public sealed class PreviewMetalDocumentValidator : AbstractValidator<PreviewMetalDocument>
{
    public PreviewMetalDocumentValidator() => RuleFor(c => c.Document).NotNull().SetValidator(new MetalDocumentInputValidator());
}

/// <summary>A metal document computed from its input: branch, karigar, date, metal, lines and the karigar's balance. Nothing is saved.</summary>
public sealed record DraftedMetalDocument(
    PurchasingOrganization Unit, KarigarSnapshot Karigar, JobWorkDate Date, JobOrder? Order, Guid MetalId, string? MetalCode, IReadOnlyList<MetalLineValues> Lines,
    decimal BalanceBefore)
{
    public decimal TotalFine => Lines.Sum(l => l.FineWeight);
}

/// <summary>
/// Computes a metal issue / return (KarigarJobWork.md §1.3): issue lines take open <c>Metal</c> lots of the branch (not at a karigar, in transit or
/// melting; 409 <c>stock.lot_insufficient</c> above the open weight); return lines bring a metal category at its measured purity to a
/// branch location (400 <c>jobwork.location_invalid</c>); one metal per document (400 <c>jobwork.metal_mixed</c>). An issue is refused while
/// metal is owed (409 <c>jobwork.metal_owed</c>), a return above the karigar's holding (409 <c>jobwork.metal_exceeds_balance</c>).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class MetalDocumentDrafter(
    PurchasingOrganizationResolver organizations, IJobWorkRepository jobWork, IInventoryCatalogue inventory, IStockDirectory stock, JobWorkSupport support)
{
    public async Task<DraftedMetalDocument> DraftAsync(PurchasingOrganization company, MetalDocumentInput input, bool forSave, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(input);
        var issue = input.Kind == MetalDocumentKinds.Issue;
        var unit = await organizations.RequireUnitAsync(company, input.UnitId ?? Guid.Empty, "unitId", cancellationToken);
        support.RequireVisible(company, unit, MetalDocumentService.EntityType);
        var karigar = await support.RequireKarigarAsync(company, unit, input.PartyId, cancellationToken);
        var date = await support.DateAsync(company, input.DocumentDate, "documentDate", forSave, cancellationToken);
        JobOrder? order = null;
        if (input.JobOrderId is { } orderId)
        {
            order = await jobWork.GetOrderAsync(company.Id, orderId, cancellationToken) ?? throw new NotFoundException("Job order", orderId);
            if (order.Status != JobOrderStatuses.Open || order.PartyId != karigar.Id || order.OrganizationUnitId != unit.Id)
            {
                throw new DomainException(JobWorkErrors.OrderInvalid, "Choose an open job order of this karigar and branch.");
            }
        }

        var entered = input.Lines ?? [];
        var categories = (await inventory.GetCategoriesAsync(company.Id, [], cancellationToken)).ToDictionary(c => c.Id);
        var lines = issue ? await IssueLinesAsync(company, unit, entered, categories, cancellationToken) : await ReturnLinesAsync(company, unit, entered, categories, cancellationToken);
        var metals = lines.Select(l => categories[l.CategoryId].MetalId).Distinct().ToList();
        if (metals.Count != 1 || metals[0] is null)
        {
            throw new DomainException(JobWorkErrors.MetalMixed, "The lines of a metal document are of one metal.");
        }

        var metalId = metals[0]!.Value;
        if (order is not null && order.Lines.Any(l => l.MetalId != metalId))
        {
            throw new DomainException(JobWorkErrors.OrderInvalid, "The job order is of another metal.");
        }

        var balance = await jobWork.FindBalanceAsync(company.Id, unit.Id, karigar.Id, metalId, cancellationToken);
        var before = balance?.FineBalance ?? 0m;
        var total = lines.Sum(l => l.FineWeight);
        if (issue && (before < 0 || balance?.OwedFine > 0))
        {
            throw new DomainException(JobWorkErrors.MetalOwed, $"{-before} g fine is owed to the karigar; settle the owed metal before issuing more.");
        }

        if (!issue && total > Math.Max(before, 0m))
        {
            throw new DomainException(JobWorkErrors.MetalExceedsBalance, $"The karigar holds {Math.Max(before, 0m)} g fine of this metal in the branch; {total} g cannot be returned.");
        }

        return new DraftedMetalDocument(
            unit, new KarigarSnapshot(karigar.Id, karigar.Name, karigar.Code), date, order, metalId, categories[lines[0].CategoryId].MetalCode, lines, before);
    }

    private async Task<IReadOnlyList<MetalLineValues>> IssueLinesAsync(
        PurchasingOrganization company, PurchasingOrganization unit, IReadOnlyList<MetalLineInput> entered, IReadOnlyDictionary<Guid, CategoryFacts> categories,
        CancellationToken cancellationToken)
    {
        var lotIds = entered.Select(l => l.LotId ?? Guid.Empty).Distinct().ToList();
        var lots = (await stock.GetOpenLotsAsync(company.Id, lotIds, cancellationToken)).ToDictionary(l => l.Id);
        var taken = new Dictionary<Guid, decimal>();
        var values = new List<MetalLineValues>();
        var no = 1;
        foreach (var line in entered)
        {
            var lot = line.LotId is { } lotId ? lots.GetValueOrDefault(lotId) : null;
            var category = lot is null ? null : categories.GetValueOrDefault(lot.CategoryId);
            if (lot is null || lot.UnitId != unit.Id || category?.Kind != "Metal" || lot.PurityId is null || BillDrafter.RefusedLocationTypes.Contains(lot.LocationType))
            {
                throw PurchasingValidation.Invalid(JobWorkErrors.LineInvalid, $"lines[{no - 1}].lotId",
                    $"Line {no}: choose an open metal lot of the branch (not with a karigar, in transit or melting).");
            }

            var gross = line.GrossWeight ?? 0m;
            taken[lot.Id] = taken.GetValueOrDefault(lot.Id) + gross;
            if (taken[lot.Id] > lot.OpenGrossWeight)
            {
                throw new DomainException(JobWorkErrors.LotInsufficient, $"Lot {lot.LotNo} has {lot.OpenGrossWeight} g open; {taken[lot.Id]} g cannot be issued.");
            }

            values.Add(new MetalLineValues(lot.Id, lot.LotNo, lot.CategoryId, category.Code, lot.PurityId.Value, lot.PurityPercent, gross, BillMath.Fine(gross, lot.PurityPercent),
                null));
            no++;
        }

        return values;
    }

    private async Task<IReadOnlyList<MetalLineValues>> ReturnLinesAsync(
        PurchasingOrganization company, PurchasingOrganization unit, IReadOnlyList<MetalLineInput> entered, IReadOnlyDictionary<Guid, CategoryFacts> categories,
        CancellationToken cancellationToken)
    {
        var locationIds = entered.Select(l => l.LocationId ?? Guid.Empty).Distinct().ToList();
        var locationsTask = inventory.GetLocationsAsync(company.Id, unit.Id, locationIds, cancellationToken);
        var puritiesTask = inventory.GetPuritiesAsync(company.Id, null, cancellationToken);
        await Task.WhenAll(locationsTask, puritiesTask);
        var locations = (await locationsTask).ToDictionary(l => l.Id);
        var purities = (await puritiesTask).ToDictionary(p => p.Id);
        var values = new List<MetalLineValues>();
        var no = 1;
        foreach (var line in entered)
        {
            var category = line.CategoryId is { } cid ? categories.GetValueOrDefault(cid) : null;
            if (category is not { Active: true, Kind: "Metal", MetalId: not null })
            {
                throw PurchasingValidation.Invalid(JobWorkErrors.LineInvalid, $"lines[{no - 1}].categoryId", $"Line {no}: choose an active metal category.");
            }

            var purity = (line.PurityId ?? category.PurityId) is { } pid ? purities.GetValueOrDefault(pid) : null;
            if (purity is not { Active: true } || purity.MetalId != category.MetalId)
            {
                throw PurchasingValidation.Invalid(JobWorkErrors.LineInvalid, $"lines[{no - 1}].purityId", $"Line {no}: choose a karat of the category's metal ({category.MetalCode}).");
            }

            var location = line.LocationId is { } lid ? locations.GetValueOrDefault(lid) : null;
            if (location is null || !location.Active || location.UnitId != unit.Id || BillDrafter.RefusedLocationTypes.Contains(location.LocationType))
            {
                throw new DomainException(JobWorkErrors.LocationInvalid, $"Line {no}: choose an active location of the branch (not a karigar, transit or melting location).");
            }

            var gross = line.GrossWeight ?? 0m;
            var percent = line.PurityPercent ?? purity.PurityPercent;
            values.Add(new MetalLineValues(null, null, category.Id, category.Code, purity.Id, percent, gross, BillMath.Fine(gross, percent), location.Id));
            no++;
        }

        return values;
    }
}

public sealed record MetalLineDto(
    Guid Id, int LineNo, Guid? LotId, string? LotNumber, Guid CategoryId, string CategoryCode, Guid PurityId, decimal PurityPercent, decimal GrossWeight, decimal FineWeight,
    Guid? LocationId, decimal? StockValue);

/// <summary>A metal issue or return; stock values are null without <c>inventory.cost.view</c>.</summary>
public sealed record MetalDocumentDto(
    Guid Id, string Kind, string? Number, string DraftRef, string Status, Guid UnitId, string? UnitName, Guid PartyId, string PartyName, string PartyCode, Guid? JobOrderId,
    string? JobOrderNumber, DateOnly DocumentDate, Guid YearId, Guid MetalId, decimal TotalFineWeight, decimal? StockValue, string StockStatus, Guid? StockDocumentId,
    string? StockDocumentNumber, string? StockMessage, string AccountingStatus, Guid? JournalId, string? JournalNumber, string? AccountingMessage, DateTimeOffset? PostedAt,
    string? PostedBy, string? Note, DateTimeOffset CreatedAt, string? CreatedBy, DateTimeOffset? ModifiedAt, string? ModifiedBy, uint RowVersion, IReadOnlyList<MetalLineDto> Lines);

public sealed record MetalDocumentSummaryDto(
    Guid Id, string Kind, string? Number, string DraftRef, string Status, Guid UnitId, string? UnitName, Guid PartyId, string PartyName, string PartyCode, string? JobOrderNumber,
    DateOnly DocumentDate, decimal TotalFineWeight, string StockStatus, string? StockDocumentNumber, string AccountingStatus, string? JournalNumber, DateTimeOffset CreatedAt);

public sealed record MetalPreviewLineDto(int LineNo, Guid? LotId, string? LotNumber, string CategoryCode, decimal PurityPercent, decimal GrossWeight, decimal FineWeight);

/// <summary>What the drawer shows: fine weights and the karigar's balance before and after (Dr +, Cr −). Nothing is saved.</summary>
public sealed record MetalPreviewDto(
    string Kind, Guid UnitId, Guid MetalId, string? MetalCode, DateOnly DocumentDate, string YearCode, bool PeriodOpen, decimal TotalFineWeight, decimal BalanceBefore,
    decimal BalanceAfter, IReadOnlyList<MetalPreviewLineDto> Lines);

public sealed record ListMetalDocuments(
    string? Search = null, string? Kind = null, string? Status = null, string? StockStatus = null, Guid? UnitId = null, Guid? PartyId = null, Guid? JobOrderId = null,
    DateOnly? From = null, DateOnly? To = null, string? SortBy = null, bool Descending = true, int PageNumber = PagingLimits.MinPageNumber,
    int PageSize = PagingLimits.DefaultPageSize);

public sealed class ListMetalDocumentsValidator : AbstractValidator<ListMetalDocuments>
{
    public ListMetalDocumentsValidator()
    {
        RuleFor(q => q.PageNumber).ValidPageNumber();
        RuleFor(q => q.PageSize).ValidPageSize();
        RuleFor(q => q.Search).MaximumLength(100);
        RuleFor(q => q.Kind).Must(k => k is null || MetalDocumentKinds.All.Contains(k)).WithMessage("Unknown kind.");
        RuleFor(q => q.Status).Must(s => s is null || JobWorkDocumentStatuses.All.Contains(s)).WithMessage("Unknown status.");
        RuleFor(q => q.StockStatus)
            .Must(s => s is null or ReturnStockStatuses.NotRequired or ReturnStockStatuses.Pending or ReturnStockStatuses.Issued or ReturnStockStatuses.Failed)
            .WithMessage("Unknown stock status.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithName("from").WithMessage("'From' must not be after 'To'.");
    }
}

public sealed record GetMetalDocument(Guid Id);

public sealed record ExportMetalDocuments(
    string? Search = null, string? Kind = null, string? Status = null, string? StockStatus = null, Guid? UnitId = null, Guid? PartyId = null, Guid? JobOrderId = null,
    DateOnly? From = null, DateOnly? To = null);

/// <summary>
/// Metal issues and returns (KarigarJobWork.md §1.3): drafts, preview, cancel, posting without Workflow (J11: balance row lock, re-check, number,
/// ledger, balance, <c>JobWorkMetalPostedV1</c> to Inventory), <i>Retry stock</i>, reads and export.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class MetalDocumentService(
    CompanyGuard guard, MetalDocumentDrafter drafter, IPurchasingOrganizationRepository units, IJobWorkRepository jobWork, JobWorkSupport support,
    IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork)
{
    public const string EntityType = "KarigarMetalDocument";

    public Task<MetalDocumentDto> CreateAsync(CreateMetalDocument command, CancellationToken cancellationToken) => JobWorkFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var d = await drafter.DraftAsync(company, command.Document, forSave: true, cancellationToken);
        var document = KarigarMetalDocument.Draft(
            company.Id, d.Unit.Id, command.Document.Kind!, d.Karigar, d.Date.Date, d.Date.Year.YearId, d.Order?.Id, d.Order?.Number, d.MetalId, command.Document.Note, d.Lines);
        jobWork.Add(document);
        await audit.RecordAsync(Entry("created", document), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await DetailAsync(document, cancellationToken);
    });

    public Task<MetalDocumentDto> UpdateAsync(UpdateMetalDocument command, CancellationToken cancellationToken) => JobWorkFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var document = await RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        document.EnsureStatus(JobWorkDocumentStatuses.Draft);
        if (command.Document.Kind != document.Kind)
        {
            throw PurchasingValidation.Invalid(JobWorkErrors.LineInvalid, "kind", "The kind of a metal document does not change.");
        }

        var d = await drafter.DraftAsync(company, command.Document, forSave: true, cancellationToken);
        var before = Values(document);
        document.Apply(d.Unit.Id, d.Karigar, d.Date.Date, d.Date.Year.YearId, d.Order?.Id, d.Order?.Number, d.MetalId, command.Document.Note, d.Lines);
        await audit.RecordAsync(PurchasingAudit.Entry(
            $"purchasing.{Noun(document)}.updated", $"Metal {document.Kind.ToLowerInvariant()} {document.DraftRef} changed.", document.Id, before, Values(document), EntityType),
            cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await DetailAsync(document, cancellationToken);
    });

    public Task<MetalDocumentDto> CancelAsync(CancelMetalDocument command, CancellationToken cancellationToken) => JobWorkFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var document = await RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        document.Cancel();
        await audit.RecordAsync(Entry("cancelled", document), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await DetailAsync(document, cancellationToken);
    });

    /// <summary>
    /// Posts a draft in one transaction: the karigar's balance row (<c>FOR UPDATE</c>), the re-check, the number (<c>MI/</c> or <c>MR/</c>), the
    /// ledger row and balance, Posted with stock Pending, <c>JobWorkMetalPostedV1</c> and the audit in the outbox.
    /// </summary>
    public Task<MetalDocumentDto> PostAsync(PostMetalDocument command, CancellationToken cancellationToken) => JobWorkFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var document = await RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        document.EnsureStatus(JobWorkDocumentStatuses.Draft);
        await using (var transaction = await jobWork.BeginTransactionAsync(cancellationToken))
        {
            var at = support.Now;
            var balance = await jobWork.LockBalanceAsync(company.Id, document.OrganizationUnitId, document.PartyId, document.MetalId, at, cancellationToken);
            var d = await drafter.DraftAsync(company, InputOf(document), forSave: true, cancellationToken);
            document.Apply(d.Unit.Id, d.Karigar, d.Date.Date, d.Date.Year.YearId, d.Order?.Id, d.Order?.Number, d.MetalId, document.Note, d.Lines);
            // The refreshed draft lines are saved while the document is still a Draft: the line guard refuses line changes of a Posted document.
            await unitOfWork.SaveChangesAsync(cancellationToken);
            var number = await support.NumberAsync(company, d.Unit, document.DocumentType, s => document.IsIssue ? s.MetalIssueFormat : s.MetalReturnFormat, d.Date.Year,
                document.DocumentDate, cancellationToken);
            var fine = document.TotalFineWeight;
            if (document.IsIssue)
            {
                balance.Debit(fine, at);
            }
            else
            {
                balance.Return(fine, at);
            }

            jobWork.Add(KarigarMetalLedgerEntry.Create(
                balance, document.DocumentDate, document.DocumentType, document.Id, number, document.IsIssue ? fine : 0m, document.IsIssue ? 0m : fine, 0m, support.Actor, at));
            document.Post(number, support.Actor, at);
            await publisher.PublishAsync(Stock(document));
            await audit.RecordAsync(Entry("posted", document), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return await DetailAsync(document, cancellationToken);
    });

    /// <summary><i>Retry stock</i>: a document whose stock posting Inventory refused waits again and <c>JobWorkMetalPostedV1</c> is published again.</summary>
    public Task<MetalDocumentDto> RetryStockAsync(RetryMetalDocumentStock command, CancellationToken cancellationToken) => JobWorkFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var document = await RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        document.RetryStock();
        await publisher.PublishAsync(Stock(document));
        await audit.RecordAsync(Entry("stock-retried", document), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await DetailAsync(document, cancellationToken);
    });

    public Task<MetalPreviewDto> PreviewAsync(PreviewMetalDocument command, CancellationToken cancellationToken) => JobWorkFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var d = await drafter.DraftAsync(company, command.Document, forSave: false, cancellationToken);
        var issue = command.Document.Kind == MetalDocumentKinds.Issue;
        var no = 1;
        return new MetalPreviewDto(
            command.Document.Kind!, d.Unit.Id, d.MetalId, d.MetalCode, d.Date.Date, d.Date.Year.YearCode, d.Date.PeriodOpen, d.TotalFine, d.BalanceBefore,
            issue ? d.BalanceBefore + d.TotalFine : d.BalanceBefore - d.TotalFine,
            d.Lines.Select(l => new MetalPreviewLineDto(no++, l.LotId, l.LotNumber, l.CategoryCode, l.PurityPercent, l.GrossWeight, l.FineWeight)).ToList());
    });

    public async Task<MetalDocumentDto> GetAsync(GetMetalDocument query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var document = await jobWork.GetMetalDocumentAsync(company.Id, query.Id, cancellationToken) ?? throw new NotFoundException("Metal document", query.Id);
        return await DetailAsync(document, cancellationToken);
    }

    public async Task<PagedResult<MetalDocumentSummaryDto>> ListAsync(ListMetalDocuments query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (items, total) = await jobWork.ListMetalDocumentsAsync(company.Id, new MetalDocumentListFilter(
            query.Search, query.Kind, query.Status, query.StockStatus, query.UnitId, query.PartyId, query.JobOrderId, query.From, query.To, query.SortBy, query.Descending,
            query.PageNumber, query.PageSize), null, cancellationToken);
        return new PagedResult<MetalDocumentSummaryDto>(await SummariesAsync(items, cancellationToken), query.PageNumber, query.PageSize, total);
    }

    public async Task<IReadOnlyList<MetalDocumentSummaryDto>> ExportRowsAsync(ExportMetalDocuments query, int maxRows, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (items, _) = await jobWork.ListMetalDocumentsAsync(company.Id, new MetalDocumentListFilter(
            query.Search, query.Kind, query.Status, query.StockStatus, query.UnitId, query.PartyId, query.JobOrderId, query.From, query.To, null, true, 1, maxRows + 1),
            maxRows + 1, cancellationToken);
        return await SummariesAsync(items, cancellationToken);
    }

    public async Task<MetalDocumentDto> DetailAsync(KarigarMetalDocument document, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        var unit = await units.GetAsync(document.OrganizationUnitId, cancellationToken);
        var cost = await support.CostVisibleAsync(cancellationToken);
        var d = document;
        return new MetalDocumentDto(
            d.Id, d.Kind, d.Number, d.DraftRef, d.Status, d.OrganizationUnitId, unit?.Name, d.PartyId, d.PartyName, d.PartyCode, d.JobOrderId, d.JobOrderNumber, d.DocumentDate,
            d.YearId, d.MetalId, d.TotalFineWeight, JobWorkSupport.Masked(d.StockValue, cost), d.StockStatus, d.StockDocumentId, d.StockDocumentNumber, d.StockMessage,
            d.AccountingStatus, d.JournalId, d.JournalNumber, d.AccountingMessage, d.PostedAt, d.PostedBy, d.Note, d.CreatedAt, d.CreatedBy, d.ModifiedAt, d.ModifiedBy,
            d.RowVersion,
            d.Lines.OrderBy(l => l.LineNo).Select(l => new MetalLineDto(
                l.Id, l.LineNo, l.LotId, l.LotNumber, l.CategoryId, l.CategoryCode, l.PurityId, l.PurityPercent, l.GrossWeight, l.FineWeight, l.LocationId,
                JobWorkSupport.Masked(l.StockValue, cost))).ToList());
    }

    /// <summary>The document of the user's company and branch scope, at the version the client read.</summary>
    public async Task<KarigarMetalDocument> RequireAsync(PurchasingOrganization company, Guid id, uint rowVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        var document = await jobWork.GetMetalDocumentAsync(company.Id, id, cancellationToken) ?? throw new NotFoundException("Metal document", id);
        if (document.RowVersion != rowVersion)
        {
            throw new ConflictException("concurrency_conflict", "The metal document was changed by someone else. Reload it and try again.");
        }

        jobWork.ExpectVersion(document, rowVersion);
        return document;
    }

    /// <summary>The stored document as input (the re-check of the posting).</summary>
    public static MetalDocumentInput InputOf(KarigarMetalDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return new MetalDocumentInput(
            document.Kind, document.OrganizationUnitId, document.PartyId, document.DocumentDate, document.JobOrderId, document.Note,
            document.Lines.OrderBy(l => l.LineNo).Select(l => document.IsIssue
                ? new MetalLineInput(l.LotId, null, null, null, l.GrossWeight, null)
                : new MetalLineInput(null, l.CategoryId, l.PurityId, l.PurityPercent, l.GrossWeight, l.LocationId)).ToList());
    }

    /// <summary>The operational event Inventory posts the <c>KarigarIssue</c> / <c>KarigarReturn</c> document from.</summary>
    public static JobWorkMetalPostedV1 Stock(KarigarMetalDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return new JobWorkMetalPostedV1(
            document.Id, document.Kind, document.Number!, document.OrganizationUnitId, document.DocumentDate, document.PartyId, document.PartyCode, document.PartyName,
            document.MetalId,
            document.Lines.OrderBy(l => l.LineNo).Select(l => new JobWorkMetalLine(
                l.Id, l.LineNo, document.IsIssue ? l.LotId : null, l.CategoryId, l.PurityId, l.PurityPercent, l.GrossWeight, l.FineWeight, l.LocationId)).ToList())
        {
            OrganizationId = document.OrganizationId,
        };
    }

    public static string Noun(KarigarMetalDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return document.IsIssue ? "metal-issue" : "metal-return";
    }

    public static AuditEntry Entry(string verb, KarigarMetalDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return PurchasingAudit.Entry(
            $"purchasing.{Noun(document)}.{verb}", $"Metal {document.Kind.ToLowerInvariant()} {document.Number ?? document.DraftRef} {verb}.", document.Id, null, Values(document),
            EntityType);
    }

    /// <summary>Audit values (weights, no stock value).</summary>
    public static Dictionary<string, object?> Values(KarigarMetalDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return new Dictionary<string, object?>
        {
            ["kind"] = document.Kind,
            ["number"] = document.Number,
            ["draftRef"] = document.DraftRef,
            ["status"] = document.Status,
            ["unitId"] = document.OrganizationUnitId,
            ["partyId"] = document.PartyId,
            ["partyCode"] = document.PartyCode,
            ["jobOrderId"] = document.JobOrderId,
            ["documentDate"] = PurchasingFormat.Date(document.DocumentDate),
            ["metalId"] = document.MetalId,
            ["totalFineWeight"] = PurchasingFormat.Number(document.TotalFineWeight),
            ["stockStatus"] = document.StockStatus,
            ["lines"] = document.Lines.OrderBy(l => l.LineNo).Select(l => new
            {
                l.LotId,
                l.CategoryCode,
                GrossWeight = PurchasingFormat.Number(l.GrossWeight),
                FineWeight = PurchasingFormat.Number(l.FineWeight),
                l.LocationId,
            }).ToList(),
        };
    }

    private async Task<IReadOnlyList<MetalDocumentSummaryDto>> SummariesAsync(IReadOnlyList<KarigarMetalDocument> items, CancellationToken cancellationToken)
    {
        var names = new Dictionary<Guid, string?>();
        foreach (var unitId in items.Select(d => d.OrganizationUnitId).Distinct())
        {
            names[unitId] = (await units.GetAsync(unitId, cancellationToken))?.Name;
        }

        return items.Select(d => new MetalDocumentSummaryDto(
            d.Id, d.Kind, d.Number, d.DraftRef, d.Status, d.OrganizationUnitId, names.GetValueOrDefault(d.OrganizationUnitId), d.PartyId, d.PartyName, d.PartyCode,
            d.JobOrderNumber, d.DocumentDate, d.TotalFineWeight, d.StockStatus, d.StockDocumentNumber, d.AccountingStatus, d.JournalNumber, d.CreatedAt)).ToList();
    }
}

public static class MetalDocumentHandler
{
    public static Task<MetalDocumentDto> Handle(CreateMetalDocument command, MetalDocumentService service, CancellationToken cancellationToken) =>
        service.CreateAsync(command, cancellationToken);

    public static Task<MetalDocumentDto> Handle(UpdateMetalDocument command, MetalDocumentService service, CancellationToken cancellationToken) =>
        service.UpdateAsync(command, cancellationToken);

    public static Task<MetalDocumentDto> Handle(CancelMetalDocument command, MetalDocumentService service, CancellationToken cancellationToken) =>
        service.CancelAsync(command, cancellationToken);

    public static Task<MetalDocumentDto> Handle(PostMetalDocument command, MetalDocumentService service, CancellationToken cancellationToken) =>
        service.PostAsync(command, cancellationToken);

    public static Task<MetalDocumentDto> Handle(RetryMetalDocumentStock command, MetalDocumentService service, CancellationToken cancellationToken) =>
        service.RetryStockAsync(command, cancellationToken);

    public static Task<MetalPreviewDto> Handle(PreviewMetalDocument command, MetalDocumentService service, CancellationToken cancellationToken) =>
        service.PreviewAsync(command, cancellationToken);

    public static Task<MetalDocumentDto> Handle(GetMetalDocument query, MetalDocumentService service, CancellationToken cancellationToken) =>
        service.GetAsync(query, cancellationToken);

    public static Task<PagedResult<MetalDocumentSummaryDto>> Handle(ListMetalDocuments query, MetalDocumentService service, CancellationToken cancellationToken) =>
        service.ListAsync(query, cancellationToken);

    public static async Task<ExportResult<MetalDocumentSummaryDto>> Handle(
        ExportMetalDocuments query, MetalDocumentService service, IAuditPublisher audit, IUnitOfWork unitOfWork, IOptions<ExportOptions> options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var result = ExportResult<MetalDocumentSummaryDto>.FromList(await service.ExportRowsAsync(query, options.Value.MaxRows, cancellationToken), options.Value.MaxRows);
        var filters = new Dictionary<string, object?>
        {
            ["search"] = query.Search,
            ["kind"] = query.Kind,
            ["status"] = query.Status,
            ["stockStatus"] = query.StockStatus,
            ["unitId"] = query.UnitId,
            ["partyId"] = query.PartyId,
            ["jobOrderId"] = query.JobOrderId,
            ["from"] = query.From is { } f ? PurchasingFormat.Date(f) : null,
            ["to"] = query.To is { } t ? PurchasingFormat.Date(t) : null,
        };
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.Transaction, "purchasing.metal-document.exported", MetalDocumentService.EntityType, result, filters),
            cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }
}
