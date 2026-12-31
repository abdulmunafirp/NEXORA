using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Nexora.AccountingEngine.Domain.AutoPosting;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.Contracts.IntegrationEvents.Accounting;

namespace Nexora.AccountingEngine.Application.AutoPosting;

/// <summary>
/// Consumes accounting events (AccountingEventMapping.md §1.4): a known event id is acknowledged and ignored (exit X1); a
/// business failure becomes a posting exception (acknowledged, <c>AccountingPostingFailedV1</c>); a dependency outage is
/// rethrown so Wolverine retries and finally dead-letters (nothing half-posted). Messages have no user: no data scope.
/// </summary>
/// <remarks>
/// Public on purpose: Wolverine's generated handler code cannot reference internal types. A singleton without scoped
/// dependencies: each event gets its own consumer scope (<see cref="ConsumerScopes.CreateConsumerScope"/>).
/// </remarks>
public sealed partial class AccountingEventConsumer(IServiceScopeFactory scopes, ILogger<AccountingEventConsumer> logger)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task ConsumeAsync(AccountingEventPayload payload, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateConsumerScope();
        using var system = scope.ServiceProvider.GetRequiredService<IDataScope>().IgnoreDataScope("accounting event: no user; the event names the company and branch");
        using var actor = SystemActor.Enter(AutoPostingOptions.SystemActor);
        var pipeline = scope.ServiceProvider.GetRequiredService<AutoPostingPipeline>();
        if (await pipeline.Repository.GetProcessedAsync(payload.EventId, cancellationToken) is not null)
        {
            LogDuplicate(logger, payload.EventId, payload.EventCode);
            return;
        }

        try
        {
            var (_, number) = await pipeline.PostAsync(payload, journalId =>
            {
                pipeline.Repository.Add(Processed(payload, ProcessingOutcomes.Posted, journalId));
                return Task.CompletedTask;
            }, cancellationToken);
            LogPosted(logger, payload.EventId, payload.EventCode, number);
        }
        catch (PostingFailure failure)
        {
            await RecordExceptionAsync(payload, failure, cancellationToken);
        }
    }

    /// <summary>In a fresh scope (the failed transaction's changes are discarded): exception, idempotency row, failure event, audit.</summary>
    private async Task RecordExceptionAsync(AccountingEventPayload payload, PostingFailure failure, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateConsumerScope();
        var services = scope.ServiceProvider;
        var d = payload.Document;
        var exception = PostingException.Open(payload.OrganizationId, d?.OrganizationUnitId is { } unit && unit != Guid.Empty ? unit : payload.OrganizationId, payload.EventId, payload.EventCode,
            d?.SourceDocumentId ?? string.Empty, d?.DocumentDate ?? default, JsonSerializer.Serialize(payload, Json), failure.ReasonCode, failure.Message);
        var repository = services.GetRequiredService<IAutoPostingRepository>();
        repository.Add(exception);
        repository.Add(Processed(payload, ProcessingOutcomes.Exception, null));
        await services.GetRequiredService<IIntegrationEventPublisher>().PublishAsync(
            new AccountingPostingFailedV1(payload.EventId, d?.SourceDocumentId ?? string.Empty, failure.ReasonCode, failure.Message) { OrganizationId = payload.OrganizationId, UserId = AutoPostingOptions.SystemActor });
        await services.GetRequiredService<IAuditPublisher>().RecordAsync(ExceptionAudit.Entry("accounts.posting-exception.created", exception, $"{payload.EventCode} {d?.DocumentNumber}: {failure.ReasonCode}."), cancellationToken);
        await services.GetRequiredService<IUnitOfWork>().SaveChangesAsync(cancellationToken);
        LogException(logger, payload.EventId, payload.EventCode, failure.ReasonCode);
    }

    public static ProcessedAccountingEvent Processed(AccountingEventPayload payload, string outcome, Guid? journalId) =>
        ProcessedAccountingEvent.Record(payload.EventId, payload.OrganizationId, payload.EventCode, payload.Document?.SourceModule ?? string.Empty, payload.Document?.SourceDocumentType ?? string.Empty,
            payload.Document?.SourceDocumentId ?? string.Empty, payload.Document?.DocumentDate ?? default, outcome, journalId, DateTimeOffset.UtcNow);

    [LoggerMessage(Level = LogLevel.Information, Message = "Accounting event {EventId} ({EventCode}) already processed; ignored.")]
    private static partial void LogDuplicate(ILogger logger, Guid eventId, string eventCode);

    [LoggerMessage(Level = LogLevel.Information, Message = "Accounting event {EventId} ({EventCode}) posted as {Number}.")]
    private static partial void LogPosted(ILogger logger, Guid eventId, string eventCode, string number);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Accounting event {EventId} ({EventCode}) became a posting exception: {Reason}.")]
    private static partial void LogException(ILogger logger, Guid eventId, string eventCode, string reason);
}

