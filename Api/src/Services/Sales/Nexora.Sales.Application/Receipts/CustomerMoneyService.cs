using FluentValidation;
using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Numbering;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents.Accounting;
using Nexora.Contracts.IntegrationEvents.Workflow;
using Nexora.Sales.Application.Controls;
using Nexora.Sales.Application.Orders;
using Nexora.Sales.Application.Organizations;
using Nexora.Sales.Domain.Orders;
using Nexora.Sales.Domain.Organizations;
using Nexora.Sales.Domain.Receipts;

namespace Nexora.Sales.Application.Receipts;

/// <summary>The header of a receipt or refund checked against the masters: branch, named customer, account, today and its open year.</summary>
public sealed record PreparedMoney(SalesOrganization Unit, PartyFacts Customer, CustomerMoneyHeader Header, FinancialYearFacts Year, SalesSettings Settings);

/// <summary>The header fields shared by the receipt and refund inputs.</summary>
public sealed record MoneyHeaderInput(
    Guid UnitId, Guid CustomerId, string Mode, Guid BankAccountId, decimal Amount, string? Reference, string? ChequeNumber, DateOnly? ChequeDate, string? Note);

/// <summary>
/// The checks of receipts and refunds shared by the draft save, <i>Post</i> and the approval answer (SalesReturnsAndReceipts.md §2.2, §3):
/// branch in scope, a named customer of the branch (CR-R1), today in an open period (CR-R2), the bank / cash account of the mode (CR-R3), the
/// customer's open items in the Engine (CR-R4, RF-R2; the Engine unanswered → 503) and the discount key (CR-R5).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class CustomerMoneyPreparation(
    SalesOrganizationResolver organizations, ISalesOrganizationRepository units, IPartyDirectory parties, IFinancialYears years, ISalesSettings settings,
    IBankAccounts bankAccounts, ICustomerLedger ledger, IOrderRepository orders, IPermissionProbe permissions, IDataScope dataScope, TimeProvider clock)
{
    public async Task<PreparedMoney> HeaderAsync(SalesOrganization company, MoneyHeaderInput input, bool refund, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(input);
        var unit = await organizations.RequireUnitAsync(company, input.UnitId, "unitId", cancellationToken);
        if (!InScope(unit.Id))
        {
            throw new DataScopeDeniedException(refund ? CustomerMoneyService.RefundEntity : CustomerMoneyService.ReceiptEntity, company.Id, unit.Id);
        }

        var customerCode = refund ? CustomerMoneyErrors.RefundCustomerInvalid : CustomerMoneyErrors.ReceiptCustomerInvalid;
        var party = await parties.GetAsync(company.Id, input.CustomerId, cancellationToken);
        RequireCustomer(party, unit, customerCode, input.CustomerId);
        var companySettings = await settings.GetAsync(company.Id, cancellationToken);
        var today = companySettings.LocalDate(clock.GetUtcNow());
        var year = await RequireYearAsync(company.Id, today, cancellationToken);
        var account = await AccountAsync(company, unit.Id, input.Mode, input.BankAccountId, refund, cancellationToken);
        var header = new CustomerMoneyHeader(
            unit.Id, new CustomerSnapshot(party.Id, party.Name, party.Code, party.Gstin, party.StateCode, party.RegistrationType), today, year.YearId, input.Mode, account,
            input.Reference, input.ChequeNumber, input.ChequeDate, input.Amount, input.Note);
        return new PreparedMoney(unit, party, header, year, companySettings);
    }

    /// <summary>
    /// CR-R4 / CR-R5: each allocation is an open debit item (Invoice / Opening) of the customer in a branch of the user; the open amount is the
    /// Engine's now. A discount needs <c>sales.receipt.discount</c> (403) unless the draft already holds it for that item.
    /// </summary>
    public async Task<IReadOnlyList<ReceiptAllocationValues>> ReceiptAllocationsAsync(
        SalesOrganization company, Guid customerId, IReadOnlyList<ReceiptAllocationInput> inputs, CustomerReceipt? existing, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(inputs);
        if (inputs.Count == 0)
        {
            return [];
        }

        var items = (await ledger.GetAsync(company.Id, customerId, "Dr", cancellationToken)).Items
            .Where(i => IsDebitItem(i) && InScope(i.UnitId)).ToDictionary(i => i.Id);
        var result = new List<ReceiptAllocationValues>();
        for (var n = 0; n < inputs.Count; n++)
        {
            var a = inputs[n];
            if (!items.TryGetValue(a.OpenItemId ?? Guid.Empty, out var item))
            {
                throw SalesValidation.Invalid(CustomerMoneyErrors.ReceiptAllocationInvalid, $"allocations[{n}].openItemId",
                    $"Allocation {n + 1}: choose an open invoice of the customer in your branches.");
            }

            var discount = a.Discount ?? 0m;
            var held = existing?.Allocations.Any(x => x.OpenItemId == item.Id && x.Discount == discount) ?? false;
            if (discount > 0m && !held && !await permissions.HasAsync(SalesPermissions.ReceiptDiscount, cancellationToken))
            {
                throw new ForbiddenAccessException($"Allocation {n + 1}: a settlement discount needs {SalesPermissions.ReceiptDiscount}.", CustomerMoneyErrors.ReceiptDiscountDenied);
            }

            result.Add(new ReceiptAllocationValues(item.Id, item.DocumentRef, item.DocumentDate, item.DueDate, item.OpenAmount, a.Amount ?? 0m, discount));
        }

        return result;
    }

    /// <summary>RF-R2: each allocation is an open credit item (Advance / CreditNote) of the customer in a branch of the user; AR advances of sales orders found.</summary>
    public async Task<IReadOnlyList<RefundAllocationValues>> RefundAllocationsAsync(
        SalesOrganization company, Guid customerId, IReadOnlyList<RefundAllocationInput> inputs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(inputs);
        var items = (await ledger.GetAsync(company.Id, customerId, "Cr", cancellationToken)).Items
            .Where(i => IsCreditItem(i) && InScope(i.UnitId)).ToDictionary(i => i.Id);
        var result = new List<RefundAllocationValues>();
        for (var n = 0; n < inputs.Count; n++)
        {
            var a = inputs[n];
            if (!items.TryGetValue(a.OpenItemId ?? Guid.Empty, out var item))
            {
                throw SalesValidation.Invalid(CustomerMoneyErrors.RefundAllocationInvalid, $"allocations[{n}].openItemId",
                    $"Allocation {n + 1}: choose an open advance or credit note of the customer in your branches.");
            }

            var advance = item.Kind == CustomerRefund.AdvanceKind ? await orders.FindAdvanceByNumberAsync(company.Id, item.DocumentRef, cancellationToken) : null;
            result.Add(new RefundAllocationValues(item.Id, item.DocumentRef, item.Kind, item.DocumentDate, item.OpenAmount, a.Amount ?? 0m, advance?.Id));
        }

        return result;
    }

    /// <summary>
    /// The re-check of <i>Post</i> and of the approval answer: the customer is still a named, active customer, the period of the document's
    /// date is open and every allocation is still open in the Engine for its amount (<c>allocation.exceeds_open</c> otherwise).
    /// </summary>
    public async Task RecheckAsync(CustomerMoneyDocument document, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        var refund = document is CustomerRefund;
        var party = await parties.GetAsync(document.OrganizationId, document.CustomerId, cancellationToken);
        if (!party.Found || party.IsWalkIn || !party.Active || party.PartyType is not ("Customer" or "Both"))
        {
            throw new DomainException(refund ? CustomerMoneyErrors.RefundCustomerInvalid : CustomerMoneyErrors.ReceiptCustomerInvalid,
                $"Customer {document.CustomerCode} is no longer an active named customer.");
        }

        await RequireYearAsync(document.OrganizationId, document.DocumentDate, cancellationToken);
        var items = (await ledger.GetAsync(document.OrganizationId, document.CustomerId, refund ? "Cr" : "Dr", cancellationToken)).Items.ToDictionary(i => i.Id);
        var needed = document switch
        {
            CustomerReceipt r => r.Allocations.Select(a => (a.OpenItemId, a.DocumentRef, a.Settled)).ToList(),
            CustomerRefund f => f.Allocations.Select(a => (a.OpenItemId, a.DocumentRef, Settled: a.Amount)).ToList(),
            _ => [],
        };
        foreach (var (itemId, documentRef, settled) in needed)
        {
            var open = items.TryGetValue(itemId, out var item) ? item.OpenAmount : 0m;
            if (settled > open)
            {
                throw new DomainException(CustomerMoneyErrors.AllocationExceedsOpen,
                    $"{documentRef} has {SalesFormat.Number(open)} open now; {SalesFormat.Number(settled)} cannot be settled. Enter a new document.");
            }
        }
    }

    public async Task<SalesOrganization> UnitAsync(Guid unitId, CancellationToken cancellationToken) =>
        await units.GetAsync(unitId, cancellationToken) ?? throw new DomainException(SalesErrors.UnitInvalid, "The document's branch is unknown.");

    public async Task<FinancialYearFacts> RequireYearAsync(Guid organizationId, DateOnly date, CancellationToken cancellationToken)
    {
        var year = await years.ForDateAsync(organizationId, date, cancellationToken)
            ?? throw new DomainException(SalesErrors.PeriodNotFound, $"No financial year covers {SalesFormat.Date(date)}.");
        return string.Equals(year.PeriodStatus, "Open", StringComparison.Ordinal)
            ? year
            : throw new DomainException(SalesErrors.PeriodNotOpen, $"The period of {SalesFormat.Date(date)} is not open; receipts and refunds cannot be entered.");
    }

    /// <summary>Open debit items a receipt can settle (CR-R4).</summary>
    public static bool IsDebitItem(CustomerOpenItem item) =>
        item is { Side: "Dr", Kind: "Invoice" or "Opening", OpenAmount: > 0m } && !string.IsNullOrWhiteSpace(item.DocumentRef);

    /// <summary>Open credit items a refund can pay back (RF-R2).</summary>
    public static bool IsCreditItem(CustomerOpenItem item) =>
        item is { Side: "Cr", Kind: CustomerRefund.AdvanceKind or CustomerRefund.CreditNoteKind, OpenAmount: > 0m } && !string.IsNullOrWhiteSpace(item.DocumentRef);

    /// <summary>A branch the request may use (consumers ignore the data scope; items without a branch belong to the company).</summary>
    public bool InScope(Guid? unitId) =>
        unitId is null || dataScope.IsIgnored || (dataScope.Current is { Granted: true } scope && (scope.AllUnits || scope.UnitIds.Contains(unitId.Value)));

    private static void RequireCustomer(PartyFacts party, SalesOrganization unit, string code, Guid id)
    {
        if (!party.Found || party.PartyType is not ("Customer" or "Both"))
        {
            throw SalesValidation.Invalid(code, "customerId", "Choose a customer of the company.");
        }

        if (party.IsWalkIn)
        {
            throw SalesValidation.Invalid(code, "customerId", "Receipts and refunds are entered for named customers, not the walk-in customer.");
        }

        if (!party.Active)
        {
            throw SalesValidation.Invalid(code, "customerId", $"Customer {party.Code} is inactive.");
        }

        if (party.BranchUnitIds.Count > 0 && !party.BranchUnitIds.Intersect(SalesOrganizationResolver.PathIds(unit)).Any())
        {
            throw SalesValidation.Invalid(code, "customerId", $"Customer {party.Code} is not served by this branch ({id}).");
        }
    }

    private async Task<BankAccountRef> AccountAsync(SalesOrganization company, Guid unitId, string mode, Guid accountId, bool refund, CancellationToken cancellationToken)
    {
        var code = refund ? CustomerMoneyErrors.RefundAccountInvalid : CustomerMoneyErrors.ReceiptAccountInvalid;
        var found = (await bankAccounts.ListAsync(company.Id, unitId, cancellationToken)).FirstOrDefault(a => a.Id == accountId)
            ?? throw SalesValidation.Invalid(code, "bankAccountId", "Choose a bank or cash account of the branch.");
        if (string.Equals(found.Kind, "Cash", StringComparison.Ordinal) != (mode == AdvanceModes.Cash))
        {
            throw SalesValidation.Invalid(code, "bankAccountId", mode == AdvanceModes.Cash ? "Cash goes to a cash account." : $"{mode} goes to a bank account.");
        }

        return new BankAccountRef(found.Id, found.MaskedNumber is null ? found.Name : $"{found.Name} {found.MaskedNumber}", found.Kind);
    }
}

