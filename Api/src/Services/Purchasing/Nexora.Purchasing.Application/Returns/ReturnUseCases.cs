using FluentValidation;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Purchasing.Application.Organizations;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.Organizations;
using Nexora.Purchasing.Domain.Returns;

namespace Nexora.Purchasing.Application.Returns;

public sealed record CreateReturn(ReturnInput Return);

public sealed record UpdateReturn(Guid Id, ReturnInput Return, uint RowVersion);

public sealed record CancelReturn(Guid Id, uint RowVersion);

/// <summary>Lines, tax shares and totals of a return as entered; nothing is saved.</summary>
public sealed record PreviewReturn(ReturnInput Return);

public sealed class CreateReturnValidator : AbstractValidator<CreateReturn>
{
    public CreateReturnValidator() => RuleFor(c => c.Return).NotNull().SetValidator(new ReturnSaveInputValidator());
}

public sealed class UpdateReturnValidator : AbstractValidator<UpdateReturn>
{
    public UpdateReturnValidator() => RuleFor(c => c.Return).NotNull().SetValidator(new ReturnSaveInputValidator());
}

public sealed class PreviewReturnValidator : AbstractValidator<PreviewReturn>
{
    public PreviewReturnValidator() => RuleFor(c => c.Return).NotNull().SetValidator(new ReturnInputValidator());
}

/// <summary>
/// Maps return rules to answers: input rules 400 (on their field), state rules 409 (<c>purchasing.status_invalid</c>,
/// <c>return.stock_status_invalid</c>); bill, stock, limit and period rules stay 422 (<c>return.bill_invalid</c>, <c>return.exceeds_bill</c>,
/// <c>return.stock_unavailable</c>, <c>period.*</c>).
/// </summary>
public static class ReturnFailures
{
    private static readonly HashSet<string> Conflicts = [BillErrors.StatusInvalid, ReturnErrors.StockStatusInvalid];

    private static readonly HashSet<string> Input = [ReturnErrors.LineInvalid, ReturnErrors.ReasonInvalid, BillErrors.RoundOffInvalid, BillErrors.DateInvalid];

    public static async Task<T> RunAsync<T>(Func<Task<T>> body)
    {
        ArgumentNullException.ThrowIfNull(body);
        try
        {
            return await body();
        }
        catch (DomainException ex) when (Conflicts.Contains(ex.Code) || Input.Contains(ex.Code))
        {
            throw Translate(ex);
        }
    }

    public static Exception Translate(DomainException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return Conflicts.Contains(exception.Code)
            ? new ConflictException(exception.Code, exception.Message)
            : PurchasingValidation.From(exception, exception.Code switch
            {
                ReturnErrors.ReasonInvalid => "reason",
                BillErrors.RoundOffInvalid => "roundOff",
                BillErrors.DateInvalid => "returnDate",
                _ => "lines",
            });
    }
}

