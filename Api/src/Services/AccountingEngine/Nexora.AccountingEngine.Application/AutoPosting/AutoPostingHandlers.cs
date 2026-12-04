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
