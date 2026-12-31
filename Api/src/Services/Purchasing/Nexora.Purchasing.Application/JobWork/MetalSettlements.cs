using FluentValidation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents.Accounting;
using Nexora.Contracts.IntegrationEvents.Purchasing;
using Nexora.Contracts.IntegrationEvents.Workflow;
using Nexora.Purchasing.Application.Bills;
using Nexora.Purchasing.Application.Organizations;
using Nexora.Purchasing.Application.Returns;
using Nexora.Purchasing.Domain;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.JobWork;
using Nexora.Purchasing.Domain.Organizations;
using Nexora.Purchasing.Domain.Returns;

namespace Nexora.Purchasing.Application.JobWork;

/// <summary>A settlement line as entered: an open metal lot of the branch and the gross weight given.</summary>
public sealed record SettlementLineInput(Guid? LotId, decimal? GrossWeight);

/// <summary>A fine-gold settlement as entered (KarigarJobWork.md §2.1); <c>SettlementDate</c> null = today.</summary>
public sealed record MetalSettlementInput(Guid? UnitId, Guid? PartyId, Guid? MetalId, DateOnly? SettlementDate, string? Note, IReadOnlyList<SettlementLineInput>? Lines);

public sealed class MetalSettlementInputValidator : AbstractValidator<MetalSettlementInput>
{
    public MetalSettlementInputValidator()
    {
        RuleFor(s => s.UnitId).NotNull().WithErrorCode(BillErrors.UnitInvalid).WithMessage("Choose the branch.");
        RuleFor(s => s.PartyId).NotNull().WithErrorCode(JobWorkErrors.KarigarInvalid).WithMessage("Choose the karigar.");
        RuleFor(s => s.MetalId).NotNull().WithErrorCode(JobWorkErrors.LineInvalid).WithMessage("Choose the metal.");
        RuleFor(s => s.Note).MaximumLength(MetalSettlement.NoteMaxLength);
        RuleFor(s => s.Lines).NotEmpty().WithErrorCode(JobWorkErrors.LineInvalid).WithMessage("Add at least one lot.")
            .Must(l => l is null || l.Count <= MetalSettlement.MaxLines).WithErrorCode(JobWorkErrors.LineInvalid)
            .WithMessage($"A settlement has at most {MetalSettlement.MaxLines} lot lines.");
        RuleForEach(s => s.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.LotId).NotNull().WithErrorCode(JobWorkErrors.LineInvalid).WithMessage("Choose the lot.");
            line.RuleFor(l => l.GrossWeight).Must(w => w is > 0 && BillMath.IsWeight(w.Value)).WithErrorCode(JobWorkErrors.LineInvalid)
                .WithMessage("The gross weight is above 0 grams with at most 3 decimals.");
        });
    }
}

public sealed record CreateMetalSettlement(MetalSettlementInput Settlement);

public sealed record UpdateMetalSettlement(Guid Id, MetalSettlementInput Settlement, uint RowVersion);

public sealed record CancelMetalSettlement(Guid Id, uint RowVersion);

/// <summary>Submits a draft settlement for approval (type <c>purchasing.metal-settlement</c>); it posts when Workflow completes the approval.</summary>
public sealed record PostMetalSettlement(Guid Id, uint RowVersion);

public sealed record RetryMetalSettlementStock(Guid Id, uint RowVersion);

public sealed record PreviewMetalSettlement(MetalSettlementInput Settlement);

public sealed class CreateMetalSettlementValidator : AbstractValidator<CreateMetalSettlement>
{
    public CreateMetalSettlementValidator() => RuleFor(c => c.Settlement).NotNull().SetValidator(new MetalSettlementInputValidator());
}

public sealed class UpdateMetalSettlementValidator : AbstractValidator<UpdateMetalSettlement>
{
    public UpdateMetalSettlementValidator() => RuleFor(c => c.Settlement).NotNull().SetValidator(new MetalSettlementInputValidator());
}

public sealed class PreviewMetalSettlementValidator : AbstractValidator<PreviewMetalSettlement>
{
    public PreviewMetalSettlementValidator() => RuleFor(c => c.Settlement).NotNull().SetValidator(new MetalSettlementInputValidator());
}

/// <summary>A settlement computed from its input: branch, karigar, date, metal, lot lines and the karigar's owed metal. Nothing is saved.</summary>
public sealed record DraftedSettlement(
    PurchasingOrganization Unit, KarigarSnapshot Karigar, JobWorkDate Date, Guid MetalId, string? MetalCode, IReadOnlyList<SettlementLineValues> Lines, decimal OwedFine,
    decimal OwedValue, decimal PayableRelieved)
{
    public decimal TotalFine => Lines.Sum(l => l.FineWeight);
}

