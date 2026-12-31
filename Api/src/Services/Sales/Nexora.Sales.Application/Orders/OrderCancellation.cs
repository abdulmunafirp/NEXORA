using FluentValidation;
using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents.Accounting;
using Nexora.Contracts.IntegrationEvents.Purchasing;
using Nexora.Contracts.IntegrationEvents.Sales;
using Nexora.Contracts.IntegrationEvents.Workflow;
using Nexora.Sales.Application.Invoices;
using Nexora.Sales.Application.Organizations;
using Nexora.Sales.Application.Receipts;
using Nexora.Sales.Application.Returns;
using Nexora.Sales.Domain.Orders;

namespace Nexora.Sales.Application.Orders;

/// <summary>
/// <c>POST orders/{id}/cancel</c>: a draft (C8a, <c>sales.order.create</c>) or a confirmed order (C8b, <c>sales.order.cancel</c>). An order holding
/// advances splits them into a refund (mode, account) and a forfeit (SO-R12).
/// </summary>
public sealed record CancelSalesOrder(
    Guid Id, string? Reason, uint RowVersion, decimal? RefundAmount = null, decimal? ForfeitAmount = null, string? RefundMode = null, Guid? RefundBankAccountId = null);

public sealed class CancelSalesOrderValidator : AbstractValidator<CancelSalesOrder>
{
    public CancelSalesOrderValidator()
    {
        RuleFor(c => c.Reason).NotEmpty().WithMessage("Enter the reason for the cancellation.").MaximumLength(SalesOrder.ReasonMaxLength);
        RuleFor(c => c.RefundAmount).Must(a => a is null || (a >= 0m && decimal.Round(a.Value, 2) == a.Value)).WithErrorCode(SalesErrors.CancelSplitInvalid)
            .WithMessage("The refund is zero or more, 2 decimals.");
        RuleFor(c => c.ForfeitAmount).Must(a => a is null || (a >= 0m && decimal.Round(a.Value, 2) == a.Value)).WithErrorCode(SalesErrors.CancelSplitInvalid)
            .WithMessage("The forfeit is zero or more, 2 decimals.");
        RuleFor(c => c.RefundMode).Must(m => m is null || AdvanceModes.All.Contains(m)).WithErrorCode(SalesErrors.AdvanceAccountInvalid)
            .WithMessage("The refund mode is Cash, Card, Upi, BankTransfer or Cheque.");
    }
}

/// <summary><c>POST orders/{id}/retry-job-order</c> (<c>sales.order.confirm</c>): asks Purchasing again after a refused job order.</summary>
public sealed record RetrySalesJobOrder(Guid Id, uint RowVersion);

/// <summary>Workflow type of the cancellation of an order holding advances (E-C8-8).</summary>
public static class SalesApprovalTypes
{
    public const string OrderCancel = "sales.order.cancel";
}

