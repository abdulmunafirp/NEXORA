using FluentValidation;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Purchasing.Application.Bills;
using Nexora.Purchasing.Application.Organizations;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.Organizations;
using Nexora.Purchasing.Domain.Payments;

namespace Nexora.Purchasing.Application.Payments;

/// <summary>An allocation as entered (SupplierPayments.md §1.2).</summary>
/// <param name="DocumentRef">The open item's document reference (our bill number such as <c>PB/26-27/0076</c>).</param>
/// <param name="Amount">Money allocated; null = settle the rest of the outstanding after the discount.</param>
/// <param name="Discount">Early discount; null = the proposal (only for a full settlement within the party's discount days).</param>
public sealed record PaymentAllocationInput(string? DocumentRef, decimal? Amount, decimal? Discount);

/// <summary>A payment as entered (SupplierPayments.md §1.1); <c>PaidAmount</c> null = Σ allocations (no advance).</summary>
public sealed record PaymentInput(
    Guid? UnitId, Guid? PartyId, DateOnly? PaymentDate, string? Mode, Guid? BankAccountId, string? InstrumentNo, DateOnly? InstrumentDate, decimal? PaidAmount, string? Note,
    IReadOnlyList<PaymentAllocationInput>? Allocations);

public sealed class PaymentInputValidator : AbstractValidator<PaymentInput>
{
    public PaymentInputValidator()
    {
        RuleFor(p => p.Mode).Must(m => m is null || PaymentModes.All.Contains(m)).WithErrorCode(PaymentErrors.ModeInvalid)
            .WithMessage("The mode is BankTransfer, Cheque, Cash or Upi.");
        RuleFor(p => p.InstrumentNo).MaximumLength(SupplierPayment.InstrumentNoMaxLength).WithErrorCode(PaymentErrors.InstrumentRequired);
        RuleFor(p => p.Note).MaximumLength(SupplierPayment.NoteMaxLength);
        RuleFor(p => p.PaidAmount).Must(a => a is null || (a >= 0 && BillMath.IsMoney(a.Value))).WithErrorCode(PaymentErrors.AmountInvalid)
            .WithMessage("The amount paid is zero or more with at most 2 decimals.");
        RuleFor(p => p.Allocations).Must(a => a is null || a.Count <= SupplierPayment.MaxAllocations).WithErrorCode(PaymentErrors.AllocationInvalid)
            .WithMessage($"A payment settles at most {SupplierPayment.MaxAllocations} open items.");
        RuleForEach(p => p.Allocations).ChildRules(line =>
        {
            line.RuleFor(l => l.DocumentRef).NotEmpty().MaximumLength(SupplierPaymentAllocation.DocumentRefMaxLength).WithErrorCode(PaymentErrors.AllocationInvalid)
                .WithMessage("Choose an open item.");
            line.RuleFor(l => l.Amount).Must(a => a is null || (a >= 0 && BillMath.IsMoney(a.Value))).WithErrorCode(PaymentErrors.AllocationInvalid)
                .WithMessage("The allocated amount is zero or more with at most 2 decimals.");
            line.RuleFor(l => l.Discount).Must(a => a is null || (a >= 0 && BillMath.IsMoney(a.Value))).WithErrorCode(PaymentErrors.AllocationInvalid)
                .WithMessage("The discount is zero or more with at most 2 decimals.");
        });
    }
}

/// <summary>Save rules on top of <see cref="PaymentInputValidator"/>: party, mode and pay-from account are required.</summary>
public sealed class PaymentSaveInputValidator : AbstractValidator<PaymentInput>
{
    public PaymentSaveInputValidator()
    {
        Include(new PaymentInputValidator());
        RuleFor(p => p.PartyId).NotNull().WithErrorCode(BillErrors.SupplierInvalid).WithMessage("Choose the supplier or karigar.");
        RuleFor(p => p.Mode).NotEmpty().WithErrorCode(PaymentErrors.ModeInvalid).WithMessage("Choose the mode.");
        RuleFor(p => p.BankAccountId).NotNull().WithErrorCode(PaymentErrors.BankAccountInvalid).WithMessage("Choose the account to pay from.");
    }
}

/// <summary>An allocation line computed from the input and the Engine's open items.</summary>
public sealed record DraftedAllocation(
    int Index, Guid OpenItemId, string DocumentRef, Guid? BillId, string? SupplierBillNo, string Kind, DateOnly DocumentDate, DateOnly DueDate, decimal Outstanding,
    decimal ProposedDiscount, decimal Discount, bool DiscountOverridden, decimal Amount)
{
    public PaymentAllocationValues Values() => new(OpenItemId, DocumentRef, BillId, DocumentDate, DueDate, Outstanding, Discount, DiscountOverridden, Amount);
}