/// <summary>Audit entries of posting exceptions (category Transaction).</summary>
public static class ExceptionAudit
{
    public static AuditEntry Entry(string action, PostingException exception, string summary, IReadOnlyDictionary<string, object?>? values = null) => new()
    {
        Category = AuditCategories.Transaction,
        Action = action,
        Summary = summary,
        EntityType = "PostingException",
        EntityId = exception.Id.ToString(),
        NewValues = values ?? new Dictionary<string, object?> { ["eventCode"] = exception.EventCode, ["sourceEventId"] = exception.SourceEventId, ["reason"] = exception.ReasonCode, ["status"] = exception.Status },
    };
}

public static class CustomerAdvanceReceivedHandler
{
    public static Task Handle(CustomerAdvanceReceivedV1 message, AccountingEventConsumer consumer, CancellationToken cancellationToken) =>
        consumer.ConsumeAsync(AccountingEventPayload.From(message), cancellationToken);
}

public static class SupplierAdvancePaidHandler
{
    public static Task Handle(SupplierAdvancePaidV1 message, AccountingEventConsumer consumer, CancellationToken cancellationToken) =>
        consumer.ConsumeAsync(AccountingEventPayload.From(message), cancellationToken);
}

public static class SalesInvoicePostedHandler
{
    public static Task Handle(SalesInvoicePostedV1 message, AccountingEventConsumer consumer, CancellationToken cancellationToken) =>
        consumer.ConsumeAsync(AccountingEventPayload.From(message), cancellationToken);
}

public static class PurchaseInvoicePostedHandler
{
    public static Task Handle(PurchaseInvoicePostedV1 message, AccountingEventConsumer consumer, CancellationToken cancellationToken) =>
        consumer.ConsumeAsync(AccountingEventPayload.From(message), cancellationToken);
}

public static class StockAdjustmentPostedHandler
{
    public static Task Handle(StockAdjustmentPostedV1 message, AccountingEventConsumer consumer, CancellationToken cancellationToken) =>
        consumer.ConsumeAsync(AccountingEventPayload.From(message), cancellationToken);
}

public static class MetalLossPostedHandler
{
    public static Task Handle(MetalLossPostedV1 message, AccountingEventConsumer consumer, CancellationToken cancellationToken) =>
        consumer.ConsumeAsync(AccountingEventPayload.From(message), cancellationToken);
}

/// <summary>Supplier bills (SupplierBills.md §1.10): the Gross credit to the supplier's payable becomes an Invoice open item.</summary>
public static class PurchaseBillAccountingPostedHandler
{
    public static Task Handle(PurchaseBillAccountingPostedV1 message, AccountingEventConsumer consumer, CancellationToken cancellationToken) =>
        consumer.ConsumeAsync(AccountingEventPayload.From(message), cancellationToken);
}
/// <summary>Supplier payments (SupplierPayments.md §1.4–§1.5): the allocations by document ref are applied exactly in the posting transaction.</summary>
public static class SupplierPaymentAccountingPostedHandler
{
    public static Task Handle(SupplierPaymentAccountingPostedV1 message, AccountingEventConsumer consumer, CancellationToken cancellationToken) =>
        consumer.ConsumeAsync(AccountingEventPayload.From(message), cancellationToken);
}

/// <summary>Purchase returns (SupplierBills.md §2.4): the party debit becomes a CreditNote settling the bill as far as it is still open.</summary>
public static class PurchaseReturnAccountingPostedHandler
{
    public static Task Handle(PurchaseReturnAccountingPostedV1 message, AccountingEventConsumer consumer, CancellationToken cancellationToken) =>
        consumer.ConsumeAsync(AccountingEventPayload.From(message), cancellationToken);
}

/// <summary>Karigar metal issues and returns (KarigarJobWork.md §1.3, <c>JOBWORK_METAL_ISSUED</c>): fixed accounts, one line per item category.</summary>
public static class JobWorkMetalAccountingPostedHandler
{
    public static Task Handle(JobWorkMetalAccountingPostedV1 message, AccountingEventConsumer consumer, CancellationToken cancellationToken) =>
        consumer.ConsumeAsync(AccountingEventPayload.From(message), cancellationToken);
}

/// <summary>Job-work receipts (KarigarJobWork.md §1.4, <c>JOBWORK_METAL_RECEIVED</c>): pieces at cost against consumed karigar metal, owed metal and accrued charges.</summary>
public static class JobWorkReceiptAccountingPostedHandler
{
    public static Task Handle(JobWorkReceiptAccountingPostedV1 message, AccountingEventConsumer consumer, CancellationToken cancellationToken) =>
        consumer.ConsumeAsync(AccountingEventPayload.From(message), cancellationToken);
}