/// <summary>
/// Cancellation of sales orders (SalesOrders.md §2.2 step 6): drafts and confirmed orders without advance at once; with advance through
/// Workflow <c>sales.order.cancel</c> (amount = advance held; no rule → automatic). Every cancellation publishes <c>SalesOrderCancelledV1</c>
/// (Purchasing cancels a linked job order when allowed; Sales releases the reserved pieces). Also <i>Retry job order</i>.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class SalesOrderCancellationService(
    CompanyGuard guard, IOrderRepository orders, ISalesOrganizationRepository units, SalesOrderAdvanceService advances, IPermissionProbe permissions,
    IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, ICurrentUser currentUser, SalesOrderQueryService queries, TimeProvider clock)
{
    private string Actor => currentUser.UserId ?? "system";

    public Task<SalesOrderDto> CancelAsync(CancelSalesOrder command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var order = await OrderAccess.RequireAsync(orders, company, command.Id, command.RowVersion, cancellationToken);
        var reason = command.Reason?.Trim() ?? string.Empty;
        var now = clock.GetUtcNow();
        if (order.Status == SalesOrderStatuses.Draft)
        {
            await RequirePermissionAsync(SalesPermissions.OrderCreate, "Cancelling a draft", cancellationToken);
            order.CancelDraft(reason, Actor, now);
            await CancelledAsync(order, "sales.order.cancelled", cancellationToken);
        }
        else
        {
            // The status first: a cancelled or pending order answers 409 to anyone who may open it, whatever their keys.
            order.EnsureStatus(SalesOrderStatuses.Confirmed, SalesOrderStatuses.InProduction, SalesOrderStatuses.Ready);
            await RequirePermissionAsync(SalesPermissions.OrderCancel, "Cancelling a confirmed order", cancellationToken);
            if (order.AdvanceHeld <= 0m)
            {
                order.Cancel(reason, Actor, now);
                await CancelledAsync(order, "sales.order.cancelled", cancellationToken);
            }
            else
            {
                await RequestAsync(company, order, command, reason, cancellationToken);
            }
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(order, cancellationToken);
    });

    public Task<SalesOrderDto> RetryJobOrderAsync(RetrySalesJobOrder command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var order = await OrderAccess.RequireAsync(orders, company, command.Id, command.RowVersion, cancellationToken);
        order.RetryJobOrder();
        await publisher.PublishAsync(SalesOrderService.Confirmed(order));
        await audit.RecordAsync(SalesOrderService.Entry("sales.order.job-order-retried", order), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(order, cancellationToken);
    });

    /// <summary>The order is cancelled: outbox <c>SalesOrderCancelledV1</c> (job order, reserved pieces) and audit.</summary>
    private async Task CancelledAsync(SalesOrder order, string action, CancellationToken cancellationToken)
    {
        await publisher.PublishAsync(new SalesOrderCancelledV1(order.Id, order.Number, order.CancelReason ?? string.Empty) { OrganizationId = order.OrganizationId });
        await audit.RecordAsync(SalesOrderService.Entry(action, order), cancellationToken);
    }

    /// <summary>Refund / forfeit split (exact), the refund account of the branch, <c>CancelPending</c> and <c>ApprovalRequestedV1</c>.</summary>
    private async Task RequestAsync(Domain.Organizations.SalesOrganization company, SalesOrder order, CancelSalesOrder command, string reason,
        CancellationToken cancellationToken)
    {
        var refund = command.RefundAmount ?? 0m;
        var forfeit = command.ForfeitAmount ?? 0m;
        if (refund + forfeit != order.AdvanceHeld)
        {
            throw SalesValidation.Invalid(SalesErrors.CancelSplitInvalid, "refundAmount",
                $"Refund and forfeit add up to the advance held ({SalesFormat.Number(SalesOrderQueryService.Money(order.AdvanceHeld))}).");
        }

        BankAccountRef? account = null;
        if (refund > 0m)
        {
            if (command.RefundMode is null || command.RefundBankAccountId is not { } accountId)
            {
                throw SalesValidation.Invalid(SalesErrors.AdvanceAccountInvalid, "refundBankAccountId", "A refund needs its mode and account.");
            }

            account = await advances.RequireAccountAsync(company, order.OrganizationUnitId, command.RefundMode, accountId, "refundBankAccountId", cancellationToken);
        }

        var unit = await units.GetAsync(order.OrganizationUnitId, cancellationToken) ?? throw new NotFoundException("Organisation", order.OrganizationUnitId);
        var currency = company.BaseCurrencyCode
            ?? throw SalesValidation.Invalid(SalesErrors.UnitInvalid, "unitId", "The company has no base currency; approvals need one.");
        var submissionId = Guid.CreateVersion7();
        order.RequestCancel(reason, refund, forfeit, command.RefundMode, account, submissionId);
        var amount = SalesOrderQueryService.Money(order.AdvanceHeld);
        var description = $"{order.Number} - {order.CustomerName} - refund {SalesFormat.Number(refund)} / forfeit {SalesFormat.Number(forfeit)} {currency}";
        await publisher.PublishAsync(new ApprovalRequestedV1(
            submissionId, SalesApprovalTypes.OrderCancel, order.Id, unit.Id, SalesOrganizationResolver.PathIds(unit), amount, currency,
            Guid.TryParse(currentUser.UserId, out var userId) ? userId : Guid.Empty, ApprovalRequiredWithoutRule: false,
            new ApprovalSummary(order.Number ?? order.DraftRef, order.BookingDate, description.Length <= 200 ? description : description[..200], order.Lines.Count))
        {
            OrganizationId = company.Id,
        });
        await audit.RecordAsync(SalesOrderService.Entry("sales.order.cancel-requested", order), cancellationToken);
    }

    private async Task RequirePermissionAsync(string permission, string what, CancellationToken cancellationToken)
    {
        if (!await permissions.HasAsync(permission, cancellationToken))
        {
            throw new ForbiddenAccessException($"{what} needs {permission}.");
        }
    }
}