/// <summary>
/// Drafts and previews of purchase returns (SupplierBills.md §2.1). A save holds the bill's row lock (<c>FOR UPDATE</c>) while it counts
/// the bill's live returns, so two returns cannot both take the last gram.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class ReturnService(
    CompanyGuard guard, ReturnDrafter drafter, ReturnQueryService queries, IReturnRepository returns, IBillRepository bills, IAuditPublisher audit, IUnitOfWork unitOfWork)
{
    public const string EntityType = "PurchaseReturn";

    public Task<ReturnDto> CreateAsync(CreateReturn command, CancellationToken cancellationToken) => ReturnFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        PurchaseReturn purchaseReturn;
        await using (var transaction = await returns.BeginTransactionAsync(cancellationToken))
        {
            await bills.LockAsync(command.Return.BillId ?? Guid.Empty, cancellationToken);
            var drafted = await drafter.DraftAsync(company, command.Return, forSave: true, Guid.Empty, cancellationToken);
            purchaseReturn = PurchaseReturn.Draft(company.Id, drafted.Bill.OrganizationUnitId, drafted.Header(), drafted.Lines.Select(l => l.Values).ToList());
            returns.Add(purchaseReturn);
            await audit.RecordAsync(Entry("purchasing.return.created", purchaseReturn), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return await queries.DetailAsync(purchaseReturn, cancellationToken);
    });

    public Task<ReturnDto> UpdateAsync(UpdateReturn command, CancellationToken cancellationToken) => ReturnFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var purchaseReturn = await RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        purchaseReturn.EnsureStatus(BillStatuses.Draft);
        if (command.Return.BillId is { } billId && billId != purchaseReturn.BillId)
        {
            throw PurchasingValidation.Invalid(ReturnErrors.BillInvalid, "billId", "The bill of a return does not change; cancel it and enter a new one.");
        }

        await using (var transaction = await returns.BeginTransactionAsync(cancellationToken))
        {
            await bills.LockAsync(purchaseReturn.BillId, cancellationToken);
            var drafted = await drafter.DraftAsync(company, command.Return with { BillId = purchaseReturn.BillId }, forSave: true, purchaseReturn.Id, cancellationToken);
            var before = Values(purchaseReturn);
            purchaseReturn.Apply(purchaseReturn.OrganizationUnitId, drafted.Header(), drafted.Lines.Select(l => l.Values).ToList());
            await audit.RecordAsync(PurchasingAudit.Entry(
                "purchasing.return.updated", $"Purchase return {purchaseReturn.DraftRef} changed.", purchaseReturn.Id, before, Values(purchaseReturn), EntityType), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return await queries.DetailAsync(purchaseReturn, cancellationToken);
    });

    public Task<ReturnDto> CancelAsync(CancelReturn command, CancellationToken cancellationToken) => ReturnFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var purchaseReturn = await RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        purchaseReturn.Cancel();
        await audit.RecordAsync(Entry("purchasing.return.cancelled", purchaseReturn), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(purchaseReturn, cancellationToken);
    });

    public Task<ReturnPreviewDto> PreviewAsync(PreviewReturn command, CancellationToken cancellationToken) => ReturnFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var drafted = await drafter.DraftAsync(company, command.Return, forSave: false, Guid.Empty, cancellationToken);
        var no = 1;
        return new ReturnPreviewDto(
            drafted.Bill.Id, drafted.Bill.Number!, drafted.Bill.OrganizationUnitId, drafted.ReturnDate, drafted.Year.YearCode, drafted.PeriodOpen,
            ReturnQueryService.Money(drafted.TaxableAmount), ReturnQueryService.Money(drafted.TaxAmount), ReturnQueryService.Money(drafted.RoundOff),
            ReturnQueryService.Money(drafted.TotalAmount),
            drafted.Lines.Select(l => new ReturnPreviewLineDto(
                no++, l.BillLine.Id, l.BillLine.LineNo, l.Values.LineKind, l.Values.CategoryCode, l.Values.LotId, l.Values.PieceIds, l.Values.TagNumbers, l.Values.GrossWeight,
                l.Values.NetWeight, l.Values.FineWeight, l.Values.Amount, l.Values.Cgst, l.Values.Sgst, l.Values.Utgst, l.Values.Igst, l.Values.Cess,
                l.Values.Cgst + l.Values.Sgst + l.Values.Utgst + l.Values.Igst + l.Values.Cess, BillLineKinds.IsStock(l.Values.LineKind) ? l.Remaining.Gross : null,
                ReturnQueryService.Money(l.Remaining.Amount))).ToList());
    });

    /// <summary>The return of the user's company and branch scope, at the version the client read.</summary>
    public async Task<PurchaseReturn> RequireAsync(PurchasingOrganization company, Guid id, uint rowVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        var purchaseReturn = await returns.GetAsync(company.Id, id, cancellationToken) ?? throw new NotFoundException("Purchase return", id);
        if (purchaseReturn.RowVersion != rowVersion)
        {
            throw new ConflictException("concurrency_conflict", "The return was changed by someone else. Reload it and try again.");
        }

        returns.ExpectVersion(purchaseReturn, rowVersion);
        return purchaseReturn;
    }

    public static AuditEntry Entry(string action, PurchaseReturn purchaseReturn, string? extra = null)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(purchaseReturn);
        return PurchasingAudit.Entry(
            action, $"Purchase return {purchaseReturn.Number ?? purchaseReturn.DraftRef} {action[(action.LastIndexOf('.') + 1)..]}{extra}.", purchaseReturn.Id, null,
            Values(purchaseReturn), EntityType);
    }

    /// <summary>Audit values of a return (no GSTIN; per line the bill line, weights, stock and amount).</summary>
    public static Dictionary<string, object?> Values(PurchaseReturn purchaseReturn)
    {
        ArgumentNullException.ThrowIfNull(purchaseReturn);
        return new Dictionary<string, object?>
        {
            ["number"] = purchaseReturn.Number,
            ["draftRef"] = purchaseReturn.DraftRef,
            ["status"] = purchaseReturn.Status,
            ["unitId"] = purchaseReturn.OrganizationUnitId,
            ["billId"] = purchaseReturn.BillId,
            ["billNumber"] = purchaseReturn.BillNumber,
            ["partyId"] = purchaseReturn.PartyId,
            ["partyCode"] = purchaseReturn.PartyCode,
            ["returnDate"] = PurchasingFormat.Date(purchaseReturn.ReturnDate),
            ["reason"] = purchaseReturn.Reason,
            ["taxableAmount"] = PurchasingFormat.Number(ReturnQueryService.Money(purchaseReturn.TaxableAmount)),
            ["taxAmount"] = PurchasingFormat.Number(ReturnQueryService.Money(purchaseReturn.TaxAmount)),
            ["roundOff"] = PurchasingFormat.Number(ReturnQueryService.Money(purchaseReturn.RoundOff)),
            ["totalAmount"] = PurchasingFormat.Number(ReturnQueryService.Money(purchaseReturn.TotalAmount)),
            ["stockStatus"] = purchaseReturn.StockStatus,
            ["lines"] = purchaseReturn.Lines.OrderBy(l => l.LineNo).Select(l => new
            {
                l.BillLineId,
                l.LineKind,
                GrossWeight = l.GrossWeight is { } g ? PurchasingFormat.Number(g) : null,
                l.LotId,
                Tags = l.TagNumbers.Length,
                Amount = PurchasingFormat.Number(ReturnQueryService.Money(l.Amount)),
            }).ToList(),
        };
    }
}

public static class ReturnCommandHandler
{
    public static Task<ReturnDto> Handle(CreateReturn command, ReturnService service, CancellationToken cancellationToken) => service.CreateAsync(command, cancellationToken);

    public static Task<ReturnDto> Handle(UpdateReturn command, ReturnService service, CancellationToken cancellationToken) => service.UpdateAsync(command, cancellationToken);

    public static Task<ReturnDto> Handle(CancelReturn command, ReturnService service, CancellationToken cancellationToken) => service.CancelAsync(command, cancellationToken);

    public static Task<ReturnPreviewDto> Handle(PreviewReturn command, ReturnService service, CancellationToken cancellationToken) =>
        service.PreviewAsync(command, cancellationToken);
}
