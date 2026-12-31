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

/// <summary>A finished piece as entered; an empty description takes the order line's.</summary>
public sealed record ReceiptPieceInput(
    Guid? JobOrderLineId, string? Description, decimal? GrossWeight, decimal? StoneWeight, string? StoneDetails, decimal? StoneValue, decimal? HallmarkCharge, string? Huid);

/// <summary>A job-work receipt as entered (KarigarJobWork.md §1.4); <c>ReceiptDate</c> null = today.</summary>
public sealed record JobReceiptInput(Guid? JobOrderId, DateOnly? ReceiptDate, Guid? LocationId, string? KarigarRef, string? Note, IReadOnlyList<ReceiptPieceInput>? Pieces);

public sealed class JobReceiptInputValidator : AbstractValidator<JobReceiptInput>
{
    public JobReceiptInputValidator()
    {
        RuleFor(r => r.JobOrderId).NotNull().WithErrorCode(JobWorkErrors.OrderInvalid).WithMessage("Choose the open job order.");
        RuleFor(r => r.LocationId).NotNull().WithErrorCode(JobWorkErrors.LocationInvalid).WithMessage("Choose the receiving location.");
        RuleFor(r => r.KarigarRef).MaximumLength(JobReceipt.KarigarRefMaxLength);
        RuleFor(r => r.Note).MaximumLength(JobReceipt.NoteMaxLength);
        RuleFor(r => r.Pieces).NotEmpty().WithErrorCode(JobWorkErrors.LineInvalid).WithMessage("Add at least one piece.")
            .Must(p => p is null || p.Count <= JobReceipt.MaxPieces).WithErrorCode(JobWorkErrors.LineInvalid).WithMessage($"A receipt has at most {JobReceipt.MaxPieces} pieces.");
        RuleForEach(r => r.Pieces).ChildRules(piece =>
        {
            piece.RuleFor(p => p.JobOrderLineId).NotNull().WithErrorCode(JobWorkErrors.LineInvalid).WithMessage("Choose the job order line.");
            piece.RuleFor(p => p.Description).MaximumLength(JobOrder.DescriptionMaxLength).WithErrorCode(JobWorkErrors.LineInvalid);
            piece.RuleFor(p => p.StoneDetails).MaximumLength(JobOrder.StoneDetailsMaxLength).WithErrorCode(JobWorkErrors.LineInvalid);
            piece.RuleFor(p => p.GrossWeight).Must(w => w is > 0 && BillMath.IsWeight(w.Value)).WithErrorCode(JobWorkErrors.LineInvalid)
                .WithMessage("The gross weight is above 0 grams with at most 3 decimals.");
            piece.RuleFor(p => p.StoneWeight).Must(w => w is null || (w >= 0 && BillMath.IsWeight(w.Value))).WithErrorCode(JobWorkErrors.LineInvalid)
                .WithMessage("The stone weight is 0 or more grams with at most 3 decimals.");
            piece.RuleFor(p => p).Must(p => p.GrossWeight is null || (p.GrossWeight - (p.StoneWeight ?? 0m)) > 0).WithName("stoneWeight").WithErrorCode(JobWorkErrors.LineInvalid)
                .WithMessage("The net weight (gross − stone) is above 0.");
            piece.RuleFor(p => p.StoneValue).Must(v => v is null || (v >= 0 && BillMath.IsMoney(v.Value))).WithErrorCode(JobWorkErrors.LineInvalid)
                .WithMessage("The stone value is zero or more with at most 2 decimals.");
            piece.RuleFor(p => p.HallmarkCharge).Must(v => v is null || (v >= 0 && BillMath.IsMoney(v.Value))).WithErrorCode(JobWorkErrors.LineInvalid)
                .WithMessage("The hallmark charge is zero or more with at most 2 decimals.");
            piece.RuleFor(p => p.Huid).Must(h => string.IsNullOrWhiteSpace(h) || JobReceipt.IsHuid(h.Trim().ToUpperInvariant())).WithErrorCode(JobWorkErrors.LineInvalid)
                .WithMessage("The HUID has 6 letters or digits.");
        });
    }
}

public sealed record CreateJobReceipt(JobReceiptInput Receipt);

public sealed record UpdateJobReceipt(Guid Id, JobReceiptInput Receipt, uint RowVersion);

public sealed record CancelJobReceipt(Guid Id, uint RowVersion);

public sealed record PostJobReceipt(Guid Id, uint RowVersion);

public sealed record RetryJobReceiptStock(Guid Id, uint RowVersion);

public sealed record PreviewJobReceipt(JobReceiptInput Receipt);

