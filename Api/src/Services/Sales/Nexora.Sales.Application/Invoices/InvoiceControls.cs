using Nexora.BuildingBlocks.Domain;
using Nexora.Sales.Application.Controls;
using Nexora.Sales.Domain.Invoices;
using Nexora.Sales.Domain.Receipts;

namespace Nexora.Sales.Application.Invoices;

/// <summary>The outcome of the controls for an invoice: a credit warning to store (<i>Warn</i>) or an approval reason (<i>Approve</i>).</summary>
public sealed record InvoiceControlOutcome(string? CreditWarning, string? ApprovalReason)
{
    public static InvoiceControlOutcome None { get; } = new(null, null);
}

/// <summary>
/// The sales controls of an invoice (SalesReturnsAndReceipts.md §4; E-C10-12), run at the draft save (early message), at <i>Post invoice</i>
/// and at the approval answer: KYC on the invoice total, the cash limit on its cash tenders, the credit limit on its <c>Credit</c> tender.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class SalesInvoiceControls(SalesControls controls)
{
    /// <summary>
    /// KYC and cash refusals are thrown (audited, 422); credit over the limit: <i>Block</i> → 422 <c>sales.credit_limit_exceeded</c>;
    /// <i>Approve</i> → an approval reason (<paramref name="approved"/>: Workflow approved the invoice already → a warning instead);
    /// <i>Warn</i> → the warning stored at posting. <paramref name="party"/>: the named customer's facts (null for a walk-in).
    /// </summary>
    public async Task<InvoiceControlOutcome> CheckAsync(
        Guid organizationId, SalesSettings settings, InvoiceCustomer customer, PartyFacts? party, DateOnly date, decimal total, IReadOnlyList<SalesInvoiceTenderValues> tenders,
        Guid invoiceId, string reference, string actor, CancellationToken cancellationToken, bool approved = false)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(customer);
        ArgumentNullException.ThrowIfNull(tenders);
        var named = customer.IsWalkIn ? null : party;
        var document = $"Invoice {reference}";
        await controls.RequireKycAsync(organizationId, settings.KycThreshold, total, named, document, invoiceId, actor, cancellationToken);
        var cash = tenders.Where(t => t.Mode == TenderModes.Cash).Sum(t => t.Amount);
        await controls.RequireCashAsync(organizationId, settings.CashLimit, new CashOwner(customer.Customer.Id, customer.IsWalkIn, customer.WalkInMobile), date, cash, document,
            invoiceId, actor, cancellationToken);
        var credit = tenders.Where(t => t.Mode == TenderModes.Credit).Sum(t => t.Amount);
        if (credit <= 0m || named is null)
        {
            return InvoiceControlOutcome.None;
        }

        var position = await controls.CreditAsync(organizationId, named, credit, invoiceId, settings.CreditLimitAction, cancellationToken);
        if (!position.Exceeded)
        {
            return InvoiceControlOutcome.None;
        }

        return settings.CreditLimitAction switch
        {
            CreditLimitActions.Block => throw new DomainException(CustomerMoneyErrors.CreditLimitExceeded,
                $"{position.Message} for customer {named.Code}; credit above the limit is blocked. Take the rest by another mode."),
            CreditLimitActions.Approve when !approved => new InvoiceControlOutcome(null,
                $"{InvoiceApprovalReasons.CreditLimit}: exposure {SalesControls.Rupees(position.Exposure)} of {SalesControls.Rupees(position.Limit ?? 0m)}"),
            _ => new InvoiceControlOutcome(position.Message, null),
        };
    }
}