/// <summary>A payment computed from its input: header facts, allocations and totals. Nothing is saved.</summary>
public sealed record DraftedPayment(
    PurchasingOrganization Unit, SupplierFacts? Supplier, DateOnly PaymentDate, FinancialYearFacts Year, string? Mode, BankAccountFacts? BankAccount, string? InstrumentNo,
    DateOnly? InstrumentDate, decimal PaidAmount, string? Note, IReadOnlyList<DraftedAllocation> Allocations, PartyOpenItemsFacts? OpenItems, bool PeriodOpen)
{
    public decimal DiscountAmount => Allocations.Sum(a => a.Discount);

    public decimal AllocatedMoney => Allocations.Sum(a => a.Amount);

    public decimal AdvanceAmount => PaidAmount - AllocatedMoney;

    public PaymentHeader Header() => new(
        Supplier!.Id, Supplier.Name, Supplier.Code, PaymentDate, Year.YearId, Mode!, BankAccount!.Id, BankAccount.Name, BankAccount.Kind, InstrumentNo, InstrumentDate, PaidAmount,
        Note);
}

/// <summary>
/// Computes a payment from its input (SupplierPayments.md §1.1–§1.2): party (<c>PartyLookup</c>), pay-from account and the party's open
/// credit items (Engine <c>BankAccountLookup</c> / <c>OpenItems</c>, Z5), financial year and period (<c>PeriodService</c>), early discount
/// and totals. Input rules answer 400 on their field; party and period rules 422; an unanswered service 503. Used by save, preview and the
/// posting re-check.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class PaymentDrafter(
    PurchasingOrganizationResolver organizations, IPartyDirectory parties, IPayablesDirectory payables, IPaymentRepository payments, IFinancialYears years,
    IPurchasingSettings settings, IPermissionProbe permissions, IDataScope dataScope, TimeProvider clock)
{
    /// <summary>Open items a payment settles: the credit (payable) side.</summary>
    public const string PayableSide = "Cr";

    /// <param name="company">The active company.</param>
    /// <param name="input">The payment as entered.</param>
    /// <param name="forSave">Save and posting: party, mode, account, an open period and known open items are required; preview tolerates them missing.</param>
    /// <param name="checkDiscountPermission">False when the system re-checks a submitted payment (the change was allowed at save).</param>
    /// <param name="cancellationToken">Cancels the calls.</param>
    public async Task<DraftedPayment> DraftAsync(PurchasingOrganization company, PaymentInput input, bool forSave, bool checkDiscountPermission,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(input);
        var unit = await organizations.RequireUnitAsync(company, input.UnitId ?? Guid.Empty, "unitId", cancellationToken);
        var companySettings = await settings.GetAsync(company.Id, cancellationToken);
        var today = companySettings.LocalDate(clock.GetUtcNow());
        var paymentDate = input.PaymentDate ?? today;
        if (paymentDate > today)
        {
            throw PurchasingValidation.Invalid(BillErrors.DateInvalid, "paymentDate", "The payment date cannot be in the future.");
        }

        var supplier = input.PartyId is { } partyId ? await BillDrafter.RequireSupplierAsync(parties, company, unit, partyId, cancellationToken) : null;
        var year = await years.ForDateAsync(company.Id, paymentDate, cancellationToken)
            ?? throw new DomainException(BillDrafter.PeriodNotFound, $"No financial year covers {PurchasingFormat.Date(paymentDate)}.");
        var periodOpen = string.Equals(year.PeriodStatus, "Open", StringComparison.Ordinal);
        if (forSave && !periodOpen)
        {
            throw new DomainException(BillPosting.PeriodNotOpen, $"The accounting period of {PurchasingFormat.Date(paymentDate)} is not open.");
        }

        var bankAccount = await BankAccountAsync(company, unit, input, cancellationToken);
        var (instrumentNo, instrumentDate) = Instrument(input, paymentDate, companySettings.MaxChequeDays);
        var openItems = supplier is null ? null : await payables.ListOpenItemsAsync(company.Id, supplier.Id, PayableSide, UnitFilter(), cancellationToken);
        var allocations = await AllocationsAsync(company, supplier, paymentDate, input.Allocations ?? [], openItems, forSave, cancellationToken);

        if (checkDiscountPermission && allocations.Any(a => a.DiscountOverridden) && !await permissions.HasAsync(PurchasingPermissions.PaymentDiscount, cancellationToken))
        {
            throw new ForbiddenAccessException($"Changing the early payment discount needs '{PurchasingPermissions.PaymentDiscount}'.");
        }

        var allocatedMoney = allocations.Sum(a => a.Amount);
        var paid = input.PaidAmount ?? allocatedMoney;
        if (paid < allocatedMoney)
        {
            throw PurchasingValidation.Invalid(PaymentErrors.AmountInvalid, "paidAmount",
                $"The amount paid ({PurchasingFormat.Number(paid)}) is less than the allocations ({PurchasingFormat.Number(allocatedMoney)}).");
        }

        if (forSave && paid + allocations.Sum(a => a.Discount) <= 0)
        {
            throw PurchasingValidation.Invalid(PaymentErrors.AmountInvalid, "paidAmount", "Enter the amount paid or settle an open item.");
        }

        var note = input.Note?.Trim();
        return new DraftedPayment(
            unit, supplier, paymentDate, year, input.Mode, bankAccount, instrumentNo, instrumentDate, paid, string.IsNullOrEmpty(note) ? null : note, allocations, openItems,
            periodOpen);
    }

    /// <summary>
    /// The cash limit (P4-Q18 / P4-Q19): a cash payment plus the party's other Submitted / Posted cash payments of the same day stays within
    /// <c>purchasing.payment.cash-limit</c> (0 = no limit). Null when within; otherwise the refusal (422 <c>payment.cash_limit_exceeded</c>).
    /// </summary>
    public async Task<DomainException?> CashLimitRefusalAsync(PurchasingOrganization company, DraftedPayment drafted, Guid exceptId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(drafted);
        if (drafted.Mode != PaymentModes.Cash || drafted.Supplier is null)
        {
            return null;
        }

        var limit = (await settings.GetAsync(company.Id, cancellationToken)).CashLimit;
        if (limit <= 0)
        {
            return null;
        }

        var earlier = await payments.CashPaidAsync(company.Id, drafted.Supplier.Id, drafted.PaymentDate, exceptId, cancellationToken);
        return earlier + drafted.PaidAmount <= limit
            ? null
            : new DomainException(PaymentErrors.CashLimitExceeded,
                $"Cash paid to {drafted.Supplier.Code} on {PurchasingFormat.Date(drafted.PaymentDate)} would be {PurchasingFormat.Number(earlier + drafted.PaidAmount)}; "
                + $"the limit per day is {PurchasingFormat.Number(limit)}.");
    }

    /// <summary>The branches the open items are read for: the user's (data scope), every branch for a system re-check or a user with all units.</summary>
    public IReadOnlyList<Guid> UnitFilter()
    {
        if (dataScope.IsIgnored)
        {
            return [];
        }

        var scope = dataScope.Current;
        if (!scope.Granted)
        {
            throw new ForbiddenAccessException("You have no access to the data of this company.");
        }

        return scope.AllUnits ? [] : scope.UnitIds;
    }

    /// <summary>A branch the user may work in (data scope).</summary>
    public bool Visible(Guid unitId) => dataScope.IsIgnored || (dataScope.Current is { Granted: true } scope && (scope.AllUnits || scope.UnitIds.Contains(unitId)));

    private async Task<BankAccountFacts?> BankAccountAsync(PurchasingOrganization company, PurchasingOrganization unit, PaymentInput input, CancellationToken cancellationToken)
    {
        if (input.BankAccountId is not { } bankAccountId)
        {
            return null;
        }

        var account = (await payables.ListBankAccountsAsync(company.Id, unit.Id, cancellationToken)).FirstOrDefault(a => a.Id == bankAccountId)
            ?? throw PurchasingValidation.Invalid(PaymentErrors.BankAccountInvalid, "bankAccountId", "Choose an active bank or cash account of the company.");
        if (input.Mode is { } mode && (mode == PaymentModes.Cash) != (account.Kind == BankAccountKinds.Cash))
        {
            throw PurchasingValidation.Invalid(PaymentErrors.ModeAccountMismatch, "bankAccountId",
                "Cash payments are made from a cash account; every other mode from a bank account.");
        }

        return account;
    }

    private static (string? No, DateOnly? Date) Instrument(PaymentInput input, DateOnly paymentDate, int maxChequeDays)
    {
        var no = input.InstrumentNo?.Trim();
        no = string.IsNullOrEmpty(no) ? null : no;
        if (input.Mode == PaymentModes.Cheque)
        {
            if (no is null)
            {
                throw PurchasingValidation.Invalid(PaymentErrors.InstrumentRequired, "instrumentNo", "Enter the cheque number.");
            }

            if (input.InstrumentDate is null)
            {
                throw PurchasingValidation.Invalid(PaymentErrors.InstrumentRequired, "instrumentDate", "Enter the cheque date.");
            }
        }

        if (input.InstrumentDate is { } date && Math.Abs(date.DayNumber - paymentDate.DayNumber) > maxChequeDays)
        {
            throw PurchasingValidation.Invalid(PaymentErrors.InstrumentDateInvalid, "instrumentDate",
                $"The instrument date is at most {maxChequeDays} days before or after the payment date.");
        }

        return (no, input.InstrumentDate);
    }

    private async Task<IReadOnlyList<DraftedAllocation>> AllocationsAsync(
        PurchasingOrganization company, SupplierFacts? supplier, DateOnly paymentDate, IReadOnlyList<PaymentAllocationInput> inputs, PartyOpenItemsFacts? openItems, bool forSave,
        CancellationToken cancellationToken)
    {
        if (inputs.Count == 0)
        {
            return [];
        }

        if (supplier is null || openItems is null)
        {
            throw PurchasingValidation.Invalid(BillErrors.SupplierInvalid, "partyId", "Choose the supplier or karigar before allocating.");
        }

        // Several open items may share a ref (an opening item and a bill): the Engine settles them oldest due first, so they count together.
        var byRef = openItems.Items.Where(i => i.Side == PayableSide && i.OpenAmount > 0)
            .GroupBy(i => i.DocumentRef, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.OrderBy(i => i.DueDate).ThenBy(i => i.DocumentDate).ThenBy(i => i.JournalNumber, StringComparer.Ordinal).ToList(), StringComparer.Ordinal);
        var refs = inputs.Select(i => i.DocumentRef?.Trim() ?? string.Empty).ToList();
        var duplicate = refs.GroupBy(r => r, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            throw PurchasingValidation.Invalid(PaymentErrors.AllocationInvalid, "allocations", $"{duplicate.Key} appears more than once; each open item once per payment.");
        }

        var bills = await payments.BillsByNumberAsync(company.Id, supplier.Id, refs.Where(byRef.ContainsKey).ToList(), cancellationToken);
        var percent = supplier.EarlyDiscountPercent is > 0 and <= 100 ? supplier.EarlyDiscountPercent.Value : 0m;
        var result = new List<DraftedAllocation>();
        for (var i = 0; i < inputs.Count; i++)
        {
            var input = inputs[i];
            var reference = refs[i];
            if (!byRef.TryGetValue(reference, out var items))
            {
                throw PurchasingValidation.Invalid(PaymentErrors.AllocationUnknown, $"allocations[{i}].documentRef",
                    $"{reference} is not an open item of {supplier.Code} in your branches.");
            }

            var first = items[0];
            var outstanding = items.Sum(x => x.OpenAmount);
            var eligible = percent > 0 && paymentDate.DayNumber <= first.DocumentDate.DayNumber + supplier.EarlyDiscountDays;
            var proposal = eligible ? Math.Min(BillQueryService.Money(outstanding * percent / 100m), outstanding) : 0m;
            var discount = input.Discount ?? (input.Amount is null || input.Amount + proposal == outstanding ? proposal : 0m);
            var amount = input.Amount ?? outstanding - discount;
            var expected = amount + proposal == outstanding ? proposal : 0m;
            if (amount < 0 || amount + discount > outstanding)
            {
                throw PurchasingValidation.Invalid(PaymentErrors.ExceedsOpen, $"allocations[{i}].amount",
                    $"{reference}: {PurchasingFormat.Number(amount + discount)} exceeds the outstanding {PurchasingFormat.Number(outstanding)}.");
            }

            if (forSave && amount + discount <= 0)
            {
                throw PurchasingValidation.Invalid(PaymentErrors.AllocationInvalid, $"allocations[{i}].amount", $"{reference}: allocate an amount or remove the line.");
            }

            var bill = bills.TryGetValue(reference, out var b) ? b : default((Guid BillId, string SupplierBillNo)?);
            result.Add(new DraftedAllocation(
                i, first.Id, reference, bill?.BillId, bill?.SupplierBillNo, first.Kind, first.DocumentDate, first.DueDate, outstanding, proposal, discount,
                input.Discount is not null && discount != expected, amount));
        }

        return result;
    }
}
