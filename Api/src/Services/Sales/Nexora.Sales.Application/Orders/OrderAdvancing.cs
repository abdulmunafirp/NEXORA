using FluentValidation;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Numbering;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents.Accounting;
using Nexora.Sales.Application.Controls;
using Nexora.Sales.Application.Organizations;
using Nexora.Sales.Domain.Orders;
using Nexora.Sales.Domain.Organizations;

namespace Nexora.Sales.Application.Orders;

/// <summary>A booking advance as entered (SO-R11): amount, mode and the bank / cash account it is received into.</summary>
public sealed record SalesAdvanceInput(decimal? Amount, string? Mode, Guid? BankAccountId, string? Reference);

public sealed class SalesAdvanceInputValidator : AbstractValidator<SalesAdvanceInput>
{
    public SalesAdvanceInputValidator()
    {
        RuleFor(a => a.Amount).NotNull().WithErrorCode(SalesErrors.AdvanceInvalid).WithMessage("Enter the advance amount.")
            .Must(a => a is null || (a > 0m && decimal.Round(a.Value, 2) == a.Value)).WithErrorCode(SalesErrors.AdvanceInvalid)
            .WithMessage("The advance is above zero, 2 decimals.");
        RuleFor(a => a.Mode).NotEmpty().WithErrorCode(SalesErrors.AdvanceInvalid).WithMessage("Choose the mode.")
            .Must(m => m is null || AdvanceModes.All.Contains(m)).WithErrorCode(SalesErrors.AdvanceInvalid)
            .WithMessage("The mode is Cash, Card, Upi, BankTransfer or Cheque.");
        RuleFor(a => a.BankAccountId).NotNull().WithErrorCode(SalesErrors.AdvanceAccountInvalid).WithMessage("Choose the bank or cash account.");
        RuleFor(a => a.Reference).MaximumLength(SalesOrderAdvance.ReferenceMaxLength);
    }
}

/// <summary><c>POST orders/{id}/advance</c> (<c>sales.order.advance</c>).</summary>
public sealed record ReceiveSalesOrderAdvance(Guid Id, SalesAdvanceInput Advance, uint RowVersion);

public sealed class ReceiveSalesOrderAdvanceValidator : AbstractValidator<ReceiveSalesOrderAdvance>
{
    public ReceiveSalesOrderAdvanceValidator() => RuleFor(c => c.Advance).NotNull().SetValidator(new SalesAdvanceInputValidator());
}

/// <summary>The remote checks of an advance, done before the transaction: the account of the branch (mode rule), today and its open period.</summary>
public sealed record PreparedAdvance(SalesAdvanceInput Input, BankAccountRef Account, DateOnly Date, FinancialYearFacts Year, string Format);

