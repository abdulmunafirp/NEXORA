using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Sales.Application.Controls;
using Nexora.Sales.Application.Orders;
using Nexora.Sales.Application.Organizations;
using Nexora.Sales.Domain.Orders;
using Nexora.Sales.Domain.Organizations;
using Nexora.Sales.Domain.Receipts;

namespace Nexora.Sales.Application.Receipts;

/// <summary>Reads of receipts and refunds and the lookups of their drawers (SalesReturnsAndReceipts.md §6).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class CustomerMoneyQueryService(
    CompanyGuard guard, ISalesOrganizationRepository units, ICustomerMoneyRepository documents, ICustomerLedger ledger, IPartyDirectory parties, IOrderRepository orders,
    SalesOrganizationResolver organizations, SalesControls controls, ISalesSettings settings, IDataScope dataScope, TimeProvider clock)
{
    public Task<SalesSettings> SettingsAsync(Guid organizationId, CancellationToken cancellationToken) => settings.GetAsync(organizationId, cancellationToken);

    public async Task<CustomerReceiptDto> GetReceiptAsync(GetCustomerReceipt query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var receipt = await documents.GetReceiptAsync(company.Id, query.Id, cancellationToken) ?? throw new NotFoundException("Customer receipt", query.Id);
        return await ReceiptDetailAsync(receipt, cancellationToken);
    }

    public async Task<CustomerRefundDto> GetRefundAsync(GetCustomerRefund query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var refund = await documents.GetRefundAsync(company.Id, query.Id, cancellationToken) ?? throw new NotFoundException("Customer refund", query.Id);
        return await RefundDetailAsync(refund, cancellationToken);
    }

    public async Task<PagedResult<CustomerMoneySummaryDto>> ListReceiptsAsync(ListCustomerReceipts query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (items, total) = await documents.ListReceiptsAsync(company.Id, new CustomerMoneyListFilter(
            query.Search, query.Status, query.Mode, query.UnitId, query.CustomerId, query.From, query.To, query.SortBy, query.Descending, query.PageNumber, query.PageSize),
            null, cancellationToken);
        return new PagedResult<CustomerMoneySummaryDto>(await SummariesAsync(items, cancellationToken), query.PageNumber, query.PageSize, total);
    }

    public async Task<PagedResult<CustomerMoneySummaryDto>> ListRefundsAsync(ListCustomerRefunds query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (items, total) = await documents.ListRefundsAsync(company.Id, new CustomerMoneyListFilter(
            query.Search, query.Status, query.Mode, query.UnitId, query.CustomerId, query.From, query.To, query.SortBy, query.Descending, query.PageNumber, query.PageSize),
            null, cancellationToken);
        return new PagedResult<CustomerMoneySummaryDto>(await SummariesAsync(items, cancellationToken), query.PageNumber, query.PageSize, total);
    }

    public async Task<IReadOnlyList<CustomerMoneySummaryDto>> ExportReceiptsAsync(ExportCustomerReceipts query, int maxRows, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (items, _) = await documents.ListReceiptsAsync(company.Id, new CustomerMoneyListFilter(
            query.Search, query.Status, query.Mode, query.UnitId, query.CustomerId, query.From, query.To, null, true, 1, maxRows + 1), maxRows + 1, cancellationToken);
        return await SummariesAsync(items, cancellationToken);
    }

    /// <summary>Print data of a posted receipt (409 <c>sales.status_invalid</c> otherwise).</summary>
    public async Task<CustomerReceiptPrintDto> PrintReceiptAsync(GetCustomerReceiptPrint query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var receipt = await documents.GetReceiptAsync(company.Id, query.Id, cancellationToken) ?? throw new NotFoundException("Customer receipt", query.Id);
        RequirePosted(receipt);
        var unit = await units.GetAsync(receipt.OrganizationUnitId, cancellationToken);
        return new CustomerReceiptPrintDto(await ReceiptDetailAsync(receipt, cancellationToken), unit?.Code ?? string.Empty, unit?.Name ?? string.Empty, company.Name);
    }

    /// <summary>Print data of a posted refund (409 <c>sales.status_invalid</c> otherwise).</summary>
    public async Task<CustomerRefundPrintDto> PrintRefundAsync(GetCustomerRefundPrint query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var refund = await documents.GetRefundAsync(company.Id, query.Id, cancellationToken) ?? throw new NotFoundException("Customer refund", query.Id);
        RequirePosted(refund);
        var unit = await units.GetAsync(refund.OrganizationUnitId, cancellationToken);
        return new CustomerRefundPrintDto(await RefundDetailAsync(refund, cancellationToken), unit?.Code ?? string.Empty, unit?.Name ?? string.Empty, company.Name);
    }

    /// <summary>The receipt grid: open Invoice / Opening debit items of the customer in the branches of the user, oldest due first (Engine unanswered → 503).</summary>
    public async Task<IReadOnlyList<CustomerOpenItemDto>> OpenDebitsAsync(GetCustomerOpenDebits query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var (company, customer, today) = await NamedCustomerAsync(query.CustomerId, query.UnitId, CustomerMoneyErrors.ReceiptCustomerInvalid, cancellationToken);
        var items = (await ledger.GetAsync(company.Id, customer.Id, "Dr", cancellationToken)).Items.Where(i => CustomerMoneyPreparation.IsDebitItem(i) && InScope(i.UnitId));
        return items.OrderBy(i => i.DueDate ?? i.DocumentDate ?? DateOnly.MaxValue).ThenBy(i => i.DocumentRef, StringComparer.Ordinal)
            .Select(i => Item(i, today, null, null)).ToList();
    }

    /// <summary>The refund grid: open Advance / CreditNote credit items of the customer in the branches of the user; AR advances with their sales order.</summary>
    public async Task<IReadOnlyList<CustomerOpenItemDto>> OpenCreditsAsync(GetCustomerOpenCredits query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var (company, customer, today) = await NamedCustomerAsync(query.CustomerId, query.UnitId, CustomerMoneyErrors.RefundCustomerInvalid, cancellationToken);
        var items = (await ledger.GetAsync(company.Id, customer.Id, "Cr", cancellationToken)).Items.Where(i => CustomerMoneyPreparation.IsCreditItem(i) && InScope(i.UnitId))
            .OrderBy(i => i.DocumentDate ?? DateOnly.MaxValue).ThenBy(i => i.DocumentRef, StringComparer.Ordinal).ToList();
        var result = new List<CustomerOpenItemDto>();
        foreach (var i in items)
        {
            var advance = i.Kind == CustomerRefund.AdvanceKind ? await orders.FindAdvanceByNumberAsync(company.Id, i.DocumentRef, cancellationToken) : null;
            var order = advance is null ? null : await orders.GetAnyScopeAsync(advance.OrderId, cancellationToken);
            result.Add(Item(i, today, order?.Id, order?.Number));
        }

        return result;
    }

    /// <summary>The credit position of a named customer (§4.1): limit, Engine balance (every branch), pending credit invoices, exposure, the company's action.</summary>
    public async Task<CustomerCreditStatusDto> CreditStatusAsync(GetCustomerCreditStatus query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var party = query.CustomerId is { } id ? await parties.GetAsync(company.Id, id, cancellationToken) : null;
        if (party is not { Found: true, PartyType: "Customer" or "Both" } || party.IsWalkIn)
        {
            throw SalesValidation.Invalid(Domain.Invoices.InvoiceErrors.CustomerInvalid, "customerId", "Choose a named customer of the company.");
        }

        var companySettings = await settings.GetAsync(company.Id, cancellationToken);
        var position = await controls.CreditAsync(company.Id, party, 0m, Guid.Empty, companySettings.CreditLimitAction, cancellationToken);
        return new CustomerCreditStatusDto(party.Id, party.CreditLimit, Money(position.Balance), Money(position.Pending), Money(position.Exposure),
            party.CreditLimit is { } limit ? Money(limit - position.Exposure) : null, position.Action, party.CreditDays);
    }

    public async Task<CustomerReceiptDto> ReceiptDetailAsync(CustomerReceipt r, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(r);
        var unit = await units.GetAsync(r.OrganizationUnitId, cancellationToken);
        var allocations = r.Allocations.OrderBy(a => a.LineNo).Select(a => new CustomerReceiptAllocationDto(
            a.Id, a.LineNo, a.OpenItemId, a.DocumentRef, a.DocumentDate, a.DueDate, Money(a.OpenAmount), Money(a.Amount), Money(a.Discount))).ToList();
        return new CustomerReceiptDto(
            r.Id, r.Number, r.DraftRef, r.Status, r.OrganizationUnitId, unit?.Name, r.CustomerId, r.CustomerName, r.CustomerCode, r.DocumentDate, r.Mode, r.BankAccountId,
            r.BankAccountName, r.BankAccountKind, r.Reference, r.ChequeNumber, r.ChequeDate, Money(r.Amount), Money(r.Allocated), Money(r.Discount), Money(r.OnAccount), r.Note,
            r.RejectionReason, r.SubmittedAt, r.SubmittedBy, r.PostedAt, r.PostedBy, r.CancelledAt, r.CancelledBy, r.AccountingStatus, r.JournalNumber, r.AccountingMessage,
            r.CreatedAt, r.CreatedBy, r.ModifiedAt, r.ModifiedBy, r.RowVersion, allocations);
    }

    public async Task<CustomerRefundDto> RefundDetailAsync(CustomerRefund r, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(r);
        var unit = await units.GetAsync(r.OrganizationUnitId, cancellationToken);
        var allocations = r.Allocations.OrderBy(a => a.LineNo).Select(a => new CustomerRefundAllocationDto(
            a.Id, a.LineNo, a.OpenItemId, a.DocumentRef, a.Kind, a.DocumentDate, Money(a.OpenAmount), Money(a.Amount), a.AdvanceId)).ToList();
        return new CustomerRefundDto(
            r.Id, r.Number, r.DraftRef, r.Status, r.OrganizationUnitId, unit?.Name, r.CustomerId, r.CustomerName, r.CustomerCode, r.DocumentDate, r.Mode, r.BankAccountId,
            r.BankAccountName, r.BankAccountKind, r.Reference, r.ChequeNumber, r.ChequeDate, Money(r.Amount), r.Note ?? string.Empty, r.RejectionReason, r.SubmittedAt,
            r.SubmittedBy, r.PostedAt, r.PostedBy, r.CancelledAt, r.CancelledBy, r.AccountingStatus, r.JournalNumber, r.AccountingMessage, r.CreatedAt, r.CreatedBy,
            r.ModifiedAt, r.ModifiedBy, r.RowVersion, allocations);
    }

    private static decimal Money(decimal value) => SalesOrderQueryService.Money(value);

    private static void RequirePosted(CustomerMoneyDocument document)
    {
        if (document.Status != CustomerMoneyStatuses.Posted)
        {
            throw new ConflictException(SalesErrors.StatusInvalid, $"The document is {document.Status}; only posted documents are printed.");
        }
    }

    private static CustomerOpenItemDto Item(CustomerOpenItem i, DateOnly today, Guid? orderId, string? orderNumber) => new(
        i.Id, i.UnitId, i.Kind, i.DocumentRef, i.DocumentDate, i.DueDate, Money(i.OriginalAmount), Money(i.OpenAmount),
        i.DueDate is { } due && due < today ? today.DayNumber - due.DayNumber : null, orderId, orderNumber);

    private bool InScope(Guid? unitId) =>
        unitId is null || (dataScope.Current is { Granted: true } scope && (scope.AllUnits || scope.UnitIds.Contains(unitId.Value)));

    /// <summary>The branch in the user's scope and a named customer of the company (400 with <paramref name="code"/> otherwise); today in the company's time zone.</summary>
    private async Task<(SalesOrganization Company, PartyFacts Customer, DateOnly Today)> NamedCustomerAsync(Guid? customerId, Guid? unitId, string code,
        CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var unit = await organizations.RequireUnitAsync(company, unitId ?? Guid.Empty, "unitId", cancellationToken);
        if (!InScope(unit.Id))
        {
            throw new DataScopeDeniedException(CustomerMoneyService.ReceiptEntity, company.Id, unit.Id);
        }

        var party = customerId is { } id ? await parties.GetAsync(company.Id, id, cancellationToken) : null;
        if (party is not { Found: true, PartyType: "Customer" or "Both" } || party.IsWalkIn)
        {
            throw SalesValidation.Invalid(code, "customerId", "Choose a named customer of the company.");
        }

        var today = (await settings.GetAsync(company.Id, cancellationToken)).LocalDate(clock.GetUtcNow());
        return (company, party, today);
    }

    private async Task<IReadOnlyList<CustomerMoneySummaryDto>> SummariesAsync<T>(IReadOnlyList<T> items, CancellationToken cancellationToken)
        where T : CustomerMoneyDocument
    {
        var names = new Dictionary<Guid, string?>();
        foreach (var unitId in items.Select(i => i.OrganizationUnitId).Distinct())
        {
            names[unitId] = (await units.GetAsync(unitId, cancellationToken))?.Name;
        }

        return items.Select(d =>
        {
            var (allocated, discount, onAccount, count) = d switch
            {
                CustomerReceipt r => (r.Allocated, r.Discount, r.OnAccount, r.Allocations.Count),
                CustomerRefund f => (0m, 0m, 0m, f.Allocations.Count),
                _ => (0m, 0m, 0m, 0),
            };
            return new CustomerMoneySummaryDto(
                d.Id, d.Number, d.DraftRef, d.Status, d.OrganizationUnitId, names.GetValueOrDefault(d.OrganizationUnitId), d.CustomerId, d.CustomerName, d.CustomerCode,
                d.DocumentDate, d.Mode, d.BankAccountName, d.Reference, Money(d.Amount), Money(allocated), Money(discount), Money(onAccount), count, d.AccountingStatus,
                d.JournalNumber, d.CreatedAt);
        }).ToList();
    }
}