/// <summary>
/// Computes a fine-gold settlement (KarigarJobWork.md §2.1): lot lines take open <c>Metal</c> lots of the settlement's metal in the branch (not at a
/// karigar, in-transit or melting location; 400 on the line; 409 <c>stock.lot_insufficient</c> above the open weight); the karigar must owe
/// nothing less than the settled fine (409 <c>metal.nothing_owed</c>, <c>metal.settlement_exceeds_owed</c>). The payable relieved is the share
/// of the owed value (J17).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class MetalSettlementDrafter(
    PurchasingOrganizationResolver organizations, IJobWorkRepository jobWork, IInventoryCatalogue inventory, IStockDirectory stock, JobWorkSupport support)
{
    public async Task<DraftedSettlement> DraftAsync(PurchasingOrganization company, MetalSettlementInput input, bool forSave, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(input);
        var unit = await organizations.RequireUnitAsync(company, input.UnitId ?? Guid.Empty, "unitId", cancellationToken);
        support.RequireVisible(company, unit, MetalSettlementService.EntityType);
        var karigar = await support.RequireKarigarAsync(company, unit, input.PartyId, cancellationToken);
        var date = await support.DateAsync(company, input.SettlementDate, "settlementDate", forSave, cancellationToken);
        var metalId = input.MetalId ?? throw PurchasingValidation.Invalid(JobWorkErrors.LineInvalid, "metalId", "Choose the metal.");
        var entered = input.Lines ?? [];
        var lotIds = entered.Select(l => l.LotId ?? Guid.Empty).Distinct().ToList();
        var lotsTask = stock.GetOpenLotsAsync(company.Id, lotIds, cancellationToken);
        var categoriesTask = inventory.GetCategoriesAsync(company.Id, [], cancellationToken);
        await Task.WhenAll(lotsTask, categoriesTask);
        var lots = (await lotsTask).ToDictionary(l => l.Id);
        var categories = (await categoriesTask).ToDictionary(c => c.Id);
        var taken = new Dictionary<Guid, decimal>();
        var values = new List<SettlementLineValues>();
        string? metalCode = null;
        var no = 1;
        foreach (var line in entered)
        {
            var lot = line.LotId is { } lotId ? lots.GetValueOrDefault(lotId) : null;
            var category = lot is null ? null : categories.GetValueOrDefault(lot.CategoryId);
            if (lot is null || lot.UnitId != unit.Id || category?.Kind != "Metal" || category.MetalId != metalId || BillDrafter.RefusedLocationTypes.Contains(lot.LocationType))
            {
                throw PurchasingValidation.Invalid(JobWorkErrors.LineInvalid, $"lines[{no - 1}].lotId",
                    $"Line {no}: choose an open lot of the settlement's metal in the branch (not with a karigar, in transit or melting).");
            }

            var gross = line.GrossWeight ?? 0m;
            taken[lot.Id] = taken.GetValueOrDefault(lot.Id) + gross;
            if (taken[lot.Id] > lot.OpenGrossWeight)
            {
                throw new DomainException(JobWorkErrors.LotInsufficient, $"Lot {lot.LotNo} has {lot.OpenGrossWeight} g open; {taken[lot.Id]} g cannot be given.");
            }

            metalCode ??= category.MetalCode;
            values.Add(new SettlementLineValues(lot.Id, lot.LotNo, lot.CategoryId, category.Code, lot.PurityPercent, gross, BillMath.Fine(gross, lot.PurityPercent)));
            no++;
        }

        var balance = await jobWork.FindBalanceAsync(company.Id, unit.Id, karigar.Id, metalId, cancellationToken);
        var total = values.Sum(v => v.FineWeight);
        var relieved = balance is null
            ? throw new DomainException(SettlementErrors.NothingOwed, "The karigar is owed no metal of this metal in the branch.")
            : balance.Relief(total);
        return new DraftedSettlement(
            unit, new KarigarSnapshot(karigar.Id, karigar.Name, karigar.Code), date, metalId, metalCode, values, balance.OwedFine, JobWorkMath.Money(balance.OwedValue), relieved);
    }
}

public sealed record SettlementLineDto(
    Guid Id, int LineNo, Guid LotId, string LotNumber, Guid CategoryId, string CategoryCode, decimal PurityPercent, decimal GrossWeight, decimal FineWeight, decimal? StockValue);

