using System.Text.Json;
using FluentValidation;
using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.Contracts.IntegrationEvents;
using Nexora.Contracts.IntegrationEvents.Accounting;
using Nexora.Contracts.IntegrationEvents.Sales;

namespace Nexora.Sample.Application.Harness;

/// <summary>Harness settings (section <c>Harness</c>, P2B-Q13): Development only.</summary>
public sealed class HarnessOptions
{
    public const string SectionName = "Harness";

    public bool Enabled { get; set; }
}

/// <summary>
/// Publishes one accounting event contract through the outbox (AccountingEventMapping.md §1.7, P2B-Q13): the test
/// harness for the Engine's posting pipeline. <paramref name="EventId"/> lets tests resend the same event (exit X1).
/// </summary>
public sealed record PublishAccountingEvent(string Contract, JsonElement Payload, Guid? EventId);

public sealed record PublishedAccountingEvent(string Contract, Guid EventId);

public sealed class PublishAccountingEventValidator : AbstractValidator<PublishAccountingEvent>
{
    public PublishAccountingEventValidator() =>
        RuleFor(c => c.Contract).Must(c => AccountingEventHarness.Contracts.ContainsKey(c ?? string.Empty))
            .WithMessage($"Contract must be one of {string.Join(", ", AccountingEventHarness.Contracts.Keys)}.");
}

/// <summary>The accounting event contracts the harness can publish.</summary>
public static class AccountingEventHarness
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IReadOnlyDictionary<string, Type> Contracts { get; } = new Dictionary<string, Type>(StringComparer.Ordinal)
    {
        [nameof(CustomerAdvanceReceivedV1)] = typeof(CustomerAdvanceReceivedV1),
        [nameof(SupplierAdvancePaidV1)] = typeof(SupplierAdvancePaidV1),
        [nameof(SalesInvoicePostedV1)] = typeof(SalesInvoicePostedV1),
        [nameof(PurchaseInvoicePostedV1)] = typeof(PurchaseInvoicePostedV1),
        [nameof(StockAdjustmentPostedV1)] = typeof(StockAdjustmentPostedV1),
        [nameof(MetalLossPostedV1)] = typeof(MetalLossPostedV1),
        [nameof(PurchaseBillAccountingPostedV1)] = typeof(PurchaseBillAccountingPostedV1),
        [nameof(SupplierPaymentAccountingPostedV1)] = typeof(SupplierPaymentAccountingPostedV1),
        [nameof(PurchaseReturnAccountingPostedV1)] = typeof(PurchaseReturnAccountingPostedV1),
        [nameof(JobWorkMetalAccountingPostedV1)] = typeof(JobWorkMetalAccountingPostedV1),
        [nameof(JobWorkReceiptAccountingPostedV1)] = typeof(JobWorkReceiptAccountingPostedV1),
        [nameof(MetalSettlementAccountingPostedV1)] = typeof(MetalSettlementAccountingPostedV1),
        [nameof(SalesOrderCancellationAccountingPostedV1)] = typeof(SalesOrderCancellationAccountingPostedV1),
        [nameof(SalesTaxInvoiceAccountingPostedV1)] = typeof(SalesTaxInvoiceAccountingPostedV1),
        [nameof(StockIssuedForSaleV1)] = typeof(StockIssuedForSaleV1),
        [nameof(CustomerReceiptAccountingPostedV1)] = typeof(CustomerReceiptAccountingPostedV1),
        [nameof(SalesReturnAccountingPostedV1)] = typeof(SalesReturnAccountingPostedV1),
        [nameof(StockReturnedFromSaleV1)] = typeof(StockReturnedFromSaleV1),
        [nameof(CustomerRefundAccountingPostedV1)] = typeof(CustomerRefundAccountingPostedV1),
        // C9a (SI-08): Sales -> Inventory stock issue of a posted invoice, redelivered to show the consumer is idempotent by invoice.
        [nameof(SalesTaxInvoicePostedV1)] = typeof(SalesTaxInvoicePostedV1),
        [nameof(SalesReturnPostedV1)] = typeof(SalesReturnPostedV1),
        // C14a (OG-07): Sales -> Inventory old-gold stock receipt, sent for another branch's location to draw Inventory's refusal.
        [nameof(OldGoldReceivedV1)] = typeof(OldGoldReceivedV1),
        // C14b (OG-18): Sales -> Inventory customer-metal issue of a gold return, sent for another branch to draw Inventory's refusal.
        [nameof(OldGoldReturnIssuedV1)] = typeof(OldGoldReturnIssuedV1),
    };
}