/// <summary>
/// Booking advances (SalesOrders.md §2.2 step 5, §4.1): receipt <c>AR/…</c> (gapless, <c>numbering.sales-advance.format</c>), advance held on
/// the order, <c>CUSTOMER_ADVANCE_RECEIVED</c> in the outbox. Sales never writes GL: the Engine posts the journal (Dr bank / cash, Cr customer)
/// and keeps an <b>Advance</b> open item with the AR number as reference.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class SalesOrderAdvanceService(
    CompanyGuard guard, IOrderRepository orders, ISalesOrganizationRepository units, IBankAccounts bankAccounts, IFinancialYears years, ISalesSettings settings,
    IDocumentSequences sequences, IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, ICurrentUser currentUser,
    SalesOrderQueryService queries, TimeProvider clock, IPartyDirectory parties, SalesControls controls)
{
    public const string SourceModule = "Sales";

    public Task<SalesOrderDto> ReceiveAsync(ReceiveSalesOrderAdvance command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var order = await OrderAccess.RequireAsync(orders, company, command.Id, command.RowVersion, cancellationToken);
        order.EnsureStatus(SalesOrderStatuses.Confirmed, SalesOrderStatuses.InProduction, SalesOrderStatuses.Ready);
        var prepared = await PrepareAsync(company, order, command.Advance, cancellationToken);
        var now = clock.GetUtcNow();
        await using (var transaction = await orders.BeginTransactionAsync(cancellationToken))
        {
            await orders.LockAsync(order.Id, cancellationToken);
            await AddAsync(company, order, prepared, currentUser.UserId ?? "system", now, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return await queries.DetailAsync(order, cancellationToken);
    });

    /// <summary>
    /// The account must be an active bank / cash account of the branch (Engine <c>BankAccountLookup</c>) matching the mode (400
    /// <c>sales.advance.account_invalid</c>); the advance date is today (company time zone) in an open period (422 <c>period.not_open</c>).
    /// C10a (§4.2, §4.3): an advance ≥ the KYC threshold needs the customer's verified KYC; a cash advance stays below the customer's cash limit
    /// of the day (refusals audited, 422).
    /// </summary>
    public async Task<PreparedAdvance> PrepareAsync(SalesOrganization company, SalesOrder order, SalesAdvanceInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(input);
        var validation = await new SalesAdvanceInputValidator().ValidateAsync(input, cancellationToken);
        if (!validation.IsValid)
        {
            throw new ValidationException(validation.Errors);
        }

        var account = await RequireAccountAsync(company, order.OrganizationUnitId, input.Mode!, input.BankAccountId!.Value, "bankAccountId", cancellationToken);
        var companySettings = await settings.GetAsync(company.Id, cancellationToken);
        var today = companySettings.LocalDate(clock.GetUtcNow());
        var year = await years.ForDateAsync(company.Id, today, cancellationToken)
            ?? throw new DomainException(SalesErrors.PeriodNotFound, $"No financial year covers {SalesFormat.Date(today)}.");
        if (!string.Equals(year.PeriodStatus, "Open", StringComparison.Ordinal))
        {
            throw new DomainException(SalesErrors.PeriodNotOpen, $"The period of {SalesFormat.Date(today)} is not open; advances cannot be received.");
        }

        var actor = currentUser.UserId ?? "system";
        var document = $"Advance on {order.Number ?? order.DraftRef}";
        if (companySettings.KycThreshold > 0m && input.Amount!.Value >= companySettings.KycThreshold)
        {
            var party = await parties.GetAsync(company.Id, order.CustomerId, cancellationToken);
            await controls.RequireKycAsync(company.Id, companySettings.KycThreshold, input.Amount.Value, party.Found ? party : null, document, order.Id, actor, cancellationToken);
        }

        if (input.Mode == AdvanceModes.Cash)
        {
            await controls.RequireCashAsync(company.Id, companySettings.CashLimit, new CashOwner(order.CustomerId, false, null), today, input.Amount!.Value, document, order.Id,
                actor, cancellationToken);
        }

        return new PreparedAdvance(input, account, today, year, companySettings.AdvanceFormat);
    }

    /// <summary>A bank / cash account of the branch for an advance or a refund, checked against the mode (SO-R11).</summary>
    public async Task<BankAccountRef> RequireAccountAsync(SalesOrganization company, Guid unitId, string mode, Guid accountId, string field, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        var found = (await bankAccounts.ListAsync(company.Id, unitId, cancellationToken)).FirstOrDefault(a => a.Id == accountId)
            ?? throw SalesValidation.Invalid(SalesErrors.AdvanceAccountInvalid, field, "Choose a bank or cash account of the branch.");
        var account = new BankAccountRef(found.Id, found.MaskedNumber is null ? found.Name : $"{found.Name} {found.MaskedNumber}", found.Kind);
        try
        {
            SalesOrderAdvance.RequireAccount(mode, account);
        }
        catch (DomainException ex)
        {
            throw SalesValidation.From(ex, field);
        }

        return account;
    }

    /// <summary>Inside the caller's transaction (order row locked): number, advance row, accounting event row, outbox, audit. No save.</summary>
    public async Task<SalesOrderAdvance> AddAsync(SalesOrganization company, SalesOrder order, PreparedAdvance prepared, string actor, DateTimeOffset at,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(prepared);
        var unit = await units.GetAsync(order.OrganizationUnitId, cancellationToken) ?? throw new NotFoundException("Organisation", order.OrganizationUnitId);
        var scope = DocumentNumber.IsPerBranch(prepared.Format) ? unit.Id : company.Id;
        var value = await sequences.NextValueAsync(company.Id, SalesDocumentTypes.SalesAdvance, scope, prepared.Year.YearId, cancellationToken);
        var number = DocumentNumber.Format(prepared.Format, new DocumentNumberContext(
            SalesDocumentTypes.SalesAdvance, prepared.Year.YearCode, prepared.Year.StartDate, prepared.Year.EndDate, prepared.Date, unit.Code, value));
        var input = prepared.Input;
        var advance = order.ReceiveAdvance(number, prepared.Date, prepared.Year.YearId, input.Mode!, prepared.Account, input.Amount!.Value, input.Reference, actor, at);
        orders.AddAdvance(advance);
        var accounting = Accounting(order, advance);
        orders.AddAccountingEvent(SalesAccountingEvent.ForAdvance(accounting.EventId, advance, at));
        await publisher.PublishAsync(accounting);
        await audit.RecordAsync(SalesAudit.Entry("sales.order.advance-received", $"Advance {number} of {SalesFormat.Number(advance.Amount)} for sales order {order.Number}.",
            order.Id, null, new Dictionary<string, object?>
            {
                ["number"] = number,
                ["orderNumber"] = order.Number,
                ["date"] = SalesFormat.Date(advance.AdvanceDate),
                ["mode"] = advance.Mode,
                ["bankAccountId"] = advance.BankAccountId,
                ["amount"] = SalesFormat.Number(advance.Amount),
                ["advanceHeld"] = SalesFormat.Number(order.AdvanceHeld),
            }) with { UserId = actor, OrganizationId = company.Id }, cancellationToken);
        return advance;
    }

    /// <summary><c>CUSTOMER_ADVANCE_RECEIVED</c> v1 (§4.1): document type <c>SalesAdvance</c>, number = the AR number, party = customer, no GST.</summary>
    public static CustomerAdvanceReceivedV1 Accounting(SalesOrder order, SalesOrderAdvance advance)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(advance);
        var narration = $"Advance {advance.Number} for {order.Number} - {order.CustomerName}";
        var document = new AccountingSourceDocument(
            advance.OrganizationUnitId, SourceModule, SalesDocumentTypes.SalesAdvance, advance.Id.ToString(), advance.Number, advance.AdvanceDate,
            narration.Length <= 300 ? narration : narration[..300], order.CustomerId, advance.BankAccountId, advance.Mode, null);
        return new CustomerAdvanceReceivedV1(document, SalesOrderQueryService.Money(advance.Amount)) { OrganizationId = order.OrganizationId };
    }
}

/// <summary>Reads an order of the request's company and scope at the version the client read (409 <c>concurrency_conflict</c> otherwise).</summary>
public static class OrderAccess
{
    public static async Task<SalesOrder> RequireAsync(IOrderRepository orders, SalesOrganization company, Guid id, uint rowVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(orders);
        ArgumentNullException.ThrowIfNull(company);
        var order = await orders.GetAsync(company.Id, id, cancellationToken) ?? throw new NotFoundException("Sales order", id);
        if (order.RowVersion != rowVersion)
        {
            throw new ConflictException("concurrency_conflict", "The order was changed by someone else. Reload it and try again.");
        }

        orders.ExpectVersion(order, rowVersion);
        return order;
    }
}

public static class SalesOrderAdvanceHandler
{
    public static Task<SalesOrderDto> Handle(ReceiveSalesOrderAdvance command, SalesOrderAdvanceService service, CancellationToken cancellationToken) =>
        service.ReceiveAsync(command, cancellationToken);
}
