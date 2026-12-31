using FluentValidation;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Purchasing.Application.Organizations;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.Organizations;

namespace Nexora.Purchasing.Application.Bills;

public sealed record CreateBill(BillInput Bill);

public sealed record UpdateBill(Guid Id, BillInput Bill, uint RowVersion);

public sealed record CancelBill(Guid Id, uint RowVersion);

/// <summary>Weights, tax and totals of a bill as entered; nothing is saved.</summary>
public sealed record PreviewBill(BillInput Bill);

public sealed class CreateBillValidator : AbstractValidator<CreateBill>
{
    public CreateBillValidator() => RuleFor(c => c.Bill).NotNull().SetValidator(new BillSaveInputValidator());
}

public sealed class UpdateBillValidator : AbstractValidator<UpdateBill>
{
    public UpdateBillValidator() => RuleFor(c => c.Bill).NotNull().SetValidator(new BillSaveInputValidator());
}

public sealed class PreviewBillValidator : AbstractValidator<PreviewBill>
{
    public PreviewBillValidator() => RuleFor(c => c.Bill).NotNull().SetValidator(new BillInputValidator());
}

/// <summary>Maps bill rules to answers: input rules 400 (on their field), state and duplicate rules 409; other rules stay 422.</summary>
public static class BillFailures
{
    private static readonly HashSet<string> Conflicts = [BillErrors.StatusInvalid, BillErrors.SupplierBillDuplicate, BillErrors.TaxChanged];

    private static readonly HashSet<string> Unprocessable = [BillErrors.AttachmentRequired];

    public static async Task<T> RunAsync<T>(Func<Task<T>> body)
    {
        ArgumentNullException.ThrowIfNull(body);
        try
        {
            return await body();
        }
        catch (DomainException ex) when (Conflicts.Contains(ex.Code) || (ex.Code.StartsWith("purchasing.", StringComparison.Ordinal) && !Unprocessable.Contains(ex.Code)))
        {
            throw Translate(ex);
        }
    }

    public static Exception Translate(DomainException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return Conflicts.Contains(exception.Code)
            ? new ConflictException(exception.Code, exception.Message)
            : PurchasingValidation.From(exception, FieldOf(exception.Code));
    }

    private static string FieldOf(string code) => code switch
    {
        BillErrors.RoundOffInvalid => "roundOff",
        BillErrors.DateInvalid => "dueDate",
        BillErrors.SupplierInvalid => "partyId",
        BillErrors.LocationInvalid => "locationId",
        _ => "lines",
    };
}