public sealed class CreateJobReceiptValidator : AbstractValidator<CreateJobReceipt>
{
    public CreateJobReceiptValidator() => RuleFor(c => c.Receipt).NotNull().SetValidator(new JobReceiptInputValidator());
}

public sealed class UpdateJobReceiptValidator : AbstractValidator<UpdateJobReceipt>
{
    public UpdateJobReceiptValidator() => RuleFor(c => c.Receipt).NotNull().SetValidator(new JobReceiptInputValidator());
}

public sealed class PreviewJobReceiptValidator : AbstractValidator<PreviewJobReceipt>
{
    public PreviewJobReceiptValidator() => RuleFor(c => c.Receipt).NotNull().SetValidator(new JobReceiptInputValidator());
}

/// <summary>A receipt computed from its input: order, branch, date, location, pieces and the metal from the karigar's balance. Nothing is saved.</summary>
public sealed record DraftedReceipt(
    JobOrder Order, PurchasingOrganization Unit, JobWorkDate Date, Guid LocationId, Guid MetalId, decimal BalanceBefore, ReceiptMetal Metal,
    IReadOnlyList<ReceiptPieceValues> Pieces);

/// <summary>
/// Computes a job-work receipt (KarigarJobWork.md §1.4): an open job order of the user's branches, the receiving location (400
/// <c>jobwork.location_invalid</c>), pieces within the open count of their line (409 <c>jobwork.line_complete</c>), HUIDs (required for a
/// hallmark-required category, unique in the receipt and in stock – 409 <c>jobwork.huid_duplicate</c>), per piece net fine, wastage
/// allowance (J7) and making; the consumption first from the karigar's holding, the rest owed metal at the basis board rate of the
/// receipt date (J8, J10; 422 <c>rate.missing</c>), shared over the pieces by consumption (the last piece takes the rest).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class JobReceiptDrafter(
    PurchasingOrganizationResolver organizations, IJobWorkRepository jobWork, IInventoryCatalogue inventory, IStockDirectory stock, IPurchasingSettings settings,
    JobWorkSupport support)
{
    public async Task<DraftedReceipt> DraftAsync(PurchasingOrganization company, JobReceiptInput input, bool forSave, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(input);
        var orderId = input.JobOrderId ?? throw PurchasingValidation.Invalid(JobWorkErrors.OrderInvalid, "jobOrderId", "Choose the open job order.");
        var order = await jobWork.GetOrderAsync(company.Id, orderId, cancellationToken) ?? throw new NotFoundException("Job order", orderId);
        if (order.Status != JobOrderStatuses.Open)
        {
            throw new DomainException(JobWorkErrors.OrderInvalid, $"The job order is {order.Status}; pieces are received against an open order.");
        }

        var unit = await organizations.RequireUnitAsync(company, order.OrganizationUnitId, "jobOrderId", cancellationToken);
        support.RequireVisible(company, unit, JobReceiptService.EntityType);
        await support.RequireKarigarAsync(company, unit, order.PartyId, cancellationToken);
        var date = await support.DateAsync(company, input.ReceiptDate, "receiptDate", forSave, cancellationToken);
        if (date.Date < order.OrderDate)
        {
            throw PurchasingValidation.Invalid(BillErrors.DateInvalid, "receiptDate", $"The receipt date is on or after the order date ({PurchasingFormat.Date(order.OrderDate)}).");
        }

        var locationId = input.LocationId ?? Guid.Empty;
        var location = (await inventory.GetLocationsAsync(company.Id, unit.Id, [locationId], cancellationToken)).FirstOrDefault(l => l.Id == locationId);
        if (location is null || !location.Active || location.UnitId != unit.Id || BillDrafter.RefusedLocationTypes.Contains(location.LocationType))
        {
            throw new DomainException(JobWorkErrors.LocationInvalid, "Choose an active location of the branch (not a karigar, transit or melting location).");
        }

        var orderLines = order.Lines.ToDictionary(l => l.Id);
        var entered = input.Pieces ?? [];
        var categories = (await inventory.GetCategoriesAsync(company.Id, order.Lines.Select(l => l.CategoryId).Distinct().ToList(), cancellationToken)).ToDictionary(c => c.Id);
        var counts = new Dictionary<Guid, int>();
        var huids = new List<string>();
        var drafts = new List<(JobOrderLine Line, ReceiptPieceInput Input, string? Huid, decimal Net, decimal Fine, decimal Allowance, decimal Making)>();
        var no = 1;
        foreach (var piece in entered)
        {
            var line = piece.JobOrderLineId is { } lid ? orderLines.GetValueOrDefault(lid) : null;
            if (line is null)
            {
                throw PurchasingValidation.Invalid(JobWorkErrors.LineInvalid, $"pieces[{no - 1}].jobOrderLineId", $"Piece {no}: choose a line of the job order.");
            }

            counts[line.Id] = counts.GetValueOrDefault(line.Id) + 1;
            if (counts[line.Id] > line.PiecesOpen)
            {
                throw new DomainException(JobWorkErrors.LineComplete, $"Line {line.LineNo} ({line.Description}): only {line.PiecesOpen} of {line.PiecesOrdered} pieces are still open.");
            }

            var huid = string.IsNullOrWhiteSpace(piece.Huid) ? null : piece.Huid.Trim().ToUpperInvariant();
            if (huid is null && categories.GetValueOrDefault(line.CategoryId)?.HuidRequired == true)
            {
                throw PurchasingValidation.Invalid(JobWorkErrors.LineInvalid, $"pieces[{no - 1}].huid", $"Piece {no}: {line.CategoryCode} pieces are hallmarked; enter the HUID.");
            }

            if (huid is not null)
            {
                if (huids.Contains(huid, StringComparer.Ordinal))
                {
                    throw new DomainException(JobWorkErrors.HuidDuplicate, $"HUID {huid} appears more than once on the receipt.");
                }

                huids.Add(huid);
            }

            var gross = piece.GrossWeight ?? 0m;
            var net = gross - (piece.StoneWeight ?? 0m);
            var fine = BillMath.Fine(net, line.PurityPercent);
            drafts.Add((line, piece, huid, net, fine, JobWorkMath.Allowance(net, line.WastagePercent), JobWorkMath.Money(line.MakingPerGram * net)));
            no++;
        }

        if (huids.Count > 0 && (await stock.GetPiecesByHuidAsync(company.Id, huids, cancellationToken)).FirstOrDefault(p => p.Huid is not null) is { } existing)
        {
            throw new DomainException(JobWorkErrors.HuidDuplicate, $"HUID {existing.Huid} is already on piece {existing.TagNo}.");
        }

        var metalId = order.Lines[0].MetalId;
        var balance = await jobWork.FindBalanceAsync(company.Id, unit.Id, order.PartyId, metalId, cancellationToken);
        var before = balance?.FineBalance ?? 0m;
        var consumed = drafts.Sum(d => d.Fine + d.Allowance);
        var fromBalance = Math.Min(consumed, Math.Max(before, 0m));
        var owed = consumed - fromBalance;
        decimal? rate = null;
        decimal? basisPercent = null;
        var owedValue = 0m;
        if (owed > 0)
        {
            (rate, basisPercent) = await BasisRateAsync(company, metalId, date.Date, cancellationToken);
            owedValue = JobWorkMath.Money(owed * rate.Value * 100m / basisPercent.Value);
        }

        var pieces = new List<ReceiptPieceValues>();
        var owedLeft = owedValue;
        for (var i = 0; i < drafts.Count; i++)
        {
            var d = drafts[i];
            var consumption = d.Fine + d.Allowance;
            var share = i == drafts.Count - 1 || consumed == 0 ? owedLeft : Math.Min(owedLeft, JobWorkMath.Money(owedValue * consumption / consumed));
            owedLeft -= share;
            pieces.Add(new ReceiptPieceValues(
                d.Line.Id, d.Line.CategoryId, d.Line.CategoryCode, d.Line.DesignId, d.Line.PurityId, d.Line.PurityPercent,
                string.IsNullOrWhiteSpace(d.Input.Description) ? d.Line.Description : d.Input.Description, d.Input.StoneDetails ?? d.Line.StoneDetails, d.Input.GrossWeight ?? 0m,
                d.Input.StoneWeight ?? 0m, d.Net, d.Fine, d.Allowance, d.Line.WastagePercent, d.Line.MakingPerGram, d.Huid, d.Input.StoneValue ?? 0m, d.Input.HallmarkCharge ?? 0m,
                d.Making, share));
        }

        var metal = new ReceiptMetal(drafts.Sum(d => d.Fine), drafts.Sum(d => d.Allowance), consumed, fromBalance, owed, rate, basisPercent, owedValue);
        return new DraftedReceipt(order, unit, date, location.Id, metalId, before, metal, pieces);
    }

    /// <summary>The rate of the metal's rate-basis purity in force at the end of the receipt date (company time zone); 422 <c>rate.missing</c>.</summary>
    private async Task<(decimal Rate, decimal BasisPercent)> BasisRateAsync(PurchasingOrganization company, Guid metalId, DateOnly date, CancellationToken cancellationToken)
    {
        var zone = (await settings.GetAsync(company.Id, cancellationToken)).TimeZone;
        var endOfDay = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(date.ToDateTime(new TimeOnly(23, 59, 59)), DateTimeKind.Unspecified), zone));
        var basis = (await inventory.GetPuritiesAsync(company.Id, metalId, cancellationToken)).FirstOrDefault(p => p.IsRateBasis && p.Active);
        var rate = basis is null ? null : (await inventory.GetRatesAsync(company.Id, endOfDay, cancellationToken)).FirstOrDefault(r => r.PurityId == basis.Id)?.RatePerGram;
        if (basis is null || rate is not > 0 || basis.PurityPercent <= 0)
        {
            throw new DomainException(JobWorkErrors.RateMissing, $"No board rate of the metal's basis purity is in force on {PurchasingFormat.Date(date)}; metal owed to the karigar is valued at it.");
        }

        return (rate.Value, basis.PurityPercent);
    }
}