/// <summary>A fine-gold settlement; money (payable relieved, inventory cost, gain / loss) is null without <c>inventory.cost.view</c>.</summary>
public sealed record MetalSettlementDto(
    Guid Id, string? Number, string DraftRef, string Status, Guid UnitId, string? UnitName, Guid PartyId, string PartyName, string PartyCode, Guid MetalId,
    DateOnly SettlementDate, Guid YearId, decimal TotalFineWeight, decimal? PayableRelieved, decimal? InventoryCost, decimal? GainLoss, Guid? ApprovalSubmissionId,
    string? ApprovedBy, DateTimeOffset? ApprovedAt, string? RejectionReason, string StockStatus, Guid? StockDocumentId, string? StockDocumentNumber, string? StockMessage,
    string AccountingStatus, Guid? JournalId, string? JournalNumber, string? AccountingMessage, DateTimeOffset? PostedAt, string? PostedBy, string? Note, DateTimeOffset CreatedAt,
    string? CreatedBy, DateTimeOffset? ModifiedAt, string? ModifiedBy, uint RowVersion, IReadOnlyList<SettlementLineDto> Lines);

public sealed record MetalSettlementSummaryDto(
    Guid Id, string? Number, string DraftRef, string Status, Guid UnitId, string? UnitName, Guid PartyId, string PartyName, string PartyCode, Guid MetalId,
    DateOnly SettlementDate, decimal TotalFineWeight, decimal? PayableRelieved, decimal? GainLoss, string StockStatus, string AccountingStatus, string? JournalNumber,
    DateTimeOffset CreatedAt);

public sealed record SettlementPreviewLineDto(int LineNo, Guid LotId, string LotNumber, string CategoryCode, decimal PurityPercent, decimal GrossWeight, decimal FineWeight);

/// <summary>
/// What the settlement editor shows: owed fine before and after and – with <c>inventory.cost.view</c> – the owed value and the payable relieved.
/// The inventory cost and the gain / loss come with Inventory's answer after posting (AB-C7b-2). Nothing is saved.
/// </summary>
public sealed record SettlementPreviewDto(
    Guid UnitId, Guid MetalId, string? MetalCode, DateOnly SettlementDate, string YearCode, bool PeriodOpen, decimal OwedFineBefore, decimal TotalFineWeight,
    decimal OwedFineAfter, decimal? OwedValueBefore, decimal? PayableRelieved, decimal? OwedValueAfter, IReadOnlyList<SettlementPreviewLineDto> Lines);

public sealed record ListMetalSettlements(
    string? Search = null, string? Status = null, string? StockStatus = null, Guid? UnitId = null, Guid? PartyId = null, Guid? MetalId = null, DateOnly? From = null,
    DateOnly? To = null, string? SortBy = null, bool Descending = true, int PageNumber = PagingLimits.MinPageNumber, int PageSize = PagingLimits.DefaultPageSize);

