using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Sales.Domain.Invoices;
using Nexora.Sales.Domain.OldGold;
using Nexora.Sales.Domain.Orders;
using Nexora.Sales.Domain.Receipts;
using Nexora.Sales.Domain.Returns;

namespace Nexora.Sales.Application;

/// <summary>
/// Maps sales rules to answers (SalesOrders.md §2.3): input rules 400 on their field, state rules 409 (<c>sales.status_invalid</c>, C10b <c>sales.return.line_returned</c> / <c>figures_changed</c> / <c>stock_not_failed</c>,
/// <c>sales.order.line_has_photos</c>, <c>sales.order.job_order_not_failed</c>, <c>allocation.exceeds_open</c>); rate, tax, period, party rules
/// and the sales controls (<c>sales.kyc_required</c>, <c>sales.cash_limit_exceeded</c>, <c>sales.credit_limit_exceeded</c>) stay 422.
/// </summary>
public static class SalesFailures
{
    private static readonly HashSet<string> Conflicts =
        [SalesErrors.StatusInvalid, SalesErrors.LineHasPhotos, SalesErrors.JobOrderNotFailed, InvoiceErrors.StockNotFailed, InvoiceErrors.TaxChanged,
            InvoiceErrors.OrderLineInvoiced, CustomerMoneyErrors.AllocationExceedsOpen, SalesReturnErrors.LineReturned, SalesReturnErrors.FiguresChanged,
            SalesReturnErrors.StockNotFailed, OldGoldErrors.FiguresChanged, OldGoldErrors.StockNotFailed, OldGoldErrors.BalanceInsufficient];

    private static readonly Dictionary<string, string> Input = new(StringComparer.Ordinal)
    {
        [SalesErrors.UnitInvalid] = "unitId",
        [SalesErrors.CustomerInvalid] = "customerId",
        [SalesErrors.KarigarInvalid] = "karigarId",
        [SalesErrors.DatesInvalid] = "promisedDate",
        [SalesErrors.LockDate] = "bookingDate",
        [SalesErrors.TypeInvalid] = "orderType",
        [SalesErrors.LineInvalid] = "lines",
        [SalesErrors.AdvanceInvalid] = "amount",
        [SalesErrors.AdvanceAccountInvalid] = "bankAccountId",
        [SalesErrors.CancelSplitInvalid] = "refundAmount",
        [InvoiceErrors.CustomerInvalid] = "customerId",
        [InvoiceErrors.LineInvalid] = "lines",
        [InvoiceErrors.DiscountInvalid] = "lines",
        [InvoiceErrors.TenderMismatch] = "tenders",
        [InvoiceErrors.AccountInvalid] = "tenders",
        [InvoiceErrors.OrderInvalid] = "orderId",
        [InvoiceErrors.OrderLineMismatch] = "lines",
        [InvoiceErrors.AdvanceInvalid] = "tenders",
        [InvoiceErrors.CreditInvalid] = "tenders",
        [InvoiceErrors.OldGoldInvalid] = "oldGold",
        [InvoiceErrors.OldGoldExceedsMetal] = "oldGold.fineWeight",
        [CustomerMoneyErrors.ReceiptCustomerInvalid] = "customerId",
        [CustomerMoneyErrors.ReceiptAccountInvalid] = "bankAccountId",
        [CustomerMoneyErrors.ReceiptAmountInvalid] = "amount",
        [CustomerMoneyErrors.ReceiptChequeInvalid] = "chequeNumber",
        [CustomerMoneyErrors.ReceiptAllocationInvalid] = "allocations",
        [CustomerMoneyErrors.ReceiptOverAllocated] = "allocations",
        [CustomerMoneyErrors.RefundCustomerInvalid] = "customerId",
        [CustomerMoneyErrors.RefundAccountInvalid] = "bankAccountId",
        [CustomerMoneyErrors.RefundAllocationInvalid] = "allocations",
        [CustomerMoneyErrors.RefundAmountMismatch] = "allocations",
        [CustomerMoneyErrors.RefundReasonRequired] = "reason",
        [SalesReturnErrors.InvoiceInvalid] = "invoiceId",
        [SalesReturnErrors.LineInvalid] = "invoiceLineIds",
        [SalesReturnErrors.TenderMismatch] = "tenders",
        [SalesReturnErrors.AccountInvalid] = "tenders",
        [SalesReturnErrors.CreditInvalid] = "tenders",
        [SalesReturnErrors.ReasonRequired] = "reason",
        [OldGoldErrors.CustomerInvalid] = "customerId",
        [OldGoldErrors.WalkInCredit] = "customerId",
        [OldGoldErrors.WalkInDetails] = "walkInName",
        [OldGoldErrors.SettlementInvalid] = "settlement",
        [OldGoldErrors.LineInvalid] = "lines",
        [OldGoldErrors.MetalMixed] = "lines",
        [OldGoldErrors.AccountInvalid] = "bankAccountId",
        [OldGoldErrors.OrderInvalid] = "orderId",
        [OldGoldErrors.LocationInvalid] = "locationId",
        [OldGoldReturnErrors.ModeInvalid] = "mode",
        [OldGoldReturnErrors.WeightMismatch] = "lines",
        [OldGoldReturnErrors.LotInvalid] = "lines",
        [OldGoldReturnErrors.FineInvalid] = "fineWeight",
    };

    public static async Task<T> RunAsync<T>(Func<Task<T>> body)
    {
        ArgumentNullException.ThrowIfNull(body);
        try
        {
            return await body();
        }
        catch (DomainException ex) when (Conflicts.Contains(ex.Code))
        {
            throw new ConflictException(ex.Code, ex.Message);
        }
        catch (DomainException ex) when (Input.TryGetValue(ex.Code, out var property))
        {
            throw SalesValidation.From(ex, property);
        }
    }
}
