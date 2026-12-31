using FluentValidation;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents.Purchasing;
using Nexora.Purchasing.Application.Organizations;
using Nexora.Purchasing.Domain;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.JobWork;
using Nexora.Purchasing.Domain.Organizations;

namespace Nexora.Purchasing.Application.JobWork;

/// <summary>A job order line as entered; empty wastage / making take the category's defaults, an empty karat the category's purity.</summary>
public sealed record JobOrderLineInput(
    Guid? CategoryId, Guid? PurityId, string? Description, int? PiecesOrdered, decimal? EstGrossWeight, decimal? EstNetWeight, decimal? WastagePercent, decimal? MakingPerGram,
    string? StoneDetails);

/// <summary>A job order as entered (KarigarJobWork.md §1.2); <c>OrderDate</c> null = today.</summary>
public sealed record JobOrderInput(Guid? UnitId, Guid? PartyId, DateOnly? OrderDate, DateOnly? PromisedDate, string? Note, IReadOnlyList<JobOrderLineInput>? Lines);

public sealed class JobOrderInputValidator : AbstractValidator<JobOrderInput>
{
    public JobOrderInputValidator()
    {
        RuleFor(o => o.UnitId).NotNull().WithErrorCode(BillErrors.UnitInvalid).WithMessage("Choose the branch.");
        RuleFor(o => o.PartyId).NotNull().WithErrorCode(JobWorkErrors.KarigarInvalid).WithMessage("Choose the karigar.");
        RuleFor(o => o.Note).MaximumLength(JobOrder.NoteMaxLength);
        RuleFor(o => o).Must(o => o.PromisedDate is null || o.OrderDate is null || o.PromisedDate >= o.OrderDate).WithName("promisedDate")
            .WithErrorCode(BillErrors.DateInvalid).WithMessage("The promised date is on or after the order date.");
        RuleFor(o => o.Lines).NotEmpty().WithErrorCode(JobWorkErrors.LineInvalid).WithMessage("Add at least one line.")
            .Must(l => l is null || l.Count <= JobOrder.MaxLines).WithErrorCode(JobWorkErrors.LineInvalid).WithMessage($"A job order has at most {JobOrder.MaxLines} lines.");
        RuleForEach(o => o.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.CategoryId).NotNull().WithErrorCode(JobWorkErrors.LineInvalid).WithMessage("Choose the category.");
            line.RuleFor(l => l.Description).MaximumLength(JobOrder.DescriptionMaxLength).WithErrorCode(JobWorkErrors.LineInvalid);
            line.RuleFor(l => l.StoneDetails).MaximumLength(JobOrder.StoneDetailsMaxLength).WithErrorCode(JobWorkErrors.LineInvalid);
            line.RuleFor(l => l.PiecesOrdered).Must(p => p is null or (>= 1 and <= 10000)).WithErrorCode(JobWorkErrors.LineInvalid).WithMessage("Order 1 to 10000 pieces.");
            line.RuleFor(l => l.WastagePercent).Must(w => w is null || (w >= 0 && w <= JobWorkMath.MaxWastagePercent)).WithErrorCode(JobWorkErrors.LineInvalid)
                .WithMessage($"The wastage allowance is 0 to {JobWorkMath.MaxWastagePercent} %.");
            line.RuleFor(l => l.MakingPerGram).Must(m => m is null || m >= 0).WithErrorCode(JobWorkErrors.LineInvalid).WithMessage("The making charge per gram is zero or more.");
            line.RuleFor(l => l.EstGrossWeight).Must(w => w is null || (w >= 0 && BillMath.IsWeight(w.Value))).WithErrorCode(JobWorkErrors.LineInvalid)
                .WithMessage("Weights are grams with at most 3 decimals.");
            line.RuleFor(l => l.EstNetWeight).Must(w => w is null || (w >= 0 && BillMath.IsWeight(w.Value))).WithErrorCode(JobWorkErrors.LineInvalid)
                .WithMessage("Weights are grams with at most 3 decimals.");
        });
    }
}

public sealed record CreateJobOrder(JobOrderInput Order);

public sealed record UpdateJobOrder(Guid Id, JobOrderInput Order, uint RowVersion);

