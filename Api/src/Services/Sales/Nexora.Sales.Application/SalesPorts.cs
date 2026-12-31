using FluentValidation;
using FluentValidation.Results;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Domain;
using Nexora.Sales.Domain.Orders;
using Nexora.Sales.Domain.Organizations;
using Nexora.Sales.Domain.Receipts;

namespace Nexora.Sales.Application;

// ---- Persistence ports -----------------------------------------------------------------------------------------------

public interface ISalesOrganizationRepository
{
    Task<SalesOrganization?> GetAsync(Guid id, CancellationToken cancellationToken);

    void Add(SalesOrganization organization);

    Task InsertIfMissingAsync(SalesOrganization organization, CancellationToken cancellationToken);

    /// <summary>The company and every unit below it (path prefix), for the branch pickers.</summary>
    Task<IReadOnlyList<SalesOrganization>> ListSubtreeAsync(SalesOrganization company, CancellationToken cancellationToken);
}

/// <summary>Filter of the order list (shared list conventions).</summary>
public sealed record OrderListFilter(
    string? Search, string? Status, string? OrderType, string? RateOption, Guid? UnitId, Guid? CustomerId, Guid? KarigarId, DateOnly? From, DateOnly? To, string? SortBy,
    bool Descending, int Page, int PageSize);

/// <summary>Sales orders (branch-scoped: the data-scope filter applies to every read of a request).</summary>
public interface IOrderRepository
{
    void Add(SalesOrder order);

    /// <summary>The order with its lines, rate locks and advances (tracked).</summary>
    Task<SalesOrder?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    /// <summary>The order with its lines and locks, without the data scope (consumers acting for the system).</summary>
    Task<SalesOrder?> GetAnyScopeAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The id of the order a line belongs to, in the request's data scope (null when unknown or outside the scope).</summary>
    Task<Guid?> OrderIdOfLineAsync(Guid organizationId, Guid lineId, bool anyScope, CancellationToken cancellationToken);

    /// <summary>Row lock on the order inside the open transaction (confirmation and answers of other services).</summary>
    Task LockAsync(Guid id, CancellationToken cancellationToken);

    Task<(IReadOnlyList<SalesOrder> Items, int Total)> ListAsync(Guid organizationId, OrderListFilter filter, int? limit, CancellationToken cancellationToken);

    /// <summary>
    /// The save must find the order at <paramref name="rowVersion"/>; the order row is always written (modification stamp), so a save that
    /// changes only lines still gives the order a new row version (AB-C9a-13).
    /// </summary>
    void ExpectVersion(SalesOrder order, uint rowVersion);

    Task<ISalesTransaction> BeginTransactionAsync(CancellationToken cancellationToken);

    /// <summary>The order waiting for this Workflow submission (any scope, tracked, with advances).</summary>
    Task<SalesOrder?> GetBySubmissionAsync(Guid submissionId, CancellationToken cancellationToken);

    void AddAdvance(SalesOrderAdvance advance);

    void AddAccountingEvent(SalesAccountingEvent accountingEvent);

    Task<SalesAccountingEvent?> GetAccountingEventAsync(Guid eventId, CancellationToken cancellationToken);

    Task<SalesOrderAdvance?> GetAdvanceAnyScopeAsync(Guid advanceId, CancellationToken cancellationToken);

    /// <summary>C9b: the Sales advance receipt with this AR number (any scope; null when the AR was not received on a sales order).</summary>
    Task<SalesOrderAdvance?> FindAdvanceByNumberAsync(Guid organizationId, string number, CancellationToken cancellationToken);

    /// <summary>Row lock on an advance inside the open transaction (Engine answers).</summary>
    Task LockAdvanceAsync(Guid advanceId, CancellationToken cancellationToken);

    /// <summary>Forgets the tracked changes (a failed attempt inside a consumer).</summary>
    void ClearChanges();
}

