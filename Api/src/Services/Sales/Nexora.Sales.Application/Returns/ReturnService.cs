using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Numbering;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents.Accounting;
using Nexora.Contracts.IntegrationEvents.Inventory;
using Nexora.Contracts.IntegrationEvents.Sales;
using Nexora.Contracts.IntegrationEvents.Workflow;
using Nexora.Sales.Application.Organizations;
using Nexora.Sales.Domain.Invoices;
using Nexora.Sales.Domain.Orders;
using Nexora.Sales.Domain.Organizations;
using Nexora.Sales.Domain.Pricing;
using Nexora.Sales.Domain.Returns;

namespace Nexora.Sales.Application.Returns;

/// <summary>A return checked against its invoice: the invoice, today's open year, the settings, the lines, the figures, the tenders and the limits.</summary>
public sealed record PreparedReturn(
    SalesInvoice Invoice, DateOnly Today, FinancialYearFacts Year, SalesSettings Settings, IReadOnlyList<SalesInvoiceLine> Lines, ReturnTotals Totals,
    IReadOnlyList<ReturnTenderValues> Tenders, ReturnLimits Limits);

/// <summary>A return re-checked at <i>Post</i> or at the approval: its invoice, the open year of <paramref name="Today"/>, the settings and the posting date.</summary>
public sealed record ReturnRecheck(SalesInvoice Invoice, FinancialYearFacts Year, SalesSettings Settings, DateOnly Today);

/// <summary>
/// The credit note figures (SR-R3): components = Σ of the returned invoice lines; each tax component (N18) = the invoice's component × Σ returned
/// lines' tax ÷ Σ invoice lines' tax, 2 decimals away from zero – the return that completes the invoice takes the remainder of every component
/// (the invoice less its other submitted / posted returns); the total rounded to the rupee only when <c>sales.invoice.round-off</c> is on.
/// </summary>
public static class ReturnPricing
{
    public static ReturnTotals Totals(SalesInvoice invoice, IReadOnlyList<SalesInvoiceLine> returned, IReadOnlyList<SalesReturn> others, bool roundOff)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(returned);
        ArgumentNullException.ThrowIfNull(others);
        var counted = others.Where(r => r.Status is SalesReturnStatuses.Submitted or SalesReturnStatuses.Posted).ToList();
        var covered = returned.Select(l => l.Id).Concat(counted.SelectMany(r => r.Lines).Select(l => l.InvoiceLineId)).ToHashSet();
        var last = invoice.Lines.All(l => covered.Contains(l.Id));
        var invoiceTax = invoice.Lines.Sum(l => l.Tax);
        var share = returned.Sum(l => l.Tax);
        decimal Part(decimal component, Func<SalesReturn, decimal> earlier) =>
            last ? Math.Max(0m, component - counted.Sum(earlier)) : invoiceTax == 0m ? 0m : PriceEngine.Money(component * share / invoiceTax);
        var cgst = Part(invoice.Cgst, r => r.Cgst);
        var sgst = Part(invoice.Sgst, r => r.Sgst);
        var utgst = Part(invoice.Utgst, r => r.Utgst);
        var igst = Part(invoice.Igst, r => r.Igst);
        var cess = Part(invoice.Cess, r => r.Cess);
        var taxable = PriceEngine.Money(returned.Sum(l => l.Taxable));
        var exact = taxable + cgst + sgst + utgst + igst + cess;
        var total = roundOff ? decimal.Round(exact, 0, MidpointRounding.AwayFromZero) : exact;
        return new ReturnTotals(
            PriceEngine.Money(returned.Sum(l => l.MetalValue)), PriceEngine.Money(returned.Sum(l => l.ValueAddition)), PriceEngine.Money(returned.Sum(l => l.Making)),
            PriceEngine.Money(returned.Sum(l => l.Discount)), PriceEngine.Money(returned.Sum(l => l.Stones)), PriceEngine.Money(returned.Sum(l => l.Hallmarking)), taxable,
            cgst, sgst, utgst, igst, cess, total - exact, total);
    }

    /// <summary>The stored figures still equal what the invoice gives now (another return of the invoice may have been posted or cancelled meanwhile).</summary>
    public static bool Same(SalesReturn document, ReturnTotals totals)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(totals);
        return document.Taxable == totals.Taxable && document.Cgst == totals.Cgst && document.Sgst == totals.Sgst && document.Utgst == totals.Utgst
            && document.Igst == totals.Igst && document.Cess == totals.Cess && document.RoundOff == totals.RoundOff && document.Total == totals.Total;
    }
}