public sealed record ReceiptPieceDto(
    Guid Id, int LineNo, Guid JobOrderLineId, Guid CategoryId, string CategoryCode, Guid PurityId, decimal PurityPercent, string Description, string? StoneDetails,
    decimal GrossWeight, decimal StoneWeight, decimal NetWeight, decimal FineWeight, decimal AllowanceWeight, decimal ConsumedWeight, decimal WastagePercent,
    decimal MakingPerGram, string? Huid, decimal StoneValue, decimal HallmarkCharge, decimal MakingAmount, decimal OwedValue, Guid? PieceId, string? TagNo, decimal? CostValue);

/// <summary>A job-work receipt; the consumed value and piece costs are null without <c>inventory.cost.view</c>.</summary>
public sealed record JobReceiptDto(
    Guid Id, string? Number, string DraftRef, string Status, Guid UnitId, string? UnitName, Guid PartyId, string PartyName, string PartyCode, Guid JobOrderId,
    string JobOrderNumber, DateOnly ReceiptDate, Guid YearId, string? KarigarRef, Guid LocationId, Guid MetalId, decimal NetFineWeight, decimal AllowanceWeight,
    decimal ConsumedWeight, decimal FromBalanceWeight, decimal OwedWeight, decimal? BoardRate, decimal? BasisPurityPercent, decimal OwedValue, decimal MakingAmount,
    decimal StoneAmount, decimal HallmarkAmount, decimal? ConsumedValue, string StockStatus, Guid? StockDocumentId, string? StockDocumentNumber, string? StockMessage,
    string AccountingStatus, Guid? JournalId, string? JournalNumber, string? AccountingMessage, DateTimeOffset? PostedAt, string? PostedBy, string? Note,
    DateTimeOffset CreatedAt, string? CreatedBy, DateTimeOffset? ModifiedAt, string? ModifiedBy, uint RowVersion, IReadOnlyList<ReceiptPieceDto> Pieces);