/// <summary>Filter of the invoice list (shared list conventions).</summary>
public sealed record InvoiceListFilter(
    string? Search, string? Status, string? StockStatus, Guid? UnitId, Guid? CustomerId, DateOnly? From, DateOnly? To, string? SortBy, bool Descending, int Page, int PageSize);

/// <summary>Sales invoices (branch-scoped: the data-scope filter applies to every read of a request).</summary>
public interface IInvoiceRepository
{
    void Add(Nexora.Sales.Domain.Invoices.SalesInvoice invoice);

    /// <summary>The invoice with its lines and tenders (tracked).</summary>
    Task<Nexora.Sales.Domain.Invoices.SalesInvoice?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    /// <summary>The invoice with its lines and tenders, without the data scope (consumers acting for the system).</summary>
    Task<Nexora.Sales.Domain.Invoices.SalesInvoice?> GetAnyScopeAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The invoice waiting for this Workflow submission (any scope, tracked).</summary>
    Task<Nexora.Sales.Domain.Invoices.SalesInvoice?> GetBySubmissionAsync(Guid submissionId, CancellationToken cancellationToken);

    /// <summary>Row lock on the invoice inside the open transaction (posting and answers of other services).</summary>
    Task LockAsync(Guid id, CancellationToken cancellationToken);

    Task<(IReadOnlyList<Nexora.Sales.Domain.Invoices.SalesInvoice> Items, int Total)> ListAsync(Guid organizationId, InvoiceListFilter filter, int? limit,
        CancellationToken cancellationToken);

    /// <summary>
    /// The save must find the invoice at <paramref name="rowVersion"/>; the invoice row is always written (modification stamp), so a save that
    /// changes only lines or tenders still gives the invoice a new row version.
    /// </summary>
    void ExpectVersion(Nexora.Sales.Domain.Invoices.SalesInvoice invoice, uint rowVersion);

    Task<ISalesTransaction> BeginTransactionAsync(CancellationToken cancellationToken);

    void AddAccountingEvent(SalesAccountingEvent accountingEvent);

    /// <summary>Forgets the tracked changes (a failed attempt inside a consumer).</summary>
    void ClearChanges();
}

/// <summary>Gapless document numbers per company (or branch) + financial year and document type (§18.7).</summary>
public interface IDocumentSequences
{
    /// <summary>Next value; the row lock is held until the open transaction ends (gapless, D11).</summary>
    Task<long> NextValueAsync(Guid organizationId, string documentType, Guid scopeUnitId, Guid yearId, CancellationToken cancellationToken);
}

/// <summary>A database transaction of a use case; disposing without <see cref="CommitAsync"/> rolls it back.</summary>
public interface ISalesTransaction : IAsyncDisposable
{
    Task CommitAsync(CancellationToken cancellationToken);
}

/// <summary>Document types numbered by Sales (<c>document_sequences.document_type</c>).</summary>
public static class SalesDocumentTypes
{
    public const string SalesOrder = "SalesOrder";
    public const string SalesAdvance = "SalesAdvance";
    public const string SalesOrderCancellation = "SalesOrderCancellation";
    public const string SalesInvoice = "SalesInvoice";
    public const string CustomerReceipt = "CustomerReceipt";
    public const string CustomerRefund = "CustomerRefund";
    public const string SalesReturn = "SalesReturn";
    public const string OldGoldReceipt = "OldGoldReceipt";
    public const string OldGoldReturn = "OldGoldReturn";
}

/// <summary>Filter of the receipt and refund lists (shared list conventions).</summary>
public sealed record CustomerMoneyListFilter(
    string? Search, string? Status, string? Mode, Guid? UnitId, Guid? CustomerId, DateOnly? From, DateOnly? To, string? SortBy, bool Descending, int Page, int PageSize);

/// <summary>Customer receipts and refunds (C10a; branch-scoped: the data-scope filter applies to every read of a request).</summary>
public interface ICustomerMoneyRepository
{
    void Add(CustomerMoneyDocument document);