/// <summary>
/// Customer receipts and refunds (SalesReturnsAndReceipts.md §2–§3): drafts replaced freely and cancelled; <i>Post</i> re-checks (open items,
/// period, cash limit) and submits to Workflow (<c>sales.receipt</c> / <c>sales.refund</c>; no rule → approved at once); the approval answer
/// posts. Sales never writes GL: the Engine posts the journal from the outbox event.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class CustomerMoneyService(
    CompanyGuard guard, ICustomerMoneyRepository documents, ISalesOrganizationRepository units, CustomerMoneyPreparation preparation, SalesControls controls,
    IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, ICurrentUser currentUser, CustomerMoneyQueryService queries, TimeProvider clock)
{
    public const string ReceiptEntity = "CustomerReceipt";
    public const string RefundEntity = "CustomerRefund";

    private string Actor => currentUser.UserId ?? "system";

    public Task<CustomerReceiptDto> CreateReceiptAsync(CreateCustomerReceipt command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var input = command.Receipt;
        var prepared = await preparation.HeaderAsync(company, HeaderOf(input), refund: false, cancellationToken);
        var values = await preparation.ReceiptAllocationsAsync(company, prepared.Customer.Id, input.Allocations ?? [], null, cancellationToken);
        var receipt = CustomerReceipt.Draft(company.Id, prepared.Header, values);
        await CashAsync(prepared.Settings, receipt, cancellationToken);
        documents.Add(receipt);
        await audit.RecordAsync(CustomerMoneyPosting.Entry("sales.receipt.created", receipt), cancellationToken);
        await DiscountAuditAsync(receipt, 0m, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.ReceiptDetailAsync(receipt, cancellationToken);
    });

    public Task<CustomerReceiptDto> UpdateReceiptAsync(UpdateCustomerReceipt command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var receipt = Expect(await documents.GetReceiptAsync(company.Id, command.Id, cancellationToken), command.Id, command.RowVersion, "Customer receipt");
        receipt.EnsureStatus(CustomerMoneyStatuses.Draft);
        var input = command.Receipt;
        var prepared = await preparation.HeaderAsync(company, HeaderOf(input), refund: false, cancellationToken);
        var values = await preparation.ReceiptAllocationsAsync(company, prepared.Customer.Id, input.Allocations ?? [], receipt, cancellationToken);
        var before = CustomerMoneyPosting.Values(receipt);
        var discountBefore = receipt.Discount;
        receipt.Apply(prepared.Header, values);
        await CashAsync(prepared.Settings, receipt, cancellationToken);
        await audit.RecordAsync(SalesAudit.Entry("sales.receipt.updated", $"Customer receipt {receipt.DraftRef} changed.", receipt.Id, before, CustomerMoneyPosting.Values(receipt),
            ReceiptEntity), cancellationToken);
        await DiscountAuditAsync(receipt, discountBefore, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.ReceiptDetailAsync(receipt, cancellationToken);
    });

    public Task<CustomerReceiptDto> CancelReceiptAsync(CancelCustomerReceipt command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var receipt = Expect(await documents.GetReceiptAsync(company.Id, command.Id, cancellationToken), command.Id, command.RowVersion, "Customer receipt");
        receipt.Cancel(Actor, clock.GetUtcNow());
        await audit.RecordAsync(CustomerMoneyPosting.Entry("sales.receipt.cancelled", receipt), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.ReceiptDetailAsync(receipt, cancellationToken);
    });

    public Task<CustomerReceiptDto> PostReceiptAsync(PostCustomerReceipt command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var receipt = Expect(await documents.GetReceiptAsync(company.Id, command.Id, cancellationToken), command.Id, command.RowVersion, "Customer receipt");
        await SubmitAsync(company, receipt, CustomerMoneyApprovalTypes.ReceiptPost, cancellationToken);
        return await queries.ReceiptDetailAsync(receipt, cancellationToken);
    });

    public Task<CustomerRefundDto> CreateRefundAsync(CreateCustomerRefund command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var input = command.Refund;
        var prepared = await preparation.HeaderAsync(company, HeaderOf(input), refund: true, cancellationToken);
        var values = await preparation.RefundAllocationsAsync(company, prepared.Customer.Id, input.Allocations ?? [], cancellationToken);
        var refund = CustomerRefund.Draft(company.Id, prepared.Header, values);
        documents.Add(refund);
        await audit.RecordAsync(CustomerMoneyPosting.Entry("sales.refund.created", refund), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.RefundDetailAsync(refund, cancellationToken);
    });

    public Task<CustomerRefundDto> UpdateRefundAsync(UpdateCustomerRefund command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var refund = Expect(await documents.GetRefundAsync(company.Id, command.Id, cancellationToken), command.Id, command.RowVersion, "Customer refund");
        refund.EnsureStatus(CustomerMoneyStatuses.Draft);
        var input = command.Refund;
        var prepared = await preparation.HeaderAsync(company, HeaderOf(input), refund: true, cancellationToken);
        var values = await preparation.RefundAllocationsAsync(company, prepared.Customer.Id, input.Allocations ?? [], cancellationToken);
        var before = CustomerMoneyPosting.Values(refund);
        refund.Apply(prepared.Header, values);
        await audit.RecordAsync(SalesAudit.Entry("sales.refund.updated", $"Customer refund {refund.DraftRef} changed.", refund.Id, before, CustomerMoneyPosting.Values(refund),
            RefundEntity), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.RefundDetailAsync(refund, cancellationToken);
    });

    public Task<CustomerRefundDto> CancelRefundAsync(CancelCustomerRefund command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var refund = Expect(await documents.GetRefundAsync(company.Id, command.Id, cancellationToken), command.Id, command.RowVersion, "Customer refund");
        refund.Cancel(Actor, clock.GetUtcNow());
        await audit.RecordAsync(CustomerMoneyPosting.Entry("sales.refund.cancelled", refund), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.RefundDetailAsync(refund, cancellationToken);
    });

    public Task<CustomerRefundDto> PostRefundAsync(PostCustomerRefund command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var refund = Expect(await documents.GetRefundAsync(company.Id, command.Id, cancellationToken), command.Id, command.RowVersion, "Customer refund");
        await SubmitAsync(company, refund, CustomerMoneyApprovalTypes.RefundPost, cancellationToken);
        return await queries.RefundDetailAsync(refund, cancellationToken);
    });

    private static MoneyHeaderInput HeaderOf(CustomerReceiptInput i) =>
        new(i.UnitId!.Value, i.CustomerId!.Value, i.Mode!, i.BankAccountId!.Value, i.Amount!.Value, i.Reference, i.ChequeNumber, i.ChequeDate, i.Notes);

    private static MoneyHeaderInput HeaderOf(CustomerRefundInput i) =>
        new(i.UnitId!.Value, i.CustomerId!.Value, i.Mode!, i.BankAccountId!.Value, i.Amount!.Value, i.Reference, i.ChequeNumber, i.ChequeDate, i.Reason);

    private T Expect<T>(T? document, Guid id, uint rowVersion, string name)
        where T : CustomerMoneyDocument
    {
        if (document is null)
        {
            throw new NotFoundException(name, id);
        }

        if (document.RowVersion != rowVersion)
        {
            throw new ConflictException("concurrency_conflict", $"The {name.ToLowerInvariant()} was changed by someone else. Reload it and try again.");
        }

        documents.ExpectVersion(document, rowVersion);
        return document;
    }

    /// <summary>CR-R7: a cash receipt within the cash limit of the customer's day (a refusal audited in its own scope, 422).</summary>
    private Task CashAsync(SalesSettings settings, CustomerReceipt receipt, CancellationToken cancellationToken) =>
        receipt.Mode != AdvanceModes.Cash
            ? Task.CompletedTask
            : controls.RequireCashAsync(receipt.OrganizationId, settings.CashLimit, new CashOwner(receipt.CustomerId, false, null), receipt.DocumentDate, receipt.Amount,
                $"Receipt {receipt.Number ?? receipt.DraftRef}", receipt.Id, Actor, cancellationToken);

    /// <summary>CR-R5: a discount given (or raised) on the draft is audited <c>sales.receipt.discount-given</c>.</summary>
    private async Task DiscountAuditAsync(CustomerReceipt receipt, decimal before, CancellationToken cancellationToken)
    {
        if (receipt.Discount <= before)
        {
            return;
        }

        await audit.RecordAsync(SalesAudit.Entry("sales.receipt.discount-given",
            $"Customer receipt {receipt.DraftRef}: settlement discount {SalesFormat.Number(receipt.Discount)} for {receipt.CustomerCode}.", receipt.Id, null,
            new Dictionary<string, object?>
            {
                ["customerId"] = receipt.CustomerId,
                ["discount"] = SalesFormat.Number(receipt.Discount),
                ["allocations"] = receipt.Allocations.Where(a => a.Discount > 0m)
                    .Select(a => new { a.DocumentRef, Discount = SalesFormat.Number(a.Discount) }).ToList(),
            }, ReceiptEntity), cancellationToken);
    }

    /// <summary>
    /// <i>Post</i>: the draft re-checked (customer, period, open items, cash limit), then <c>Submitted</c> with <c>ApprovalRequestedV1</c>
    /// (amount = the document's amount) in one transaction; Workflow answers with the approval (no rule → at once).
    /// </summary>
    private async Task SubmitAsync(SalesOrganization company, CustomerMoneyDocument document, string approvalType, CancellationToken cancellationToken)
    {
        document.EnsureStatus(CustomerMoneyStatuses.Draft);
        await preparation.RecheckAsync(document, cancellationToken);
        if (document is CustomerReceipt receipt)
        {
            var companySettings = await queries.SettingsAsync(company.Id, cancellationToken);
            await CashAsync(companySettings, receipt, cancellationToken);
        }

        var currency = company.BaseCurrencyCode
            ?? throw SalesValidation.Invalid(SalesErrors.UnitInvalid, "unitId", "The company has no base currency; approvals need one.");
        var unit = await units.GetAsync(document.OrganizationUnitId, cancellationToken) ?? throw new NotFoundException("Organisation", document.OrganizationUnitId);
        var refund = document is CustomerRefund;
        await using var transaction = await documents.BeginTransactionAsync(cancellationToken);
        await documents.LockAsync(document.Id, cancellationToken);
        var submissionId = Guid.CreateVersion7();
        document.Submit(submissionId, Actor, clock.GetUtcNow());
        var lines = document is CustomerReceipt r ? r.Allocations.Count : ((CustomerRefund)document).Allocations.Count;
        var description = $"{document.DraftRef} - {document.CustomerName} - {document.Mode} {SalesFormat.Number(document.Amount)}";
        await publisher.PublishAsync(new ApprovalRequestedV1(
            submissionId, approvalType, document.Id, unit.Id, SalesOrganizationResolver.PathIds(unit), document.Amount, currency,
            Guid.TryParse(currentUser.UserId, out var userId) ? userId : Guid.Empty, ApprovalRequiredWithoutRule: false,
            new ApprovalSummary(document.DraftRef, document.DocumentDate, description.Length <= 200 ? description : description[..200], lines))
        {
            OrganizationId = company.Id,
        });
        await audit.RecordAsync(CustomerMoneyPosting.Entry(refund ? "sales.refund.submitted" : "sales.receipt.submitted", document), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}

/// <summary>
/// The posting of an approved receipt or refund inside the caller's transaction (§2.3, RF-R4, RF-R5): gapless number (<c>CR/…</c> /
/// <c>RF/…</c>, per branch with <c>{BRANCH}</c>), <c>Posted</c> with frozen allocations, the accounting event row and the outbox event
/// (<c>CUSTOMER_RECEIPT_RECEIVED</c> / <c>CUSTOMER_REFUND_PAID</c>), refunded order advances lowered on their orders, audit.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class CustomerMoneyPosting(
    ICustomerMoneyRepository documents, IOrderRepository orders, IDocumentSequences sequences, IIntegrationEventPublisher publisher, IAuditPublisher audit)
{
    public const string SourceModule = "Sales";

    public async Task PostAsync(CustomerMoneyDocument document, SalesOrganization unit, FinancialYearFacts year, SalesSettings settings, string actor, DateTimeOffset at,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(unit);
        ArgumentNullException.ThrowIfNull(year);
        ArgumentNullException.ThrowIfNull(settings);
        var refund = document is CustomerRefund;
        var (type, format) = refund ? (SalesDocumentTypes.CustomerRefund, settings.RefundFormat) : (SalesDocumentTypes.CustomerReceipt, settings.ReceiptFormat);
        var scope = DocumentNumber.IsPerBranch(format) ? unit.Id : document.OrganizationId;
        var value = await sequences.NextValueAsync(document.OrganizationId, type, scope, year.YearId, cancellationToken);
        var number = DocumentNumber.Format(format, new DocumentNumberContext(type, year.YearCode, year.StartDate, year.EndDate, document.DocumentDate, unit.Code, value));
        document.Post(number, actor, at);
        if (document is CustomerRefund r)
        {
            await AdvancesRefundedAsync(r, actor, cancellationToken);
        }

        IntegrationEventEnvelope accounting = document switch
        {
            CustomerReceipt receipt => new(ReceiptAccounting(receipt), SalesAccountingEvent.ForReceipt),
            CustomerRefund f => new(RefundAccounting(f), SalesAccountingEvent.ForRefund),
            _ => throw new InvalidOperationException("Unknown customer money document."),
        };
        documents.AddAccountingEvent(accounting.Row(document, at));
        await publisher.PublishAsync(accounting.Event);
        await audit.RecordAsync(Entry(refund ? "sales.refund.posted" : "sales.receipt.posted", document) with { UserId = actor, OrganizationId = document.OrganizationId },
            cancellationToken);
    }

    /// <summary>
    /// <c>CUSTOMER_RECEIPT_RECEIVED</c> v1 (§2.4): <c>Received</c> (bank / cash account of the receipt) and <c>Discount</c>; allocations =
    /// allocated + discount per document, Exact; the unallocated rest stays an Advance item with the receipt number.
    /// </summary>
    public static CustomerReceiptAccountingPostedV1 ReceiptAccounting(CustomerReceipt receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        var lines = new List<AccountingComponentLine> { new("Received", SalesOrderQueryService.Money(receipt.Amount), null, receipt.BankAccountId) };
        if (SalesOrderQueryService.Money(receipt.Discount) is > 0m and var discount)
        {
            lines.Add(new AccountingComponentLine("Discount", discount, null));
        }

        var allocations = receipt.Allocations.OrderBy(a => a.LineNo).GroupBy(a => a.DocumentRef, StringComparer.OrdinalIgnoreCase)
            .Select(g => new AccountingAllocation(g.Key, SalesOrderQueryService.Money(g.Sum(a => a.Settled)))).ToList();
        return new CustomerReceiptAccountingPostedV1(Document(receipt, SalesDocumentTypes.CustomerReceipt, $"Receipt {receipt.Number} - {receipt.CustomerName}"), lines, allocations)
        {
            OrganizationId = receipt.OrganizationId,
        };
    }

    /// <summary><c>CUSTOMER_REFUND_PAID</c> v1 (§3): <c>Refunded</c> (bank / cash account of the refund); allocations = the refund per credit item, Exact.</summary>
    public static CustomerRefundAccountingPostedV1 RefundAccounting(CustomerRefund refund)
    {
        ArgumentNullException.ThrowIfNull(refund);
        var lines = new List<AccountingComponentLine> { new("Refunded", SalesOrderQueryService.Money(refund.Amount), null, refund.BankAccountId) };
        var allocations = refund.Allocations.OrderBy(a => a.LineNo).GroupBy(a => a.DocumentRef, StringComparer.OrdinalIgnoreCase)
            .Select(g => new AccountingAllocation(g.Key, SalesOrderQueryService.Money(g.Sum(a => a.Amount)))).ToList();
        return new CustomerRefundAccountingPostedV1(Document(refund, SalesDocumentTypes.CustomerRefund, $"Refund {refund.Number} - {refund.CustomerName}"), lines, allocations)
        {
            OrganizationId = refund.OrganizationId,
        };
    }

    public static AuditEntry Entry(string action, CustomerMoneyDocument document)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(document);
        var (name, entity) = document is CustomerRefund ? ("Customer refund", CustomerMoneyService.RefundEntity) : ("Customer receipt", CustomerMoneyService.ReceiptEntity);
        return SalesAudit.Entry(action, $"{name} {document.Number ?? document.DraftRef} {action[(action.LastIndexOf('.') + 1)..]}.", document.Id, null, Values(document), entity);
    }

    /// <summary>Audit values: no account or cheque number in full (the cheque number masked), allocations by document reference.</summary>
    public static Dictionary<string, object?> Values(CustomerMoneyDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var values = new Dictionary<string, object?>
        {
            ["number"] = document.Number,
            ["draftRef"] = document.DraftRef,
            ["status"] = document.Status,
            ["unitId"] = document.OrganizationUnitId,
            ["customerId"] = document.CustomerId,
            ["customerCode"] = document.CustomerCode,
            ["date"] = SalesFormat.Date(document.DocumentDate),
            ["mode"] = document.Mode,
            ["bankAccountId"] = document.BankAccountId,
            ["chequeNumber"] = SalesFormat.Mask(document.ChequeNumber),
            ["amount"] = SalesFormat.Number(SalesOrderQueryService.Money(document.Amount)),
            ["rejectionReason"] = document.RejectionReason,
        };
        switch (document)
        {
            case CustomerReceipt r:
                values["allocated"] = SalesFormat.Number(SalesOrderQueryService.Money(r.Allocated));
                values["discount"] = SalesFormat.Number(SalesOrderQueryService.Money(r.Discount));
                values["onAccount"] = SalesFormat.Number(SalesOrderQueryService.Money(r.OnAccount));
                values["allocations"] = r.Allocations.OrderBy(a => a.LineNo)
                    .Select(a => new { a.DocumentRef, Amount = SalesFormat.Number(a.Amount), Discount = SalesFormat.Number(a.Discount) }).ToList();
                break;
            case CustomerRefund f:
                values["reason"] = f.Note;
                values["allocations"] = f.Allocations.OrderBy(a => a.LineNo).Select(a => new { a.DocumentRef, a.Kind, Amount = SalesFormat.Number(a.Amount) }).ToList();
                break;
        }

        return values;
    }

    private static AccountingSourceDocument Document(CustomerMoneyDocument d, string type, string narration) => new(
        d.OrganizationUnitId, SourceModule, type, d.Id.ToString(), d.Number!, d.DocumentDate, narration.Length <= 300 ? narration : narration[..300], d.CustomerId,
        d.BankAccountId, d.Mode, null);

    /// <summary>RF-R4: each AR advance of a sales order refunded here lowers that order's advance held (orders locked first); audited.</summary>
    private async Task AdvancesRefundedAsync(CustomerRefund refund, string actor, CancellationToken cancellationToken)
    {
        foreach (var g in refund.Allocations.Where(a => a.AdvanceId is not null).GroupBy(a => a.AdvanceId!.Value))
        {
            var advance = await orders.GetAdvanceAnyScopeAsync(g.Key, cancellationToken);
            if (advance is null)
            {
                continue;
            }

            await orders.LockAsync(advance.OrderId, cancellationToken);
            var order = await orders.GetAnyScopeAsync(advance.OrderId, cancellationToken)
                ?? throw new DomainException(CustomerMoneyErrors.RefundAllocationInvalid, $"The order of advance {advance.Number} is unknown.");
            var amount = g.Sum(a => a.Amount);
            order.AdvanceRefunded(advance.Id, amount);
            await audit.RecordAsync(SalesAudit.Entry("sales.order.advance-refunded",
                $"Advance {advance.Number} of sales order {order.Number}: {SalesFormat.Number(amount)} refunded by {refund.Number}.", order.Id, null,
                new Dictionary<string, object?>
                {
                    ["advanceNumber"] = advance.Number,
                    ["refundNumber"] = refund.Number,
                    ["amount"] = SalesFormat.Number(amount),
                    ["advanceHeld"] = SalesFormat.Number(order.AdvanceHeld),
                }) with { UserId = actor, OrganizationId = order.OrganizationId }, cancellationToken);
        }
    }

    /// <summary>An accounting event with the factory of its <c>sales_accounting_events</c> row.</summary>
    private sealed record IntegrationEventEnvelope(Nexora.Contracts.IntegrationEvents.IntegrationEvent Event, Func<Guid, Guid, Guid, DateTimeOffset, SalesAccountingEvent> Factory)
    {
        public SalesAccountingEvent Row(CustomerMoneyDocument document, DateTimeOffset at) => Factory(Event.EventId, document.OrganizationId, document.Id, at);
    }
}