public sealed record CancelJobOrder(Guid Id, uint RowVersion);

public sealed record ConfirmJobOrder(Guid Id, uint RowVersion);

public sealed record CompleteJobOrder(Guid Id, uint RowVersion);

public sealed class CreateJobOrderValidator : AbstractValidator<CreateJobOrder>
{
    public CreateJobOrderValidator() => RuleFor(c => c.Order).NotNull().SetValidator(new JobOrderInputValidator());
}

public sealed class UpdateJobOrderValidator : AbstractValidator<UpdateJobOrder>
{
    public UpdateJobOrderValidator() => RuleFor(c => c.Order).NotNull().SetValidator(new JobOrderInputValidator());
}

public sealed record JobOrderLineDto(
    Guid Id, int LineNo, Guid CategoryId, string CategoryCode, Guid MetalId, Guid PurityId, decimal PurityPercent, string Description, string? StoneDetails, int PiecesOrdered,
    int PiecesReceived, int PiecesOpen, decimal? EstGrossWeight, decimal? EstNetWeight, decimal WastagePercent, decimal MakingPerGram);

/// <summary>A metal document or receipt as listed on its job order.</summary>
public sealed record JobOrderDocumentDto(Guid Id, string DocumentType, string? Number, string DraftRef, string Status, DateOnly Date, decimal FineWeight, string StockStatus);

public sealed record JobOrderDto(
    Guid Id, string? Number, string DraftRef, string Status, Guid UnitId, string? UnitName, Guid PartyId, string PartyName, string PartyCode, DateOnly OrderDate,
    DateOnly? PromisedDate, Guid YearId, string? Note, DateTimeOffset? ConfirmedAt, string? ConfirmedBy, DateTimeOffset? CompletedAt, string? CompletedBy,
    DateTimeOffset CreatedAt, string? CreatedBy, DateTimeOffset? ModifiedAt, string? ModifiedBy, uint RowVersion, IReadOnlyList<JobOrderLineDto> Lines,
    IReadOnlyList<JobOrderDocumentDto> Documents, Guid? SalesOrderId, string? SalesOrderNumber, string? CustomerName);

public sealed record JobOrderSummaryDto(
    Guid Id, string? Number, string DraftRef, string Status, Guid UnitId, string? UnitName, Guid PartyId, string PartyName, string PartyCode, DateOnly OrderDate,
    DateOnly? PromisedDate, int LineCount, int PiecesOrdered, int PiecesReceived, DateTimeOffset CreatedAt, string? SalesOrderNumber);

public sealed record ListJobOrders(
    string? Search = null, string? Status = null, Guid? UnitId = null, Guid? PartyId = null, DateOnly? From = null, DateOnly? To = null, string? SortBy = null,
    bool Descending = true, int PageNumber = PagingLimits.MinPageNumber, int PageSize = PagingLimits.DefaultPageSize);