public sealed class ListMetalSettlementsValidator : AbstractValidator<ListMetalSettlements>
{
    public ListMetalSettlementsValidator()
    {
        RuleFor(q => q.PageNumber).ValidPageNumber();
        RuleFor(q => q.PageSize).ValidPageSize();
        RuleFor(q => q.Search).MaximumLength(100);
        RuleFor(q => q.Status).Must(s => s is null || MetalSettlementStatuses.All.Contains(s)).WithMessage("Unknown status.");
        RuleFor(q => q.StockStatus)
            .Must(s => s is null or ReturnStockStatuses.NotRequired or ReturnStockStatuses.Pending or ReturnStockStatuses.Issued or ReturnStockStatuses.Failed)
            .WithMessage("Unknown stock status.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithName("from").WithMessage("'From' must not be after 'To'.");
    }
}

public sealed record GetMetalSettlement(Guid Id);

public sealed record ExportMetalSettlements(
    string? Search = null, string? Status = null, string? StockStatus = null, Guid? UnitId = null, Guid? PartyId = null, Guid? MetalId = null, DateOnly? From = null,
    DateOnly? To = null);

/// <summary>
/// Fine-gold settlements (KarigarJobWork.md §2.1): drafts, preview, cancel, submission through Workflow, posting at the approval answer (balance row
/// lock, re-check, number, ledger Dr, owed fine and value reduced, <c>MetalSettlementPostedV1</c> to Inventory), <i>Retry stock</i>, reads and export.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class MetalSettlementService(
    CompanyGuard guard, MetalSettlementDrafter drafter, IPurchasingOrganizationRepository units, IJobWorkRepository jobWork, JobWorkSupport support,
    IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, ICurrentUser currentUser)
{
    public const string EntityType = "MetalSettlement";

    public Task<MetalSettlementDto> CreateAsync(CreateMetalSettlement command, CancellationToken cancellationToken) => JobWorkFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var d = await drafter.DraftAsync(company, command.Settlement, forSave: true, cancellationToken);
        var settlement = MetalSettlement.Draft(company.Id, d.Unit.Id, d.Karigar, d.MetalId, d.Date.Date, d.Date.Year.YearId, command.Settlement.Note, d.Lines);
        jobWork.Add(settlement);
        await audit.RecordAsync(Entry("created", settlement), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await DetailAsync(settlement, cancellationToken);
    });

    public Task<MetalSettlementDto> UpdateAsync(UpdateMetalSettlement command, CancellationToken cancellationToken) => JobWorkFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var settlement = await RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        settlement.EnsureStatus(MetalSettlementStatuses.Draft);
        var d = await drafter.DraftAsync(company, command.Settlement, forSave: true, cancellationToken);
        var before = Values(settlement);
        settlement.Apply(d.Unit.Id, d.Karigar, d.MetalId, d.Date.Date, d.Date.Year.YearId, command.Settlement.Note, d.Lines);
        await audit.RecordAsync(PurchasingAudit.Entry(
            "purchasing.metal-settlement.updated", $"Fine-gold settlement {settlement.DraftRef} changed.", settlement.Id, before, Values(settlement), EntityType), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await DetailAsync(settlement, cancellationToken);
    });

    public Task<MetalSettlementDto> CancelAsync(CancelMetalSettlement command, CancellationToken cancellationToken) => JobWorkFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var settlement = await RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        settlement.Cancel();
        await audit.RecordAsync(Entry("cancelled", settlement), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await DetailAsync(settlement, cancellationToken);
    });

    /// <summary>
    /// <i>Post settlement</i> (§2.1 step 3): the draft is re-checked and submitted to Workflow (type <c>purchasing.metal-settlement</c>, amount = the
    /// payable relieved, no rule → approved automatically, J19); the approval answer posts it.
    /// </summary>
    public Task<MetalSettlementDto> SubmitAsync(PostMetalSettlement command, CancellationToken cancellationToken) => JobWorkFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var settlement = await RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        settlement.EnsureStatus(MetalSettlementStatuses.Draft);
        // Re-check only: the stored lines are submitted as saved (the line guard allows line changes in Draft only, F-C7a-1).
        var d = await drafter.DraftAsync(company, InputOf(settlement), forSave: true, cancellationToken);
        var currency = company.BaseCurrencyCode
            ?? throw PurchasingValidation.Invalid(BillErrors.UnitInvalid, "unitId", "The company has no base currency; approvals need one.");
        var submissionId = Guid.CreateVersion7();
        settlement.Submit(submissionId);
        var initiator = Guid.TryParse(currentUser.UserId, out var userId) ? userId : Guid.Empty;
        var description = $"{settlement.DraftRef} - {settlement.PartyName} - {PurchasingFormat.Number(settlement.TotalFineWeight)} g fine - {PurchasingFormat.Number(d.PayableRelieved)} {currency}";
        await publisher.PublishAsync(new ApprovalRequestedV1(
            submissionId, PurchasingApprovalTypes.MetalSettlement, settlement.Id, d.Unit.Id, PurchasingOrganizationResolver.PathIds(d.Unit), d.PayableRelieved, currency, initiator,
            ApprovalRequiredWithoutRule: false,
            new ApprovalSummary(settlement.DraftRef, settlement.SettlementDate, description.Length <= 200 ? description : description[..200], settlement.Lines.Count))
        {
            OrganizationId = company.Id,
        });
        await audit.RecordAsync(Entry("submitted", settlement), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await DetailAsync(settlement, cancellationToken);
    });

    /// <summary>
    /// Posts an approved (Submitted) settlement in one transaction: the karigar's balance row (<c>FOR UPDATE</c>), the re-check (lots, owed metal,
    /// period), the number (<c>MS/</c>), the ledger row (Dr fine, owed value − relieved), the balance, Posted with stock Pending,
    /// <c>MetalSettlementPostedV1</c> and the audit in the outbox. The caller holds no transaction.
    /// </summary>
    /// <remarks>beforeSave runs inside the transaction before the save (the consumer marks its message processed).</remarks>
    public async Task PostApprovedAsync(PurchasingOrganization company, MetalSettlement settlement, string actor, DateTimeOffset at, Action? beforeSave,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(settlement);
        settlement.EnsureStatus(MetalSettlementStatuses.Submitted);
        await using var transaction = await jobWork.BeginTransactionAsync(cancellationToken);
        var balance = await jobWork.LockBalanceAsync(company.Id, settlement.OrganizationUnitId, settlement.PartyId, settlement.MetalId, at, cancellationToken);

        // Re-check only: the lines of a submitted settlement are not rewritten (the line guard allows changes in Draft only).
        var d = await drafter.DraftAsync(company, InputOf(settlement), forSave: true, cancellationToken);
        var number = await support.NumberAsync(company, d.Unit, DocumentTypes.MetalSettlement, s => s.MetalSettlementFormat, d.Date.Year, settlement.SettlementDate,
            cancellationToken);
        var fine = settlement.TotalFineWeight;
        var relieved = balance.Settle(fine, at);
        jobWork.Add(KarigarMetalLedgerEntry.Create(balance, settlement.SettlementDate, DocumentTypes.MetalSettlement, settlement.Id, number, fine, 0m, -relieved, actor, at));
        settlement.Post(number, relieved, actor, at);
        await publisher.PublishAsync(Stock(settlement));
        beforeSave?.Invoke();
        await audit.RecordAsync(Entry("posted", settlement) with { UserId = actor, OrganizationId = company.Id }, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary><i>Retry stock</i>: a settlement whose stock posting Inventory refused waits again and <c>MetalSettlementPostedV1</c> is published again.</summary>
    public Task<MetalSettlementDto> RetryStockAsync(RetryMetalSettlementStock command, CancellationToken cancellationToken) => JobWorkFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var settlement = await RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        settlement.RetryStock();
        await publisher.PublishAsync(Stock(settlement));
        await audit.RecordAsync(Entry("stock-retried", settlement), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await DetailAsync(settlement, cancellationToken);
    });

    public Task<SettlementPreviewDto> PreviewAsync(PreviewMetalSettlement command, CancellationToken cancellationToken) => JobWorkFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var d = await drafter.DraftAsync(company, command.Settlement, forSave: false, cancellationToken);
        var cost = await support.CostVisibleAsync(cancellationToken);
        var after = d.OwedFine - d.TotalFine;
        var no = 1;
        return new SettlementPreviewDto(
            d.Unit.Id, d.MetalId, d.MetalCode, d.Date.Date, d.Date.Year.YearCode, d.Date.PeriodOpen, d.OwedFine, d.TotalFine, after, JobWorkSupport.Masked(d.OwedValue, cost),
            JobWorkSupport.Masked(d.PayableRelieved, cost), JobWorkSupport.Masked(after == 0 ? 0m : d.OwedValue - d.PayableRelieved, cost),
            d.Lines.Select(l => new SettlementPreviewLineDto(no++, l.LotId, l.LotNumber, l.CategoryCode, l.PurityPercent, l.GrossWeight, l.FineWeight)).ToList());
    });

    public async Task<MetalSettlementDto> GetAsync(GetMetalSettlement query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var settlement = await jobWork.GetSettlementAsync(company.Id, query.Id, cancellationToken) ?? throw new NotFoundException("Metal settlement", query.Id);
        return await DetailAsync(settlement, cancellationToken);
    }

    public async Task<PagedResult<MetalSettlementSummaryDto>> ListAsync(ListMetalSettlements query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (items, total) = await jobWork.ListSettlementsAsync(company.Id, new MetalSettlementListFilter(
            query.Search, query.Status, query.StockStatus, query.UnitId, query.PartyId, query.MetalId, query.From, query.To, query.SortBy, query.Descending, query.PageNumber,
            query.PageSize), null, cancellationToken);
        return new PagedResult<MetalSettlementSummaryDto>(await SummariesAsync(items, cancellationToken), query.PageNumber, query.PageSize, total);
    }

    public async Task<IReadOnlyList<MetalSettlementSummaryDto>> ExportRowsAsync(ExportMetalSettlements query, int maxRows, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (items, _) = await jobWork.ListSettlementsAsync(company.Id, new MetalSettlementListFilter(
            query.Search, query.Status, query.StockStatus, query.UnitId, query.PartyId, query.MetalId, query.From, query.To, null, true, 1, maxRows + 1), maxRows + 1,
            cancellationToken);
        return await SummariesAsync(items, cancellationToken);
    }

    public async Task<MetalSettlementDto> DetailAsync(MetalSettlement settlement, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settlement);
        var unit = await units.GetAsync(settlement.OrganizationUnitId, cancellationToken);
        var cost = await support.CostVisibleAsync(cancellationToken);
        var s = settlement;
        return new MetalSettlementDto(
            s.Id, s.Number, s.DraftRef, s.Status, s.OrganizationUnitId, unit?.Name, s.PartyId, s.PartyName, s.PartyCode, s.MetalId, s.SettlementDate, s.YearId, s.TotalFineWeight,
            JobWorkSupport.Masked(s.PayableRelieved, cost), JobWorkSupport.Masked(s.InventoryCost, cost), JobWorkSupport.Masked(s.GainLoss, cost), s.ApprovalSubmissionId,
            s.ApprovedBy, s.ApprovedAt, s.RejectionReason, s.StockStatus, s.StockDocumentId, s.StockDocumentNumber, s.StockMessage, s.AccountingStatus, s.JournalId,
            s.JournalNumber, s.AccountingMessage, s.PostedAt, s.PostedBy, s.Note, s.CreatedAt, s.CreatedBy, s.ModifiedAt, s.ModifiedBy, s.RowVersion,
            s.Lines.OrderBy(l => l.LineNo).Select(l => new SettlementLineDto(
                l.Id, l.LineNo, l.LotId, l.LotNumber, l.CategoryId, l.CategoryCode, l.PurityPercent, l.GrossWeight, l.FineWeight, JobWorkSupport.Masked(l.StockValue, cost)))
                .ToList());
    }

    /// <summary>The settlement of the user's company and branch scope, at the version the client read.</summary>
    public async Task<MetalSettlement> RequireAsync(PurchasingOrganization company, Guid id, uint rowVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        var settlement = await jobWork.GetSettlementAsync(company.Id, id, cancellationToken) ?? throw new NotFoundException("Metal settlement", id);
        if (settlement.RowVersion != rowVersion)
        {
            throw new ConflictException("concurrency_conflict", "The settlement was changed by someone else. Reload it and try again.");
        }

        jobWork.ExpectVersion(settlement, rowVersion);
        return settlement;
    }

    /// <summary>The stored settlement as input (the re-check of submission and posting).</summary>
    public static MetalSettlementInput InputOf(MetalSettlement settlement)
    {
        ArgumentNullException.ThrowIfNull(settlement);
        return new MetalSettlementInput(
            settlement.OrganizationUnitId, settlement.PartyId, settlement.MetalId, settlement.SettlementDate, settlement.Note,
            settlement.Lines.OrderBy(l => l.LineNo).Select(l => new SettlementLineInput(l.LotId, l.GrossWeight)).ToList());
    }

    /// <summary>The operational event Inventory posts the <c>MetalSettlement</c> stock document from.</summary>
    public static MetalSettlementPostedV1 Stock(MetalSettlement settlement)
    {
        ArgumentNullException.ThrowIfNull(settlement);
        return new MetalSettlementPostedV1(
            settlement.Id, settlement.Number!, settlement.OrganizationUnitId, settlement.SettlementDate, settlement.PartyId, settlement.PartyName, settlement.MetalId,
            settlement.Lines.OrderBy(l => l.LineNo).Select(l => new MetalSettlementLotLine(l.Id, l.LineNo, l.LotId, l.GrossWeight, l.FineWeight)).ToList())
        {
            OrganizationId = settlement.OrganizationId,
        };
    }

    public static AuditEntry Entry(string verb, MetalSettlement settlement)
    {
        ArgumentNullException.ThrowIfNull(settlement);
        return PurchasingAudit.Entry(
            $"purchasing.metal-settlement.{verb}", $"Fine-gold settlement {settlement.Number ?? settlement.DraftRef} {verb}.", settlement.Id, null, Values(settlement), EntityType);
    }

    /// <summary>Audit values (weights only: no payable, cost or gain / loss).</summary>
    public static Dictionary<string, object?> Values(MetalSettlement settlement)
    {
        ArgumentNullException.ThrowIfNull(settlement);
        return new Dictionary<string, object?>
        {
            ["number"] = settlement.Number,
            ["draftRef"] = settlement.DraftRef,
            ["status"] = settlement.Status,
            ["unitId"] = settlement.OrganizationUnitId,
            ["partyId"] = settlement.PartyId,
            ["partyCode"] = settlement.PartyCode,
            ["metalId"] = settlement.MetalId,
            ["settlementDate"] = PurchasingFormat.Date(settlement.SettlementDate),
            ["totalFineWeight"] = PurchasingFormat.Number(settlement.TotalFineWeight),
            ["stockStatus"] = settlement.StockStatus,
            ["rejectionReason"] = settlement.RejectionReason,
            ["lines"] = settlement.Lines.OrderBy(l => l.LineNo).Select(l => new
            {
                l.LotId,
                l.LotNumber,
                GrossWeight = PurchasingFormat.Number(l.GrossWeight),
                FineWeight = PurchasingFormat.Number(l.FineWeight),
            }).ToList(),
        };
    }

    private async Task<IReadOnlyList<MetalSettlementSummaryDto>> SummariesAsync(IReadOnlyList<MetalSettlement> items, CancellationToken cancellationToken)
    {
        var cost = await support.CostVisibleAsync(cancellationToken);
        var names = new Dictionary<Guid, string?>();
        foreach (var unitId in items.Select(s => s.OrganizationUnitId).Distinct())
        {
            names[unitId] = (await units.GetAsync(unitId, cancellationToken))?.Name;
        }

        return items.Select(s => new MetalSettlementSummaryDto(
            s.Id, s.Number, s.DraftRef, s.Status, s.OrganizationUnitId, names.GetValueOrDefault(s.OrganizationUnitId), s.PartyId, s.PartyName, s.PartyCode, s.MetalId,
            s.SettlementDate, s.TotalFineWeight, JobWorkSupport.Masked(s.PayableRelieved, cost), JobWorkSupport.Masked(s.GainLoss, cost), s.StockStatus, s.AccountingStatus,
            s.JournalNumber, s.CreatedAt)).ToList();
    }
}