public static class CustomerMoneyQueryHandler
{
    public static Task<CustomerReceiptDto> Handle(GetCustomerReceipt query, CustomerMoneyQueryService service, CancellationToken cancellationToken) =>
        service.GetReceiptAsync(query, cancellationToken);

    public static Task<CustomerRefundDto> Handle(GetCustomerRefund query, CustomerMoneyQueryService service, CancellationToken cancellationToken) =>
        service.GetRefundAsync(query, cancellationToken);

    public static Task<PagedResult<CustomerMoneySummaryDto>> Handle(ListCustomerReceipts query, CustomerMoneyQueryService service, CancellationToken cancellationToken) =>
        service.ListReceiptsAsync(query, cancellationToken);

    public static Task<PagedResult<CustomerMoneySummaryDto>> Handle(ListCustomerRefunds query, CustomerMoneyQueryService service, CancellationToken cancellationToken) =>
        service.ListRefundsAsync(query, cancellationToken);

    public static Task<CustomerReceiptPrintDto> Handle(GetCustomerReceiptPrint query, CustomerMoneyQueryService service, CancellationToken cancellationToken) =>
        service.PrintReceiptAsync(query, cancellationToken);

    public static Task<CustomerRefundPrintDto> Handle(GetCustomerRefundPrint query, CustomerMoneyQueryService service, CancellationToken cancellationToken) =>
        service.PrintRefundAsync(query, cancellationToken);