/// <summary>
/// The checks of returns shared by the draft save, the preview, <i>Post</i> and the approval answer (SR-R1..SR-R6): a posted invoice of the
/// user's branches with its pieces issued, inside the return window, today in an open period; piece lines not held by another return
/// (409 <c>sales.return.line_returned</c>); refund accounts of the branch; the invoice's open amount in the Engine (credit invoices; 503 when the
/// Engine does not answer) and the cash still refundable.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class SalesReturnPreparation(
    IInvoiceRepository invoices, ISalesReturnRepository returns, ISalesOrganizationRepository units, IFinancialYears years, ISalesSettings settings, IBankAccounts bankAccounts,
    ICustomerLedger ledger, TimeProvider clock)
{
    public async Task<PreparedReturn> PrepareAsync(
        SalesOrganization company, Guid invoiceId, IReadOnlyList<Guid> lineIds, IReadOnlyList<SalesReturnTenderInput>? tenders, SalesReturn? existing,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(lineIds);
        if (existing is not null && existing.InvoiceId != invoiceId)
        {
            throw SalesValidation.Invalid(SalesReturnErrors.InvoiceInvalid, "invoiceId", "A draft return stays against its invoice; cancel it and start a new one.");
        }

        var invoice = await invoices.GetAsync(company.Id, invoiceId, cancellationToken)
            ?? throw SalesValidation.Invalid(SalesReturnErrors.InvoiceInvalid, "invoiceId", "Choose a posted invoice of your branches.");
        RequireInvoice(invoice);
        var companySettings = await settings.GetAsync(company.Id, cancellationToken);
        var today = companySettings.LocalDate(clock.GetUtcNow());
        RequireWindow(invoice, today, companySettings.ReturnMaxDays);
        var year = await RequireYearAsync(company.Id, today, cancellationToken);
        var lines = LinesOf(invoice, lineIds);
        var exceptId = existing?.Id ?? Guid.Empty;
        await RequireFreeAsync(invoice.Id, lines.Select(l => l.Id), exceptId, cancellationToken);
        var others = await returns.ForInvoiceAsync(invoice.Id, exceptId, cancellationToken);
        var totals = ReturnPricing.Totals(invoice, lines, others, companySettings.RoundOff);
        var values = tenders is null ? [] : await TendersAsync(company.Id, invoice.OrganizationUnitId, tenders, cancellationToken);
        var limits = await LimitsAsync(invoice, others, cancellationToken);
        return new PreparedReturn(invoice, today, year, companySettings, lines, totals, values, limits);
    }

    /// <summary>
    /// The re-check of <i>Post</i> and of the approval answer (SR-R1, G3-C10b decision 1): the return is dated the day it is posted, so the
    /// invoice still posted with its pieces issued, the window and the open period are checked against <b>today</b> (the company's local date)
    /// – a draft saved inside the window cannot be posted once it has closed; lines free, the figures unchanged (409
    /// <c>sales.return.figures_changed</c>) and the tenders within today's limits. The caller stamps the returned date and year on the return.
    /// </summary>
    public async Task<ReturnRecheck> RecheckAsync(SalesReturn document, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        var invoice = await invoices.GetAnyScopeAsync(document.InvoiceId, cancellationToken)
            ?? throw new DomainException(SalesReturnErrors.InvoiceInvalid, $"Invoice {document.InvoiceNumber} is unknown.");
        RequireInvoice(invoice);
        var companySettings = await settings.GetAsync(document.OrganizationId, cancellationToken);
        var today = companySettings.LocalDate(clock.GetUtcNow());
        RequireWindow(invoice, today, companySettings.ReturnMaxDays);
        var year = await RequireYearAsync(document.OrganizationId, today, cancellationToken);
        await RequireFreeAsync(invoice.Id, document.Lines.Select(l => l.InvoiceLineId), document.Id, cancellationToken);
        var others = await returns.ForInvoiceAsync(invoice.Id, document.Id, cancellationToken);
        var returned = invoice.Lines.Where(l => document.Lines.Any(r => r.InvoiceLineId == l.Id)).ToList();
        if (!ReturnPricing.Same(document, ReturnPricing.Totals(invoice, returned, others, companySettings.RoundOff)))
        {
            throw new DomainException(SalesReturnErrors.FiguresChanged,
                $"The credit note figures changed (another return of invoice {invoice.Number} was posted or cancelled); open the draft and save it again.");
        }

        document.Recheck(await LimitsAsync(invoice, others, cancellationToken));
        return new ReturnRecheck(invoice, year, companySettings, today);
    }

    public async Task<SalesOrganization> UnitAsync(Guid unitId, CancellationToken cancellationToken) =>
        await units.GetAsync(unitId, cancellationToken) ?? throw new DomainException(SalesErrors.UnitInvalid, "The return's branch is unknown.");

    /// <summary>Last day a piece of the invoice can be returned (null = no window, <c>sales.return.max-days</c> = 0).</summary>
    public static DateOnly? WindowEnds(SalesInvoice invoice, int maxDays)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        return maxDays > 0 ? invoice.InvoiceDate.AddDays(maxDays) : null;
    }

    /// <summary>SR-R1: a posted invoice whose pieces were issued by Inventory (an invoice without pieces has nothing to return).</summary>
    public static void RequireInvoice(SalesInvoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        if (invoice.Status != SalesInvoiceStatuses.Posted)
        {
            throw new DomainException(SalesReturnErrors.InvoiceInvalid, $"The invoice is {invoice.Status}; only posted invoices are returned.");
        }

        if (invoice.StockStatus != SalesStockStatuses.Issued)
        {
            throw new DomainException(SalesReturnErrors.InvoiceNotIssued, invoice.StockStatus == SalesStockStatuses.None
                ? $"Invoice {invoice.Number} has no pieces to return."
                : $"The pieces of invoice {invoice.Number} are not issued by Inventory yet (stock {invoice.StockStatus}); return them once they are.");
        }
    }

    /// <summary>
    /// SR-R4 / SR-R6: the invoice's open amount (credit invoices – read from the Engine once its journal is posted; others have nothing open)
    /// and the cash refundable (the invoice's cash tenders less the cash refunds of its other submitted / posted returns).
    /// </summary>
    public async Task<ReturnLimits> LimitsAsync(SalesInvoice invoice, IReadOnlyList<SalesReturn> others, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(others);
        var cashPaid = invoice.Tenders.Where(t => t.Mode == TenderModes.Cash).Sum(t => t.Amount);
        var cashRefunded = others.Where(r => r.Status is SalesReturnStatuses.Submitted or SalesReturnStatuses.Posted)
            .SelectMany(r => r.Tenders).Where(t => t.Mode == AdvanceModes.Cash).Sum(t => t.Amount);
        var open = 0m;
        if (invoice.Tenders.Any(t => t.Mode == TenderModes.Credit))
        {
            if (invoice.AccountingStatus != SalesAccountingStatuses.Posted)
            {
                throw new DomainException(SalesReturnErrors.InvoicePending,
                    $"The journal of credit invoice {invoice.Number} is not posted yet, so its open amount is unknown; try the return again shortly.");
            }

            var items = (await ledger.GetAsync(invoice.OrganizationId, invoice.CustomerId, "Dr", cancellationToken)).Items;
            open = items.Where(i => i.Kind == "Invoice" && string.Equals(i.DocumentRef, invoice.Number, StringComparison.OrdinalIgnoreCase)).Sum(i => i.OpenAmount);
        }

        return new ReturnLimits(PriceEngine.Money(open), Math.Max(0m, cashPaid - cashRefunded));
    }

    private static void RequireWindow(SalesInvoice invoice, DateOnly date, int maxDays)
    {
        if (WindowEnds(invoice, maxDays) is { } last && date > last)
        {
            throw new DomainException(SalesReturnErrors.WindowClosed,
                $"Invoice {invoice.Number} of {SalesFormat.Date(invoice.InvoiceDate)} could be returned until {SalesFormat.Date(last)} ({maxDays} days).");
        }
    }

    private static List<SalesInvoiceLine> LinesOf(SalesInvoice invoice, IReadOnlyList<Guid> lineIds)
    {
        var result = new List<SalesInvoiceLine>();
        for (var n = 0; n < lineIds.Count; n++)
        {
            var line = invoice.Lines.FirstOrDefault(l => l.Id == lineIds[n])
                ?? throw SalesValidation.Invalid(SalesReturnErrors.LineInvalid, $"invoiceLineIds[{n}]", $"Line {n + 1} is not a line of invoice {invoice.Number}.");
            result.Add(line);
        }

        return result;
    }

    private async Task RequireFreeAsync(Guid invoiceId, IEnumerable<Guid> lineIds, Guid exceptId, CancellationToken cancellationToken)
    {
        var held = (await returns.ActiveLinesAsync(invoiceId, exceptId, cancellationToken)).ToDictionary(h => h.InvoiceLineId);
        foreach (var id in lineIds)
        {
            if (held.TryGetValue(id, out var holder))
            {
                throw new DomainException(SalesReturnErrors.LineReturned, $"A piece is already on return {holder.Reference} ({holder.Status}).");
            }
        }
    }

    private async Task<FinancialYearFacts> RequireYearAsync(Guid organizationId, DateOnly date, CancellationToken cancellationToken)
    {
        var year = await years.ForDateAsync(organizationId, date, cancellationToken)
            ?? throw new DomainException(SalesErrors.PeriodNotFound, $"No financial year covers {SalesFormat.Date(date)}.");
        return string.Equals(year.PeriodStatus, "Open", StringComparison.Ordinal)
            ? year
            : throw new DomainException(SalesErrors.PeriodNotOpen, $"The period of {SalesFormat.Date(date)} is not open; returns cannot be entered.");
    }

    private async Task<IReadOnlyList<ReturnTenderValues>> TendersAsync(Guid organizationId, Guid unitId, IReadOnlyList<SalesReturnTenderInput> tenders,
        CancellationToken cancellationToken)
    {
        var accounts = tenders.Any(t => t.Mode != ReturnTenderModes.Credit)
            ? (await bankAccounts.ListAsync(organizationId, unitId, cancellationToken)).ToDictionary(a => a.Id)
            : [];
        var result = new List<ReturnTenderValues>();
        for (var n = 0; n < tenders.Count; n++)
        {
            var t = tenders[n];
            BankAccountRef? account = null;
            if (t.Mode != ReturnTenderModes.Credit)
            {
                var found = accounts.GetValueOrDefault(t.BankAccountId ?? Guid.Empty)
                    ?? throw SalesValidation.Invalid(SalesReturnErrors.AccountInvalid, $"tenders[{n}].bankAccountId", $"Refund {n + 1}: choose a bank or cash account of the branch.");
                account = new BankAccountRef(found.Id, found.MaskedNumber is null ? found.Name : $"{found.Name} {found.MaskedNumber}", found.Kind);
            }

            result.Add(new ReturnTenderValues(t.Mode!, t.Amount!.Value, account, t.Reference));
        }

        return result;
    }
}