    /// <summary>The receipt with its allocations (tracked).</summary>
    Task<CustomerReceipt?> GetReceiptAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    /// <summary>The refund with its allocations (tracked).</summary>
    Task<CustomerRefund?> GetRefundAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    /// <summary>The receipt or refund with this id, without the data scope (consumers acting for the system).</summary>
    Task<CustomerMoneyDocument?> GetAnyScopeAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The receipt or refund waiting for this Workflow submission (any scope, tracked).</summary>
    Task<CustomerMoneyDocument?> GetBySubmissionAsync(Guid submissionId, CancellationToken cancellationToken);

    /// <summary>Row lock on the receipt or refund inside the open transaction (posting and answers).</summary>
    Task LockAsync(Guid id, CancellationToken cancellationToken);

    Task<(IReadOnlyList<CustomerReceipt> Items, int Total)> ListReceiptsAsync(Guid organizationId, CustomerMoneyListFilter filter, int? limit, CancellationToken cancellationToken);

    Task<(IReadOnlyList<CustomerRefund> Items, int Total)> ListRefundsAsync(Guid organizationId, CustomerMoneyListFilter filter, int? limit, CancellationToken cancellationToken);

    /// <summary>The save must find the document at <paramref name="rowVersion"/>; the header row is always written (modification stamp).</summary>
    void ExpectVersion(CustomerMoneyDocument document, uint rowVersion);

    Task<ISalesTransaction> BeginTransactionAsync(CancellationToken cancellationToken);

    void AddAccountingEvent(SalesAccountingEvent accountingEvent);

    /// <summary>Forgets the tracked changes (a failed attempt inside a consumer).</summary>
    void ClearChanges();
}

/// <summary>Filter of the sales return list (shared list conventions; <c>InvoiceId</c> = the returns of one invoice).</summary>
public sealed record SalesReturnListFilter(
    string? Search, string? Status, string? StockStatus, Guid? UnitId, Guid? CustomerId, Guid? InvoiceId, DateOnly? From, DateOnly? To, string? SortBy, bool Descending,
    int Page, int PageSize);

/// <summary>An invoice line held by a return (active: Draft / Submitted / Posted) – the return's number or draft reference and status.</summary>
public sealed record ReturnedInvoiceLine(Guid InvoiceLineId, Guid ReturnId, string Reference, string Status);

/// <summary>Sales returns / credit notes (C10b; branch-scoped: the data-scope filter applies to every read of a request).</summary>
public interface ISalesReturnRepository
{
    void Add(Nexora.Sales.Domain.Returns.SalesReturn salesReturn);

    /// <summary>The return with its lines and tenders (tracked).</summary>
    Task<Nexora.Sales.Domain.Returns.SalesReturn?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    /// <summary>The return with its lines and tenders, without the data scope (consumers acting for the system).</summary>
    Task<Nexora.Sales.Domain.Returns.SalesReturn?> GetAnyScopeAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The return waiting for this Workflow submission (any scope, tracked).</summary>
    Task<Nexora.Sales.Domain.Returns.SalesReturn?> GetBySubmissionAsync(Guid submissionId, CancellationToken cancellationToken);

    /// <summary>The other returns of an invoice (any scope, not tracked; <paramref name="exceptId"/> left out), with lines and tenders.</summary>
    Task<IReadOnlyList<Nexora.Sales.Domain.Returns.SalesReturn>> ForInvoiceAsync(Guid invoiceId, Guid exceptId, CancellationToken cancellationToken);

    /// <summary>The invoice's lines held by active returns other than <paramref name="exceptId"/> (any scope).</summary>
    Task<IReadOnlyList<ReturnedInvoiceLine>> ActiveLinesAsync(Guid invoiceId, Guid exceptId, CancellationToken cancellationToken);

    /// <summary>Row lock on the return inside the open transaction (posting and answers).</summary>
    Task LockAsync(Guid id, CancellationToken cancellationToken);

