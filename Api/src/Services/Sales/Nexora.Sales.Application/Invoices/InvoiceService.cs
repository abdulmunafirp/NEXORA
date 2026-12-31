using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Numbering;
using Nexora.Contracts.IntegrationEvents.Accounting;
using Nexora.Contracts.IntegrationEvents.Sales;
using Nexora.Contracts.IntegrationEvents.Workflow;
using Nexora.Sales.Application.OldGold;
using Nexora.Sales.Application.Orders;
using Nexora.Sales.Application.Organizations;
using Nexora.Sales.Domain.Invoices;
using Nexora.Sales.Domain.OldGold;
using Nexora.Sales.Domain.Orders;
using Nexora.Sales.Domain.Organizations;
using Nexora.Sales.Domain.Pricing;

namespace Nexora.Sales.Application.Invoices;

/// <summary>
/// Sales invoices (SalesInvoices.md §2.2): drafts own counter reservations of their pieces (with expiry, renewed on every save), are priced by
/// the shared pricing and cancelled with their reservations released; <i>Post invoice</i> re-checks and re-prices at today's rates, reserves
/// the pieces without expiry, then posts at once or waits for Workflow <c>sales.invoice</c> when a discount or override exceeds the limits.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class SalesInvoiceService(
    CompanyGuard guard, IInvoiceRepository invoices, IOrderRepository orders, ISalesOrganizationRepository units, SalesInvoicePricing pricing, SalesInvoicePosting posting, IStockReservations stock,
    SalesInvoiceControls controls, IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, ICurrentUser currentUser, SalesInvoiceQueryService queries, TimeProvider clock)
{
    public const string EntityType = "SalesInvoice";

    private string Actor => currentUser.UserId ?? "system";

    public Task<SalesInvoiceDto> CreateAsync(CreateSalesInvoice command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var id = Guid.CreateVersion7();
        var prepared = await pricing.PrepareAsync(company, command.Invoice, null, id, cancellationToken);
        await ControlsAsync(company, prepared, id, "(new)", cancellationToken);
        await HoldAsync(company.Id, id, prepared, posting: false, cancellationToken);
        var invoice = SalesInvoice.Draft(id, company.Id, prepared.Header, prepared.Lines, prepared.Tenders, prepared.Totals);
        invoices.Add(invoice);
        await audit.RecordAsync(SalesInvoicePosting.Entry("sales.invoice.created", invoice), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(invoice, cancellationToken);
    });

    /// <summary>
    /// Saves a draft: pieces no longer on it are released (C9b: a reserved piece of a Stock Reservation order goes back to the order), the
    /// others reserved again (expiry renewed; pieces of order lines are held without expiry).
    /// </summary>
    public Task<SalesInvoiceDto> UpdateAsync(UpdateSalesInvoice command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var invoice = await RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        invoice.EnsureStatus(SalesInvoiceStatuses.Draft);
        var prepared = await pricing.PrepareAsync(company, command.Invoice, invoice, invoice.Id, cancellationToken);
        await ControlsAsync(company, prepared, invoice.Id, invoice.DraftRef, cancellationToken);
        await DropAsync(company.Id, invoice, PieceIds(prepared.Lines), cancellationToken);
        await HoldAsync(company.Id, invoice.Id, prepared, posting: false, cancellationToken);
        var before = SalesInvoicePosting.Values(invoice);
        invoice.Apply(prepared.Header, prepared.Lines, prepared.Tenders, prepared.Totals);
        await audit.RecordAsync(SalesAudit.Entry("sales.invoice.updated", $"Sales invoice {invoice.DraftRef} changed.", invoice.Id, before, SalesInvoicePosting.Values(invoice),
            EntityType), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(invoice, cancellationToken);
    });

    /// <summary>
    /// <i>Post invoice</i> (§2.2 steps 2–3): customer, period, pieces, board rates and tenders checked again and priced; the pieces reserved
    /// without expiry (a piece taken meanwhile → 409, nothing numbered); then posted in one transaction, or <c>PendingApproval</c> with
    /// <c>ApprovalRequestedV1</c> when a discount or override exceeds the company's limits.
    /// </summary>
    public Task<SalesInvoiceDto> PostAsync(PostSalesInvoice command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var invoice = await RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        invoice.EnsureStatus(SalesInvoiceStatuses.Draft);
        var prepared = await pricing.PrepareAsync(company, SalesInvoicePosting.InputOf(invoice), invoice, invoice.Id, cancellationToken,
            storedTenders: SalesInvoicePosting.StoredTenders(invoice));
        SalesInvoicePosting.RequireOpen(prepared.Year, prepared.Header.InvoiceDate);
        RequireTenders(prepared);
        var outcome = await ControlsAsync(company, prepared, invoice.Id, invoice.DraftRef, cancellationToken);
        if (outcome.ApprovalReason is { } creditReason)
        {
            prepared = prepared with { Reasons = [.. prepared.Reasons, creditReason] };
        }

        await HoldAsync(company.Id, invoice.Id, prepared, posting: true, cancellationToken);
        var now = clock.GetUtcNow();
        await using (var transaction = await invoices.BeginTransactionAsync(cancellationToken))
        {
            await invoices.LockAsync(invoice.Id, cancellationToken);
            // Two saves in one transaction: the lines are rewritten while the invoice is a draft (the line guard refuses changes once posted).
            invoice.Apply(prepared.Header, prepared.Lines, prepared.Tenders, prepared.Totals);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            if (prepared.Reasons.Count > 0)
            {
                await SubmitAsync(company, prepared, invoice, now, cancellationToken);
            }
            else
            {
                await posting.PostAsync(invoice, prepared.Unit, prepared.Year, prepared.Settings.InvoiceFormat, prepared.Header.Customer, Actor, now, cancellationToken,
                    prepared.Order, outcome.CreditWarning);
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return await queries.DetailAsync(invoice, cancellationToken);
    });

    /// <summary>
    /// Cancels a draft (SI-R8): its reservations are released first (Inventory unanswered → 503, nothing changes); C9b: reserved pieces of a
    /// Stock Reservation order go back to the order.
    /// </summary>
    public Task<SalesInvoiceDto> CancelAsync(CancelSalesInvoice command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var invoice = await RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        invoice.EnsureStatus(SalesInvoiceStatuses.Draft);
        await DropAsync(company.Id, invoice, [], cancellationToken);
        await stock.ReleaseAsync(company.Id, SalesInvoicePricing.LockOwnerType, invoice.Id, cancellationToken);
        invoice.Cancel(Actor, clock.GetUtcNow());
        await audit.RecordAsync(SalesInvoicePosting.Entry("sales.invoice.cancelled", invoice), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(invoice, cancellationToken);
    });

    /// <summary><i>Retry stock</i> (M27): asks Inventory again to issue the pieces of a posted invoice whose issue was refused.</summary>
    public Task<SalesInvoiceDto> RetryStockAsync(RetrySalesInvoiceStock command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var invoice = await RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        invoice.RetryStock();
        await publisher.PublishAsync(SalesInvoicePosting.StockEvent(invoice));
        await audit.RecordAsync(SalesInvoicePosting.Entry("sales.invoice.stock-retried", invoice), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(invoice, cancellationToken);
    });

    /// <summary>C10a controls (KYC, cash limit, credit limit) on the priced invoice; refusals thrown before any reservation changes.</summary>
    private Task<InvoiceControlOutcome> ControlsAsync(SalesOrganization company, PreparedInvoice prepared, Guid invoiceId, string reference, CancellationToken cancellationToken) =>
        controls.CheckAsync(company.Id, prepared.Settings, prepared.Header.Customer, prepared.Party, prepared.Header.InvoiceDate, prepared.Totals.Total, prepared.Tenders,
            invoiceId, reference, Actor, cancellationToken);

    private static IReadOnlyCollection<Guid> PieceIds(IReadOnlyList<SalesInvoiceLineValues> lines) =>
        lines.Where(l => l.PieceId is not null).Select(l => l.PieceId!.Value).ToList();

    /// <summary>Σ tenders = the invoice total and one tender at least (SI-R5); checked before any reservation is changed.</summary>
    private static void RequireTenders(PreparedInvoice prepared)
    {
        var paid = prepared.Tenders.Sum(t => t.Amount);
        if (prepared.Tenders.Count == 0 || paid != prepared.Totals.Total)
        {
            throw SalesValidation.Invalid(InvoiceErrors.TenderMismatch, "tenders",
                $"The tenders ({SalesFormat.Number(paid)}) must add up to the invoice total ({SalesFormat.Number(PriceEngine.Money(prepared.Totals.Total))}).");
        }
    }

    /// <summary>
    /// Reserves the pieces of the invoice: plain pieces with expiry while a draft (renewed on every save), pieces of order lines without
    /// expiry and taken over from the order (E-C9-5: a Stock Reservation order's pieces move to the invoice); at posting every piece without expiry.
    /// </summary>
    private async Task HoldAsync(Guid organizationId, Guid invoiceId, PreparedInvoice prepared, bool posting, CancellationToken cancellationToken)
    {
        var plain = prepared.Lines.Where(l => l.PieceId is not null && l.OrderLineId is null).Select(l => l.PieceId!.Value).ToList();
        var ordered = prepared.Lines.Where(l => l.PieceId is not null && l.OrderLineId is not null).Select(l => l.PieceId!.Value).ToList();
        if (plain.Count > 0)
        {
            await stock.ReserveAsync(organizationId, SalesInvoicePricing.LockOwnerType, invoiceId, plain, cancellationToken, expires: !posting);
        }

        if (ordered.Count > 0 && prepared.Order is { } order)
        {
            await stock.ReserveAsync(organizationId, SalesInvoicePricing.LockOwnerType, invoiceId, ordered, cancellationToken, expires: false,
                takeOverOwnerType: SalesOrderService.LockOwnerType, takeOverOwnerId: order.Id);
        }
    }

    /// <summary>
    /// Pieces dropped from the draft (all of them on cancel): reserved pieces of a Stock Reservation order go back to the order (held without
    /// expiry again), the others are released.
    /// </summary>
    private async Task DropAsync(Guid organizationId, SalesInvoice invoice, IReadOnlyCollection<Guid> kept, CancellationToken cancellationToken)
    {
        var dropped = invoice.Lines.Where(l => l.PieceId is { } id && !kept.Contains(id)).ToList();
        if (dropped.Count == 0)
        {
            return;
        }

        var order = invoice.OrderId is { } orderId && dropped.Any(l => l.OrderLineId is not null) ? await orders.GetAsync(organizationId, orderId, cancellationToken) : null;
        var back = order is { OrderType: SalesOrderTypes.StockReservation }
            ? dropped.Where(l => order.Lines.Any(o => o.Id == l.OrderLineId && o.PieceId == l.PieceId)).Select(l => l.PieceId!.Value).ToList()
            : [];
        if (back.Count > 0)
        {
            await stock.ReserveAsync(organizationId, SalesOrderService.LockOwnerType, order!.Id, back, cancellationToken, expires: false,
                takeOverOwnerType: SalesInvoicePricing.LockOwnerType, takeOverOwnerId: invoice.Id);
        }

        var release = dropped.Select(l => l.PieceId!.Value).Except(back).ToList();
        if (release.Count > 0)
        {
            await stock.ReleaseAsync(organizationId, SalesInvoicePricing.LockOwnerType, invoice.Id, cancellationToken, release);
        }
    }

    /// <summary><c>PendingApproval</c> and <c>ApprovalRequestedV1</c> type <c>sales.invoice</c> (amount = the invoice total, reasons in the summary).</summary>
    private async Task SubmitAsync(SalesOrganization company, PreparedInvoice prepared, SalesInvoice invoice, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var currency = company.BaseCurrencyCode
            ?? throw SalesValidation.Invalid(SalesErrors.UnitInvalid, "unitId", "The company has no base currency; approvals need one.");
        var unit = await units.GetAsync(invoice.OrganizationUnitId, cancellationToken) ?? prepared.Unit;
        var submissionId = Guid.CreateVersion7();
        var reasons = string.Join("; ", prepared.Reasons);
        invoice.Submit(reasons, submissionId, Actor, at);
        var description = $"{invoice.DraftRef} - {invoice.CustomerName} - {reasons}";
        await publisher.PublishAsync(new ApprovalRequestedV1(
            submissionId, InvoiceApprovalTypes.InvoicePost, invoice.Id, unit.Id, SalesOrganizationResolver.PathIds(unit), PriceEngine.Money(invoice.Total), currency,
            Guid.TryParse(currentUser.UserId, out var userId) ? userId : Guid.Empty, ApprovalRequiredWithoutRule: false,
            new ApprovalSummary(invoice.DraftRef, invoice.InvoiceDate, description.Length <= 200 ? description : description[..200], invoice.Lines.Count))
        {
            OrganizationId = company.Id,
        });
        await audit.RecordAsync(SalesInvoicePosting.Entry("sales.invoice.submitted", invoice), cancellationToken);
    }

    private async Task<SalesInvoice> RequireAsync(SalesOrganization company, Guid id, uint rowVersion, CancellationToken cancellationToken)
    {
        var invoice = await invoices.GetAsync(company.Id, id, cancellationToken) ?? throw new NotFoundException("Sales invoice", id);
        if (invoice.RowVersion != rowVersion)
        {
            throw new ConflictException("concurrency_conflict", "The invoice was changed by someone else. Reload it and try again.");
        }

        invoices.ExpectVersion(invoice, rowVersion);
        return invoice;
    }
}

/// <summary>
/// The posting of an invoice inside the caller's transaction (§2.2 step 3, shared by <i>Post invoice</i> and the approval answer): gapless
/// number <c>SI/…</c> (per branch with <c>{BRANCH}</c>), customer snapshot, status <c>Posted</c>, outbox <c>SalesTaxInvoicePostedV1</c>
/// (Inventory issues the pieces) and <c>SalesTaxInvoiceAccountingPostedV1</c> (Engine), audit. Sales never writes GL. C9b: the order's lines
/// invoiced (rate locks consumed, <c>PartlyInvoiced</c> / <c>Invoiced</c>) and the advances adjusted on their orders, in the same transaction.
/// C14b (OGI-R2 / OGI-R4): the old gold applied debits the customer's metal balance under its row lock (409
/// <c>sales.old_gold.balance_insufficient</c>) with the carried value released, in the same transaction.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class SalesInvoicePosting(
    IInvoiceRepository invoices, IOrderRepository orders, IDocumentSequences sequences, IIntegrationEventPublisher publisher, IAuditPublisher audit,
    ITaxResolver taxes, IOldGoldRepository oldGold)
{
    public const string SourceModule = "Sales";

    /// <summary>
    /// Posts the invoice inside the caller's transaction; <paramref name="order"/> = the invoice's order when the caller loaded it. C10a:
    /// <paramref name="creditWarning"/> = the credit-limit warning (<i>Warn</i>), stored and audited <c>sales.invoice.credit-limit-warned</c>.
    /// </summary>
    public async Task PostAsync(SalesInvoice invoice, SalesOrganization unit, FinancialYearFacts year, string format, InvoiceCustomer customer, string actor, DateTimeOffset at,
        CancellationToken cancellationToken, SalesOrder? order = null, string? creditWarning = null)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(unit);
        ArgumentNullException.ThrowIfNull(year);
        var scope = DocumentNumber.IsPerBranch(format) ? unit.Id : invoice.OrganizationId;
        var value = await sequences.NextValueAsync(invoice.OrganizationId, SalesDocumentTypes.SalesInvoice, scope, year.YearId, cancellationToken);
        var number = DocumentNumber.Format(format, new DocumentNumberContext(
            SalesDocumentTypes.SalesInvoice, year.YearCode, year.StartDate, year.EndDate, invoice.InvoiceDate, unit.Code, value));
        // C12a (R22): the branch's own registration state is the place of supply of a customer without a state (walk-in).
        var sellerState = string.IsNullOrWhiteSpace(customer.Customer.StateCode)
            ? (await taxes.GetRegistrationAsync(invoice.OrganizationId, invoice.OrganizationUnitId, invoice.InvoiceDate, cancellationToken))?.StateCode
            : null;
        await OldGoldAsync(invoice, number, at, cancellationToken);
        invoice.Post(number, customer, sellerState, actor, at, creditWarning);
        await OrderEffectsAsync(invoice, order, actor, at, cancellationToken);
        if (invoice.CreditWarning is { } warning)
        {
            await audit.RecordAsync(SalesAudit.Entry("sales.invoice.credit-limit-warned", $"Sales invoice {number}: {warning}.", invoice.Id, null,
                new Dictionary<string, object?> { ["customerId"] = invoice.CustomerId, ["customerCode"] = invoice.CustomerCode, ["warning"] = warning },
                SalesInvoiceService.EntityType) with { UserId = actor, OrganizationId = invoice.OrganizationId }, cancellationToken);
        }

        if (invoice.StockStatus == SalesStockStatuses.Pending)
        {
            await publisher.PublishAsync(StockEvent(invoice));
        }
        var accounting = Accounting(invoice);
        invoices.AddAccountingEvent(SalesAccountingEvent.ForInvoice(accounting.EventId, invoice.OrganizationId, invoice.Id, at));
        await publisher.PublishAsync(accounting);
        await audit.RecordAsync(Entry("sales.invoice.posted", invoice) with { UserId = actor, OrganizationId = invoice.OrganizationId }, cancellationToken);
    }

    /// <summary>
    /// C14b (OGI-R2, OGI-R4): the balance of the invoice's branch, customer and metal locked <c>FOR UPDATE</c> (parallel postings run one at a
    /// time), checked again and debited by the fine applied; the ledger row names the invoice; the carried value released is stored on the tender.
    /// </summary>
    private async Task OldGoldAsync(SalesInvoice invoice, string number, DateTimeOffset at, CancellationToken cancellationToken)
    {
        if (invoice.OldGoldTender is not { OldGoldMetalId: { } metalId, OldGoldFine: { } fine } tender)
        {
            return;
        }

        var balance = await oldGold.LockBalanceAsync(new MetalBalanceKey(
            invoice.OrganizationId, invoice.OrganizationUnitId, invoice.CustomerId, invoice.CustomerName, invoice.CustomerCode, metalId, tender.OldGoldMetalCode ?? string.Empty),
            cancellationToken);
        var (entry, carried) = balance.Debit(fine, invoice.InvoiceDate, CustomerMetalSources.SalesInvoice, invoice.Id, number, at);
        oldGold.AddLedgerEntry(entry);
        invoice.OldGoldReleased(carried);
    }

    /// <summary>
    /// C9b (SI-10..SI-12): the order lines on the invoice are invoiced once (409 <c>sales.invoice.order_line_invoiced</c>), the locked weight of
    /// each karat consumed; each advance received on a sales order and adjusted here lowers that order's advance held. Orders are locked first.
    /// </summary>
    private async Task OrderEffectsAsync(SalesInvoice invoice, SalesOrder? order, string actor, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var changed = new Dictionary<Guid, SalesOrder>();
        if (invoice.OrderId is { } orderId)
        {
            await orders.LockAsync(orderId, cancellationToken);
            order = await orders.GetAnyScopeAsync(orderId, cancellationToken) ?? order
                ?? throw new Nexora.BuildingBlocks.Domain.DomainException(InvoiceErrors.OrderInvalid, "The invoice's order is unknown.");
            var lines = invoice.Lines.Where(l => l.OrderLineId is not null).ToList();
            if (lines.Any(l => order.Lines.FirstOrDefault(o => o.Id == l.OrderLineId)?.InvoicedInvoiceId is not null))
            {
                throw new ConflictException(InvoiceErrors.OrderLineInvoiced, $"A line of order {order.Number} is already invoiced.");
            }

            var locked = lines.Where(l => l.LockedRate is not null && l.LockedWeight > 0m && l.PurityId is not null)
                .GroupBy(l => l.PurityId!.Value).ToDictionary(g => g.Key, g => g.Sum(l => l.LockedWeight));
            order.Invoiced(lines.Select(l => l.OrderLineId!.Value).ToList(), locked, invoice.Id, at);
            changed[order.Id] = order;
        }

        foreach (var tender in invoice.Tenders.Where(t => t.Mode == TenderModes.Advance && t.AdvanceId is not null).OrderBy(t => t.LineNo))
        {
            var advance = await orders.GetAdvanceAnyScopeAsync(tender.AdvanceId!.Value, cancellationToken);
            if (advance is null)
            {
                continue;
            }

            if (!changed.TryGetValue(advance.OrderId, out var owner))
            {
                await orders.LockAsync(advance.OrderId, cancellationToken);
                owner = await orders.GetAnyScopeAsync(advance.OrderId, cancellationToken)
                    ?? throw new Nexora.BuildingBlocks.Domain.DomainException(InvoiceErrors.AdvanceInvalid, $"The order of advance {tender.AdvanceNumber} is unknown.");
                changed[owner.Id] = owner;
            }

            owner.AdvanceAdjusted(advance.Id, tender.Amount);
        }

        foreach (var o in changed.Values)
        {
            await audit.RecordAsync(SalesOrderService.Entry("sales.order.invoiced", o) with { UserId = actor, OrganizationId = o.OrganizationId }, cancellationToken);
        }
    }

    /// <summary>The invoice date's period must be open (422 <c>period.not_open</c>).</summary>
    public static void RequireOpen(FinancialYearFacts year, DateOnly date)
    {
        ArgumentNullException.ThrowIfNull(year);
        if (!string.Equals(year.PeriodStatus, "Open", StringComparison.Ordinal))
        {
            throw new Nexora.BuildingBlocks.Domain.DomainException(SalesErrors.PeriodNotOpen, $"The period of {SalesFormat.Date(date)} is not open; invoices cannot be posted.");
        }
    }

    /// <summary><c>SalesTaxInvoicePostedV1</c>: the pieces of the posted invoice for Inventory's sale issue (idempotent by invoice id there).</summary>
    public static SalesTaxInvoicePostedV1 StockEvent(SalesInvoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        var pieces = invoice.Lines.Where(l => l.PieceId is not null).OrderBy(l => l.LineNo)
            .Select(l => new SalesInvoicePieceLine(l.Id, l.LineNo, l.PieceId!.Value, l.TagNo ?? string.Empty)).ToList();
        return new SalesTaxInvoicePostedV1(invoice.Id, invoice.Number!, invoice.OrganizationUnitId, invoice.InvoiceDate, pieces) { OrganizationId = invoice.OrganizationId };
    }

    /// <summary>
    /// <c>SALES_TAX_INVOICE_POSTED</c> v2 (SalesInvoices.md §4.1): revenue components and discount per item category, output taxes, round-off,
    /// <c>Gross</c> (customer → Invoice open item) and one <c>Tendered</c> line per money tender with its bank / cash account (settled in the same
    /// journal). Party = the customer (the walk-in party for walk-ins); payment method of the first money tender. Zero lines are left out. C9b:
    /// each <c>Advance</c> tender is an Exact allocation of its AR advance against the invoice (AP-17 b); a <c>Credit</c> tender leaves the
    /// rest open, due on its due date. C14b (OldGoldExchange.md §4.2): an <c>OldGold</c> tender adds <c>OldGoldTendered</c> (the tender amount,
    /// settling the invoice item in the journal), <c>OldGoldApplied</c> (the carried value released) and <c>OldGoldGain</c> / <c>OldGoldLoss</c>
    /// (carried − tender).
    /// </summary>
    public static SalesTaxInvoiceAccountingPostedV1 Accounting(SalesInvoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        var lines = new List<AccountingComponentLine>();
        void Add(string component, decimal amount, string? category, Guid? bankAccountId = null)
        {
            var money = PriceEngine.Money(amount);
            if (money > 0m)
            {
                lines.Add(new AccountingComponentLine(component, money, category, bankAccountId));
            }
        }

        foreach (var g in invoice.Lines.GroupBy(l => l.CategoryCode).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            Add("MetalValue", g.Sum(l => l.MetalValue), g.Key);
            Add("ValueAddition", g.Sum(l => l.ValueAddition), g.Key);
            Add("MakingCharges", g.Sum(l => l.Making), g.Key);
            Add("StoneValue", g.Sum(l => l.Stones), g.Key);
            Add("HallmarkCharges", g.Sum(l => l.Hallmarking), g.Key);
            Add("ServiceCharges", g.Sum(l => l.ServiceCharge), g.Key);
            Add("Discount", g.Sum(l => l.Discount), g.Key);
        }

        Add("CGST", invoice.Cgst, null);
        Add("SGST", invoice.Sgst, null);
        Add("UTGST", invoice.Utgst, null);
        Add("IGST", invoice.Igst, null);
        Add("Cess", invoice.Cess, null);
        Add(invoice.RoundOff >= 0m ? "RoundOffCredit" : "RoundOffDebit", Math.Abs(invoice.RoundOff), null);
        Add("Gross", invoice.Total, null);
        foreach (var tender in invoice.Tenders.Where(t => TenderModes.IsMoney(t.Mode)).OrderBy(t => t.LineNo))
        {
            Add("Tendered", tender.Amount, null, tender.BankAccountId);
        }

        if (invoice.OldGoldTender is { } oldGoldTender)
        {
            var carried = oldGoldTender.OldGoldCarried ?? 0m;
            var difference = carried - oldGoldTender.Amount;
            Add("OldGoldTendered", oldGoldTender.Amount, null);
            Add("OldGoldApplied", carried, null);
            Add(difference >= 0m ? "OldGoldGain" : "OldGoldLoss", Math.Abs(difference), null);
        }

        var allocations = invoice.Tenders.Where(t => t.Mode == TenderModes.Advance && t.AdvanceNumber is not null).OrderBy(t => t.LineNo)
            .GroupBy(t => t.AdvanceNumber!, StringComparer.OrdinalIgnoreCase)
            .Select(g => new AccountingAllocation(g.Key, PriceEngine.Money(g.Sum(t => t.Amount)))).ToList();
        var first = invoice.Tenders.Where(t => TenderModes.IsMoney(t.Mode)).OrderBy(t => t.LineNo).FirstOrDefault();
        var narration = $"Sales invoice {invoice.Number} - {invoice.CustomerName}";
        var document = new AccountingSourceDocument(
            invoice.OrganizationUnitId, SourceModule, SalesDocumentTypes.SalesInvoice, invoice.Id.ToString(), invoice.Number!, invoice.InvoiceDate,
            narration.Length <= 300 ? narration : narration[..300], invoice.CustomerId, first?.BankAccountId, first?.Mode, invoice.DueDate);
        return new SalesTaxInvoiceAccountingPostedV1(document, lines, allocations) { OrganizationId = invoice.OrganizationId };
    }

    /// <summary>The tenders as the draft saved them (accounts and advances checked at the save).</summary>
    public static IReadOnlyList<SalesInvoiceTenderValues> StoredTenders(SalesInvoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        return invoice.Tenders.OrderBy(t => t.LineNo)
            .Select(t => new SalesInvoiceTenderValues(
                t.Mode, t.Amount,
                t.BankAccountId is { } accountId ? new BankAccountRef(accountId, t.BankAccountName ?? string.Empty, t.BankAccountKind ?? string.Empty) : null,
                t.Reference, t.AdvanceNumber, t.AdvanceId, t.DueDate, t.OldGoldMetalId, t.OldGoldMetalCode, t.OldGoldFine))
            .ToList();
    }

    /// <summary>The input a stored draft was saved with (posting re-checks it against today's masters and rates).</summary>
    public static SalesInvoiceInput InputOf(SalesInvoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        return new SalesInvoiceInput(
            invoice.OrganizationUnitId, invoice.IsWalkIn ? null : invoice.CustomerId, invoice.WalkInName, invoice.WalkInMobile,
            invoice.Lines.OrderBy(l => l.LineNo).Select(l => new SalesInvoiceLineInput(
                l.TagNo, l.RateSource == RateSources.Override ? l.Rate : null, l.Discount > 0m ? l.Discount : null, l.Stones > 0m ? l.Stones : null, l.Description,
                l.OrderLineId)).ToList(),
            invoice.Tenders.Where(t => t.Mode != TenderModes.OldGold).OrderBy(t => t.LineNo)
                .Select(t => new SalesInvoiceTenderInput(t.Mode, t.Amount, t.BankAccountId, t.Reference, t.AdvanceNumber)).ToList(),
            invoice.OrderId,
            invoice.OldGoldTender is { } oldGoldTender ? new SalesInvoiceOldGoldInput(oldGoldTender.OldGoldMetalId, oldGoldTender.OldGoldFine) : null);
    }

    public static AuditEntry Entry(string action, SalesInvoice invoice)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(invoice);
        return SalesAudit.Entry(action, $"Sales invoice {invoice.Number ?? invoice.DraftRef} {action[(action.LastIndexOf('.') + 1)..]}.", invoice.Id, null, Values(invoice),
            SalesInvoiceService.EntityType);
    }

    /// <summary>Audit values: no GSTIN, the walk-in mobile masked (SI-R9); rate overrides and discounts visible per line with the board rate.</summary>
    public static Dictionary<string, object?> Values(SalesInvoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        return new Dictionary<string, object?>
        {
            ["number"] = invoice.Number,
            ["draftRef"] = invoice.DraftRef,
            ["status"] = invoice.Status,
            ["unitId"] = invoice.OrganizationUnitId,
            ["customerId"] = invoice.CustomerId,
            ["customerCode"] = invoice.CustomerCode,
            ["isWalkIn"] = invoice.IsWalkIn,
            ["walkInName"] = invoice.WalkInName,
            ["walkInMobile"] = SalesFormat.Mask(invoice.WalkInMobile),
            ["invoiceDate"] = SalesFormat.Date(invoice.InvoiceDate),
            ["taxable"] = SalesFormat.Number(PriceEngine.Money(invoice.Taxable)),
            ["total"] = SalesFormat.Number(PriceEngine.Money(invoice.Total)),
            ["approvalReasons"] = invoice.ApprovalReasons,
            ["creditWarning"] = invoice.CreditWarning,
            ["rejectionReason"] = invoice.RejectionReason,
            ["stockStatus"] = invoice.StockStatus,
            ["lines"] = invoice.Lines.OrderBy(l => l.LineNo).Select(l => new
            {
                l.LineNo,
                l.TagNo,
                l.CategoryCode,
                l.RateSource,
                BoardRate = l.BoardRate is { } b ? SalesFormat.Number(b) : null,
                Rate = l.Rate is { } r ? SalesFormat.Number(r) : null,
                Discount = l.Discount > 0m ? SalesFormat.Number(PriceEngine.Money(l.Discount)) : null,
            }).ToList(),
            ["orderNumber"] = invoice.OrderNumber,
            ["dueDate"] = invoice.DueDate is { } due ? SalesFormat.Date(due) : null,
            ["tenders"] = invoice.Tenders.OrderBy(t => t.LineNo)
                .Select(t => new
                {
                    t.Mode, Amount = SalesFormat.Number(PriceEngine.Money(t.Amount)), t.BankAccountId, t.AdvanceNumber, t.OldGoldMetalCode,
                    OldGoldFine = t.OldGoldFine is { } f ? SalesFormat.Number(f) : null,
                }).ToList(),
        };
    }
}

public static class SalesInvoiceHandler
{
    public static Task<SalesInvoiceDto> Handle(CreateSalesInvoice command, SalesInvoiceService service, CancellationToken cancellationToken) =>
        service.CreateAsync(command, cancellationToken);

    public static Task<SalesInvoiceDto> Handle(UpdateSalesInvoice command, SalesInvoiceService service, CancellationToken cancellationToken) =>
        service.UpdateAsync(command, cancellationToken);

    public static Task<SalesInvoiceDto> Handle(PostSalesInvoice command, SalesInvoiceService service, CancellationToken cancellationToken) =>
        service.PostAsync(command, cancellationToken);

    public static Task<SalesInvoiceDto> Handle(CancelSalesInvoice command, SalesInvoiceService service, CancellationToken cancellationToken) =>
        service.CancelAsync(command, cancellationToken);

    public static Task<SalesInvoiceDto> Handle(RetrySalesInvoiceStock command, SalesInvoiceService service, CancellationToken cancellationToken) =>
        service.RetryStockAsync(command, cancellationToken);
}