/// <summary>
/// Sales returns / credit notes (SalesReturnsAndReceipts.md §5): drafts replaced freely and cancelled; <i>Post</i> re-checks and submits to
/// Workflow <c>sales.return</c> (no rule → approved at once); the approval posts. Sales never writes GL and never re-prices: the figures come
/// from the invoice; the Engine posts the journal and Inventory takes the pieces back from the outbox events.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class SalesReturnService(
    CompanyGuard guard, ISalesReturnRepository returns, ISalesOrganizationRepository units, SalesReturnPreparation preparation, IIntegrationEventPublisher publisher,
    IAuditPublisher audit, IUnitOfWork unitOfWork, ICurrentUser currentUser, SalesReturnQueryService queries, TimeProvider clock)
{
    public const string EntityType = "SalesReturn";

    private string Actor => currentUser.UserId ?? "system";

    public Task<SalesReturnDto> CreateAsync(CreateSalesReturn command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var input = command.Return;
        var p = await preparation.PrepareAsync(company, input.InvoiceId!.Value, input.InvoiceLineIds ?? [], input.Tenders ?? [], null, cancellationToken);
        var document = SalesReturn.Draft(company.Id, p.Invoice, p.Today, p.Year.YearId, input.Reason ?? string.Empty, p.Lines, p.Totals, p.Tenders, p.Limits);
        returns.Add(document);
        await audit.RecordAsync(SalesReturnPosting.Entry("sales.return.created", document), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(document, cancellationToken);
    });

    public Task<SalesReturnDto> UpdateAsync(UpdateSalesReturn command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var document = await RequireAsync(company.Id, command.Id, command.RowVersion, cancellationToken);
        document.EnsureStatus(SalesReturnStatuses.Draft);
        var input = command.Return;
        var p = await preparation.PrepareAsync(company, input.InvoiceId!.Value, input.InvoiceLineIds ?? [], input.Tenders ?? [], document, cancellationToken);
        var before = SalesReturnPosting.Values(document);
        document.Apply(p.Today, p.Year.YearId, input.Reason ?? string.Empty, p.Lines, p.Totals, p.Tenders, p.Limits);
        await audit.RecordAsync(SalesAudit.Entry("sales.return.updated", $"Sales return {document.DraftRef} changed.", document.Id, before, SalesReturnPosting.Values(document),
            EntityType), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(document, cancellationToken);
    });

    public Task<SalesReturnDto> CancelAsync(CancelSalesReturn command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var document = await RequireAsync(company.Id, command.Id, command.RowVersion, cancellationToken);
        document.Cancel(Actor, clock.GetUtcNow());
        await audit.RecordAsync(SalesReturnPosting.Entry("sales.return.cancelled", document), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(document, cancellationToken);
    });

    /// <summary>
    /// <i>Post return</i>: re-checked (invoice, window, period, lines, figures, Engine open amount, cash), then <c>Submitted</c> with
    /// <c>ApprovalRequestedV1</c> (amount = the credit note total) in one transaction; Workflow answers with the approval (no rule → at once).
    /// </summary>
    public Task<SalesReturnDto> PostAsync(PostSalesReturn command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var document = await RequireAsync(company.Id, command.Id, command.RowVersion, cancellationToken);
        document.EnsureStatus(SalesReturnStatuses.Draft);
        var recheck = await preparation.RecheckAsync(document, cancellationToken);
        var currency = company.BaseCurrencyCode
            ?? throw SalesValidation.Invalid(SalesErrors.UnitInvalid, "unitId", "The company has no base currency; approvals need one.");
        var unit = await units.GetAsync(document.OrganizationUnitId, cancellationToken) ?? throw new NotFoundException("Organisation", document.OrganizationUnitId);
        await using var transaction = await returns.BeginTransactionAsync(cancellationToken);
        await returns.LockAsync(document.Id, cancellationToken);
        var submissionId = Guid.CreateVersion7();
        document.Submit(submissionId, recheck.Today, recheck.Year.YearId, Actor, clock.GetUtcNow());
        var description = $"{document.DraftRef} - {document.CustomerName} - against {document.InvoiceNumber} - {SalesFormat.Number(document.Total)}";
        await publisher.PublishAsync(new ApprovalRequestedV1(
            submissionId, SalesReturnApprovalTypes.ReturnPost, document.Id, unit.Id, SalesOrganizationResolver.PathIds(unit), document.Total, currency,
            Guid.TryParse(currentUser.UserId, out var userId) ? userId : Guid.Empty, ApprovalRequiredWithoutRule: false,
            new ApprovalSummary(document.DraftRef, document.ReturnDate, description.Length <= 200 ? description : description[..200], document.Lines.Count))
        {
            OrganizationId = company.Id,
        });
        await audit.RecordAsync(SalesReturnPosting.Entry("sales.return.submitted", document), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return await queries.DetailAsync(document, cancellationToken);
    });

    /// <summary><i>Retry stock</i>: asks Inventory again to take back the pieces of a posted return whose stock return was refused.</summary>
    public Task<SalesReturnDto> RetryStockAsync(RetrySalesReturnStock command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var document = await RequireAsync(company.Id, command.Id, command.RowVersion, cancellationToken);
        document.RetryStock();
        await publisher.PublishAsync(SalesReturnPosting.StockEvent(document));
        await audit.RecordAsync(SalesReturnPosting.Entry("sales.return.stock-retried", document), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(document, cancellationToken);
    });

    private async Task<SalesReturn> RequireAsync(Guid organizationId, Guid id, uint rowVersion, CancellationToken cancellationToken)
    {
        var document = await returns.GetAsync(organizationId, id, cancellationToken) ?? throw new NotFoundException("Sales return", id);
        if (document.RowVersion != rowVersion)
        {
            throw new ConflictException("concurrency_conflict", "The sales return was changed by someone else. Reload it and try again.");
        }

        returns.ExpectVersion(document, rowVersion);
        return document;
    }
}