    Task<(IReadOnlyList<Nexora.Sales.Domain.Returns.SalesReturn> Items, int Total)> ListAsync(Guid organizationId, SalesReturnListFilter filter, int? limit,
        CancellationToken cancellationToken);

    /// <summary>The save must find the return at <paramref name="rowVersion"/>; the header row is always written (modification stamp).</summary>
    void ExpectVersion(Nexora.Sales.Domain.Returns.SalesReturn salesReturn, uint rowVersion);

    Task<ISalesTransaction> BeginTransactionAsync(CancellationToken cancellationToken);

    void AddAccountingEvent(SalesAccountingEvent accountingEvent);

    /// <summary>Forgets the tracked changes (a failed attempt inside a consumer).</summary>
    void ClearChanges();
}

/// <summary>Whose cash of the day is summed (§4.3): a named customer by id; a walk-in by mobile (none = the document alone).</summary>
public sealed record CashOwner(Guid CustomerId, bool IsWalkIn, string? WalkInMobile);

/// <summary>Reads of the sales controls across every branch of the company (C10a, SalesReturnsAndReceipts.md §4).</summary>
public interface ISalesControlData
{
    /// <summary>
    /// Cash received from the owner on the date: cash tenders of pending and posted invoices, cash order advances and cash receipts
    /// (submitted and posted), every branch; the document <paramref name="exceptId"/> left out (it is counted by the caller).
    /// </summary>
    Task<decimal> CashOfDayAsync(Guid organizationId, CashOwner owner, DateOnly date, Guid exceptId, CancellationToken cancellationToken);

    /// <summary>Credit tenders of the customer's posted invoices whose journal is still pending (not yet in the Engine's balance).</summary>
    Task<decimal> PendingCreditAsync(Guid organizationId, Guid customerId, Guid exceptInvoiceId, CancellationToken cancellationToken);
}

/// <summary>
/// An audit record saved on its own (new service scope): a refusal of the sales controls is recorded even though the request fails and its
/// tracked changes (row versions, outbox) must never be committed.
/// </summary>
public interface IIsolatedAudit
{
    Task RecordAsync(AuditEntry entry, CancellationToken cancellationToken);
}

// ---- Other services ------------------------------------------------------------------------------------------------

/// <summary>Reads an organisation unit from User Administration (gRPC <c>OrganizationService</c>, service token).</summary>
public interface IOrganizationDirectory
{
    Task<OrganizationSnapshot?> FindAsync(Guid organizationId, CancellationToken cancellationToken);
}

/// <summary>
/// A party as the Party service knows it (<c>PartyLookup</c>, service token: GSTIN unmasked). <c>WalkInUnitId</c>: the branch of a walk-in
/// customer (null = the company's); <c>CreditDays</c>: the customer's terms (C9). C10a: <c>CreditLimit</c> (null = unlimited, 0 = no credit)
/// and <c>HasVerifiedKyc</c> (a verified KYC record).
/// </summary>
public sealed record PartyFacts(
    Guid Id, bool Found, string Code, string Name, string PartyType, string? SupplierType, bool Active, bool IsWalkIn, string? RegistrationType, string? StateCode,
    string? Gstin, IReadOnlyList<Guid> BranchUnitIds, Guid? WalkInUnitId = null, int CreditDays = 0, decimal? CreditLimit = null, bool HasVerifiedKyc = false);

/// <summary>Customers and karigars of the company (Party <c>PartyLookup.Get / Search</c>, service token).</summary>
public interface IPartyDirectory
{
    Task<PartyFacts> GetAsync(Guid organizationId, Guid partyId, CancellationToken cancellationToken);

    /// <summary>Active parties of a kind (<c>Customer</c> / <c>Supplier</c>), optionally of a supplier type, used by the branch.</summary>
    Task<IReadOnlyList<PartyFacts>> SearchAsync(Guid organizationId, string kind, string? supplierType, string? query, Guid? unitId, int take, CancellationToken cancellationToken);
}

