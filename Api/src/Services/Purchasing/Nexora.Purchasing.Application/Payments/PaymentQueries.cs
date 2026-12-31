using FluentValidation;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Purchasing.Application.Bills;
using Nexora.Purchasing.Application.Organizations;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.Payments;

namespace Nexora.Purchasing.Application.Payments;

public sealed record PaymentAllocationDto(
    Guid Id, int LineNo, Guid OpenItemId, string DocumentRef, Guid? BillId, string? SupplierBillNo, DateOnly DocumentDate, DateOnly DueDate, decimal OutstandingAmount,
    decimal DiscountAmount, bool DiscountOverridden, decimal Amount);

/// <summary>A supplier payment with its allocations; the account number is never stored (only the account name).</summary>
public sealed record PaymentDto(
    Guid Id, string? Number, string DraftRef, string Status, Guid UnitId, string? UnitName, Guid PartyId, string PartyName, string PartyCode, DateOnly PaymentDate, Guid YearId,
    string Mode, Guid BankAccountId, string BankAccountName, string BankAccountKind, string? InstrumentNo, DateOnly? InstrumentDate, decimal PaidAmount, decimal DiscountAmount,
    decimal AllocatedAmount, decimal AdvanceAmount, string? Note, Guid? ApprovalSubmissionId, string? ApprovedBy, DateTimeOffset? ApprovedAt, string? PostedBy,
    DateTimeOffset? PostedAt, string? RejectionReason, string AccountingStatus, Guid? JournalId, string? JournalNumber, string? AccountingMessage, DateTimeOffset CreatedAt,
    string? CreatedBy, DateTimeOffset? ModifiedAt, string? ModifiedBy, uint RowVersion, IReadOnlyList<PaymentAllocationDto> Allocations);

public sealed record PaymentSummaryDto(
    Guid Id, string? Number, string DraftRef, string Status, Guid UnitId, string? UnitName, Guid PartyId, string PartyName, string PartyCode, DateOnly PaymentDate, string Mode,
    string BankAccountName, string? InstrumentNo, int AllocationCount, decimal PaidAmount, decimal DiscountAmount, decimal AdvanceAmount, string AccountingStatus,
    string? JournalNumber, DateTimeOffset CreatedAt);

public sealed record PaymentPreviewLineDto(
    int LineNo, Guid OpenItemId, string DocumentRef, Guid? BillId, string? SupplierBillNo, string Kind, DateOnly DocumentDate, DateOnly DueDate, decimal OutstandingAmount,
    decimal ProposedDiscount, decimal DiscountAmount, bool DiscountOverridden, decimal Amount);

/// <summary>What the modal shows: allocations with the discount proposal and the totals (*Paying* = allocated money + advance). Nothing is saved.</summary>
public sealed record PaymentPreviewDto(
    Guid UnitId, Guid? PartyId, DateOnly PaymentDate, string YearCode, bool PeriodOpen, string? Mode, Guid? BankAccountId, decimal OutstandingTotal, decimal PaidAmount,
    decimal DiscountAmount, decimal AllocatedAmount, decimal AdvanceAmount, IReadOnlyList<PaymentPreviewLineDto> Lines);

public sealed record ListPayments(
    string? Search = null, string? Status = null, string? AccountingStatus = null, string? Mode = null, Guid? UnitId = null, Guid? PartyId = null, DateOnly? From = null,
    DateOnly? To = null, string? SortBy = null, bool Descending = true, int PageNumber = PagingLimits.MinPageNumber, int PageSize = PagingLimits.DefaultPageSize);