public sealed record JobReceiptSummaryDto(
    Guid Id, string? Number, string DraftRef, string Status, Guid UnitId, string? UnitName, Guid PartyId, string PartyName, string PartyCode, string JobOrderNumber,
    DateOnly ReceiptDate, int PieceCount, decimal ConsumedWeight, decimal OwedWeight, decimal OwedValue, string StockStatus, string? StockDocumentNumber,
    string AccountingStatus, string? JournalNumber, DateTimeOffset CreatedAt);

public sealed record ReceiptPreviewPieceDto(
    int LineNo, Guid JobOrderLineId, string CategoryCode, string Description, decimal GrossWeight, decimal StoneWeight, decimal NetWeight, decimal FineWeight,
    decimal AllowanceWeight, decimal ConsumedWeight, decimal MakingAmount, decimal StoneValue, decimal HallmarkCharge, decimal OwedValue, string? Huid);

/// <summary>What the receipt drawer shows (§1.4): per piece the consumption; the karigar's balance before / after, metal owed and its value.</summary>
public sealed record ReceiptPreviewDto(
    Guid JobOrderId, string JobOrderNumber, Guid UnitId, DateOnly ReceiptDate, string YearCode, bool PeriodOpen, decimal BalanceBefore, decimal NetFineWeight,
    decimal AllowanceWeight, decimal ConsumedWeight, decimal FromBalanceWeight, decimal OwedWeight, decimal? BoardRate, decimal? BasisPurityPercent, decimal OwedValue,
    decimal BalanceAfter, decimal MakingAmount, decimal StoneAmount, decimal HallmarkAmount, IReadOnlyList<ReceiptPreviewPieceDto> Pieces);

public sealed record ListJobReceipts(
    string? Search = null, string? Status = null, string? StockStatus = null, Guid? UnitId = null, Guid? PartyId = null, Guid? JobOrderId = null, DateOnly? From = null,
    DateOnly? To = null, string? SortBy = null, bool Descending = true, int PageNumber = PagingLimits.MinPageNumber, int PageSize = PagingLimits.DefaultPageSize);