public static class PublishAccountingEventHandler
{
    public static async Task<PublishedAccountingEvent> Handle(PublishAccountingEvent command, IIntegrationEventPublisher publisher, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var type = AccountingEventHarness.Contracts[command.Contract];
        var message = (IntegrationEvent?)command.Payload.Deserialize(type, AccountingEventHarness.Json)
            ?? throw new ValidationException("The payload is empty.");
        if (command.EventId is { } id)
        {
            message = message with { EventId = id };
        }

        await PublishAsync(publisher, message);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new PublishedAccountingEvent(command.Contract, message.EventId);
    }

    /// <summary>Publishes with the concrete type so the message routes to the contract's exchange.</summary>
    private static ValueTask PublishAsync(IIntegrationEventPublisher publisher, IntegrationEvent message) => message switch
    {
        CustomerAdvanceReceivedV1 m => publisher.PublishAsync(m),
        SupplierAdvancePaidV1 m => publisher.PublishAsync(m),
        SalesInvoicePostedV1 m => publisher.PublishAsync(m),
        PurchaseInvoicePostedV1 m => publisher.PublishAsync(m),
        StockAdjustmentPostedV1 m => publisher.PublishAsync(m),
        MetalLossPostedV1 m => publisher.PublishAsync(m),
        PurchaseBillAccountingPostedV1 m => publisher.PublishAsync(m),
        SupplierPaymentAccountingPostedV1 m => publisher.PublishAsync(m),
        PurchaseReturnAccountingPostedV1 m => publisher.PublishAsync(m),
        JobWorkMetalAccountingPostedV1 m => publisher.PublishAsync(m),
        JobWorkReceiptAccountingPostedV1 m => publisher.PublishAsync(m),
        MetalSettlementAccountingPostedV1 m => publisher.PublishAsync(m),
        SalesOrderCancellationAccountingPostedV1 m => publisher.PublishAsync(m),
        SalesTaxInvoiceAccountingPostedV1 m => publisher.PublishAsync(m),
        StockIssuedForSaleV1 m => publisher.PublishAsync(m),
        CustomerReceiptAccountingPostedV1 m => publisher.PublishAsync(m),
        SalesReturnAccountingPostedV1 m => publisher.PublishAsync(m),
        StockReturnedFromSaleV1 m => publisher.PublishAsync(m),
        CustomerRefundAccountingPostedV1 m => publisher.PublishAsync(m),
        SalesTaxInvoicePostedV1 m => publisher.PublishAsync(m),
        SalesReturnPostedV1 m => publisher.PublishAsync(m),
        OldGoldReceivedV1 m => publisher.PublishAsync(m),
        OldGoldReturnIssuedV1 m => publisher.PublishAsync(m),
        _ => throw new ValidationException("Unknown contract."),
    };
}

/// <summary>The harness only logs the Engine's answers (no state).</summary>
public static partial class AccountingPostingCompletedHandler
{
    public static void Handle(AccountingPostingCompletedV1 message, ILogger<PublishedAccountingEvent> logger) =>
        LogCompleted(logger, message.SourceEventId, message.JournalNumber);

    [LoggerMessage(Level = LogLevel.Information, Message = "Harness: accounting event {EventId} posted as {JournalNumber}.")]
    private static partial void LogCompleted(ILogger logger, Guid eventId, string journalNumber);
}

public static partial class AccountingPostingFailedHandler
{
    public static void Handle(AccountingPostingFailedV1 message, ILogger<PublishedAccountingEvent> logger) =>
        LogFailed(logger, message.SourceEventId, message.ReasonCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Harness: accounting event {EventId} failed ({Reason}).")]
    private static partial void LogFailed(ILogger logger, Guid eventId, string reason);
}