/// <summary>
/// <c>METAL_SETTLEMENT_POSTED</c> v1 (KarigarJobWork.md §2.2), published after Inventory's answer: <c>PayableSettled</c> Dr = payable relieved;
/// <c>InventoryIssued</c> Cr per item category of the lots at Inventory's cost; <c>SettlementGain</c> Cr or <c>SettlementLoss</c> Dr = the
/// difference. Amounts positive with 2 decimals, zero lines left out, Σ Dr = Σ Cr; no party control line.
/// </summary>
public static class MetalSettlementAccounting
{
    public static async Task PublishAsync(IBillRepository bills, IIntegrationEventPublisher publisher, MetalSettlement settlement, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(bills);
        ArgumentNullException.ThrowIfNull(publisher);
        var accounting = Event(settlement);
        bills.Add(PurchaseAccountingEvent.Published(accounting.EventId, settlement, at));
        await publisher.PublishAsync(accounting);
    }

    public static MetalSettlementAccountingPostedV1 Event(MetalSettlement settlement)
    {
        ArgumentNullException.ThrowIfNull(settlement);
        var lines = new List<AccountingComponentLine>();
        var relieved = JobWorkMath.Money(settlement.PayableRelieved ?? 0m);
        Add(lines, "PayableSettled", relieved, null);
        var credits = new List<AccountingComponentLine>();
        foreach (var group in settlement.Lines.GroupBy(l => l.CategoryCode).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            Add(credits, "InventoryIssued", group.Sum(l => l.StockValue ?? 0m), group.Key);
        }

        lines.AddRange(credits);
        var difference = relieved - credits.Sum(l => l.Amount);
        Add(lines, difference >= 0 ? "SettlementGain" : "SettlementLoss", Math.Abs(difference), null);
        var source = new AccountingSourceDocument(
            settlement.OrganizationUnitId, ReturnPosting.SourceModule, DocumentTypes.MetalSettlement, settlement.Id.ToString(), settlement.Number!, settlement.SettlementDate,
            Narration(settlement), settlement.PartyId, null, null, null);
        return new MetalSettlementAccountingPostedV1(source, lines) { OrganizationId = settlement.OrganizationId };
    }

