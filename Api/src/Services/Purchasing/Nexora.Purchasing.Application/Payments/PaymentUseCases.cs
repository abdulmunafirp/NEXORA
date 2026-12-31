using FluentValidation;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Purchasing.Application.Bills;
using Nexora.Purchasing.Application.Organizations;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.Organizations;
using Nexora.Purchasing.Domain.Payments;

namespace Nexora.Purchasing.Application.Payments;

public sealed record CreatePayment(PaymentInput Payment);

public sealed record UpdatePayment(Guid Id, PaymentInput Payment, uint RowVersion);

public sealed record CancelPayment(Guid Id, uint RowVersion);

/// <summary>Allocations, discount proposal and totals of a payment as entered; nothing is saved.</summary>
public sealed record PreviewPayment(PaymentInput Payment);

public sealed class CreatePaymentValidator : AbstractValidator<CreatePayment>
{
    public CreatePaymentValidator() => RuleFor(c => c.Payment).NotNull().SetValidator(new PaymentSaveInputValidator());
}

public sealed class UpdatePaymentValidator : AbstractValidator<UpdatePayment>
{
    public UpdatePaymentValidator() => RuleFor(c => c.Payment).NotNull().SetValidator(new PaymentSaveInputValidator());
}

public sealed class PreviewPaymentValidator : AbstractValidator<PreviewPayment>
{
    public PreviewPaymentValidator() => RuleFor(c => c.Payment).NotNull().SetValidator(new PaymentInputValidator());
}

/// <summary>
/// Maps payment rules to answers: input rules 400 (on their field), state rules 409, the cash limit and period rules 422. At posting
/// (<c>posting</c> of <see cref="RunAsync{T}"/>) an allocation that is no longer open is 409 <c>allocation.exceeds_open</c> (Z6).
/// </summary>
public static class PaymentFailures
{
    private static readonly HashSet<string> Unprocessable = [PaymentErrors.CashLimitExceeded];

    private static readonly HashSet<string> NoLongerOpen = [PaymentErrors.ExceedsOpen, PaymentErrors.AllocationUnknown];

    public static async Task<T> RunAsync<T>(Func<Task<T>> body, bool posting = false)
    {
        ArgumentNullException.ThrowIfNull(body);
        try
        {
            return await body();
        }
        catch (ValidationException ex) when (posting && ex.Errors.FirstOrDefault() is { } first && NoLongerOpen.Contains(first.ErrorCode))
        {
            throw new ConflictException(PaymentErrors.ExceedsOpen, first.ErrorMessage);
        }
        catch (DomainException ex) when (posting && NoLongerOpen.Contains(ex.Code))
        {
            throw new ConflictException(PaymentErrors.ExceedsOpen, ex.Message);
        }
        catch (DomainException ex) when (ex.Code == BillErrors.StatusInvalid
            || ((ex.Code.StartsWith("payment.", StringComparison.Ordinal) || ex.Code.StartsWith("purchasing.", StringComparison.Ordinal)) && !Unprocessable.Contains(ex.Code)))
        {
            throw Translate(ex);
        }
    }

    public static Exception Translate(DomainException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception.Code == BillErrors.StatusInvalid
            ? new ConflictException(exception.Code, exception.Message)
            : PurchasingValidation.From(exception, FieldOf(exception.Code));
    }

    private static string FieldOf(string code) => code switch
    {
        PaymentErrors.ModeInvalid => "mode",
        PaymentErrors.ModeAccountMismatch or PaymentErrors.BankAccountInvalid => "bankAccountId",
        PaymentErrors.InstrumentRequired => "instrumentNo",
        PaymentErrors.InstrumentDateInvalid => "instrumentDate",
        PaymentErrors.AmountInvalid => "paidAmount",
        BillErrors.SupplierInvalid => "partyId",
        _ => "allocations",
    };
}