    public static Task<IReadOnlyList<CustomerOpenItemDto>> Handle(GetCustomerOpenDebits query, CustomerMoneyQueryService service, CancellationToken cancellationToken) =>
        service.OpenDebitsAsync(query, cancellationToken);

    public static Task<IReadOnlyList<CustomerOpenItemDto>> Handle(GetCustomerOpenCredits query, CustomerMoneyQueryService service, CancellationToken cancellationToken) =>
        service.OpenCreditsAsync(query, cancellationToken);

    public static Task<CustomerCreditStatusDto> Handle(GetCustomerCreditStatus query, CustomerMoneyQueryService service, CancellationToken cancellationToken) =>
        service.CreditStatusAsync(query, cancellationToken);

    /// <summary>Export (shared list conventions): up to <c>Export:MaxRows</c>, audited <c>Transaction</c> (filters only, no values).</summary>
    public static async Task<ExportResult<CustomerMoneySummaryDto>> Handle(
        ExportCustomerReceipts query, CustomerMoneyQueryService service, IAuditPublisher audit, IUnitOfWork unitOfWork, IOptions<ExportOptions> options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var result = ExportResult<CustomerMoneySummaryDto>.FromList(await service.ExportReceiptsAsync(query, options.Value.MaxRows, cancellationToken), options.Value.MaxRows);
        var filters = new Dictionary<string, object?>
        {
            ["search"] = query.Search,
            ["status"] = query.Status,
            ["mode"] = query.Mode,
            ["unitId"] = query.UnitId,
            ["customerId"] = query.CustomerId,
            ["from"] = query.From is { } f ? SalesFormat.Date(f) : null,
            ["to"] = query.To is { } t ? SalesFormat.Date(t) : null,
        };
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.Transaction, "sales.receipt.exported", CustomerMoneyService.ReceiptEntity, result, filters), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }
}