public sealed class ListJobReceiptsValidator : AbstractValidator<ListJobReceipts>
{
    public ListJobReceiptsValidator()
    {
        RuleFor(q => q.PageNumber).ValidPageNumber();
        RuleFor(q => q.PageSize).ValidPageSize();
        RuleFor(q => q.Search).MaximumLength(100);
        RuleFor(q => q.Status).Must(s => s is null || JobWorkDocumentStatuses.All.Contains(s)).WithMessage("Unknown status.");
        RuleFor(q => q.StockStatus)
            .Must(s => s is null or ReturnStockStatuses.NotRequired or ReturnStockStatuses.Pending or ReturnStockStatuses.Issued or ReturnStockStatuses.Failed)
            .WithMessage("Unknown stock status.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithName("from").WithMessage("'From' must not be after 'To'.");
    }
}

public sealed record GetJobReceipt(Guid Id);

public sealed record ExportJobReceipts(
    string? Search = null, string? Status = null, string? StockStatus = null, Guid? UnitId = null, Guid? PartyId = null, Guid? JobOrderId = null, DateOnly? From = null,
    DateOnly? To = null);

/// <summary>
/// Job-work receipts (KarigarJobWork.md §1.4): drafts, preview, cancel, posting without Workflow (J11: order and balance row locks, re-check,
/// number, ledger, balance, pieces received on the order, <c>JobWorkReceiptPostedV1</c>), <i>Retry stock</i>, reads and export.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class JobReceiptService(
    CompanyGuard guard, JobReceiptDrafter drafter, IPurchasingOrganizationRepository units, IJobWorkRepository jobWork, JobWorkSupport support,
    IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork)
{
    public const string EntityType = "JobReceipt";

    public Task<JobReceiptDto> CreateAsync(CreateJobReceipt command, CancellationToken cancellationToken) => JobWorkFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var d = await drafter.DraftAsync(company, command.Receipt, forSave: true, cancellationToken);
        var receipt = JobReceipt.Draft(company.Id, d.Order, d.Date.Date, d.Date.Year.YearId, d.LocationId, command.Receipt.KarigarRef, command.Receipt.Note, d.MetalId, d.Metal,
            d.Pieces);
        jobWork.Add(receipt);
        await audit.RecordAsync(Entry("created", receipt), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await DetailAsync(receipt, cancellationToken);
    });

    public Task<JobReceiptDto> UpdateAsync(UpdateJobReceipt command, CancellationToken cancellationToken) => JobWorkFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var receipt = await RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        receipt.EnsureStatus(JobWorkDocumentStatuses.Draft);
        var d = await drafter.DraftAsync(company, command.Receipt with { JobOrderId = receipt.JobOrderId }, forSave: true, cancellationToken);
        var before = Values(receipt);
        receipt.Apply(d.Order, d.Date.Date, d.Date.Year.YearId, d.LocationId, command.Receipt.KarigarRef, command.Receipt.Note, d.MetalId, d.Metal, d.Pieces);
        await audit.RecordAsync(PurchasingAudit.Entry(
            "purchasing.job-receipt.updated", $"Job-work receipt {receipt.DraftRef} changed.", receipt.Id, before, Values(receipt), EntityType), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await DetailAsync(receipt, cancellationToken);
    });

    public Task<JobReceiptDto> CancelAsync(CancelJobReceipt command, CancellationToken cancellationToken) => JobWorkFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var receipt = await RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        receipt.Cancel();
        await audit.RecordAsync(Entry("cancelled", receipt), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await DetailAsync(receipt, cancellationToken);
    });

    /// <summary>
    /// Posts a draft in one transaction: order and balance rows <c>FOR UPDATE</c>, the re-check (figures recomputed against the current balance
    /// and rate), the number <c>JR/…</c>, the ledger credit and balance, pieces received on the order (it completes when every line has its
    /// pieces), Posted with stock Pending, <c>JobWorkReceiptPostedV1</c> and the audit in the outbox.
    /// </summary>
    public Task<JobReceiptDto> PostAsync(PostJobReceipt command, CancellationToken cancellationToken) => JobWorkFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var receipt = await RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        receipt.EnsureStatus(JobWorkDocumentStatuses.Draft);
        await using (var transaction = await jobWork.BeginTransactionAsync(cancellationToken))
        {
            var at = support.Now;
            await jobWork.LockOrderAsync(receipt.JobOrderId, cancellationToken);
            var balance = await jobWork.LockBalanceAsync(company.Id, receipt.OrganizationUnitId, receipt.PartyId, receipt.MetalId, at, cancellationToken);
            var d = await drafter.DraftAsync(company, InputOf(receipt), forSave: true, cancellationToken);
            receipt.Apply(d.Order, d.Date.Date, d.Date.Year.YearId, d.LocationId, receipt.KarigarRef, receipt.Note, d.MetalId, d.Metal, d.Pieces);
            // The refreshed draft pieces are saved while the receipt is still a Draft: the piece guard refuses piece changes of a Posted receipt.
            await unitOfWork.SaveChangesAsync(cancellationToken);
            var number = await support.NumberAsync(company, d.Unit, DocumentTypes.JobReceipt, s => s.JobReceiptFormat, d.Date.Year, receipt.ReceiptDate, cancellationToken);
            balance.Consume(receipt.ConsumedWeight, receipt.OwedWeight, receipt.OwedValue, at);
            jobWork.Add(KarigarMetalLedgerEntry.Create(
                balance, receipt.ReceiptDate, DocumentTypes.JobReceipt, receipt.Id, number, 0m, receipt.ConsumedWeight, receipt.OwedValue, support.Actor, at));
            var completed = d.Order.Receive(receipt.Pieces.GroupBy(p => p.JobOrderLineId).ToDictionary(g => g.Key, g => g.Count()), support.Actor, at);
            receipt.Post(number, support.Actor, at);
            await publisher.PublishAsync(Stock(receipt));
            await audit.RecordAsync(Entry("posted", receipt), cancellationToken);
            if (completed)
            {
                await JobOrderService.PublishStatusAsync(publisher, d.Order, null);
                await audit.RecordAsync(JobOrderService.Entry("purchasing.job-order.completed", d.Order), cancellationToken);
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return await DetailAsync(receipt, cancellationToken);
    });

    public Task<JobReceiptDto> RetryStockAsync(RetryJobReceiptStock command, CancellationToken cancellationToken) => JobWorkFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var receipt = await RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        receipt.RetryStock();
        await publisher.PublishAsync(Stock(receipt));
        await audit.RecordAsync(Entry("stock-retried", receipt), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await DetailAsync(receipt, cancellationToken);
    });

    public Task<ReceiptPreviewDto> PreviewAsync(PreviewJobReceipt command, CancellationToken cancellationToken) => JobWorkFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var d = await drafter.DraftAsync(company, command.Receipt, forSave: false, cancellationToken);
        var m = d.Metal;
        var no = 1;
        return new ReceiptPreviewDto(
            d.Order.Id, d.Order.Number ?? d.Order.DraftRef, d.Unit.Id, d.Date.Date, d.Date.Year.YearCode, d.Date.PeriodOpen, d.BalanceBefore, m.NetFineWeight, m.AllowanceWeight,
            m.ConsumedWeight, m.FromBalanceWeight, m.OwedWeight, m.BoardRate, m.BasisPurityPercent, m.OwedValue, d.BalanceBefore - m.ConsumedWeight,
            d.Pieces.Sum(p => p.MakingAmount), d.Pieces.Sum(p => p.StoneValue), d.Pieces.Sum(p => p.HallmarkCharge),
            d.Pieces.Select(p => new ReceiptPreviewPieceDto(
                no++, p.JobOrderLineId, p.CategoryCode, p.Description, p.GrossWeight, p.StoneWeight, p.NetWeight, p.FineWeight, p.AllowanceWeight, p.Consumption, p.MakingAmount,
                p.StoneValue, p.HallmarkCharge, p.OwedValue, p.Huid)).ToList());
    });

    public async Task<JobReceiptDto> GetAsync(GetJobReceipt query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var receipt = await jobWork.GetReceiptAsync(company.Id, query.Id, cancellationToken) ?? throw new NotFoundException("Job-work receipt", query.Id);
        return await DetailAsync(receipt, cancellationToken);
    }

    public async Task<PagedResult<JobReceiptSummaryDto>> ListAsync(ListJobReceipts query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (items, total) = await jobWork.ListReceiptsAsync(company.Id, new JobReceiptListFilter(
            query.Search, query.Status, query.StockStatus, query.UnitId, query.PartyId, query.JobOrderId, query.From, query.To, query.SortBy, query.Descending, query.PageNumber,
            query.PageSize), null, cancellationToken);
        return new PagedResult<JobReceiptSummaryDto>(await SummariesAsync(items, cancellationToken), query.PageNumber, query.PageSize, total);
    }

    public async Task<IReadOnlyList<JobReceiptSummaryDto>> ExportRowsAsync(ExportJobReceipts query, int maxRows, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (items, _) = await jobWork.ListReceiptsAsync(company.Id, new JobReceiptListFilter(
            query.Search, query.Status, query.StockStatus, query.UnitId, query.PartyId, query.JobOrderId, query.From, query.To, null, true, 1, maxRows + 1), maxRows + 1,
            cancellationToken);
        return await SummariesAsync(items, cancellationToken);
    }

    public async Task<JobReceiptDto> DetailAsync(JobReceipt receipt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        var unit = await units.GetAsync(receipt.OrganizationUnitId, cancellationToken);
        var cost = await support.CostVisibleAsync(cancellationToken);
        var r = receipt;
        return new JobReceiptDto(
            r.Id, r.Number, r.DraftRef, r.Status, r.OrganizationUnitId, unit?.Name, r.PartyId, r.PartyName, r.PartyCode, r.JobOrderId, r.JobOrderNumber, r.ReceiptDate, r.YearId,
            r.KarigarRef, r.LocationId, r.MetalId, r.NetFineWeight, r.AllowanceWeight, r.ConsumedWeight, r.FromBalanceWeight, r.OwedWeight, r.BoardRate, r.BasisPurityPercent,
            JobWorkSupport.Money(r.OwedValue), JobWorkSupport.Money(r.MakingAmount), JobWorkSupport.Money(r.StoneAmount), JobWorkSupport.Money(r.HallmarkAmount),
            JobWorkSupport.Masked(r.ConsumedValue, cost), r.StockStatus, r.StockDocumentId, r.StockDocumentNumber, r.StockMessage, r.AccountingStatus, r.JournalId, r.JournalNumber,
            r.AccountingMessage, r.PostedAt, r.PostedBy, r.Note, r.CreatedAt, r.CreatedBy, r.ModifiedAt, r.ModifiedBy, r.RowVersion,
            r.Pieces.OrderBy(p => p.LineNo).Select(p => new ReceiptPieceDto(
                p.Id, p.LineNo, p.JobOrderLineId, p.CategoryId, p.CategoryCode, p.PurityId, p.PurityPercent, p.Description, p.StoneDetails, p.GrossWeight, p.StoneWeight, p.NetWeight,
                p.FineWeight, p.AllowanceWeight, p.Consumption, p.WastagePercent, p.MakingPerGram, p.Huid, JobWorkSupport.Money(p.StoneValue),
                JobWorkSupport.Money(p.HallmarkCharge), JobWorkSupport.Money(p.MakingAmount), JobWorkSupport.Money(p.OwedValue), p.PieceId, p.TagNo,
                JobWorkSupport.Masked(p.CostValue, cost))).ToList());
    }

    public async Task<JobReceipt> RequireAsync(PurchasingOrganization company, Guid id, uint rowVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        var receipt = await jobWork.GetReceiptAsync(company.Id, id, cancellationToken) ?? throw new NotFoundException("Job-work receipt", id);
        if (receipt.RowVersion != rowVersion)
        {
            throw new ConflictException("concurrency_conflict", "The receipt was changed by someone else. Reload it and try again.");
        }

        jobWork.ExpectVersion(receipt, rowVersion);
        return receipt;
    }

    public static JobReceiptInput InputOf(JobReceipt receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        return new JobReceiptInput(
            receipt.JobOrderId, receipt.ReceiptDate, receipt.LocationId, receipt.KarigarRef, receipt.Note,
            receipt.Pieces.OrderBy(p => p.LineNo).Select(p => new ReceiptPieceInput(
                p.JobOrderLineId, p.Description, p.GrossWeight, p.StoneWeight, p.StoneDetails, p.StoneValue, p.HallmarkCharge, p.Huid)).ToList());
    }

    /// <summary>The operational event Inventory creates the pieces from (consumption per piece = its share of the consumed karigar metal).</summary>
    public static JobWorkReceiptPostedV1 Stock(JobReceipt receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        return new JobWorkReceiptPostedV1(
            receipt.Id, receipt.Number!, receipt.JobOrderNumber, receipt.OrganizationUnitId, receipt.LocationId, receipt.ReceiptDate, receipt.PartyId, receipt.MetalId,
            receipt.FromBalanceWeight,
            receipt.Pieces.OrderBy(p => p.LineNo).Select(p => new JobWorkReceiptPiece(
                p.Id, p.LineNo, p.CategoryId, p.DesignId, p.PurityId, p.PurityPercent, p.Description, p.GrossWeight, p.StoneWeight, p.Consumption, p.StoneDetails, p.Huid,
                p.OwedValue, p.MakingAmount, p.StoneValue, p.HallmarkCharge)).ToList())
        {
            OrganizationId = receipt.OrganizationId,
        };
    }

    public static AuditEntry Entry(string verb, JobReceipt receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        return PurchasingAudit.Entry(
            $"purchasing.job-receipt.{verb}", $"Job-work receipt {receipt.Number ?? receipt.DraftRef} {verb}.", receipt.Id, null, Values(receipt), EntityType);
    }

    /// <summary>Audit values (weights and charges; no stock cost).</summary>
    public static Dictionary<string, object?> Values(JobReceipt receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        return new Dictionary<string, object?>
        {
            ["number"] = receipt.Number,
            ["draftRef"] = receipt.DraftRef,
            ["status"] = receipt.Status,
            ["unitId"] = receipt.OrganizationUnitId,
            ["partyId"] = receipt.PartyId,
            ["jobOrderId"] = receipt.JobOrderId,
            ["receiptDate"] = PurchasingFormat.Date(receipt.ReceiptDate),
            ["locationId"] = receipt.LocationId,
            ["consumedWeight"] = PurchasingFormat.Number(receipt.ConsumedWeight),
            ["owedWeight"] = PurchasingFormat.Number(receipt.OwedWeight),
            ["owedValue"] = PurchasingFormat.Number(JobWorkSupport.Money(receipt.OwedValue)),
            ["makingAmount"] = PurchasingFormat.Number(JobWorkSupport.Money(receipt.MakingAmount)),
            ["stockStatus"] = receipt.StockStatus,
            ["pieces"] = receipt.Pieces.Count,
        };
    }

    private async Task<IReadOnlyList<JobReceiptSummaryDto>> SummariesAsync(IReadOnlyList<JobReceipt> items, CancellationToken cancellationToken)
    {
        var names = new Dictionary<Guid, string?>();
        foreach (var unitId in items.Select(r => r.OrganizationUnitId).Distinct())
        {
            names[unitId] = (await units.GetAsync(unitId, cancellationToken))?.Name;
        }

        return items.Select(r => new JobReceiptSummaryDto(
            r.Id, r.Number, r.DraftRef, r.Status, r.OrganizationUnitId, names.GetValueOrDefault(r.OrganizationUnitId), r.PartyId, r.PartyName, r.PartyCode, r.JobOrderNumber,
            r.ReceiptDate, r.Pieces.Count, r.ConsumedWeight, r.OwedWeight, JobWorkSupport.Money(r.OwedValue), r.StockStatus, r.StockDocumentNumber, r.AccountingStatus,
            r.JournalNumber, r.CreatedAt)).ToList();
    }
}