public sealed class ListJobOrdersValidator : AbstractValidator<ListJobOrders>
{
    public ListJobOrdersValidator()
    {
        RuleFor(q => q.PageNumber).ValidPageNumber();
        RuleFor(q => q.PageSize).ValidPageSize();
        RuleFor(q => q.Search).MaximumLength(100);
        RuleFor(q => q.Status).Must(s => s is null || JobOrderStatuses.All.Contains(s)).WithMessage("Unknown status.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithName("from").WithMessage("'From' must not be after 'To'.");
    }
}

public sealed record GetJobOrder(Guid Id);

public sealed record ExportJobOrders(string? Search = null, string? Status = null, Guid? UnitId = null, Guid? PartyId = null, DateOnly? From = null, DateOnly? To = null);

/// <summary>
/// Job orders (KarigarJobWork.md §1.2): drafts with the category's wastage and making defaults, confirm (gapless <c>JO/</c> number, terms
/// fixed), complete, cancel (a draft, or an open order without receipts), reads and export. No value, no accounting.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class JobOrderService(
    CompanyGuard guard, PurchasingOrganizationResolver organizations, IPurchasingOrganizationRepository units, IJobWorkRepository jobWork, IInventoryCatalogue inventory,
    JobWorkSupport support, IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork)
{
    public const string EntityType = "JobOrder";
    public const string PerGram = "PerGram";

    public Task<JobOrderDto> CreateAsync(CreateJobOrder command, CancellationToken cancellationToken) => JobWorkFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var (unit, karigar, date, values) = await DraftAsync(company, command.Order, cancellationToken);
        var order = JobOrder.Draft(company.Id, unit.Id, karigar, date.Date, command.Order.PromisedDate, date.Year.YearId, command.Order.Note, values);
        jobWork.Add(order);
        await audit.RecordAsync(Entry("purchasing.job-order.created", order), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await DetailAsync(order, cancellationToken);
    });

    public Task<JobOrderDto> UpdateAsync(UpdateJobOrder command, CancellationToken cancellationToken) => JobWorkFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var order = await RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        order.EnsureStatus(JobOrderStatuses.Draft);
        var (unit, karigar, date, values) = await DraftAsync(company, command.Order, cancellationToken);
        var before = Values(order);
        order.Apply(unit.Id, karigar, date.Date, command.Order.PromisedDate, date.Year.YearId, command.Order.Note, values);
        await audit.RecordAsync(PurchasingAudit.Entry(
            "purchasing.job-order.updated", $"Job order {order.DraftRef} changed.", order.Id, before, Values(order), EntityType), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await DetailAsync(order, cancellationToken);
    });

    /// <summary>Numbers the order (<c>JO/…</c>, gapless per company and financial year of the order date) and opens it; the karigar is checked again.</summary>
    public Task<JobOrderDto> ConfirmAsync(ConfirmJobOrder command, CancellationToken cancellationToken) => JobWorkFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var order = await RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        order.EnsureStatus(JobOrderStatuses.Draft);
        var unit = await organizations.RequireUnitAsync(company, order.OrganizationUnitId, "unitId", cancellationToken);
        await support.RequireKarigarAsync(company, unit, order.PartyId, cancellationToken);
        var date = await support.DateAsync(company, order.OrderDate, "orderDate", requireOpen: false, cancellationToken);
        await using (var transaction = await jobWork.BeginTransactionAsync(cancellationToken))
        {
            var number = await support.NumberAsync(company, unit, DocumentTypes.JobOrder, s => s.JobOrderFormat, date.Year, order.OrderDate, cancellationToken);
            order.Confirm(number, support.Actor, support.Now);
            await PublishStatusAsync(publisher, order, null);
            await audit.RecordAsync(Entry("purchasing.job-order.confirmed", order), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return await DetailAsync(order, cancellationToken);
    });

    public Task<JobOrderDto> CompleteAsync(CompleteJobOrder command, CancellationToken cancellationToken) => JobWorkFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var order = await RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        order.Complete(support.Actor, support.Now);
        await PublishStatusAsync(publisher, order, null);
        await audit.RecordAsync(Entry("purchasing.job-order.completed", order), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await DetailAsync(order, cancellationToken);
    });

    public Task<JobOrderDto> CancelAsync(CancelJobOrder command, CancellationToken cancellationToken) => JobWorkFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var order = await RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        if (order.Status == JobOrderStatuses.Open && await jobWork.HasLiveReceiptsAsync(order.Id, cancellationToken))
        {
            throw new DomainException(BillErrors.StatusInvalid, "Pieces are being received against the job order; it can only be completed.");
        }

        order.Cancel();
        await PublishStatusAsync(publisher, order, null);
        await audit.RecordAsync(Entry("purchasing.job-order.cancelled", order), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await DetailAsync(order, cancellationToken);
    });

    public async Task<JobOrderDto> GetAsync(GetJobOrder query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var order = await jobWork.GetOrderAsync(company.Id, query.Id, cancellationToken) ?? throw new NotFoundException("Job order", query.Id);
        return await DetailAsync(order, cancellationToken);
    }

    public async Task<PagedResult<JobOrderSummaryDto>> ListAsync(ListJobOrders query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (items, total) = await jobWork.ListOrdersAsync(company.Id, new JobOrderListFilter(
            query.Search, query.Status, query.UnitId, query.PartyId, query.From, query.To, query.SortBy, query.Descending, query.PageNumber, query.PageSize), null,
            cancellationToken);
        return new PagedResult<JobOrderSummaryDto>(await SummariesAsync(items, cancellationToken), query.PageNumber, query.PageSize, total);
    }

    public async Task<IReadOnlyList<JobOrderSummaryDto>> ExportRowsAsync(ExportJobOrders query, int maxRows, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (items, _) = await jobWork.ListOrdersAsync(company.Id, new JobOrderListFilter(
            query.Search, query.Status, query.UnitId, query.PartyId, query.From, query.To, null, true, 1, maxRows + 1), maxRows + 1, cancellationToken);
        return await SummariesAsync(items, cancellationToken);
    }

    /// <summary>The detail with the order's metal documents and receipts (newest first).</summary>
    public async Task<JobOrderDto> DetailAsync(JobOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        var unit = await units.GetAsync(order.OrganizationUnitId, cancellationToken);
        var (metal, _) = await jobWork.ListMetalDocumentsAsync(order.OrganizationId, new MetalDocumentListFilter(
            null, null, null, null, null, null, order.Id, null, null, null, true, 1, 200), 200, cancellationToken);
        var (receipts, _) = await jobWork.ListReceiptsAsync(order.OrganizationId, new JobReceiptListFilter(
            null, null, null, null, null, order.Id, null, null, null, true, 1, 200), 200, cancellationToken);
        var documents = metal.Select(d => new JobOrderDocumentDto(d.Id, d.DocumentType, d.Number, d.DraftRef, d.Status, d.DocumentDate, d.TotalFineWeight, d.StockStatus))
            .Concat(receipts.Select(r => new JobOrderDocumentDto(r.Id, DocumentTypes.JobReceipt, r.Number, r.DraftRef, r.Status, r.ReceiptDate, r.ConsumedWeight, r.StockStatus)))
            .OrderByDescending(d => d.Date).ToList();
        var o = order;
        return new JobOrderDto(
            o.Id, o.Number, o.DraftRef, o.Status, o.OrganizationUnitId, unit?.Name, o.PartyId, o.PartyName, o.PartyCode, o.OrderDate, o.PromisedDate, o.YearId, o.Note,
            o.ConfirmedAt, o.ConfirmedBy, o.CompletedAt, o.CompletedBy, o.CreatedAt, o.CreatedBy, o.ModifiedAt, o.ModifiedBy, o.RowVersion,
            o.Lines.OrderBy(l => l.LineNo).Select(Line).ToList(), documents, o.SalesOrderId, o.SalesOrderNumber, o.CustomerName);
    }

    public static JobOrderLineDto Line(JobOrderLine l)
    {
        ArgumentNullException.ThrowIfNull(l);
        return new JobOrderLineDto(
            l.Id, l.LineNo, l.CategoryId, l.CategoryCode, l.MetalId, l.PurityId, l.PurityPercent, l.Description, l.StoneDetails, l.PiecesOrdered, l.PiecesReceived, l.PiecesOpen,
            l.EstGrossWeight, l.EstNetWeight, l.WastagePercent, l.MakingPerGram);
    }

    /// <summary>The order of the user's company and branch scope, at the version the client read.</summary>
    public async Task<JobOrder> RequireAsync(PurchasingOrganization company, Guid id, uint rowVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        var order = await jobWork.GetOrderAsync(company.Id, id, cancellationToken) ?? throw new NotFoundException("Job order", id);
        if (order.RowVersion != rowVersion)
        {
            throw new ConflictException("concurrency_conflict", "The job order was changed by someone else. Reload it and try again.");
        }

        jobWork.ExpectVersion(order, rowVersion);
        return order;
    }

    /// <summary>
    /// A job order made for a sales order tells Sales of its status (C8b, L21): <c>Open</c> → in production, <c>Completed</c> → ready,
    /// <c>Cancelled</c>; <paramref name="message"/> explains a status that did not change (L22).
    /// </summary>
    public static async Task PublishStatusAsync(IIntegrationEventPublisher publisher, JobOrder order, string? message)
    {
        ArgumentNullException.ThrowIfNull(publisher);
        ArgumentNullException.ThrowIfNull(order);
        if (order.SalesOrderId is { } salesOrderId)
        {
            await publisher.PublishAsync(new JobOrderStatusChangedV1(salesOrderId, order.Id, order.Number ?? order.DraftRef, order.Status, message)
            {
                OrganizationId = order.OrganizationId,
            });
        }
    }

    public static AuditEntry Entry(string action, JobOrder order)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(order);
        return PurchasingAudit.Entry(
            action, $"Job order {order.Number ?? order.DraftRef} {action[(action.LastIndexOf('.') + 1)..]}.", order.Id, null, Values(order), EntityType);
    }

    public static Dictionary<string, object?> Values(JobOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        return new Dictionary<string, object?>
        {
            ["number"] = order.Number,
            ["draftRef"] = order.DraftRef,
            ["status"] = order.Status,
            ["unitId"] = order.OrganizationUnitId,
            ["partyId"] = order.PartyId,
            ["partyCode"] = order.PartyCode,
            ["orderDate"] = PurchasingFormat.Date(order.OrderDate),
            ["promisedDate"] = order.PromisedDate is { } p ? PurchasingFormat.Date(p) : null,
            ["salesOrderNumber"] = order.SalesOrderNumber,
            ["lines"] = order.Lines.OrderBy(l => l.LineNo).Select(l => new
            {
                l.CategoryCode,
                l.PiecesOrdered,
                l.PiecesReceived,
                WastagePercent = PurchasingFormat.Number(l.WastagePercent),
                MakingPerGram = PurchasingFormat.Number(l.MakingPerGram),
            }).ToList(),
        };
    }

    /// <summary>
    /// The branch (of the company, in the user's scope), the karigar, the order date and year, and per line the category's facts: a
    /// <c>Jewellery</c> category, a karat of its metal, the wastage / making defaults. One metal per order (400 <c>jobwork.metal_mixed</c>).
    /// </summary>
    private async Task<(PurchasingOrganization Unit, KarigarSnapshot Karigar, JobWorkDate Date, IReadOnlyList<JobOrderLineValues> Lines)> DraftAsync(
        PurchasingOrganization company, JobOrderInput input, CancellationToken cancellationToken)
    {
        var unit = await organizations.RequireUnitAsync(company, input.UnitId ?? Guid.Empty, "unitId", cancellationToken);
        support.RequireVisible(company, unit, EntityType);
        var karigar = await support.RequireKarigarAsync(company, unit, input.PartyId, cancellationToken);
        var date = await support.DateAsync(company, input.OrderDate, "orderDate", requireOpen: false, cancellationToken);
        if (input.PromisedDate is { } promised && promised < date.Date)
        {
            throw PurchasingValidation.Invalid(BillErrors.DateInvalid, "promisedDate", "The promised date is on or after the order date.");
        }

        var entered = input.Lines ?? [];
        var categoryIds = entered.Where(l => l.CategoryId is not null).Select(l => l.CategoryId!.Value).Distinct().ToList();
        var categoriesTask = inventory.GetCategoriesAsync(company.Id, categoryIds, cancellationToken);
        var puritiesTask = inventory.GetPuritiesAsync(company.Id, null, cancellationToken);
        await Task.WhenAll(categoriesTask, puritiesTask);
        var categories = (await categoriesTask).ToDictionary(c => c.Id);
        var purities = (await puritiesTask).ToDictionary(p => p.Id);
        var values = new List<JobOrderLineValues>();
        var no = 1;
        foreach (var line in entered)
        {
            var category = line.CategoryId is { } cid ? categories.GetValueOrDefault(cid) : null;
            if (category is not { Active: true, Kind: "Jewellery", MetalId: not null })
            {
                throw PurchasingValidation.Invalid(JobWorkErrors.LineInvalid, $"lines[{no - 1}].categoryId", $"Line {no}: choose an active jewellery category.");
            }

            var purityId = line.PurityId ?? category.PurityId;
            var purity = purityId is { } pid ? purities.GetValueOrDefault(pid) : null;
            if (purity is not { Active: true } || purity.MetalId != category.MetalId)
            {
                throw PurchasingValidation.Invalid(JobWorkErrors.LineInvalid, $"lines[{no - 1}].purityId", $"Line {no}: choose a karat of the category's metal ({category.MetalCode}).");
            }

            var making = line.MakingPerGram ?? (string.Equals(category.MakingBasis, PerGram, StringComparison.Ordinal) ? category.MakingValue ?? 0m : 0m);
            values.Add(new JobOrderLineValues(
                category.Id, category.Code, purity.MetalId, purity.Id, purity.PurityPercent, string.IsNullOrWhiteSpace(line.Description) ? category.Name : line.Description,
                line.StoneDetails, line.PiecesOrdered ?? 1, line.EstGrossWeight, line.EstNetWeight, line.WastagePercent ?? category.WastagePercent ?? 0m, making));
            no++;
        }

        if (values.Select(v => v.MetalId).Distinct().Count() > 1)
        {
            throw PurchasingValidation.Invalid(JobWorkErrors.MetalMixed, "lines", "The lines of a job order are of one metal.");
        }

        return (unit, new KarigarSnapshot(karigar.Id, karigar.Name, karigar.Code), date, values);
    }

    private async Task<IReadOnlyList<JobOrderSummaryDto>> SummariesAsync(IReadOnlyList<JobOrder> items, CancellationToken cancellationToken)
    {
        var names = new Dictionary<Guid, string?>();
        foreach (var unitId in items.Select(o => o.OrganizationUnitId).Distinct())
        {
            names[unitId] = (await units.GetAsync(unitId, cancellationToken))?.Name;
        }

        return items.Select(o => new JobOrderSummaryDto(
            o.Id, o.Number, o.DraftRef, o.Status, o.OrganizationUnitId, names.GetValueOrDefault(o.OrganizationUnitId), o.PartyId, o.PartyName, o.PartyCode, o.OrderDate,
            o.PromisedDate, o.Lines.Count, o.Lines.Sum(l => l.PiecesOrdered), o.Lines.Sum(l => l.PiecesReceived), o.CreatedAt, o.SalesOrderNumber)).ToList();
    }
}