/// <summary>
/// The posting of an approved return inside the caller's transaction (§5.3): the invoice row locked (<c>FOR UPDATE</c>, one return of an
/// invoice posts at a time), gapless number (<c>CN/{BRANCH}/…</c>), <c>Posted</c> with frozen lines and tenders, stock <c>Pending</c>, the
/// accounting event row and the outbox events (<c>SalesReturnPostedV1</c>, <c>SALES_RETURN_POSTED</c>), audit.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class SalesReturnPosting(
    ISalesReturnRepository returns, IInvoiceRepository invoices, IDocumentSequences sequences, IIntegrationEventPublisher publisher, IAuditPublisher audit)
{
    public const string SourceModule = "Sales";

    /// <summary>Numbers and posts the return dated <c>returnDate</c> – the posting day, re-checked against the window and the open period of <c>year</c>.</summary>
    public async Task PostAsync(SalesReturn document, SalesOrganization unit, FinancialYearFacts year, SalesSettings settings, DateOnly returnDate, string actor,
        DateTimeOffset at, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(unit);
        ArgumentNullException.ThrowIfNull(year);
        ArgumentNullException.ThrowIfNull(settings);
        await invoices.LockAsync(document.InvoiceId, cancellationToken);
        var format = settings.ReturnFormat;
        var scope = DocumentNumber.IsPerBranch(format) ? unit.Id : document.OrganizationId;
        var value = await sequences.NextValueAsync(document.OrganizationId, SalesDocumentTypes.SalesReturn, scope, year.YearId, cancellationToken);
        var number = DocumentNumber.Format(format, new DocumentNumberContext(
            SalesDocumentTypes.SalesReturn, year.YearCode, year.StartDate, year.EndDate, returnDate, unit.Code, value));
        document.Post(number, returnDate, year.YearId, document.InvoiceOpen, actor, at);
        await publisher.PublishAsync(StockEvent(document));
        var accounting = Accounting(document);
        returns.AddAccountingEvent(SalesAccountingEvent.ForReturn(accounting.EventId, document.OrganizationId, document.Id, at));
        await publisher.PublishAsync(accounting);
        await audit.RecordAsync(Entry("sales.return.posted", document) with { UserId = actor, OrganizationId = document.OrganizationId }, cancellationToken);
    }

    /// <summary><c>SalesReturnPostedV1</c>: the pieces for Inventory's sale return (idempotent by return id there).</summary>
    public static SalesReturnPostedV1 StockEvent(SalesReturn document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var pieces = document.Lines.OrderBy(l => l.LineNo).Select(l => new SalesReturnPieceLine(l.Id, l.InvoiceLineId, l.LineNo, l.PieceId, l.TagNo)).ToList();
        return new SalesReturnPostedV1(document.Id, document.Number!, document.InvoiceId, document.InvoiceNumber, document.OrganizationUnitId, document.ReturnDate, pieces)
        {
            OrganizationId = document.OrganizationId,
        };
    }

    /// <summary>
    /// <c>SALES_RETURN_POSTED</c> v1 (§5.4): revenue components per item category (Dr), discount (Cr), output taxes (Dr), round-off, <c>Gross</c>
    /// (customer → CreditNote item, ref <c>CN/…</c>) and one <c>Refunded</c> line per money tender with its account (settled in the journal);
    /// the rest settles the invoice up to its open amount (<c>UpToOpen</c> allocation) when the invoice had something open; any rest stays an
    /// open CreditNote item. Zero lines are left out.
    /// </summary>
    public static SalesReturnAccountingPostedV1 Accounting(SalesReturn document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var lines = new List<AccountingComponentLine>();
        void Add(string component, decimal amount, string? category, Guid? bankAccountId = null)
        {
            var money = PriceEngine.Money(amount);
            if (money > 0m)
            {
                lines.Add(new AccountingComponentLine(component, money, category, bankAccountId));
            }
        }

        foreach (var g in document.Lines.GroupBy(l => l.CategoryCode).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            Add("MetalValue", g.Sum(l => l.MetalValue), g.Key);
            Add("ValueAddition", g.Sum(l => l.ValueAddition), g.Key);
            Add("MakingCharges", g.Sum(l => l.Making), g.Key);
            Add("StoneValue", g.Sum(l => l.Stones), g.Key);
            Add("HallmarkCharges", g.Sum(l => l.Hallmarking), g.Key);
            Add("Discount", g.Sum(l => l.Discount), g.Key);
        }

        Add("CGST", document.Cgst, null);
        Add("SGST", document.Sgst, null);
        Add("UTGST", document.Utgst, null);
        Add("IGST", document.Igst, null);
        Add("Cess", document.Cess, null);
        Add(document.RoundOff >= 0m ? "RoundOffDebit" : "RoundOffCredit", Math.Abs(document.RoundOff), null);
        Add("Gross", document.Total, null);
        var money = document.Tenders.Where(t => t.Mode != ReturnTenderModes.Credit).OrderBy(t => t.LineNo).ToList();
        foreach (var tender in money)
        {
            Add("Refunded", tender.Amount, null, tender.BankAccountId);
        }

        var rest = PriceEngine.Money(document.Total - money.Sum(t => t.Amount));
        IReadOnlyList<AccountingAllocation> allocations = rest > 0m && document.InvoiceOpen > 0m ? [new AccountingAllocation(document.InvoiceNumber, rest)] : [];
        var narration = $"Credit note {document.Number} - {document.CustomerName} - against {document.InvoiceNumber}";
        var source = new AccountingSourceDocument(
            document.OrganizationUnitId, SourceModule, SalesDocumentTypes.SalesReturn, document.Id.ToString(), document.Number!, document.ReturnDate,
            narration.Length <= 300 ? narration : narration[..300], document.CustomerId, money.FirstOrDefault()?.BankAccountId, money.FirstOrDefault()?.Mode, null);
        return new SalesReturnAccountingPostedV1(source, lines, allocations) { OrganizationId = document.OrganizationId };
    }

    public static AuditEntry Entry(string action, SalesReturn document)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(document);
        return SalesAudit.Entry(action, $"Sales return {document.Number ?? document.DraftRef} {action[(action.LastIndexOf('.') + 1)..]}.", document.Id, null, Values(document),
            SalesReturnService.EntityType);
    }

    /// <summary>Audit values: no GSTIN, the walk-in mobile masked; lines by invoice line and tag; tenders by mode and account id.</summary>
    public static Dictionary<string, object?> Values(SalesReturn document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return new Dictionary<string, object?>
        {
            ["number"] = document.Number,
            ["draftRef"] = document.DraftRef,
            ["status"] = document.Status,
            ["unitId"] = document.OrganizationUnitId,
            ["invoiceNumber"] = document.InvoiceNumber,
            ["customerId"] = document.CustomerId,
            ["customerCode"] = document.CustomerCode,
            ["isWalkIn"] = document.IsWalkIn,
            ["walkInMobile"] = SalesFormat.Mask(document.WalkInMobile),
            ["returnDate"] = SalesFormat.Date(document.ReturnDate),
            ["reason"] = document.Reason,
            ["taxable"] = SalesFormat.Number(PriceEngine.Money(document.Taxable)),
            ["total"] = SalesFormat.Number(PriceEngine.Money(document.Total)),
            ["refunded"] = SalesFormat.Number(PriceEngine.Money(document.Refunded)),
            ["credit"] = SalesFormat.Number(PriceEngine.Money(document.Credit)),
            ["rejectionReason"] = document.RejectionReason,
            ["stockStatus"] = document.StockStatus,
            ["lines"] = document.Lines.OrderBy(l => l.LineNo).Select(l => new { l.LineNo, l.InvoiceLineNo, l.TagNo, Taxable = SalesFormat.Number(l.Taxable) }).ToList(),
            ["tenders"] = document.Tenders.OrderBy(t => t.LineNo).Select(t => new { t.Mode, Amount = SalesFormat.Number(t.Amount), t.BankAccountId }).ToList(),
        };
    }
}