/// <summary>An item category with its pricing and tax defaults (Inventory <c>CategoryLookup</c>); <c>HuidRequired</c>: pieces need a HUID to be sold (C9, P4-Q17).</summary>
public sealed record CategoryFacts(
    Guid Id, string Code, string Name, string Kind, Guid? MetalId, string? MetalCode, Guid? PurityId, string? PurityCode, decimal? PurityPercent, string? MakingBasis,
    decimal? MakingValue, decimal? WastagePercent, decimal HallmarkCharge, string? HsnCode, Guid? TaxCodeId, bool Active, bool HuidRequired = false, string? MainCategoryName = null);

public sealed record PurityFacts(Guid Id, Guid MetalId, string MetalCode, string Code, string Name, decimal PurityPercent, bool IsRateBasis, bool Active);

/// <summary>The board rate of a purity in force at a time (null rate = none entered or derived).</summary>
public sealed record BoardRateFacts(Guid MetalId, string MetalCode, Guid PurityId, string PurityCode, decimal PurityPercent, decimal? RatePerGram, DateOnly? RateDate);

/// <summary>A stock location of Inventory (C14a: the receiving location of old gold).</summary>
public sealed record StockLocationFacts(Guid Id, string Code, string Name, string LocationType, Guid UnitId, bool Active)
{
    /// <summary>Location types that never receive purchased metal (as supplier bills).</summary>
    public static IReadOnlySet<string> RefusedTypes { get; } = new HashSet<string>(System.StringComparer.Ordinal) { "Karigar", "InTransit", "Melting" };

    public bool Receivable => Active && !RefusedTypes.Contains(LocationType);
}

/// <summary>A rate lock stored by Inventory (<c>RateService.LockRate</c>).</summary>
public sealed record RateLockFacts(Guid LockId, Guid RateId, Guid MetalId, Guid PurityId, decimal RatePerGram, DateTimeOffset LockedAt);