/// <summary>Drafts and previews of supplier bills (SupplierBills.md §1.2–§1.4).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class BillService(
    CompanyGuard guard, BillDrafter drafter, BillQueryService queries, IBillRepository bills, IAuditPublisher audit, IUnitOfWork unitOfWork)
{
    public Task<BillDto> CreateAsync(CreateBill command, CancellationToken cancellationToken) => BillFailures.RunAsync(async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var drafted = await drafter.DraftAsync(company, command.Bill, forSave: true, checkOverridePermission: true, cancellationToken);
        await EnsureUniqueAsync(company, drafted, Guid.Empty, cancellationToken);
        var bill = PurchaseBill.Draft(company.Id, drafted.Unit.Id, drafted.Header(), drafted.Lines);
        bills.Add(bill);
        await audit.RecordAsync(Entry("purchasing.bill.created", bill), cancellationToken);
        await RecordOverridesAsync(bill, drafted, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(bill, cancellationToken);
    });

    public Task<BillDto> UpdateAsync(UpdateBill command, CancellationToken cancellationToken) => BillFailures.RunAsync(async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var bill = await RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        bill.EnsureStatus(BillStatuses.Draft);
        if (command.Bill.UnitId is { } unitId && unitId != bill.OrganizationUnitId)
        {
            throw PurchasingValidation.Invalid(BillErrors.UnitInvalid, "unitId", "The branch of a bill does not change; cancel it and enter a new one.");
        }

        var drafted = await drafter.DraftAsync(company, command.Bill with { UnitId = bill.OrganizationUnitId }, forSave: true, checkOverridePermission: true, cancellationToken);
        await EnsureUniqueAsync(company, drafted, bill.Id, cancellationToken);
        var before = Values(bill);
        bill.Apply(bill.OrganizationUnitId, drafted.Header(), drafted.Lines);
        await audit.RecordAsync(PurchasingAudit.Entry("purchasing.bill.updated", $"Supplier bill {bill.DraftRef} changed.", bill.Id, before, Values(bill)), cancellationToken);
        await RecordOverridesAsync(bill, drafted, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(bill, cancellationToken);
    });

    public Task<BillDto> CancelAsync(CancelBill command, CancellationToken cancellationToken) => BillFailures.RunAsync(async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var bill = await RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        bill.Cancel();
        await audit.RecordAsync(Entry("purchasing.bill.cancelled", bill), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(bill, cancellationToken);
    });

    public Task<BillPreviewDto> PreviewAsync(PreviewBill command, CancellationToken cancellationToken) => BillFailures.RunAsync(async () =>
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var drafted = await drafter.DraftAsync(company, command.Bill, forSave: false, checkOverridePermission: true, cancellationToken);
        var lineNo = 1;
        return new BillPreviewDto(
            drafted.Unit.Id, drafted.Supplier?.Id, drafted.BillDate, drafted.DueDate, drafted.Year.YearCode, drafted.InterState, drafted.TaxTreatment,
            BillQueryService.GstLabel(drafted.TaxTreatment, drafted.Lines.Select(l => (l.TaxRatePercent, l.TaxCodeId))), drafted.TaxPending, drafted.TaxOverridden,
            BillQueryService.Money(drafted.TaxableAmount), BillQueryService.Money(drafted.TaxAmount), drafted.RoundOff, BillQueryService.Money(drafted.TotalAmount),
            drafted.Lines.Select(l => new BillPreviewLineDto(
                lineNo++, l.Kind, l.CategoryId, l.CategoryCode, l.PurityId, l.PurityPercent, l.Description, l.GrossWeight, l.Kind == BillLineKinds.Jewellery ? l.StoneWeight : null,
                l.NetWeight, l.FineWeight, l.Amount, l.HsnCode, l.TaxCodeId, l.TaxCode, l.DefaultTaxCodeId, l.TaxRatePercent, l.Cgst, l.Sgst, l.Utgst, l.Igst, l.Cess,
                l.Cgst + l.Sgst + l.Utgst + l.Igst + l.Cess)).ToList(),
            drafted.BoardRates);
    });

    /// <summary>The bill of the user's company and branch scope, at the version the client read.</summary>
    public async Task<PurchaseBill> RequireAsync(PurchasingOrganization company, Guid id, uint rowVersion, CancellationToken cancellationToken)
    {
        var bill = await bills.GetAsync(company.Id, id, cancellationToken) ?? throw new NotFoundException("Supplier bill", id);
        if (bill.RowVersion != rowVersion)
        {
            throw new ConflictException("concurrency_conflict", "The bill was changed by someone else. Reload it and try again.");
        }

        bills.ExpectVersion(bill, rowVersion);
        return bill;
    }

    /// <summary>The supplier's number once per supplier and financial year (ignoring case and spaces) among live bills.</summary>
    public async Task EnsureUniqueAsync(PurchasingOrganization company, DraftedBill drafted, Guid exceptId, CancellationToken cancellationToken)
    {
        var key = BillMath.SupplierBillKey(drafted.SupplierBillNo);
        if (await bills.SupplierBillNoExistsAsync(company.Id, drafted.Supplier!.Id, drafted.Year.YearId, key, exceptId, cancellationToken))
        {
            throw new ConflictException(BillErrors.SupplierBillDuplicate,
                $"Bill {drafted.SupplierBillNo} of {drafted.Supplier.Code} is already recorded in {drafted.Year.YearCode} (compared ignoring case and spaces).");
        }
    }

    public static AuditEntry Entry(string action, PurchaseBill bill, string? extra = null) => PurchasingAudit.Entry(
        action, $"Supplier bill {bill.Number ?? bill.DraftRef} {action[(action.LastIndexOf('.') + 1)..]}{extra}.", bill.Id, null, Values(bill));

    /// <summary>Audit values of a bill (no GSTIN, no line detail beyond counts and totals).</summary>
    public static Dictionary<string, object?> Values(PurchaseBill bill) => new()
    {
        ["number"] = bill.Number,
        ["draftRef"] = bill.DraftRef,
        ["status"] = bill.Status,
        ["unitId"] = bill.OrganizationUnitId,
        ["partyId"] = bill.PartyId,
        ["partyCode"] = bill.PartyCode,
        ["supplierBillNo"] = bill.SupplierBillNo,
        ["billDate"] = PurchasingFormat.Date(bill.BillDate),
        ["dueDate"] = PurchasingFormat.Date(bill.DueDate),
        ["lines"] = bill.Lines.Count,
        ["taxableAmount"] = PurchasingFormat.Number(BillQueryService.Money(bill.TaxableAmount)),
        ["taxAmount"] = PurchasingFormat.Number(BillQueryService.Money(bill.TaxAmount)),
        ["roundOff"] = PurchasingFormat.Number(BillQueryService.Money(bill.RoundOff)),
        ["totalAmount"] = PurchasingFormat.Number(BillQueryService.Money(bill.TotalAmount)),
        ["taxOverridden"] = bill.TaxOverridden,
    };

    private async Task RecordOverridesAsync(PurchaseBill bill, DraftedBill drafted, CancellationToken cancellationToken)
    {
        if (drafted.Overrides.Count == 0)
        {
            return;
        }

        await audit.RecordAsync(PurchasingAudit.Entry(
            "purchasing.bill.tax-overridden", $"Tax code changed on {drafted.Overrides.Count} line(s) of supplier bill {bill.DraftRef}.", bill.Id,
            new Dictionary<string, object?> { ["lines"] = drafted.Overrides.Select(o => new { o.LineNo, TaxCode = o.DefaultTaxCode }).ToList() },
            new Dictionary<string, object?> { ["lines"] = drafted.Overrides.Select(o => new { o.LineNo, o.TaxCode }).ToList() }), cancellationToken);
    }
}

public static class BillCommandHandler
{
    public static Task<BillDto> Handle(CreateBill command, BillService service, CancellationToken cancellationToken) => service.CreateAsync(command, cancellationToken);

    public static Task<BillDto> Handle(UpdateBill command, BillService service, CancellationToken cancellationToken) => service.UpdateAsync(command, cancellationToken);

    public static Task<BillDto> Handle(CancelBill command, BillService service, CancellationToken cancellationToken) => service.CancelAsync(command, cancellationToken);

    public static Task<BillPreviewDto> Handle(PreviewBill command, BillService service, CancellationToken cancellationToken) => service.PreviewAsync(command, cancellationToken);
}