public sealed class ListPaymentsValidator : AbstractValidator<ListPayments>
{
    public ListPaymentsValidator()
    {
        RuleFor(q => q.PageNumber).ValidPageNumber();
        RuleFor(q => q.PageSize).ValidPageSize();
        RuleFor(q => q.Search).MaximumLength(100);
        RuleFor(q => q.Status).Must(s => s is null or BillStatuses.Draft or BillStatuses.Submitted or BillStatuses.Posted or BillStatuses.Rejected or BillStatuses.Cancelled)
            .WithMessage("Unknown status.");
        RuleFor(q => q.AccountingStatus)
            .Must(s => s is null or BillAccountingStatuses.NotRequired or BillAccountingStatuses.Pending or BillAccountingStatuses.Posted or BillAccountingStatuses.Failed)
            .WithMessage("Unknown accounting status.");
        RuleFor(q => q.Mode).Must(m => m is null || PaymentModes.All.Contains(m)).WithMessage("Unknown mode.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithName("from").WithMessage("'From' must not be after 'To'.");
    }
}

public sealed record GetPayment(Guid Id);

public sealed record ExportPayments(
    string? Search = null, string? Status = null, string? AccountingStatus = null, string? Mode = null, Guid? UnitId = null, Guid? PartyId = null, DateOnly? From = null,
    DateOnly? To = null);

// ---- Form options (modal) ------------------------------------------------------------------------------------------

/// <summary>An open item of the supplier on the grid (credit) or under *Available credit* (debit).</summary>
public sealed record OpenItemOptionDto(
    Guid Id, string DocumentRef, Guid? BillId, string? SupplierBillNo, string Kind, string Side, string JournalNumber, DateOnly DocumentDate, DateOnly DueDate,
    decimal OriginalAmount, decimal OpenAmount, decimal ProposedDiscount);

/// <summary>The supplier's open items in the user's branches and the balance (Σ open payable − Σ open advances / credit notes, Z15).</summary>
public sealed record PartyOpenItemsDto(
    Guid PartyId, decimal Balance, decimal OpenCredit, decimal OpenDebit, decimal? EarlyDiscountPercent, int EarlyDiscountDays, string? DefaultPaymentMode,
    IReadOnlyList<OpenItemOptionDto> Payables, IReadOnlyList<OpenItemOptionDto> AvailableCredit);

public sealed record BankAccountOptionDto(Guid Id, string Name, string Kind, string? MaskedNumber);

public sealed record PaymentFormOptionsDto(
    IReadOnlyList<BranchOptionDto> Branches, IReadOnlyList<string> Modes, DateOnly Today, decimal CashLimit, int MaxChequeDays, bool CanChangeDiscount);

public sealed record GetPaymentFormOptions;

public sealed record GetPaymentOpenItems(Guid PartyId, Guid UnitId, DateOnly? Date);

public sealed record GetPaymentBankAccounts(Guid UnitId);

/// <summary>Reads of supplier payments (branch scope applies) and the modal's options.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class PaymentQueryService(
    CompanyGuard guard, IPaymentRepository payments, IPurchasingOrganizationRepository organizations, PurchasingOrganizationResolver resolver, IPartyDirectory parties,
    IPayablesDirectory payables, PaymentDrafter drafter, IPurchasingSettings settings, IPermissionProbe permissions, TimeProvider clock)
{
    public async Task<PaymentDto> GetAsync(GetPayment query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var payment = await payments.GetAsync(company.Id, query.Id, cancellationToken) ?? throw new NotFoundException("Supplier payment", query.Id);
        return await DetailAsync(payment, cancellationToken);
    }

    /// <summary>The detail of a payment with the branch name and the supplier's bill numbers of its allocations.</summary>
    public async Task<PaymentDto> DetailAsync(SupplierPayment payment, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(payment);
        var unit = await organizations.GetAsync(payment.OrganizationUnitId, cancellationToken);
        var bills = await payments.BillsByNumberAsync(payment.OrganizationId, payment.PartyId, payment.Allocations.Select(a => a.DocumentRef).ToList(), cancellationToken);
        return new PaymentDto(
            payment.Id, payment.Number, payment.DraftRef, payment.Status, payment.OrganizationUnitId, unit?.Name, payment.PartyId, payment.PartyName, payment.PartyCode,
            payment.PaymentDate, payment.YearId, payment.Mode, payment.BankAccountId, payment.BankAccountName, payment.BankAccountKind, payment.InstrumentNo,
            payment.InstrumentDate, Money(payment.PaidAmount), Money(payment.DiscountAmount), Money(payment.AllocatedAmount), Money(payment.AdvanceAmount), payment.Note,
            payment.ApprovalSubmissionId, payment.ApprovedBy, payment.ApprovedAt, payment.PostedBy, payment.PostedAt, payment.RejectionReason, payment.AccountingStatus,
            payment.JournalId, payment.JournalNumber, payment.AccountingMessage, payment.CreatedAt, payment.CreatedBy, payment.ModifiedAt, payment.ModifiedBy,
            payment.RowVersion,
            payment.Allocations.OrderBy(a => a.LineNo).Select(a => new PaymentAllocationDto(
                a.Id, a.LineNo, a.OpenItemId, a.DocumentRef, a.BillId, bills.TryGetValue(a.DocumentRef, out var b) ? b.SupplierBillNo : null, a.DocumentDate, a.DueDate,
                Money(a.OutstandingAmount), Money(a.DiscountAmount), a.DiscountOverridden, Money(a.Amount))).ToList());
    }

    public async Task<PagedResult<PaymentSummaryDto>> ListAsync(ListPayments query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (items, total) = await payments.ListAsync(company.Id, new PaymentListFilter(
            query.Search, query.Status, query.AccountingStatus, query.Mode, query.UnitId, query.PartyId, query.From, query.To, query.SortBy, query.Descending, query.PageNumber,
            query.PageSize), null, cancellationToken);
        return new PagedResult<PaymentSummaryDto>(await SummariesAsync(items, cancellationToken), query.PageNumber, query.PageSize, total);
    }

    /// <summary>Rows of an export (at most <paramref name="maxRows"/> + 1, so the caller can flag a cut).</summary>
    public async Task<IReadOnlyList<PaymentSummaryDto>> ExportRowsAsync(ExportPayments query, int maxRows, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (items, _) = await payments.ListAsync(company.Id, new PaymentListFilter(
            query.Search, query.Status, query.AccountingStatus, query.Mode, query.UnitId, query.PartyId, query.From, query.To, null, true, 1, maxRows + 1), maxRows + 1,
            cancellationToken);
        return await SummariesAsync(items, cancellationToken);
    }

    public async Task<PaymentFormOptionsDto> FormOptionsAsync(CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var companySettings = await settings.GetAsync(company.Id, cancellationToken);
        var units = (await organizations.ListSubtreeAsync(company, cancellationToken)).Where(u => u.Active && drafter.Visible(u.Id))
            .OrderBy(u => u.Path ?? u.Code, StringComparer.Ordinal).Select(u => new BranchOptionDto(u.Id, u.Code, u.Name)).ToList();
        return new PaymentFormOptionsDto(
            units, PaymentModes.All, companySettings.LocalDate(clock.GetUtcNow()), companySettings.CashLimit, companySettings.MaxChequeDays,
            await permissions.HasAsync(PurchasingPermissions.PaymentDiscount, cancellationToken));
    }

    /// <summary>The supplier's open items in the user's branches (Engine <c>OpenItems</c>); the discount proposal for <c>Date</c> (default today).</summary>
    public async Task<PartyOpenItemsDto> OpenItemsAsync(GetPaymentOpenItems query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var unit = await resolver.RequireUnitAsync(company, query.UnitId, "unitId", cancellationToken);
        var supplier = await BillDrafter.RequireSupplierAsync(parties, company, unit, query.PartyId, cancellationToken);
        var date = query.Date ?? (await settings.GetAsync(company.Id, cancellationToken)).LocalDate(clock.GetUtcNow());
        var open = await payables.ListOpenItemsAsync(company.Id, supplier.Id, null, drafter.UnitFilter(), cancellationToken);
        var refs = open.Items.Select(i => i.DocumentRef).Distinct(StringComparer.Ordinal).ToList();
        var bills = await payments.BillsByNumberAsync(company.Id, supplier.Id, refs, cancellationToken);
        var percent = supplier.EarlyDiscountPercent is > 0 and <= 100 ? supplier.EarlyDiscountPercent.Value : 0m;
        OpenItemOptionDto Option(OpenItemFacts i)
        {
            var proposal = i.Side == PaymentDrafter.PayableSide && percent > 0 && date.DayNumber <= i.DocumentDate.DayNumber + supplier.EarlyDiscountDays
                ? Math.Min(Money(i.OpenAmount * percent / 100m), i.OpenAmount)
                : 0m;
            var bill = bills.TryGetValue(i.DocumentRef, out var b) ? b : default((Guid BillId, string SupplierBillNo)?);
            return new OpenItemOptionDto(
                i.Id, i.DocumentRef, bill?.BillId, bill?.SupplierBillNo, i.Kind, i.Side, i.JournalNumber, i.DocumentDate, i.DueDate, Money(i.OriginalAmount), Money(i.OpenAmount),
                proposal);
        }

        var payablesList = open.Items.Where(i => i.Side == PaymentDrafter.PayableSide).Select(Option).ToList();
        var credit = open.Items.Where(i => i.Side != PaymentDrafter.PayableSide).Select(Option).ToList();
        var openCredit = payablesList.Sum(i => i.OpenAmount);
        var openDebit = credit.Sum(i => i.OpenAmount);
        return new PartyOpenItemsDto(
            supplier.Id, openCredit - openDebit, openCredit, openDebit, supplier.EarlyDiscountPercent, supplier.EarlyDiscountDays, supplier.DefaultPaymentMode, payablesList,
            credit);
    }

    /// <summary>The company's active bank and cash accounts (Engine <c>BankAccountLookup</c>; number masked).</summary>
    public async Task<IReadOnlyList<BankAccountOptionDto>> BankAccountsAsync(GetPaymentBankAccounts query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var unit = await resolver.RequireUnitAsync(company, query.UnitId, "unitId", cancellationToken);
        if (!drafter.Visible(unit.Id))
        {
            return [];
        }

        return (await payables.ListBankAccountsAsync(company.Id, unit.Id, cancellationToken))
            .Select(a => new BankAccountOptionDto(a.Id, a.Name, a.Kind, a.MaskedNumber)).ToList();
    }

    public static decimal Money(decimal value) => BillQueryService.Money(value);

    private async Task<IReadOnlyList<PaymentSummaryDto>> SummariesAsync(IReadOnlyList<SupplierPayment> items, CancellationToken cancellationToken)
    {
        var names = new Dictionary<Guid, string?>();
        foreach (var unitId in items.Select(p => p.OrganizationUnitId).Distinct())
        {
            names[unitId] = (await organizations.GetAsync(unitId, cancellationToken))?.Name;
        }

        return items.Select(p => new PaymentSummaryDto(
            p.Id, p.Number, p.DraftRef, p.Status, p.OrganizationUnitId, names.GetValueOrDefault(p.OrganizationUnitId), p.PartyId, p.PartyName, p.PartyCode, p.PaymentDate, p.Mode,
            p.BankAccountName, p.InstrumentNo, p.Allocations.Count, Money(p.PaidAmount), Money(p.DiscountAmount), Money(p.AdvanceAmount), p.AccountingStatus, p.JournalNumber,
            p.CreatedAt)).ToList();
    }
}