/// <summary>
/// Answers of other services for sales returns, each idempotent (inbox) under a row lock on the return: Workflow (approved → re-checked and
/// posted, a re-check failure → <c>Rejected</c> with "code: message"; rejected → <c>Rejected</c> with the comment) and Inventory (pieces back
/// with their cost, or refused → <i>Retry stock</i>). A dependency outage is thrown so the message is retried.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class SalesReturnAnswers(
    ISalesReturnRepository returns, SalesReturnPreparation preparation, SalesReturnPosting posting, IAuditPublisher audit, IProcessedEventStore processedEvents,
    IUnitOfWork unitOfWork, IDataScope dataScope, TimeProvider clock, ILogger<SalesReturnAnswers> logger)
{
    public const string WorkflowActor = "system:workflow";
    public const string InventoryActor = "system:inventory";

    public async Task ApprovalAsync(Guid eventId, string consumer, Guid returnId, Guid submissionId, bool approved, string? by, string? comment,
        CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(eventId, consumer, cancellationToken))
        {
            return;
        }

        var actor = by ?? WorkflowActor;
        using var system = SystemActor.Enter(actor);
        using var scope = dataScope.IgnoreDataScope("Workflow answer for a sales return (message consumer without a user)");
        var document = await returns.GetBySubmissionAsync(submissionId, cancellationToken);
        var waiting = document is { Status: SalesReturnStatuses.Submitted } && document.Id == returnId;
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
                logger.LogWarning("Approved sales return {ReturnId} could not be posted: {Code}.", returnId, ex.Code);
                returns.ClearChanges();
                refusal = $"{ex.Code}: {ex.Message}";
                document = await returns.GetBySubmissionAsync(submissionId, cancellationToken);
                waiting = document is { Status: SalesReturnStatuses.Submitted } && document.Id == returnId;
            }
        }

        await using var transaction = await returns.BeginTransactionAsync(cancellationToken);
        await returns.LockAsync(returnId, cancellationToken);
        if (waiting && refusal is not null)
        {
            document!.Reject(refusal);
            await audit.RecordAsync(SalesReturnPosting.Entry("sales.return.rejected", document) with { UserId = actor, OrganizationId = document.OrganizationId }, cancellationToken);
        }

        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Inventory took the pieces back (<c>StockSaleReturnRecordedV1</c>) or refused (<c>StockSaleReturnRefusedV1</c>).</summary>
    public async Task StockAsync(Guid eventId, string consumer, Guid returnId, Func<SalesReturn, bool> apply, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(apply);
        if (await processedEvents.HasBeenProcessedAsync(eventId, consumer, cancellationToken))
        {
            return;
        }

        using var system = SystemActor.Enter(InventoryActor);
        using var scope = dataScope.IgnoreDataScope("Inventory answer for a sales return (message consumer without a user)");
        await using var transaction = await returns.BeginTransactionAsync(cancellationToken);
        await returns.LockAsync(returnId, cancellationToken);
        if (await returns.GetAnyScopeAsync(returnId, cancellationToken) is { } document && apply(document))
        {
            await audit.RecordAsync(SalesAudit.Entry("sales.return.stock-answered", $"Sales return {document.Number}: stock {document.StockStatus}.", document.Id, null,
                new Dictionary<string, object?>
                {
                    ["stockStatus"] = document.StockStatus,
                    ["stockDocumentNumber"] = document.StockDocumentNumber,
                    ["stockMessage"] = document.StockMessage,
                }, SalesReturnService.EntityType) with { UserId = InventoryActor, OrganizationId = document.OrganizationId }, cancellationToken);
        }

        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task PostApprovedAsync(Guid eventId, string consumer, SalesReturn document, string actor, CancellationToken cancellationToken)
    {
        var recheck = await preparation.RecheckAsync(document, cancellationToken);
        var unit = await preparation.UnitAsync(document.OrganizationUnitId, cancellationToken);
        await using var transaction = await returns.BeginTransactionAsync(cancellationToken);
        await returns.LockAsync(document.Id, cancellationToken);
        await posting.PostAsync(document, unit, recheck.Year, recheck.Settings, recheck.Today, actor, clock.GetUtcNow(), cancellationToken);
        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}

/// <summary>Inventory took back the pieces of a posted return: stock document number and the cost per line.</summary>
public static class SalesStockSaleReturnRecordedHandler
{
    public const string ConsumerName = "sales.stock-sale-return-recorded";

    public static Task Handle(StockSaleReturnRecordedV1 recorded, SalesReturnAnswers answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recorded);
        if (recorded.SourceModule != SalesReturnPosting.SourceModule)
        {
            return Task.CompletedTask;
        }

        var costs = recorded.Lines.GroupBy(l => l.SourceLineId).ToDictionary(g => g.Key, g => g.Sum(l => l.CostValue));
        return answers.StockAsync(recorded.EventId, ConsumerName, recorded.SourceDocumentId, r => r.StockReturned(recorded.StockDocumentNumber, costs), cancellationToken);
    }
}

