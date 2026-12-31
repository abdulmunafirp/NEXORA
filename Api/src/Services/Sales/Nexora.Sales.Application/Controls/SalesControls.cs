using System.Globalization;
using Nexora.BuildingBlocks.Domain;
using Nexora.Sales.Domain.Receipts;

namespace Nexora.Sales.Application.Controls;

/// <summary>
/// The credit position of a customer (SalesReturnsAndReceipts.md §1.1, §4.1): the Engine balance (open debit − open credit, every branch),
/// credit of posted invoices whose journal is pending and the credit asked for, against the Party limit (null = unlimited, 0 = no credit).
/// </summary>
public sealed record CreditPosition(decimal? Limit, decimal Balance, decimal Pending, decimal Requested, string Action)
{
    public decimal Exposure => Balance + Pending + Requested;

    /// <summary>Only a credit sale can exceed the limit.</summary>
    public bool Exceeded => Requested > 0m && Limit is { } limit && Exposure > limit;

    public string Message => $"Credit limit exceeded: exposure {SalesControls.Rupees(Exposure)} of {SalesControls.Rupees(Limit ?? 0m)}";
}

/// <summary>
/// The sales controls of C10a in one place (SalesReturnsAndReceipts.md §4), used by invoices, order advances and receipts: the credit limit
/// (Warn / Block / Approve, setting <c>sales.credit.limit-action</c>), the KYC rule (<c>sales.kyc.threshold-amount</c>) and the cash limit
/// (<c>sales.cash.limit-amount</c>). Thresholds and actions are settings, never coded (0 = rule off). A KYC or cash refusal is audited in its
/// own scope (the request fails) and answered 422.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class SalesControls(ICustomerLedger ledger, ISalesControlData data, IIsolatedAudit audit)
{
    public const string EntityType = "SalesControl";

    /// <summary>Indian grouping with the rupee sign (₹2,00,000.00) for messages.</summary>
    public static string Rupees(decimal value) =>
        "₹" + value.ToString("#,##0.00", CultureInfo.GetCultureInfo("en-IN"));

    /// <summary>
    /// The credit position of a named customer for <paramref name="requested"/> credit (Engine unanswered → 503: no credit decision without the
    /// balance). <paramref name="exceptInvoiceId"/>: the invoice being checked (its own credit is <paramref name="requested"/>).
    /// </summary>
    public async Task<CreditPosition> CreditAsync(Guid organizationId, PartyFacts customer, decimal requested, Guid exceptInvoiceId, string action,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(customer);
        var balanceTask = ledger.GetAsync(organizationId, customer.Id, null, cancellationToken);
        var pendingTask = data.PendingCreditAsync(organizationId, customer.Id, exceptInvoiceId, cancellationToken);
        await Task.WhenAll(balanceTask, pendingTask);
        return new CreditPosition(customer.CreditLimit, (await balanceTask).Balance, await pendingTask, requested, action);
    }

    /// <summary>
    /// KYC (§4.2): a document of <paramref name="amount"/> ≥ the threshold needs a named customer with a verified KYC record; otherwise the
    /// refusal is audited <c>sales.kyc-refused</c> and 422 <c>sales.kyc_required</c> is thrown. <paramref name="customer"/> null = walk-in.
    /// </summary>
    public async Task RequireKycAsync(Guid organizationId, decimal threshold, decimal amount, PartyFacts? customer, string document, Guid documentId, string actor,
        CancellationToken cancellationToken)
    {
        if (threshold <= 0m || amount < threshold || customer is { IsWalkIn: false, HasVerifiedKyc: true })
        {
            return;
        }

        var walkIn = customer is null || customer.IsWalkIn;
        var message = walkIn
            ? $"{document} of {Rupees(amount)} reaches the KYC threshold of {Rupees(threshold)}: record the sale against a named customer with verified KYC."
            : $"{document} of {Rupees(amount)} reaches the KYC threshold of {Rupees(threshold)}: verify the KYC of customer {customer!.Code} before this sale.";
        await audit.RecordAsync(SalesAudit.Entry("sales.kyc-refused", message, documentId, null, new Dictionary<string, object?>
        {
            ["document"] = document,
            ["customerId"] = customer?.Id,
            ["customerCode"] = customer?.Code,
            ["isWalkIn"] = walkIn,
            ["amount"] = SalesFormat.Number(amount),
            ["threshold"] = SalesFormat.Number(threshold),
        }, EntityType) with { UserId = actor, OrganizationId = organizationId }, cancellationToken);
        throw new DomainException(CustomerMoneyErrors.KycRequired, message);
    }

    /// <summary>
    /// Cash limit (§4.3): the owner's cash of the day (every branch, the document itself left out) + <paramref name="cash"/> ≥ the limit →
    /// audited <c>sales.cash-limit-refused</c> and 422 <c>sales.cash_limit_exceeded</c> with the day's total. A walk-in without a mobile counts
    /// the document alone.
    /// </summary>
    public async Task RequireCashAsync(Guid organizationId, decimal limit, CashOwner owner, DateOnly date, decimal cash, string document, Guid documentId, string actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(owner);
        if (limit <= 0m || cash <= 0m)
        {
            return;
        }

        var earlier = owner.IsWalkIn && string.IsNullOrWhiteSpace(owner.WalkInMobile) ? 0m : await data.CashOfDayAsync(organizationId, owner, date, documentId, cancellationToken);
        var total = earlier + cash;
        if (total < limit)
        {
            return;
        }

        var message = $"Cash of the day {Rupees(total)} (earlier {Rupees(earlier)} + this {Rupees(cash)}) reaches the cash limit of {Rupees(limit)}; take the rest by card, UPI, bank transfer or cheque.";
        await audit.RecordAsync(SalesAudit.Entry("sales.cash-limit-refused", $"{document}: {message}", documentId, null, new Dictionary<string, object?>
        {
            ["document"] = document,
            ["customerId"] = owner.CustomerId,
            ["isWalkIn"] = owner.IsWalkIn,
            ["walkInMobile"] = SalesFormat.Mask(owner.WalkInMobile),
            ["date"] = SalesFormat.Date(date),
            ["earlier"] = SalesFormat.Number(earlier),
            ["cash"] = SalesFormat.Number(cash),
            ["limit"] = SalesFormat.Number(limit),
        }, EntityType) with { UserId = actor, OrganizationId = organizationId }, cancellationToken);
        throw new DomainException(CustomerMoneyErrors.CashLimitExceeded, message);
    }
}