public static class PaymentQueryHandler
{
    public static Task<PaymentDto> Handle(GetPayment query, PaymentQueryService service, CancellationToken cancellationToken) => service.GetAsync(query, cancellationToken);

    public static Task<PagedResult<PaymentSummaryDto>> Handle(ListPayments query, PaymentQueryService service, CancellationToken cancellationToken) =>
        service.ListAsync(query, cancellationToken);

    public static Task<PaymentFormOptionsDto> Handle(GetPaymentFormOptions query, PaymentQueryService service, CancellationToken cancellationToken) =>
        service.FormOptionsAsync(cancellationToken);

    public static Task<PartyOpenItemsDto> Handle(GetPaymentOpenItems query, PaymentQueryService service, CancellationToken cancellationToken) =>
        service.OpenItemsAsync(query, cancellationToken);

    public static Task<IReadOnlyList<BankAccountOptionDto>> Handle(GetPaymentBankAccounts query, PaymentQueryService service, CancellationToken cancellationToken) =>
        service.BankAccountsAsync(query, cancellationToken);

    /// <summary>Export (shared list conventions): up to <c>Export:MaxRows</c>, audited <c>Transaction</c> (filters only, no values).</summary>
    public static async Task<ExportResult<PaymentSummaryDto>> Handle(
        ExportPayments query, PaymentQueryService service, IAuditPublisher audit, IUnitOfWork unitOfWork, IOptions<ExportOptions> options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var result = ExportResult<PaymentSummaryDto>.FromList(await service.ExportRowsAsync(query, options.Value.MaxRows, cancellationToken), options.Value.MaxRows);
        var filters = new Dictionary<string, object?>
        {
            ["search"] = query.Search,
            ["status"] = query.Status,
            ["accountingStatus"] = query.AccountingStatus,
            ["mode"] = query.Mode,
            ["unitId"] = query.UnitId,
            ["partyId"] = query.PartyId,
            ["from"] = query.From is { } f ? PurchasingFormat.Date(f) : null,
            ["to"] = query.To is { } t ? PurchasingFormat.Date(t) : null,
        };
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.Transaction, "purchasing.payment.exported", "SupplierPayment", result, filters), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }
}