/// <summary>Inventory masters, board rates and rate locks (gRPC <c>CategoryLookup</c>, <c>RateService</c>, service token).</summary>
public interface IInventoryCatalogue
{
    /// <summary>The company's categories (all when <paramref name="ids"/> is empty).</summary>
    Task<IReadOnlyList<CategoryFacts>> GetCategoriesAsync(Guid organizationId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    Task<IReadOnlyList<PurityFacts>> GetPuritiesAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Every purity with the board rate in force at <paramref name="at"/>.</summary>
    Task<IReadOnlyList<BoardRateFacts>> GetRatesAsync(Guid organizationId, DateTimeOffset at, CancellationToken cancellationToken);

    /// <summary>C14a: stock locations of the company (of <paramref name="unitId"/> when given; only <paramref name="ids"/> when not empty).</summary>
    Task<IReadOnlyList<StockLocationFacts>> GetLocationsAsync(Guid organizationId, Guid? unitId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>Locks the rate in force at <paramref name="at"/> for the owner (idempotent per owner and purity; 422 <c>rate.missing</c>).</summary>
    Task<RateLockFacts> LockRateAsync(Guid organizationId, Guid purityId, DateTimeOffset at, string ownerType, Guid ownerId, CancellationToken cancellationToken);
}

/// <summary>A tagged piece as Inventory knows it (<c>StockService.GetPieces</c>; no cost). HUID, stone and fine weight: C9 invoices.</summary>
public sealed record StockPieceFacts(
    Guid Id, string TagNo, Guid UnitId, Guid CategoryId, string? CategoryCode, string? Description, Guid? PurityId, string? PurityCode, decimal? PurityPercent,
    decimal GrossWeight, decimal NetWeight, string Status, string? ReservedByType, Guid? ReservedById, string? Huid = null, decimal StoneWeight = 0m, decimal FineWeight = 0m);

/// <summary>An open metal lot as Inventory knows it (<c>StockService.GetLots</c>; no cost): C14b gold balance returns.</summary>
public sealed record StockLotFacts(
    Guid Id, Guid UnitId, string LotNo, Guid CategoryId, string? CategoryCode, Guid? MetalId, Guid? PurityId, string? PurityCode, decimal PurityPercent, decimal OpenGrossWeight,
    decimal OpenFineWeight, Guid LocationId, string? LocationType);

/// <summary>
/// Inventory pieces of Stock Reservation orders (<c>StockService</c>, service token with <c>inventory.stock.view</c> and
/// <c>inventory.stock.reserve</c>; L25): reserved at confirmation without expiry, released at cancellation.
/// </summary>
public interface IStockReservations
{
    Task<IReadOnlyList<StockPieceFacts>> GetPiecesAsync(Guid organizationId, IReadOnlyCollection<string> tagNumbers, CancellationToken cancellationToken);

    /// <summary>
    /// Reserves the pieces for the owner (all or nothing). <paramref name="expires"/>: released after <c>inventory.reservation.minutes</c>
    /// (counter invoice drafts, C9); a repeated call by the owner renews an expiring reservation. <paramref name="takeOverOwnerType"/> /
    /// <paramref name="takeOverOwnerId"/> (C9b, E-C9-5): pieces held by that owner move to this owner in the same Inventory transaction.
    /// </summary>
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.ConflictException">409 <c>stock.piece_reserved</c>: a piece is reserved or no longer in stock.</exception>
    Task ReserveAsync(Guid organizationId, string ownerType, Guid ownerId, IReadOnlyCollection<Guid> pieceIds, CancellationToken cancellationToken, bool expires = false,
        string? takeOverOwnerType = null, Guid? takeOverOwnerId = null);

    /// <summary>Releases the owner's reservations: all, or only <paramref name="pieceIds"/>.</summary>
    Task<int> ReleaseAsync(Guid organizationId, string ownerType, Guid ownerId, CancellationToken cancellationToken, IReadOnlyCollection<Guid>? pieceIds = null);

    /// <summary>
    /// C14b: the open lots of a metal (only <paramref name="lotIds"/> when given) in every branch; the caller keeps those of its branch and
    /// location types. Nothing found (or an unknown id) is an empty list.
    /// </summary>
    Task<IReadOnlyList<StockLotFacts>> GetMetalLotsAsync(Guid organizationId, Guid metalId, IReadOnlyCollection<Guid> lotIds, CancellationToken cancellationToken);
}

/// <summary>
/// An open credit of a customer in the Accounting Engine adjustable on an invoice (tender <i>Advance</i>): a Cr item of kind <c>Advance</c>
/// (AR advance, CR receipt on account) or, C10b (N26), <c>CreditNote</c> (CN credit note) – its number, date, branch and open amount.
/// </summary>
public sealed record OpenAdvanceFacts(string DocumentRef, DateOnly? DocumentDate, Guid? UnitId, decimal OriginalAmount, decimal OpenAmount, string Kind = "Advance");

/// <summary>C9b (SI-R11): open advances of a customer – C10b: and credit notes (Engine <c>OpenItems.ListForParty</c>, <c>accounts.receivables.lookup</c>).</summary>
public interface IOpenAdvances
{
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">503 when the Engine does not answer.</exception>
    Task<IReadOnlyList<OpenAdvanceFacts>> ListAsync(Guid organizationId, Guid customerId, CancellationToken cancellationToken);
}

/// <summary>An open item of a customer in the Accounting Engine: kind (Invoice / CreditNote / Advance / Opening), side, reference, dates and amounts.</summary>
public sealed record CustomerOpenItem(
    Guid Id, Guid? UnitId, string Kind, string Side, string DocumentRef, DateOnly? DocumentDate, DateOnly? DueDate, decimal OriginalAmount, decimal OpenAmount);

/// <summary>The customer's open items and the sums of their open amounts (every branch).</summary>
public sealed record CustomerLedgerFacts(IReadOnlyList<CustomerOpenItem> Items, decimal OpenDebit, decimal OpenCredit)
{
    /// <summary>What the customer owes (open debit − open credit).</summary>
    public decimal Balance => OpenDebit - OpenCredit;
}

/// <summary>C10a: the customer's receivable ledger (Engine <c>OpenItems.ListForParty</c>, <c>accounts.receivables.lookup</c>).</summary>
public interface ICustomerLedger
{
    /// <summary><paramref name="side"/>: <c>Dr</c> / <c>Cr</c>, null = both.</summary>
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">503 when the Engine does not answer.</exception>
    Task<CustomerLedgerFacts> GetAsync(Guid organizationId, Guid customerId, string? side, CancellationToken cancellationToken);
}

/// <summary>A bank or cash account of the Accounting Engine (number masked, last 4).</summary>
public sealed record BankAccountFacts(Guid Id, string Name, string Kind, string? MaskedNumber);

/// <summary>Bank and cash accounts for advances and refunds (Engine <c>BankAccountLookup</c>, <c>accounts.receivables.lookup</c>, L19).</summary>
public interface IBankAccounts
{
    Task<IReadOnlyList<BankAccountFacts>> ListAsync(Guid organizationId, Guid unitId, CancellationToken cancellationToken);
}

public sealed record TaxLineRequest(string LineRef, Guid? TaxCodeId, string? HsnCode, decimal TaxableAmount);

public sealed record TaxLineResult(
    string LineRef, Guid TaxCodeId, string TaxCode, Guid? RateVersionId, decimal RatePercent, decimal Cgst, decimal Sgst, decimal Utgst, decimal Igst, decimal Cess)
{
    public decimal Tax => Cgst + Sgst + Utgst + Igst + Cess;
}

public sealed record TaxResolution(bool InterState, IReadOnlyList<TaxLineResult> Lines, IReadOnlyList<Guid> RateVersionIds);

/// <summary>The seller's own GST registration of a branch (or its nearest ancestor) on a date: printed on the tax invoice (GSTIN unmasked).</summary>
public sealed record SellerRegistration(string Gstin, string LegalName, string? TradeName, string StateCode, string? StateName);

/// <summary>Output GST by Accounting Configuration (<c>TaxService.Resolve</c> with direction <c>Outward</c>, service token).</summary>
public interface ITaxResolver
{
    /// <summary>The branch's GST registration in force on the date (<c>TaxService.GetRegistration</c>); null when none.</summary>
    Task<SellerRegistration?> GetRegistrationAsync(Guid organizationId, Guid unitId, DateOnly date, CancellationToken cancellationToken);

    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">Accounting Configuration did not answer.</exception>
    Task<TaxResolution> ResolveOutwardAsync(Guid organizationId, Guid unitId, DateOnly date, string? customerStateCode, string? customerRegistrationType,
        IReadOnlyList<TaxLineRequest> lines, CancellationToken cancellationToken);
}

/// <summary>The financial year and period of a date (<c>PeriodService.GetPeriodForDate</c>).</summary>
public sealed record FinancialYearFacts(Guid YearId, string YearCode, DateOnly? StartDate, DateOnly? EndDate, string PeriodStatus);

public interface IFinancialYears
{
    /// <summary>Null when no financial year covers the date.</summary>
    Task<FinancialYearFacts?> ForDateAsync(Guid organizationId, DateOnly date, CancellationToken cancellationToken);
}

/// <summary>
/// Settings of a company (Configuration service; organisation → global → default). C9: the invoice number format, the discount limit (% of
/// a line's making) and the rate-override tolerance (% below the board rate) above which an invoice needs approval. C10a: receipt and refund
/// number formats, the credit-limit action, the KYC threshold and the cash limit (0 = rule off). C10b: the credit-note number format and the
/// return window in days (0 = no window). C14a: the old-gold number format, deduction % and cash payout limit (0 = rule off). C14b: the
/// old-gold balance return number format.
/// </summary>
public sealed record SalesSettings(
    string OrderFormat, string AdvanceFormat, decimal SuggestedAdvancePercent, decimal RateLockTolerancePercent, bool RoundOff, TimeZoneInfo TimeZone,
    string InvoiceFormat = SalesSettingCatalog.DefaultInvoiceFormat, decimal MaxDiscountPercent = SalesSettingCatalog.DefaultMaxDiscountPercent,
    decimal RateOverrideTolerancePercent = SalesSettingCatalog.DefaultRateOverrideTolerancePercent, string ReceiptFormat = SalesSettingCatalog.DefaultReceiptFormat,
    string RefundFormat = SalesSettingCatalog.DefaultRefundFormat, string CreditLimitAction = SalesSettingCatalog.DefaultCreditLimitAction,
    decimal KycThreshold = SalesSettingCatalog.DefaultKycThreshold, decimal CashLimit = SalesSettingCatalog.DefaultCashLimit,
    string ReturnFormat = SalesSettingCatalog.DefaultReturnFormat, int ReturnMaxDays = SalesSettingCatalog.DefaultReturnMaxDays,
    string OldGoldFormat = SalesSettingCatalog.DefaultOldGoldFormat, decimal OldGoldDeductionPercent = SalesSettingCatalog.DefaultOldGoldDeductionPercent,
    decimal OldGoldCashPayoutLimit = SalesSettingCatalog.DefaultOldGoldCashPayoutLimit, int TestDayOffset = 0,
    string OldGoldReturnFormat = SalesSettingCatalog.DefaultOldGoldReturnFormat)
{
    /// <summary>The company's business date at <paramref name="at"/> (its time zone), moved by the Development-only test offset (0 elsewhere).</summary>
    public DateOnly LocalDate(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, TimeZone).DateTime).AddDays(TestDayOffset);
}

public interface ISalesSettings
{
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">The settings could not be read.</exception>
    Task<SalesSettings> GetAsync(Guid organizationId, CancellationToken cancellationToken);
}

/// <summary>Non-throwing permission check of the request's user (false without a request).</summary>
public interface IPermissionProbe
{
    Task<bool> HasAsync(string permission, CancellationToken cancellationToken);
}

// ---- Shared helpers ------------------------------------------------------------------------------------------------

/// <summary>Input errors as 400 with the documented codes.</summary>
public static class SalesValidation
{
    public static ValidationException Invalid(string code, string property, string message) =>
        new([new ValidationFailure(property, message) { ErrorCode = code }]);

    public static ValidationException From(DomainException exception, string property)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return Invalid(exception.Code, property, exception.Message);
    }
}

/// <summary>Audit entries of Sales documents (category <c>Transaction</c>, entity type <c>SalesOrder</c>).</summary>
public static class SalesAudit
{
    public static AuditEntry Entry(
        string action, string summary, Guid id, IReadOnlyDictionary<string, object?>? previous, IReadOnlyDictionary<string, object?>? current, string entityType = "SalesOrder") => new()
    {
        Category = AuditCategories.Transaction,
        Action = action,
        Summary = summary,
        EntityType = entityType,
        EntityId = id.ToString(),
        PreviousValues = previous,
        NewValues = current,
    };
}

/// <summary>Invariant formats on the wire.</summary>
public static class SalesFormat
{
    public static string Number(decimal value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static string Date(DateOnly value) => value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    public static decimal? Decimal(string? value) =>
        decimal.TryParse(value, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var number) ? number : null;

    /// <summary>GSTIN masked as <c>••••1234</c> (Phase4_Overview.md §4.8).</summary>
    public static string? Mask(string? value) => string.IsNullOrEmpty(value) ? value : "••••" + value[^Math.Min(4, value.Length)..];
}