/// <summary>Inventory refused the sale return (a piece no longer sold on that invoice): <i>Retry stock</i>.</summary>
public static class SalesStockSaleReturnRefusedHandler
{
    public const string ConsumerName = "sales.stock-sale-return-refused";

    public static Task Handle(StockSaleReturnRefusedV1 refused, SalesReturnAnswers answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(refused);
        return refused.SourceModule != SalesReturnPosting.SourceModule
            ? Task.CompletedTask
            : answers.StockAsync(refused.EventId, ConsumerName, refused.SourceDocumentId, r => r.StockRefused(refused.ReasonCode, refused.Message), cancellationToken);
    }
}

public static class SalesReturnHandler
{
    public static Task<SalesReturnDto> Handle(CreateSalesReturn command, SalesReturnService service, CancellationToken cancellationToken) =>
        service.CreateAsync(command, cancellationToken);

    public static Task<SalesReturnDto> Handle(UpdateSalesReturn command, SalesReturnService service, CancellationToken cancellationToken) =>
        service.UpdateAsync(command, cancellationToken);

    public static Task<SalesReturnDto> Handle(CancelSalesReturn command, SalesReturnService service, CancellationToken cancellationToken) =>
        service.CancelAsync(command, cancellationToken);

    public static Task<SalesReturnDto> Handle(PostSalesReturn command, SalesReturnService service, CancellationToken cancellationToken) =>
        service.PostAsync(command, cancellationToken);

    public static Task<SalesReturnDto> Handle(RetrySalesReturnStock command, SalesReturnService service, CancellationToken cancellationToken) =>
        service.RetryStockAsync(command, cancellationToken);
}