public static class JobReceiptHandler
{
    public static Task<JobReceiptDto> Handle(CreateJobReceipt command, JobReceiptService service, CancellationToken cancellationToken) =>
        service.CreateAsync(command, cancellationToken);

    public static Task<JobReceiptDto> Handle(UpdateJobReceipt command, JobReceiptService service, CancellationToken cancellationToken) =>
        service.UpdateAsync(command, cancellationToken);

    public static Task<JobReceiptDto> Handle(CancelJobReceipt command, JobReceiptService service, CancellationToken cancellationToken) =>
        service.CancelAsync(command, cancellationToken);

    public static Task<JobReceiptDto> Handle(PostJobReceipt command, JobReceiptService service, CancellationToken cancellationToken) =>
        service.PostAsync(command, cancellationToken);

    public static Task<JobReceiptDto> Handle(RetryJobReceiptStock command, JobReceiptService service, CancellationToken cancellationToken) =>
        service.RetryStockAsync(command, cancellationToken);

    public static Task<ReceiptPreviewDto> Handle(PreviewJobReceipt command, JobReceiptService service, CancellationToken cancellationToken) =>
        service.PreviewAsync(command, cancellationToken);

    public static Task<JobReceiptDto> Handle(GetJobReceipt query, JobReceiptService service, CancellationToken cancellationToken) => service.GetAsync(query, cancellationToken);

    public static Task<PagedResult<JobReceiptSummaryDto>> Handle(ListJobReceipts query, JobReceiptService service, CancellationToken cancellationToken) =>
        service.ListAsync(query, cancellationToken);

    public static async Task<ExportResult<JobReceiptSummaryDto>> Handle(
        ExportJobReceipts query, JobReceiptService service, IAuditPublisher audit, IUnitOfWork unitOfWork, IOptions<ExportOptions> options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var result = ExportResult<JobReceiptSummaryDto>.FromList(await service.ExportRowsAsync(query, options.Value.MaxRows, cancellationToken), options.Value.MaxRows);
        var filters = new Dictionary<string, object?>
        {
            ["search"] = query.Search,
            ["status"] = query.Status,
            ["stockStatus"] = query.StockStatus,
            ["unitId"] = query.UnitId,
            ["partyId"] = query.PartyId,
            ["jobOrderId"] = query.JobOrderId,
            ["from"] = query.From is { } f ? PurchasingFormat.Date(f) : null,
            ["to"] = query.To is { } t ? PurchasingFormat.Date(t) : null,
        };
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.Transaction, "purchasing.job-receipt.exported", JobReceiptService.EntityType, result, filters),
            cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }
}