/// <summary>Fine-gold settlements (KarigarJobWork.md §2.2, <c>METAL_SETTLEMENT_POSTED</c>): metal payable relieved against the inventory given and the gain or loss.</summary>
public static class MetalSettlementAccountingPostedHandler
{
    public static Task Handle(MetalSettlementAccountingPostedV1 message, AccountingEventConsumer consumer, CancellationToken cancellationToken) =>
        consumer.ConsumeAsync(AccountingEventPayload.From(message), cancellationToken);
}

/// <summary>Old-gold receipts (OldGoldExchange.md §4.1, <c>OLD_GOLD_RECEIVED</c>, C14a): the old gold received against the payment or the customer metal payable.</summary>
public static class OldGoldReceivedAccountingPostedHandler
{
    public static Task Handle(OldGoldReceivedAccountingPostedV1 message, AccountingEventConsumer consumer, CancellationToken cancellationToken) =>
        consumer.ConsumeAsync(AccountingEventPayload.From(message), cancellationToken);
}

/// <summary>Old-gold balance returns (OldGoldExchange.md §4.3, <c>OLD_GOLD_BALANCE_RETURNED</c>, C14b): the payable released against the payment or the gold issued.</summary>
public static class OldGoldBalanceReturnedAccountingPostedHandler
{
    public static Task Handle(OldGoldBalanceReturnedAccountingPostedV1 message, AccountingEventConsumer consumer, CancellationToken cancellationToken) =>
        consumer.ConsumeAsync(AccountingEventPayload.From(message), cancellationToken);
}

/// <summary>Sales order cancellations (SalesOrders.md §4.2, <c>SALES_ORDER_CANCELLED</c>): refund and forfeit settle the advance receipts exactly.</summary>
public static class SalesOrderCancellationAccountingPostedHandler
{
    public static Task Handle(SalesOrderCancellationAccountingPostedV1 message, AccountingEventConsumer consumer, CancellationToken cancellationToken) =>
        consumer.ConsumeAsync(AccountingEventPayload.From(message), cancellationToken);
}

/// <summary>Sales tax invoices (SalesInvoices.md §4.1, <c>SALES_TAX_INVOICE_POSTED</c>): revenue, taxes and the tenders, settled in the same journal.</summary>
public static class SalesTaxInvoiceAccountingPostedHandler
{
    public static Task Handle(SalesTaxInvoiceAccountingPostedV1 message, AccountingEventConsumer consumer, CancellationToken cancellationToken) =>
        consumer.ConsumeAsync(AccountingEventPayload.From(message), cancellationToken);
}

/// <summary>Customer receipts (SalesReturnsAndReceipts.md §2.4, <c>CUSTOMER_RECEIPT_RECEIVED</c>): money received settles the named invoices exactly.</summary>
public static class CustomerReceiptAccountingPostedHandler
{
    public static Task Handle(CustomerReceiptAccountingPostedV1 message, AccountingEventConsumer consumer, CancellationToken cancellationToken) =>
        consumer.ConsumeAsync(AccountingEventPayload.From(message), cancellationToken);
}

/// <summary>Customer refunds (SalesReturnsAndReceipts.md §3, <c>CUSTOMER_REFUND_PAID</c>): money paid back settles the named credit items exactly.</summary>
public static class CustomerRefundAccountingPostedHandler
{
    public static Task Handle(CustomerRefundAccountingPostedV1 message, AccountingEventConsumer consumer, CancellationToken cancellationToken) =>
        consumer.ConsumeAsync(AccountingEventPayload.From(message), cancellationToken);
}

/// <summary>Sales returns (SalesReturnsAndReceipts.md §5.4, <c>SALES_RETURN_POSTED</c>): the credit note, its refunds settled in the journal, the rest to the invoice.</summary>
public static class SalesReturnAccountingPostedHandler
{
    public static Task Handle(SalesReturnAccountingPostedV1 message, AccountingEventConsumer consumer, CancellationToken cancellationToken) =>
        consumer.ConsumeAsync(AccountingEventPayload.From(message), cancellationToken);
}

/// <summary>Cost-of-sales reversal (SalesReturnsAndReceipts.md §5.4, <c>STOCK_RETURNED_FROM_SALE</c>): published by Inventory when it took a return's pieces back.</summary>
public static class StockReturnedFromSaleHandler
{
    public static Task Handle(StockReturnedFromSaleV1 message, AccountingEventConsumer consumer, CancellationToken cancellationToken) =>
        consumer.ConsumeAsync(AccountingEventPayload.From(message), cancellationToken);
}

/// <summary>Cost of sales (SalesInvoices.md §4.2, <c>STOCK_ISSUED_FOR_SALE</c>): published by Inventory when it issued an invoice's pieces.</summary>
public static class StockIssuedForSaleHandler
{
    public static Task Handle(StockIssuedForSaleV1 message, AccountingEventConsumer consumer, CancellationToken cancellationToken) =>
        consumer.ConsumeAsync(AccountingEventPayload.From(message), cancellationToken);
}