/// <summary>
/// Answers of other services for sales orders, each idempotent (inbox) under a row lock on the order: Workflow (cancellation approved →
/// <c>Cancelled</c>, <c>SALES_ORDER_CANCELLED</c>; rejected → previous status), Accounting Engine (advance or cancellation journal), Purchasing
/// (job order created / refused / changed, forwards only) and the release of reserved pieces after a cancellation.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class SalesOrderAnswers(
    IOrderRepository orders, IInvoiceRepository invoices, ICustomerMoneyRepository customerMoney, ISalesReturnRepository salesReturns, OldGold.IOldGoldRepository oldGold, IStockReservations stock, IIntegrationEventPublisher publisher, IAuditPublisher audit,
    IProcessedEventStore processedEvents, IUnitOfWork unitOfWork, IDataScope dataScope, TimeProvider clock, ILogger<SalesOrderAnswers> logger)
{
    public const string WorkflowActor = "system:workflow";
    public const string PurchasingActor = "system:purchasing";

    public async Task ApprovalAsync(Guid eventId, string consumer, Guid orderId, Guid submissionId, bool approved, string? by, string? comment, DateTimeOffset at,
        CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(eventId, consumer, cancellationToken))
        {
            return;
        }

        var actor = by ?? WorkflowActor;
        using var system = SystemActor.Enter(actor);
        using var scope = dataScope.IgnoreDataScope("Workflow answer for a sales order cancellation (message consumer without a user)");
        await using var transaction = await orders.BeginTransactionAsync(cancellationToken);
        await orders.LockAsync(orderId, cancellationToken);
        var order = await orders.GetBySubmissionAsync(submissionId, cancellationToken);
        if (order is not null && order.Id == orderId && order.Status == SalesOrderStatuses.CancelPending)
        {
            if (approved)
            {
                order.ApproveCancel(actor, at);
                await publisher.PublishAsync(new SalesOrderCancelledV1(order.Id, order.Number, order.CancelReason ?? string.Empty) { OrganizationId = order.OrganizationId });
                var accounting = CancellationAccounting(order);
                orders.AddAccountingEvent(SalesAccountingEvent.ForCancellation(accounting.EventId, order, at));
                await publisher.PublishAsync(accounting);
                await audit.RecordAsync(SalesOrderService.Entry("sales.order.cancelled", order) with { UserId = actor, OrganizationId = order.OrganizationId }, cancellationToken);
            }
            else
            {
                order.RejectCancel(string.IsNullOrWhiteSpace(comment) ? "Rejected in the approval workflow." : comment.Trim());
                await audit.RecordAsync(SalesOrderService.Entry("sales.order.cancel-rejected", order) with { UserId = actor, OrganizationId = order.OrganizationId },
                    cancellationToken);
            }
        }

        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>An Engine answer for an event Sales published (advance, cancellation, C9 invoice, C10a receipt or refund, C10b return); events of other services are ignored.</summary>
    public async Task AccountingAsync(Guid eventId, string consumer, Guid sourceEventId, Action<SalesAccountingEvent, IAccountingAnswered?, DateTimeOffset> apply,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(apply);
        if (await processedEvents.HasBeenProcessedAsync(eventId, consumer, cancellationToken))
        {
            return;
        }

        using var scope = dataScope.IgnoreDataScope("Accounting Engine answer for a Sales document (message consumer without a user)");
        await using var transaction = await orders.BeginTransactionAsync(cancellationToken);
        if (await orders.GetAccountingEventAsync(sourceEventId, cancellationToken) is { } accounting)
        {
            IAccountingAnswered? owner = null;
            if (accounting.AdvanceId is { } advanceId)
            {
                await orders.LockAdvanceAsync(advanceId, cancellationToken);
                owner = await orders.GetAdvanceAnyScopeAsync(advanceId, cancellationToken);
            }
            else if (accounting.OrderId is { } orderId)
            {
                await orders.LockAsync(orderId, cancellationToken);
                owner = await orders.GetAnyScopeAsync(orderId, cancellationToken);
            }
            else if (accounting.InvoiceId is { } invoiceId)
            {
                await invoices.LockAsync(invoiceId, cancellationToken);
                owner = await invoices.GetAnyScopeAsync(invoiceId, cancellationToken);
            }
            else if ((accounting.ReceiptId ?? accounting.RefundId) is { } documentId)
            {
                await customerMoney.LockAsync(documentId, cancellationToken);
                owner = await customerMoney.GetAnyScopeAsync(documentId, cancellationToken);
            }
            else if (accounting.ReturnId is { } returnId)
            {
                await salesReturns.LockAsync(returnId, cancellationToken);
                owner = await salesReturns.GetAnyScopeAsync(returnId, cancellationToken);
            }
            else if (accounting.OldGoldReceiptId is { } receiptId)
            {
                await oldGold.LockAsync(receiptId, cancellationToken);
                owner = await oldGold.GetAnyScopeAsync(receiptId, cancellationToken);
            }
            else if (accounting.OldGoldReturnId is { } oldGoldReturnId)
            {
                await oldGold.LockReturnAsync(oldGoldReturnId, cancellationToken);
                owner = await oldGold.GetReturnAnyScopeAsync(oldGoldReturnId, cancellationToken);
            }

            apply(accounting, owner, clock.GetUtcNow());
        }

        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>A Purchasing answer about the order's job order; <paramref name="apply"/> returns false when nothing changed.</summary>
    public async Task JobOrderAsync(Guid eventId, string consumer, Guid orderId, Func<SalesOrder, DateTimeOffset, bool> apply, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(apply);
        if (await processedEvents.HasBeenProcessedAsync(eventId, consumer, cancellationToken))
        {
            return;
        }

        using var system = SystemActor.Enter(PurchasingActor);
        using var scope = dataScope.IgnoreDataScope("Purchasing answer for a sales order (message consumer without a user)");
        await using var transaction = await orders.BeginTransactionAsync(cancellationToken);
        await orders.LockAsync(orderId, cancellationToken);
        if (await orders.GetAnyScopeAsync(orderId, cancellationToken) is { } order && apply(order, clock.GetUtcNow()))
        {
            await audit.RecordAsync(SalesAudit.Entry("sales.order.job-order-changed",
                    $"Sales order {order.Number}: job order {order.JobOrderNumber ?? "-"} {order.JobOrderStatus}.", order.Id, null, new Dictionary<string, object?>
                    {
                        ["status"] = order.Status,
                        ["jobOrderStatus"] = order.JobOrderStatus,
                        ["jobOrderId"] = order.JobOrderId,
                        ["jobOrderNumber"] = order.JobOrderNumber,
                        ["jobOrderMessage"] = order.JobOrderMessage,
                    }) with { UserId = PurchasingActor, OrganizationId = order.OrganizationId }, cancellationToken);
        }

        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Releases the pieces reserved for a cancelled Stock Reservation order (L25). Inventory unanswered → the message is retried, so a
    /// cancellation never waits for Inventory and no reservation is left behind.
    /// </summary>
    public async Task ReleaseAsync(Guid eventId, string consumer, Guid organizationId, Guid orderId, CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(eventId, consumer, cancellationToken))
        {
            return;
        }

        using var scope = dataScope.IgnoreDataScope("Release of the pieces of a cancelled sales order (message consumer without a user)");
        var order = await orders.GetAnyScopeAsync(orderId, cancellationToken);
        if (order is { OrderType: SalesOrderTypes.StockReservation, Status: SalesOrderStatuses.Cancelled })
        {
            var released = await stock.ReleaseAsync(organizationId, SalesOrderService.LockOwnerType, order.Id, cancellationToken);
            logger.LogInformation("Released {Count} piece(s) of cancelled sales order {OrderId}.", released, order.Id);
        }

        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// <c>SALES_ORDER_CANCELLED</c> v1 (§4.2): <c>AdvanceRefunded</c> and <c>AdvanceForfeited</c> (zero lines left out); allocations = each
    /// advance receipt with its amount (exact), so the Advance open items close in the same journal. Refund account and mode from the request.
    /// </summary>
    public static SalesOrderCancellationAccountingPostedV1 CancellationAccounting(SalesOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        var lines = new List<AccountingComponentLine>();
        if (SalesOrderQueryService.Money(order.RefundAmount) is > 0m and var refund)
        {
            lines.Add(new AccountingComponentLine("AdvanceRefunded", refund, null));
        }

        if (SalesOrderQueryService.Money(order.ForfeitAmount) is > 0m and var forfeit)
        {
            lines.Add(new AccountingComponentLine("AdvanceForfeited", forfeit, null));
        }

        // C10a: only what each advance still holds (a part refunded by a customer refund is already settled in the Engine).
        var allocations = order.Advances.OrderBy(a => a.Number, StringComparer.Ordinal).Where(a => a.Remaining > 0m)
            .Select(a => new AccountingAllocation(a.Number, SalesOrderQueryService.Money(a.Remaining))).ToList();
        var narration = $"Cancellation of {order.Number} - {order.CustomerName}";
        var document = new AccountingSourceDocument(
            order.OrganizationUnitId, SalesOrderAdvanceService.SourceModule, SalesDocumentTypes.SalesOrderCancellation, order.Id.ToString(), order.Number!,
            DateOnly.FromDateTime((order.CancelledAt ?? DateTimeOffset.UtcNow).UtcDateTime), narration.Length <= 300 ? narration : narration[..300], order.CustomerId,
            order.RefundBankAccountId, order.RefundMode, null);
        return new SalesOrderCancellationAccountingPostedV1(document, lines, allocations) { OrganizationId = order.OrganizationId };
    }
}

public static class SalesOrderCancellationHandler
{
    public static Task<SalesOrderDto> Handle(CancelSalesOrder command, SalesOrderCancellationService service, CancellationToken cancellationToken) =>
        service.CancelAsync(command, cancellationToken);

    public static Task<SalesOrderDto> Handle(RetrySalesJobOrder command, SalesOrderCancellationService service, CancellationToken cancellationToken) =>
        service.RetryJobOrderAsync(command, cancellationToken);
}

/// <summary>
/// <c>ApprovalCompletedV1</c> of <c>sales.order.cancel</c> (the order is cancelled) or, C9, of <c>sales.invoice</c> (the invoice is posted);
/// last approver or <c>system:workflow</c>. C10a: <c>sales.receipt</c> / <c>sales.refund</c> (the document is posted); C10b: <c>sales.return</c>;
/// C14a: <c>sales.old-gold</c>.
/// </summary>
public static class SalesApprovalCompletedHandler
{
    public const string ConsumerName = "sales.approval-completed";

    public static Task Handle(ApprovalCompletedV1 completed, SalesOrderAnswers answers, SalesInvoiceAnswers invoiceAnswers, CustomerMoneyAnswers moneyAnswers,
        SalesReturnAnswers returnAnswers, OldGold.OldGoldAnswers oldGoldAnswers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(completed);
        var by = completed.ApprovedBy.Count > 0 ? completed.ApprovedBy[^1].ToString() : null;
        return completed.TransactionType switch
        {
            SalesApprovalTypes.OrderCancel => answers.ApprovalAsync(completed.EventId, ConsumerName, completed.TransactionId, completed.SubmissionId, approved: true, by, null,
                completed.OccurredAt, cancellationToken),
            InvoiceApprovalTypes.InvoicePost => invoiceAnswers.ApprovalAsync(completed.EventId, ConsumerName, completed.TransactionId, completed.SubmissionId, approved: true, by,
                null, cancellationToken),
            CustomerMoneyApprovalTypes.ReceiptPost or CustomerMoneyApprovalTypes.RefundPost => moneyAnswers.ApprovalAsync(completed.EventId, ConsumerName,
                completed.TransactionId, completed.SubmissionId, approved: true, by, null, cancellationToken),
            SalesReturnApprovalTypes.ReturnPost => returnAnswers.ApprovalAsync(completed.EventId, ConsumerName, completed.TransactionId, completed.SubmissionId, approved: true,
                by, null, cancellationToken),
            OldGold.OldGoldApprovalTypes.OldGold => oldGoldAnswers.ApprovalAsync(completed.EventId, ConsumerName, completed.TransactionId, completed.SubmissionId,
                approved: true, by, null, cancellationToken),
            _ => Task.CompletedTask,
        };
    }
}

/// <summary>
/// <c>ApprovalRejectedV1</c>: an order keeps its previous status; C9, an invoice goes back to <c>Draft</c> with the comment; C10a, a receipt or
/// refund is <c>Rejected</c> with the comment; C10b, a sales return too; C14a, an old-gold receipt goes back to <c>Draft</c>.
/// </summary>
public static class SalesApprovalRejectedHandler
{
    public const string ConsumerName = "sales.approval-rejected";

    public static Task Handle(ApprovalRejectedV1 rejected, SalesOrderAnswers answers, SalesInvoiceAnswers invoiceAnswers, CustomerMoneyAnswers moneyAnswers,
        SalesReturnAnswers returnAnswers, OldGold.OldGoldAnswers oldGoldAnswers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rejected);
        return rejected.TransactionType switch
        {
            SalesApprovalTypes.OrderCancel => answers.ApprovalAsync(rejected.EventId, ConsumerName, rejected.TransactionId, rejected.SubmissionId, approved: false,
                rejected.RejectedBy?.ToString(), rejected.Comment, rejected.OccurredAt, cancellationToken),
            InvoiceApprovalTypes.InvoicePost => invoiceAnswers.ApprovalAsync(rejected.EventId, ConsumerName, rejected.TransactionId, rejected.SubmissionId, approved: false,
                rejected.RejectedBy?.ToString(), rejected.Comment, cancellationToken),
            CustomerMoneyApprovalTypes.ReceiptPost or CustomerMoneyApprovalTypes.RefundPost => moneyAnswers.ApprovalAsync(rejected.EventId, ConsumerName,
                rejected.TransactionId, rejected.SubmissionId, approved: false, rejected.RejectedBy?.ToString(), rejected.Comment, cancellationToken),
            SalesReturnApprovalTypes.ReturnPost => returnAnswers.ApprovalAsync(rejected.EventId, ConsumerName, rejected.TransactionId, rejected.SubmissionId, approved: false,
                rejected.RejectedBy?.ToString(), rejected.Comment, cancellationToken),
            OldGold.OldGoldApprovalTypes.OldGold => oldGoldAnswers.ApprovalAsync(rejected.EventId, ConsumerName, rejected.TransactionId, rejected.SubmissionId,
                approved: false, rejected.RejectedBy?.ToString(), rejected.Comment, cancellationToken),
            _ => Task.CompletedTask,
        };
    }
}

public static class SalesAccountingPostingCompletedHandler
{
    public const string ConsumerName = "sales.accounting-posting-completed";

    public static Task Handle(AccountingPostingCompletedV1 completed, SalesOrderAnswers answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(completed);
        return answers.AccountingAsync(completed.EventId, ConsumerName, completed.SourceEventId, (e, owner, at) =>
        {
            e.Completed(completed.JournalId, completed.JournalNumber, at);
            owner?.AccountingCompleted(completed.JournalId, completed.JournalNumber);
        }, cancellationToken);
    }
}

public static class SalesAccountingPostingFailedHandler
{
    public const string ConsumerName = "sales.accounting-posting-failed";

    public static Task Handle(AccountingPostingFailedV1 failed, SalesOrderAnswers answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(failed);
        return answers.AccountingAsync(failed.EventId, ConsumerName, failed.SourceEventId, (e, owner, at) =>
        {
            e.Failed(failed.ReasonCode, failed.Message, at);
            owner?.AccountingFailed(failed.ReasonCode, failed.Message);
        }, cancellationToken);
    }
}

/// <summary>Purchasing made (or already holds) the Draft job order of a confirmed order (L20).</summary>
public static class SalesJobOrderCreatedHandler
{
    public const string ConsumerName = "sales.job-order-created";

    public static Task Handle(SalesJobOrderCreatedV1 created, SalesOrderAnswers answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(created);
        return answers.JobOrderAsync(created.EventId, ConsumerName, created.SalesOrderId,
            (order, _) => order.JobOrderCreated(created.JobOrderId, created.JobOrderReference), cancellationToken);
    }
}

/// <summary>Purchasing refused the job order (karigar no longer a job worker, category without terms…): <i>Retry job order</i>.</summary>
public static class SalesJobOrderRefusedHandler
{
    public const string ConsumerName = "sales.job-order-refused";

    public static Task Handle(SalesJobOrderRefusedV1 refused, SalesOrderAnswers answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(refused);
        return answers.JobOrderAsync(refused.EventId, ConsumerName, refused.SalesOrderId, (order, _) => order.JobOrderRefused(refused.ReasonCode, refused.Message),
            cancellationToken);
    }
}

/// <summary>A linked job order was confirmed (order <c>InProduction</c>), completed (<c>Ready</c>) or cancelled (L21, L22).</summary>
public static class SalesJobOrderStatusChangedHandler
{
    public const string ConsumerName = "sales.job-order-status-changed";

    public static Task Handle(JobOrderStatusChangedV1 changed, SalesOrderAnswers answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(changed);
        return answers.JobOrderAsync(changed.EventId, ConsumerName, changed.SalesOrderId,
            (order, at) => order.JobOrderChanged(changed.JobOrderId, changed.JobOrderReference, changed.Status, changed.Message, SalesOrderAnswers.PurchasingActor, at),
            cancellationToken);
    }
}

/// <summary>Sales' own copy of <c>SalesOrderCancelledV1</c>: releases the pieces of a cancelled Stock Reservation order (L25).</summary>
public static class SalesOrderCancelledReleaseHandler
{
    public const string ConsumerName = "sales.order-cancelled-release";

    public static Task Handle(SalesOrderCancelledV1 cancelled, SalesOrderAnswers answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cancelled);
        return answers.ReleaseAsync(cancelled.EventId, ConsumerName, cancelled.OrganizationId ?? Guid.Empty, cancelled.SalesOrderId, cancellationToken);
    }
}