    private static string Narration(MetalSettlement settlement)
    {
        var text = $"Fine-gold settlement {settlement.Number} - {settlement.PartyName} - {PurchasingFormat.Number(settlement.TotalFineWeight)} g";
        return text.Length <= 300 ? text : text[..300];
    }

    private static void Add(List<AccountingComponentLine> lines, string component, decimal amount, string? category)
    {
        var rounded = JobWorkMath.Money(amount);
        if (rounded > 0)
        {
            lines.Add(new AccountingComponentLine(component, rounded, category));
        }
    }
}

/// <summary>
/// Workflow answers for fine-gold settlements (§2.1 step 3): an approval posts the settlement as the last approver (or <c>system:workflow</c>); a
/// re-check that fails at that moment (owed metal reduced by another settlement, lot gone, period closed) makes it Rejected with
/// <c>code: message</c> as reason (audited, nothing posted). A rejection sets Rejected. Idempotent (inbox); a settlement that is no longer Submitted
/// with that submission is left as it is. An outage is thrown (retry).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class SettlementApprovalAnswers(
    MetalSettlementService service, PurchasingOrganizationResolver organizations, IJobWorkRepository jobWork, IAuditPublisher audit, IProcessedEventStore processedEvents,
    IUnitOfWork unitOfWork, IDataScope dataScope, ILogger<SettlementApprovalAnswers> logger)
{
    public async Task ApplyAsync(Guid eventId, string consumer, Guid settlementId, Guid submissionId, bool approved, string? by, string? comment, DateTimeOffset at,
        CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(eventId, consumer, cancellationToken))
        {
            return;
        }

        var actor = by ?? BillApprovalAnswers.WorkflowActor;
        using var system = SystemActor.Enter(actor);
        using var scope = dataScope.IgnoreDataScope("Workflow answer for a fine-gold settlement (message consumer without a user)");
        var settlement = await jobWork.GetSettlementAnyScopeAsync(settlementId, cancellationToken);
        if (settlement is null || settlement.Status != MetalSettlementStatuses.Submitted || settlement.ApprovalSubmissionId != submissionId)
        {
            await DoneAsync(eventId, consumer, cancellationToken);
            return;
        }

        if (!approved)
        {
            await RejectAsync(settlement, string.IsNullOrWhiteSpace(comment) ? "Rejected in the approval workflow." : comment.Trim(), actor, at, eventId, consumer,
                cancellationToken);
            return;
        }

        var company = await organizations.FindAsync(settlement.OrganizationId, cancellationToken)
            ?? throw new NotFoundException("Organisation", settlement.OrganizationId);
        try
        {
            settlement.Approve(actor, at);
            await service.PostApprovedAsync(company, settlement, actor, at, () => processedEvents.MarkProcessed(eventId, consumer), cancellationToken);
        }
        catch (Exception ex) when (ex is DomainException or ConflictException or FluentValidation.ValidationException or ForbiddenAccessException or NotFoundException)
        {
            var code = ex switch
            {
                DomainException d => d.Code,
                ConflictException c => c.Code,
                FluentValidation.ValidationException v => v.Errors.FirstOrDefault()?.ErrorCode ?? JobWorkErrors.LineInvalid,
                _ => BillErrors.StatusInvalid,
            };
            logger.LogWarning("Approved fine-gold settlement {SettlementId} could not be posted: {Code}.", settlement.Id, code);
            jobWork.ClearChanges();
            var current = await jobWork.GetSettlementAnyScopeAsync(settlementId, cancellationToken);
            if (current is null || current.Status != MetalSettlementStatuses.Submitted)
            {
                await DoneAsync(eventId, consumer, cancellationToken);
                return;
            }

            var message = ex is FluentValidation.ValidationException ve ? ve.Errors.FirstOrDefault()?.ErrorMessage ?? ex.Message : ex.Message;
            await RejectAsync(current, $"{code}: {message}", actor, at, eventId, consumer, cancellationToken);
        }
    }

    private async Task RejectAsync(MetalSettlement settlement, string reason, string actor, DateTimeOffset at, Guid eventId, string consumer, CancellationToken cancellationToken)
    {
        settlement.Reject(reason, actor, at);
        await audit.RecordAsync(MetalSettlementService.Entry("rejected", settlement) with { UserId = actor, OrganizationId = settlement.OrganizationId }, cancellationToken);
        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private async Task DoneAsync(Guid eventId, string consumer, CancellationToken cancellationToken)
    {
        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

public static class MetalSettlementHandler
{
    public static Task<MetalSettlementDto> Handle(CreateMetalSettlement command, MetalSettlementService service, CancellationToken cancellationToken) =>
        service.CreateAsync(command, cancellationToken);

    public static Task<MetalSettlementDto> Handle(UpdateMetalSettlement command, MetalSettlementService service, CancellationToken cancellationToken) =>
        service.UpdateAsync(command, cancellationToken);

    public static Task<MetalSettlementDto> Handle(CancelMetalSettlement command, MetalSettlementService service, CancellationToken cancellationToken) =>
        service.CancelAsync(command, cancellationToken);

    public static Task<MetalSettlementDto> Handle(PostMetalSettlement command, MetalSettlementService service, CancellationToken cancellationToken) =>
        service.SubmitAsync(command, cancellationToken);

    public static Task<MetalSettlementDto> Handle(RetryMetalSettlementStock command, MetalSettlementService service, CancellationToken cancellationToken) =>
        service.RetryStockAsync(command, cancellationToken);

    public static Task<SettlementPreviewDto> Handle(PreviewMetalSettlement command, MetalSettlementService service, CancellationToken cancellationToken) =>
        service.PreviewAsync(command, cancellationToken);

    public static Task<MetalSettlementDto> Handle(GetMetalSettlement query, MetalSettlementService service, CancellationToken cancellationToken) =>
        service.GetAsync(query, cancellationToken);

    public static Task<PagedResult<MetalSettlementSummaryDto>> Handle(ListMetalSettlements query, MetalSettlementService service, CancellationToken cancellationToken) =>
        service.ListAsync(query, cancellationToken);

    public static async Task<ExportResult<MetalSettlementSummaryDto>> Handle(
        ExportMetalSettlements query, MetalSettlementService service, IAuditPublisher audit, IUnitOfWork unitOfWork, IOptions<ExportOptions> options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var result = ExportResult<MetalSettlementSummaryDto>.FromList(await service.ExportRowsAsync(query, options.Value.MaxRows, cancellationToken), options.Value.MaxRows);
        var filters = new Dictionary<string, object?>
        {
            ["search"] = query.Search,
            ["status"] = query.Status,
            ["stockStatus"] = query.StockStatus,
            ["unitId"] = query.UnitId,
            ["partyId"] = query.PartyId,
            ["metalId"] = query.MetalId,
            ["from"] = query.From is { } f ? PurchasingFormat.Date(f) : null,
            ["to"] = query.To is { } t ? PurchasingFormat.Date(t) : null,
        };
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.Transaction, "purchasing.metal-settlement.exported", MetalSettlementService.EntityType, result, filters),
            cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }
}