public static class JobOrderHandler
{
    public static Task<JobOrderDto> Handle(CreateJobOrder command, JobOrderService service, CancellationToken cancellationToken) => service.CreateAsync(command, cancellationToken);

    public static Task<JobOrderDto> Handle(UpdateJobOrder command, JobOrderService service, CancellationToken cancellationToken) => service.UpdateAsync(command, cancellationToken);

    public static Task<JobOrderDto> Handle(CancelJobOrder command, JobOrderService service, CancellationToken cancellationToken) => service.CancelAsync(command, cancellationToken);

    public static Task<JobOrderDto> Handle(ConfirmJobOrder command, JobOrderService service, CancellationToken cancellationToken) => service.ConfirmAsync(command, cancellationToken);

    public static Task<JobOrderDto> Handle(CompleteJobOrder command, JobOrderService service, CancellationToken cancellationToken) => service.CompleteAsync(command, cancellationToken);

    public static Task<JobOrderDto> Handle(GetJobOrder query, JobOrderService service, CancellationToken cancellationToken) => service.GetAsync(query, cancellationToken);

    public static Task<PagedResult<JobOrderSummaryDto>> Handle(ListJobOrders query, JobOrderService service, CancellationToken cancellationToken) =>
        service.ListAsync(query, cancellationToken);

    /// <summary>Export (shared list conventions): up to <c>Export:MaxRows</c>, audited <c>Transaction</c> (filters only).</summary>
    public static async Task<ExportResult<JobOrderSummaryDto>> Handle(
        ExportJobOrders query, JobOrderService service, IAuditPublisher audit, IUnitOfWork unitOfWork, IOptions<ExportOptions> options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var result = ExportResult<JobOrderSummaryDto>.FromList(await service.ExportRowsAsync(query, options.Value.MaxRows, cancellationToken), options.Value.MaxRows);
        var filters = new Dictionary<string, object?>
        {
            ["search"] = query.Search,
            ["status"] = query.Status,
            ["unitId"] = query.UnitId,
            ["partyId"] = query.PartyId,
            ["from"] = query.From is { } f ? PurchasingFormat.Date(f) : null,
            ["to"] = query.To is { } t ? PurchasingFormat.Date(t) : null,
        };
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.Transaction, "purchasing.job-order.exported", JobOrderService.EntityType, result, filters),
            cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }
}