/// <summary>
/// Workflow answers for receipts and refunds, idempotent (inbox) under a row lock on the document: approved → re-checked (customer, period,
/// open items in the Engine, cash limit) and posted; a re-check failure → <c>Rejected</c> with "code: message" (CR-03); rejected →
/// <c>Rejected</c> with the comment. A dependency outage is thrown so the message is retried.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class CustomerMoneyAnswers(
    ICustomerMoneyRepository documents, CustomerMoneyPreparation preparation, CustomerMoneyPosting posting, SalesControls controls, ISalesSettings settings,
    IAuditPublisher audit, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork, IDataScope dataScope, TimeProvider clock, ILogger<CustomerMoneyAnswers> logger)
{
    public const string WorkflowActor = "system:workflow";

    public async Task ApprovalAsync(Guid eventId, string consumer, Guid documentId, Guid submissionId, bool approved, string? by, string? comment,
        CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(eventId, consumer, cancellationToken))
        {
            return;
        }

        var actor = by ?? WorkflowActor;
        using var system = SystemActor.Enter(actor);
        using var scope = dataScope.IgnoreDataScope("Workflow answer for a customer receipt or refund (message consumer without a user)");
        var document = await documents.GetBySubmissionAsync(submissionId, cancellationToken);
        var waiting = document is { Status: CustomerMoneyStatuses.Submitted } && document.Id == documentId;
        string? refusal = approved ? null : string.IsNullOrWhiteSpace(comment) ? "Rejected in the approval workflow." : comment.Trim();
        if (waiting && approved)
        {
            try
            {
                await PostApprovedAsync(eventId, consumer, document!, actor, cancellationToken);
                return;
            }
            catch (DomainException ex)
            {
                logger.LogWarning("Approved customer document {DocumentId} could not be posted: {Code}.", documentId, ex.Code);
                documents.ClearChanges();
                refusal = $"{ex.Code}: {ex.Message}";
                document = await documents.GetBySubmissionAsync(submissionId, cancellationToken);
                waiting = document is { Status: CustomerMoneyStatuses.Submitted } && document.Id == documentId;
            }
        }

        await using var transaction = await documents.BeginTransactionAsync(cancellationToken);
        await documents.LockAsync(documentId, cancellationToken);
        if (waiting && refusal is not null)
        {
            document!.Reject(refusal);
            var action = document is CustomerRefund ? "sales.refund.rejected" : "sales.receipt.rejected";
            await audit.RecordAsync(CustomerMoneyPosting.Entry(action, document) with { UserId = actor, OrganizationId = document.OrganizationId }, cancellationToken);
        }

        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task PostApprovedAsync(Guid eventId, string consumer, CustomerMoneyDocument document, string actor, CancellationToken cancellationToken)
    {
        await preparation.RecheckAsync(document, cancellationToken);
        var companySettings = await settings.GetAsync(document.OrganizationId, cancellationToken);
        if (document is CustomerReceipt { Mode: AdvanceModes.Cash } receipt)
        {
            await controls.RequireCashAsync(receipt.OrganizationId, companySettings.CashLimit, new CashOwner(receipt.CustomerId, false, null), receipt.DocumentDate,
                receipt.Amount, $"Receipt {receipt.DraftRef}", receipt.Id, actor, cancellationToken);
        }

        var year = await preparation.RequireYearAsync(document.OrganizationId, document.DocumentDate, cancellationToken);
        var unit = await preparation.UnitAsync(document.OrganizationUnitId, cancellationToken);
        await using var transaction = await documents.BeginTransactionAsync(cancellationToken);
        await documents.LockAsync(document.Id, cancellationToken);
        await posting.PostAsync(document, unit, year, companySettings, actor, clock.GetUtcNow(), cancellationToken);
        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}

public static class CustomerMoneyHandler
{
    public static Task<CustomerReceiptDto> Handle(CreateCustomerReceipt command, CustomerMoneyService service, CancellationToken cancellationToken) =>
        service.CreateReceiptAsync(command, cancellationToken);

    public static Task<CustomerReceiptDto> Handle(UpdateCustomerReceipt command, CustomerMoneyService service, CancellationToken cancellationToken) =>
        service.UpdateReceiptAsync(command, cancellationToken);

    public static Task<CustomerReceiptDto> Handle(CancelCustomerReceipt command, CustomerMoneyService service, CancellationToken cancellationToken) =>
        service.CancelReceiptAsync(command, cancellationToken);

    public static Task<CustomerReceiptDto> Handle(PostCustomerReceipt command, CustomerMoneyService service, CancellationToken cancellationToken) =>
        service.PostReceiptAsync(command, cancellationToken);

    public static Task<CustomerRefundDto> Handle(CreateCustomerRefund command, CustomerMoneyService service, CancellationToken cancellationToken) =>
        service.CreateRefundAsync(command, cancellationToken);

    public static Task<CustomerRefundDto> Handle(UpdateCustomerRefund command, CustomerMoneyService service, CancellationToken cancellationToken) =>
        service.UpdateRefundAsync(command, cancellationToken);

    public static Task<CustomerRefundDto> Handle(CancelCustomerRefund command, CustomerMoneyService service, CancellationToken cancellationToken) =>
        service.CancelRefundAsync(command, cancellationToken);

    public static Task<CustomerRefundDto> Handle(PostCustomerRefund command, CustomerMoneyService service, CancellationToken cancellationToken) =>
        service.PostRefundAsync(command, cancellationToken);
}