/// <summary>Drafts and previews of supplier payments (SupplierPayments.md §1.1–§1.2).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class PaymentService(
    CompanyGuard guard, PaymentDrafter drafter, PaymentQueryService queries, IPaymentRepository payments, IAuditPublisher audit, IUnitOfWork unitOfWork)
{
    public const string EntityType = "SupplierPayment";

    public Task<PaymentDto> CreateAsync(CreatePayment command, CancellationToken cancellationToken) => PaymentFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var drafted = await drafter.DraftAsync(company, command.Payment, forSave: true, checkDiscountPermission: true, cancellationToken);
        await EnsureCashLimitAsync(company, drafted, Guid.Empty, null, cancellationToken);
        var payment = SupplierPayment.Draft(company.Id, drafted.Unit.Id, drafted.Header(), drafted.Allocations.Select(a => a.Values()).ToList());
        payments.Add(payment);
        await audit.RecordAsync(Entry("purchasing.payment.created", payment), cancellationToken);
        await RecordDiscountOverridesAsync(payment, drafted, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(payment, cancellationToken);
    });

    public Task<PaymentDto> UpdateAsync(UpdatePayment command, CancellationToken cancellationToken) => PaymentFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var payment = await RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        payment.EnsureStatus(BillStatuses.Draft);
        if (command.Payment.UnitId is { } unitId && unitId != payment.OrganizationUnitId)
        {
            throw PurchasingValidation.Invalid(BillErrors.UnitInvalid, "unitId", "The branch of a payment does not change; cancel it and enter a new one.");
        }

        var drafted = await drafter.DraftAsync(company, command.Payment with { UnitId = payment.OrganizationUnitId }, forSave: true, checkDiscountPermission: true,
            cancellationToken);
        await EnsureCashLimitAsync(company, drafted, payment.Id, payment.DraftRef, cancellationToken);
        var before = Values(payment);
        payment.Apply(payment.OrganizationUnitId, drafted.Header(), drafted.Allocations.Select(a => a.Values()).ToList());
        await audit.RecordAsync(PurchasingAudit.Entry("purchasing.payment.updated", $"Supplier payment {payment.DraftRef} changed.", payment.Id, before, Values(payment),
            EntityType), cancellationToken);
        await RecordDiscountOverridesAsync(payment, drafted, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(payment, cancellationToken);
    });

    public Task<PaymentDto> CancelAsync(CancelPayment command, CancellationToken cancellationToken) => PaymentFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var payment = await RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        payment.Cancel();
        await audit.RecordAsync(Entry("purchasing.payment.cancelled", payment), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(payment, cancellationToken);
    });

    public Task<PaymentPreviewDto> PreviewAsync(PreviewPayment command, CancellationToken cancellationToken) => PaymentFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var drafted = await drafter.DraftAsync(company, command.Payment, forSave: false, checkDiscountPermission: true, cancellationToken);
        var lineNo = 1;
        return new PaymentPreviewDto(
            drafted.Unit.Id, drafted.Supplier?.Id, drafted.PaymentDate, drafted.Year.YearCode, drafted.PeriodOpen, drafted.Mode, drafted.BankAccount?.Id,
            PaymentQueryService.Money(drafted.Allocations.Sum(a => a.Outstanding)), PaymentQueryService.Money(drafted.PaidAmount),
            PaymentQueryService.Money(drafted.DiscountAmount), PaymentQueryService.Money(drafted.AllocatedMoney + drafted.DiscountAmount),
            PaymentQueryService.Money(drafted.AdvanceAmount),
            drafted.Allocations.Select(a => new PaymentPreviewLineDto(
                lineNo++, a.OpenItemId, a.DocumentRef, a.BillId, a.SupplierBillNo, a.Kind, a.DocumentDate, a.DueDate, PaymentQueryService.Money(a.Outstanding),
                a.ProposedDiscount, a.Discount, a.DiscountOverridden, a.Amount)).ToList());
    });

    /// <summary>The payment of the user's company and branch scope, at the version the client read.</summary>
    public async Task<SupplierPayment> RequireAsync(PurchasingOrganization company, Guid id, uint rowVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        var payment = await payments.GetAsync(company.Id, id, cancellationToken) ?? throw new NotFoundException("Supplier payment", id);
        if (payment.RowVersion != rowVersion)
        {
            throw new ConflictException("concurrency_conflict", "The payment was changed by someone else. Reload it and try again.");
        }

        payments.ExpectVersion(payment, rowVersion);
        return payment;
    }

    /// <summary>
    /// The cash limit (P4-Q18 / P4-Q19): a refusal is audited <c>purchasing.payment.cash-limit-refused</c> (saved on its own, nothing else
    /// changed yet) and answered 422 <c>payment.cash_limit_exceeded</c>.
    /// </summary>
    public async Task EnsureCashLimitAsync(PurchasingOrganization company, DraftedPayment drafted, Guid exceptId, string? reference, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(drafted);
        if (await drafter.CashLimitRefusalAsync(company, drafted, exceptId, cancellationToken) is not { } refusal)
        {
            return;
        }

        await audit.RecordAsync(CashLimitRefused(drafted, exceptId, reference, refusal.Message), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        throw refusal;
    }

    /// <summary>The audit record of a cash payment refused for the cash limit (party, date, amount; no account number).</summary>
    public static AuditEntry CashLimitRefused(DraftedPayment drafted, Guid paymentId, string? reference, string message)
    {
        ArgumentNullException.ThrowIfNull(drafted);
        return PurchasingAudit.Entry(
            "purchasing.payment.cash-limit-refused", $"Cash payment {reference ?? "(new)"} to {drafted.Supplier?.Code} refused: {message}", paymentId, null,
            new Dictionary<string, object?>
            {
                ["partyId"] = drafted.Supplier?.Id,
                ["partyCode"] = drafted.Supplier?.Code,
                ["paymentDate"] = PurchasingFormat.Date(drafted.PaymentDate),
                ["paidAmount"] = PurchasingFormat.Number(PaymentQueryService.Money(drafted.PaidAmount)),
                ["unitId"] = drafted.Unit.Id,
            },
            EntityType);
    }

    public static AuditEntry Entry(string action, SupplierPayment payment, string? extra = null)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(payment);
        return PurchasingAudit.Entry(
            action, $"Supplier payment {payment.Number ?? payment.DraftRef} {action[(action.LastIndexOf('.') + 1)..]}{extra}.", payment.Id, null, Values(payment), EntityType);
    }

    /// <summary>Audit values of a payment (no account number; allocation refs and amounts).</summary>
    public static Dictionary<string, object?> Values(SupplierPayment payment)
    {
        ArgumentNullException.ThrowIfNull(payment);
        return new Dictionary<string, object?>
        {
            ["number"] = payment.Number,
            ["draftRef"] = payment.DraftRef,
            ["status"] = payment.Status,
            ["unitId"] = payment.OrganizationUnitId,
            ["partyId"] = payment.PartyId,
            ["partyCode"] = payment.PartyCode,
            ["paymentDate"] = PurchasingFormat.Date(payment.PaymentDate),
            ["mode"] = payment.Mode,
            ["bankAccountId"] = payment.BankAccountId,
            ["instrumentNo"] = payment.InstrumentNo,
            ["paidAmount"] = PurchasingFormat.Number(PaymentQueryService.Money(payment.PaidAmount)),
            ["discountAmount"] = PurchasingFormat.Number(PaymentQueryService.Money(payment.DiscountAmount)),
            ["advanceAmount"] = PurchasingFormat.Number(PaymentQueryService.Money(payment.AdvanceAmount)),
            ["allocations"] = payment.Allocations.OrderBy(a => a.LineNo)
                .Select(a => new { a.DocumentRef, Amount = PurchasingFormat.Number(PaymentQueryService.Money(a.Amount)), Discount = PurchasingFormat.Number(PaymentQueryService.Money(a.DiscountAmount)) })
                .ToList(),
        };
    }

    private async Task RecordDiscountOverridesAsync(SupplierPayment payment, DraftedPayment drafted, CancellationToken cancellationToken)
    {
        var changed = drafted.Allocations.Where(a => a.DiscountOverridden).ToList();
        if (changed.Count == 0)
        {
            return;
        }

        await audit.RecordAsync(PurchasingAudit.Entry(
            "purchasing.payment.discount-overridden", $"Early discount changed on {changed.Count} line(s) of supplier payment {payment.DraftRef}.", payment.Id,
            new Dictionary<string, object?> { ["lines"] = changed.Select(a => new { a.DocumentRef, Discount = PurchasingFormat.Number(a.ProposedDiscount) }).ToList() },
            new Dictionary<string, object?> { ["lines"] = changed.Select(a => new { a.DocumentRef, Discount = PurchasingFormat.Number(a.Discount) }).ToList() },
            EntityType), cancellationToken);
    }
}

public static class PaymentCommandHandler
{
    public static Task<PaymentDto> Handle(CreatePayment command, PaymentService service, CancellationToken cancellationToken) => service.CreateAsync(command, cancellationToken);

    public static Task<PaymentDto> Handle(UpdatePayment command, PaymentService service, CancellationToken cancellationToken) => service.UpdateAsync(command, cancellationToken);

    public static Task<PaymentDto> Handle(CancelPayment command, PaymentService service, CancellationToken cancellationToken) => service.CancelAsync(command, cancellationToken);

    public static Task<PaymentPreviewDto> Handle(PreviewPayment command, PaymentService service, CancellationToken cancellationToken) =>
        service.PreviewAsync(command, cancellationToken);
}
