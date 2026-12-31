using System.Globalization;
using FluentValidation;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Sales.Application.OldGold;
using Nexora.Sales.Application.Organizations;
using Nexora.Sales.Application.Orders;
using Nexora.Sales.Application.Pricing;
using Nexora.Sales.Domain.Invoices;
using Nexora.Sales.Domain.OldGold;
using Nexora.Sales.Domain.Orders;
using Nexora.Sales.Domain.Organizations;
using Nexora.Sales.Domain.Pricing;

namespace Nexora.Sales.Application.Invoices;

/// <summary>
/// An invoice checked and priced: header, lines, tenders, totals, its year and the approval reasons (none = post at once). C9b: the order
/// whose lines are invoiced (tracked). C10a: the customer's Party facts (credit limit, KYC) for the sales controls. C14b: the old gold applied.
/// </summary>
public sealed record PreparedInvoice(
    SalesOrganization Unit, SalesInvoiceHeader Header, IReadOnlyList<SalesInvoiceLineValues> Lines, IReadOnlyList<SalesInvoiceTenderValues> Tenders, InvoiceTotals Totals,
    FinancialYearFacts Year, SalesSettings Settings, IReadOnlyList<string> Reasons, SalesOrder? Order = null, PartyFacts? Party = null, InvoiceOldGold? OldGold = null);

/// <summary>
/// C14b: the old gold applied on the invoice – metal, fine weight applied, the tender amount (Σ covered value) and the customer's open balance
/// of the branch and metal at the save with the carried value the application would release now (preview; the posting decides under lock).
/// </summary>
public sealed record InvoiceOldGold(Guid MetalId, string MetalCode, decimal FineWeight, decimal Amount, decimal BalanceFine, decimal CarriedReleased);

/// <summary>A piece of the invoice with its category and karat (C9b: and the order line it sells).</summary>
internal sealed record InvoicePiece(int Index, SalesInvoiceLineInput Input, StockPieceFacts Piece, CategoryFacts Category, PurityFacts Purity, SalesOrderLine? OrderLine);

/// <summary>A customer of the invoice with the credit days of its Party record (C9b, SI-R12) and the Party facts (C10a controls).</summary>
internal sealed record PricedCustomer(InvoiceCustomer Customer, int CreditDays, PartyFacts Party);

/// <summary>
/// The checks and pricing of an invoice shared by the draft save and the posting (SalesInvoices.md §1, §2.3; SI-P4 – preview, draft and
/// posting run the same code): branch in scope, customer (walk-in of the branch or a named customer), today and its financial year, the
/// pieces of the branch in stock (or reserved for this invoice), the HUID rule, the board rate of each karat now, rate overrides and discounts
/// with their keys, output GST, tenders with their accounts, and the approval reasons from the company's limits. C9b: lines of one order
/// (made pieces at the order's making and locked rate up to the lock's remaining weight, reserved pieces taken over from the order, repair
/// service lines) and the <c>Advance</c> / <c>Credit</c> tenders.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class SalesInvoicePricing(
    SalesOrganizationResolver organizations, IPartyDirectory parties, IFinancialYears years, ISalesSettings settings, IInventoryCatalogue inventory, IStockReservations stock,
    IBankAccounts bankAccounts, IOpenAdvances openAdvances, IOrderRepository orders, PricingCore pricing, IPermissionProbe permissions, IDataScope dataScope,
    IOldGoldRepository oldGold, TimeProvider clock)
{
    public const string WalkInCodePrefix = "WALKIN";
    public const string LockOwnerType = "sales.invoice";

    /// <summary>
    /// Checks and prices an invoice. <c>preview</c> = the live summary of the drawer (<c>POST invoices/preview</c>): the same checks and pricing,
    /// but the walk-in name and the tenders are not required yet (they are entered after the items); nothing is reserved or stored.
    /// <c>storedTenders</c> = the posting: the tenders as the draft saved them (their accounts and advances were checked against the Engine
    /// then), so a posting does not depend on the Engine being reachable (SI-09, SI-14); an account deactivated or an advance used meanwhile
    /// surfaces as a posting exception. The due date of a credit tender is the invoice date + the customer's credit days.
    /// </summary>
    public async Task<PreparedInvoice> PrepareAsync(
        SalesOrganization company, SalesInvoiceInput input, SalesInvoice? existing, Guid invoiceId, CancellationToken cancellationToken, bool preview = false,
        IReadOnlyList<SalesInvoiceTenderValues>? storedTenders = null)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(input);
        var unit = await organizations.RequireUnitAsync(company, input.UnitId ?? Guid.Empty, "unitId", cancellationToken);
        if (!(dataScope.IsIgnored || (dataScope.Current is { Granted: true } scope && (scope.AllUnits || scope.UnitIds.Contains(unit.Id)))))
        {
            throw new DataScopeDeniedException(SalesInvoiceService.EntityType, company.Id, unit.Id);
        }

        var order = input.OrderId is { } orderId ? await OrderAsync(company, unit, orderId, input, cancellationToken) : null;
        var companySettings = await settings.GetAsync(company.Id, cancellationToken);
        var now = clock.GetUtcNow();
        var today = companySettings.LocalDate(now);
        var lines = input.Lines ?? [];
        var customerTask = CustomerAsync(company, unit, input, order, preview, cancellationToken);
        var yearTask = years.ForDateAsync(company.Id, today, cancellationToken);
        var piecesTask = PiecesAsync(company, unit, lines, invoiceId, order, cancellationToken);
        await Task.WhenAll(customerTask, yearTask, piecesTask);
        var year = await yearTask ?? throw new DomainException(SalesErrors.PeriodNotFound, $"No financial year covers {SalesFormat.Date(today)}.");
        var pieces = await piecesTask;
        var customer = await customerTask;
        var services = ServiceLines(lines, order);
        var rates = await BoardRatesAsync(company.Id, now, pieces, cancellationToken);
        await RequireKeysAsync(pieces, rates, existing, cancellationToken);
        var header = new SalesInvoiceHeader(unit.Id, customer.Customer, today, year.YearId, order is null ? null : new SalesInvoiceOrderRef(order.Id, order.Number!, order.OrderType));
        var (priced, totals) = await PriceAsync(company.Id, unit.Id, today, customer.Customer, Values(pieces, services, rates, order), cancellationToken);
        var (covered, applied, tender) = await OldGoldAsync(company, unit, customer.Customer, input.OldGold, priced, cancellationToken);
        var tenders = storedTenders is not null
            ? storedTenders.Where(t => t.Mode != TenderModes.OldGold).Select(t => t.Mode == TenderModes.Credit ? t with { DueDate = today.AddDays(customer.CreditDays) } : t).ToList()
            : await TendersAsync(company, unit, customer, today, preview ? [] : input.Tenders ?? [], existing, cancellationToken);
        tenders = tender is null ? tenders : [tender, .. tenders];
        return new PreparedInvoice(unit, header, covered, tenders, totals, year, companySettings, Reasons(covered, companySettings), order, customer.Party, applied);
    }

    /// <summary>
    /// C14b (OldGoldExchange.md §2.1, OGI-R1..R3): the old gold applied – a named customer (400 <c>sales.invoice.old_gold_invalid</c>), a fine
    /// weight ≤ the fine weight of the invoice's lines of the metal (400 <c>sales.invoice.old_gold_exceeds_metal</c>) and ≤ the customer's open
    /// balance of the branch and metal (409 <c>sales.old_gold.balance_insufficient</c>; checked again under the row lock at posting); allocated to
    /// the lines in line order; the <c>OldGold</c> tender = Σ covered value (any amount typed by a client is never used).
    /// </summary>
    private async Task<(IReadOnlyList<SalesInvoiceLineValues> Lines, InvoiceOldGold? Applied, SalesInvoiceTenderValues? Tender)> OldGoldAsync(
        SalesOrganization company, SalesOrganization unit, InvoiceCustomer customer, SalesInvoiceOldGoldInput? input, IReadOnlyList<SalesInvoiceLineValues> lines,
        CancellationToken cancellationToken)
    {
        if (input is not { MetalId: { } metalId, FineWeight: { } fine })
        {
            return (lines, null, null);
        }

        if (customer.IsWalkIn)
        {
            throw SalesValidation.Invalid(InvoiceErrors.OldGoldInvalid, "oldGold", "Old gold is applied on invoices of named customers; the walk-in customer holds no balance.");
        }

        var metals = (await inventory.GetPuritiesAsync(company.Id, cancellationToken)).ToDictionary(p => p.Id);
        var ofMetal = lines.Select(l => l.PurityId is { } id && metals.GetValueOrDefault(id)?.MetalId == metalId).ToList();
        var metalCode = metals.Values.FirstOrDefault(p => p.MetalId == metalId)?.MetalCode ?? string.Empty;
        var lineFine = lines.Where((_, i) => ofMetal[i]).Sum(l => l.FineWeight);
        if (fine > lineFine)
        {
            throw SalesValidation.Invalid(InvoiceErrors.OldGoldExceedsMetal, "oldGold.fineWeight",
                $"{SalesFormat.Number(fine)} g fine is more than the {SalesFormat.Number(lineFine)} g fine of the invoice's {metalCode} items.");
        }

        var balance = (await oldGold.CustomerBalancesAsync(company.Id, unit.Id, customer.Customer.Id, metalId, cancellationToken)).FirstOrDefault();
        if (balance is null || fine > balance.FineWeight)
        {
            throw new ConflictException(OldGoldErrors.BalanceInsufficient,
                $"{customer.Customer.Name} has {SalesFormat.Number(balance?.FineWeight ?? 0m)} g fine {metalCode} open at this branch; {SalesFormat.Number(fine)} g cannot be applied.");
        }

        var nets = OldGoldPricing.Allocate(lines.Select((l, i) => ofMetal[i] ? (l.NetWeight, l.PurityPercent ?? 0m) : (0m, 0m)).ToList(), fine);
        var covered = lines.Select((l, i) => l with { OldGoldCoveredNet = nets[i] }).ToList();
        var amount = covered.Sum(l => OldGoldPricing.CoveredValue(l.MetalValue, l.OldGoldCoveredNet, l.NetWeight));
        if (amount <= 0m)
        {
            throw SalesValidation.Invalid(InvoiceErrors.OldGoldInvalid, "oldGold.fineWeight", "The fine weight applied covers no metal value of the invoice.");
        }

        var applied = new InvoiceOldGold(metalId, metalCode, fine, amount, balance.FineWeight, balance.CarriedFor(fine));
        return (covered, applied, new SalesInvoiceTenderValues(TenderModes.OldGold, amount, null, null, OldGoldMetalId: metalId, OldGoldMetalCode: metalCode, OldGoldFine: fine));
    }

    /// <summary>
    /// Prices stored lines again at their stored rates (posting after approval, SI-P5): board rates are not read again; a different GST
    /// (rate version changed meanwhile) is 409 <c>tax.changed</c>.
    /// </summary>
    public async Task RequireSamePricingAsync(SalesInvoice invoice, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        var stored = invoice.Lines.OrderBy(l => l.LineNo).Select(l => new SalesInvoiceLineValues(
            l.Kind, l.PieceId, l.TagNo, l.Huid, l.Description, l.CategoryId, l.CategoryCode, l.PurityId, l.PurityCode, l.PurityPercent, l.GrossWeight, l.StoneWeight, l.NetWeight,
            l.FineWeight, l.RateSource, l.BoardRate, l.Rate, l.WastagePercent, l.MakingBasis, l.MakingValue, 0m, 0m, 0m, l.Discount, l.Stones, l.Hallmarking, l.ServiceCharge, 0m,
            0m, l.TaxCodeId, l.TaxCode, 0m, l.HsnCode, l.OrderLineId, l.LockedRate, l.LockedWeight)).ToList();
        var customer = new InvoiceCustomer(
            new CustomerSnapshot(invoice.CustomerId, invoice.CustomerName, invoice.CustomerCode, invoice.CustomerGstin, invoice.CustomerStateCode, invoice.CustomerRegistrationType),
            invoice.IsWalkIn, invoice.WalkInName, invoice.WalkInMobile);
        var (_, totals) = await PriceAsync(invoice.OrganizationId, invoice.OrganizationUnitId, invoice.InvoiceDate, customer, stored, cancellationToken);
        if (totals.Total != invoice.Total || totals.Tax != invoice.Tax() || totals.Taxable != invoice.Taxable)
        {
            throw new DomainException(InvoiceErrors.TaxChanged,
                $"The GST of the invoice changed since it was priced ({invoice.Total:0.00} → {totals.Total:0.00}); open the draft and save it again.");
        }
    }

    /// <summary>The branch's walk-in customer: the one of the branch, else the company's (Party codes start with <c>WALKIN</c>).</summary>
    public async Task<PartyFacts?> WalkInAsync(SalesOrganization company, SalesOrganization unit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(unit);
        var found = await parties.SearchAsync(company.Id, "Customer", null, WalkInCodePrefix, unit.Id, 100, cancellationToken);
        return found.Where(p => p.IsWalkIn && p.Active && (p.WalkInUnitId is null || p.WalkInUnitId == unit.Id))
            .OrderByDescending(p => p.WalkInUnitId == unit.Id).FirstOrDefault();
    }

    /// <summary>Approval reasons (SalesInvoices.md §1.1): discount above the limit of the line's making; override below the board rate beyond the tolerance.</summary>
    public static IReadOnlyList<string> Reasons(IReadOnlyList<SalesInvoiceLineValues> lines, SalesSettings settings)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(settings);
        var reasons = new List<string>();
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            if (l.Discount > 0m && l.Discount > PriceEngine.Money(l.Making * settings.MaxDiscountPercent / 100m))
            {
                var percent = l.Making == 0m ? 100m : decimal.Round(l.Discount * 100m / l.Making, 2);
                reasons.Add($"{InvoiceApprovalReasons.Discount} line {i + 1}: {Number(percent)}% of making (limit {Number(settings.MaxDiscountPercent)}%)");
            }

            if (l is { RateSource: RateSources.Override, BoardRate: { } board, Rate: { } rate } && rate < board * (1m - (settings.RateOverrideTolerancePercent / 100m)))
            {
                var below = decimal.Round((board - rate) * 100m / board, 2);
                reasons.Add($"{InvoiceApprovalReasons.RateOverride} line {i + 1}: {Number(below)}% below board (limit {Number(settings.RateOverrideTolerancePercent)}%)");
            }
        }

        return reasons;
    }

    private static string Number(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static ValidationException Mismatch(int index, string message) =>
        SalesValidation.Invalid(InvoiceErrors.OrderLineMismatch, $"lines[{index}].orderLineId", $"Line {index + 1}: {message}");

    /// <summary>
    /// C9b (SI-R10): the order of the invoice – of this company and branch (400 <c>sales.invoice.order_invalid</c>), in production, ready or
    /// partly invoiced (409 <c>sales.status_invalid</c>); its lines on the invoice not invoiced before (409 <c>sales.invoice.order_line_invoiced</c>).
    /// </summary>
    private async Task<SalesOrder> OrderAsync(SalesOrganization company, SalesOrganization unit, Guid orderId, SalesInvoiceInput input, CancellationToken cancellationToken)
    {
        var order = await orders.GetAsync(company.Id, orderId, cancellationToken);
        if (order is null || order.OrganizationUnitId != unit.Id || order.Number is null)
        {
            throw SalesValidation.Invalid(InvoiceErrors.OrderInvalid, "orderId", "Choose a confirmed order of this branch.");
        }

        if (!order.IsInvoiceable)
        {
            throw new DomainException(SalesErrors.StatusInvalid, $"Order {order.Number} is {order.Status}; only orders in production, ready or partly invoiced are invoiced.");
        }

        var lines = input.Lines ?? [];
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].OrderLineId is not { } lineId)
            {
                continue;
            }

            var line = order.Lines.FirstOrDefault(l => l.Id == lineId) ?? throw Mismatch(i, $"the line is not on order {order.Number}.");
            if (line.InvoicedInvoiceId is not null)
            {
                throw new ConflictException(InvoiceErrors.OrderLineInvoiced, $"Line {i + 1}: line {line.LineNo} of order {order.Number} is already invoiced.");
            }
        }

        return order;
    }

    /// <summary>
    /// A walk-in sale needs the buyer's name (mobile optional); a named customer is Customer / Both, active and served by the branch (SI-R1).
    /// C9b: an order's invoice is for the order's customer.
    /// </summary>
    private async Task<PricedCustomer> CustomerAsync(
        SalesOrganization company, SalesOrganization unit, SalesInvoiceInput input, SalesOrder? order, bool preview, CancellationToken cancellationToken)
    {
        if (order is not null && input.CustomerId is { } chosen && chosen != order.CustomerId)
        {
            throw SalesValidation.Invalid(InvoiceErrors.CustomerInvalid, "customerId", $"The invoice of order {order.Number} is for its customer {order.CustomerCode}.");
        }

        PartyFacts party;
        if ((order?.CustomerId ?? input.CustomerId) is { } id)
        {
            party = await parties.GetAsync(company.Id, id, cancellationToken);
            if (!party.Found || party.PartyType is not ("Customer" or "Both"))
            {
                throw SalesValidation.Invalid(InvoiceErrors.CustomerInvalid, "customerId", "Choose a customer of the company.");
            }

            if (!party.Active)
            {
                throw SalesValidation.Invalid(InvoiceErrors.CustomerInvalid, "customerId", $"Customer {party.Code} is inactive.");
            }

            if (party.BranchUnitIds.Count > 0 && !party.BranchUnitIds.Intersect(SalesOrganizationResolver.PathIds(unit)).Any())
            {
                throw SalesValidation.Invalid(InvoiceErrors.CustomerInvalid, "customerId", $"Customer {party.Code} is not served by this branch.");
            }
        }
        else
        {
            party = await WalkInAsync(company, unit, cancellationToken)
                ?? throw SalesValidation.Invalid(InvoiceErrors.CustomerInvalid, "customerId", "The branch has no walk-in customer; create it in Parties or choose a customer.");
        }

        if (!party.IsWalkIn)
        {
            return new PricedCustomer(
                new InvoiceCustomer(new CustomerSnapshot(party.Id, party.Name, party.Code, party.Gstin, party.StateCode, party.RegistrationType), false, null, null),
                Math.Max(0, party.CreditDays), party);
        }

        if (string.IsNullOrWhiteSpace(input.WalkInName) && !preview)
        {
            throw SalesValidation.Invalid(InvoiceErrors.CustomerInvalid, "walkInName", "Enter the walk-in customer's name.");
        }

        // Walk-in: place of supply = the branch's own state (no state → Accounting Configuration uses the seller's, SI-R2).
        return new PricedCustomer(
            new InvoiceCustomer(new CustomerSnapshot(party.Id, party.Name, party.Code, null, null, null), true, input.WalkInName?.Trim(),
                string.IsNullOrWhiteSpace(input.WalkInMobile) ? null : input.WalkInMobile.Trim()),
            0, party);
    }

    /// <summary>
    /// Pieces by tag (SI-R3, SI-R4): of this branch (400 <c>sales.invoice.line_invalid</c>), in stock or reserved for this invoice (409
    /// <c>stock.piece_reserved</c>), of an active jewellery or metal category, with a HUID when the category needs one (422 <c>piece.huid_missing</c>).
    /// C9b: a reserved piece of a Stock Reservation order is taken over by its invoice; an order line's piece matches the line (400
    /// <c>sales.invoice.order_line_mismatch</c>: the reserved piece itself, or the made piece of the line's category and karat).
    /// </summary>
    private async Task<IReadOnlyList<InvoicePiece>> PiecesAsync(
        SalesOrganization company, SalesOrganization unit, IReadOnlyList<SalesInvoiceLineInput> lines, Guid invoiceId, SalesOrder? order, CancellationToken cancellationToken)
    {
        var indexes = Enumerable.Range(0, lines.Count).Where(i => !(lines[i].OrderLineId is not null && string.IsNullOrWhiteSpace(lines[i].TagNo))).ToList();
        var tags = indexes.Select(i => lines[i].TagNo?.Trim() ?? string.Empty).ToList();
        for (var k = 0; k < tags.Count; k++)
        {
            var i = indexes[k];
            if (tags[k].Length == 0 || tags.FindIndex(t => string.Equals(t, tags[k], StringComparison.OrdinalIgnoreCase)) != k)
            {
                throw SalesValidation.Invalid(InvoiceErrors.LineInvalid, $"lines[{i}].tagNo",
                    tags[k].Length == 0 ? $"Line {i + 1}: enter the tag number of the piece." : $"Line {i + 1}: tag {tags[k]} is already on the invoice.");
            }
        }

        if (tags.Count == 0)
        {
            return [];
        }

        var piecesTask = stock.GetPiecesAsync(company.Id, tags, cancellationToken);
        var puritiesTask = inventory.GetPuritiesAsync(company.Id, cancellationToken);
        await Task.WhenAll(piecesTask, puritiesTask);
        var pieces = (await piecesTask).ToDictionary(p => p.TagNo, StringComparer.OrdinalIgnoreCase);
        var categoryIds = pieces.Values.Select(p => p.CategoryId).Distinct().ToList();
        var categories = (await inventory.GetCategoriesAsync(company.Id, categoryIds, cancellationToken)).ToDictionary(c => c.Id);
        var purities = (await puritiesTask).ToDictionary(p => p.Id);
        var result = new List<InvoicePiece>();
        for (var k = 0; k < tags.Count; k++)
        {
            var i = indexes[k];
            if (!pieces.TryGetValue(tags[k], out var piece) || piece.UnitId != unit.Id)
            {
                throw SalesValidation.Invalid(InvoiceErrors.LineInvalid, $"lines[{i}].tagNo", $"Line {i + 1}: tag {tags[k]} is not a piece of this branch.");
            }

            var orderLine = lines[i].OrderLineId is { } lineId ? order?.Lines.FirstOrDefault(l => l.Id == lineId) : null;
            var ours = (piece.ReservedById == invoiceId && piece.ReservedByType == LockOwnerType)
                || (order is { OrderType: SalesOrderTypes.StockReservation } && piece.ReservedById == order.Id && piece.ReservedByType == SalesOrderService.LockOwnerType
                    && orderLine?.PieceId == piece.Id);
            if (!ours && (piece.ReservedById is not null || !string.Equals(piece.Status, "InStock", StringComparison.Ordinal)))
            {
                throw new ConflictException(SalesErrors.PieceReserved,
                    $"Line {i + 1}: piece {piece.TagNo} is {(piece.ReservedById is not null ? "reserved by another document" : piece.Status)}.");
            }

            var category = categories.GetValueOrDefault(piece.CategoryId);
            var purity = piece.PurityId is { } pid ? purities.GetValueOrDefault(pid) : null;
            if (category is not { Active: true, Kind: CategoryKinds.Jewellery or CategoryKinds.Metal } || purity is null)
            {
                throw SalesValidation.Invalid(InvoiceErrors.LineInvalid, $"lines[{i}].tagNo", $"Line {i + 1}: piece {piece.TagNo} is not of an active jewellery or metal category.");
            }

            if (category.HuidRequired && string.IsNullOrWhiteSpace(piece.Huid))
            {
                throw new DomainException(InvoiceErrors.HuidMissing, $"Line {i + 1}: piece {piece.TagNo} has no HUID; category {category.Code} needs one to be sold.");
            }

            if (lines[i].OrderLineId is not null)
            {
                RequireMatch(i, piece, orderLine, order!);
            }

            result.Add(new InvoicePiece(i, lines[i], piece, category, purity, orderLine));
        }

        return result;
    }

    /// <summary>The piece sold on an order line: the reserved piece of a Stock Reservation line, or a made piece of the line's category and karat.</summary>
    private static void RequireMatch(int index, StockPieceFacts piece, SalesOrderLine? line, SalesOrder order)
    {
        if (line is null || order.OrderType == SalesOrderTypes.Repair)
        {
            throw Mismatch(index, $"order {order.Number} has no piece line for tag {piece.TagNo}.");
        }

        if (order.OrderType == SalesOrderTypes.StockReservation ? line.PieceId != piece.Id : line.CategoryId != piece.CategoryId || line.PurityId != piece.PurityId)
        {
            throw Mismatch(index, order.OrderType == SalesOrderTypes.StockReservation
                ? $"tag {piece.TagNo} is not the piece reserved on line {line.LineNo} of order {order.Number}."
                : $"piece {piece.TagNo} is not of the category and karat of line {line.LineNo} of order {order.Number}.");
        }
    }

    /// <summary>C9b: the lines of a Repair order without a tag become service lines at the order line's charge and tax code.</summary>
    private static IReadOnlyList<(int Index, SalesInvoiceLineInput Input, SalesOrderLine Line)> ServiceLines(IReadOnlyList<SalesInvoiceLineInput> lines, SalesOrder? order)
    {
        var result = new List<(int, SalesInvoiceLineInput, SalesOrderLine)>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].OrderLineId is not { } lineId || !string.IsNullOrWhiteSpace(lines[i].TagNo))
            {
                continue;
            }

            var line = order?.Lines.FirstOrDefault(l => l.Id == lineId);
            if (order is null || line is null || order.OrderType != SalesOrderTypes.Repair || line.CategoryKind != CategoryKinds.Service)
            {
                throw Mismatch(i, "only the lines of a repair order are invoiced without a tag.");
            }

            if (lines[i].Rate is not null || lines[i].Discount is > 0m)
            {
                throw SalesValidation.Invalid(InvoiceErrors.LineInvalid, $"lines[{i}]", $"Line {i + 1}: a repair is invoiced at the order's charge.");
            }

            result.Add((i, lines[i], line));
        }

        return result;
    }

    /// <summary>The board rate of each karat now (SI-P1, 422 <c>rate.missing</c>).</summary>
    private async Task<IReadOnlyDictionary<Guid, decimal>> BoardRatesAsync(Guid organizationId, DateTimeOffset at, IReadOnlyList<InvoicePiece> pieces, CancellationToken cancellationToken)
    {
        if (pieces.Count == 0)
        {
            return new Dictionary<Guid, decimal>();
        }

        var rates = (await inventory.GetRatesAsync(organizationId, at, cancellationToken)).ToDictionary(r => r.PurityId);
        var result = new Dictionary<Guid, decimal>();
        foreach (var purity in pieces.Select(p => p.Purity).DistinctBy(p => p.Id))
        {
            if (rates.GetValueOrDefault(purity.Id) is not { RatePerGram: { } rate } || rate <= 0m)
            {
                throw new DomainException(SalesErrors.RateMissing, $"There is no board rate for {purity.Code} today; enter today's rate first.");
            }

            result[purity.Id] = rate;
        }

        return result;
    }

    /// <summary>
    /// A rate different from the board rate needs <c>sales.invoice.override-rate</c>, a discount <c>sales.invoice.discount</c> (403, SI-P2 / SI-P3);
    /// values already saved on this draft are not checked again (another user may post it). C9b: a rate on the line of a rate-fixed order is
    /// refused when the line is priced (400; the lock applies).
    /// </summary>
    private async Task RequireKeysAsync(IReadOnlyList<InvoicePiece> pieces, IReadOnlyDictionary<Guid, decimal> rates, SalesInvoice? existing, CancellationToken cancellationToken)
    {
        var stored = existing?.Lines.Where(l => l.PieceId is not null).ToDictionary(l => l.PieceId!.Value) ?? [];
        foreach (var p in pieces)
        {
            var saved = stored.GetValueOrDefault(p.Piece.Id);
            var rate = p.Input.Rate;
            if (rate is { } r && r != rates[p.Purity.Id] && !(saved is { RateSource: RateSources.Override } && saved.Rate == r)
                && !await permissions.HasAsync(SalesPermissions.InvoiceOverrideRate, cancellationToken))
            {
                throw new ForbiddenAccessException($"Line {p.Index + 1}: a rate different from the board rate needs {SalesPermissions.InvoiceOverrideRate}.",
                    InvoiceErrors.OverrideDenied);
            }

            if (p.Input.Discount is > 0m and var discount && saved?.Discount != discount && !await permissions.HasAsync(SalesPermissions.InvoiceDiscount, cancellationToken))
            {
                throw new ForbiddenAccessException($"Line {p.Index + 1}: a discount needs {SalesPermissions.InvoiceDiscount}.", InvoiceErrors.OverrideDenied);
            }
        }
    }


    /// <summary>The line values before pricing in the order of the input: pieces, order pieces and repair services.</summary>
    private static IReadOnlyList<SalesInvoiceLineValues> Values(
        IReadOnlyList<InvoicePiece> pieces, IReadOnlyList<(int Index, SalesInvoiceLineInput Input, SalesOrderLine Line)> services, IReadOnlyDictionary<Guid, decimal> rates,
        SalesOrder? order)
    {
        var used = new Dictionary<Guid, decimal>();
        var byIndex = new SortedDictionary<int, SalesInvoiceLineValues>();
        foreach (var p in pieces)
        {
            byIndex[p.Index] = p.OrderLine is null ? Line(p, rates[p.Purity.Id]) : OrderLine(p, rates[p.Purity.Id], order!, used);
        }

        foreach (var s in services)
        {
            byIndex[s.Index] = Service(s.Input, s.Line);
        }

        return byIndex.Values.ToList();
    }

    /// <summary>The line values before pricing: the piece's weights, the category's making, wastage and hallmark, the rate and its source.</summary>
    private static SalesInvoiceLineValues Line(InvoicePiece p, decimal boardRate)
    {
        var c = p.Category;
        var piece = p.Piece;
        var rate = p.Input.Rate ?? boardRate;
        var source = rate == boardRate ? RateSources.Board : RateSources.Override;
        var description = string.IsNullOrWhiteSpace(p.Input.Description) ? piece.Description ?? c.Name : p.Input.Description.Trim();
        return new SalesInvoiceLineValues(
            InvoiceLineKinds.Piece, piece.Id, piece.TagNo, piece.Huid, description, c.Id, c.Code, p.Purity.Id, p.Purity.Code, piece.PurityPercent ?? p.Purity.PurityPercent,
            piece.GrossWeight, piece.StoneWeight, piece.NetWeight, piece.FineWeight, source, boardRate, rate, c.WastagePercent ?? 0m,
            MakingBases.IsKnown(c.MakingBasis) ? c.MakingBasis! : MakingBases.PerGram, c.MakingValue ?? 0m, 0m, 0m, 0m, p.Input.Discount ?? 0m, p.Input.StoneValue ?? 0m,
            c.HallmarkCharge, 0m, 0m, 0m, c.TaxCodeId, null, 0m, c.HsnCode);
    }

    /// <summary>
    /// C9b (§2.7, SI-3): a piece of an order line – the order line's making, wastage, hallmark and stones; a rate-fixed order prices the net
    /// weight at its lock up to the lock's remaining weight (shared by the lines of the same karat in order) and the excess at the board rate.
    /// </summary>
    private static SalesInvoiceLineValues OrderLine(InvoicePiece p, decimal boardRate, SalesOrder order, Dictionary<Guid, decimal> used)
    {
        var line = p.OrderLine!;
        var piece = p.Piece;
        var rateLock = order.RateOption == RateOptions.Fixed ? order.RateLocks.FirstOrDefault(l => l.PurityId == p.Purity.Id) : null;
        decimal? lockedRate = null;
        var lockedWeight = 0m;
        var rate = p.Input.Rate ?? boardRate;
        var source = rate == boardRate ? RateSources.Board : RateSources.Override;
        if (rateLock is not null)
        {
            if (p.Input.Rate is not null)
            {
                throw SalesValidation.Invalid(InvoiceErrors.LineInvalid, $"lines[{p.Index}].rate", $"Line {p.Index + 1}: the line of a rate-fixed order is priced at its locked rate.");
            }

            var left = Math.Max(0m, rateLock.RemainingWeight - used.GetValueOrDefault(p.Purity.Id));
            lockedWeight = PriceEngine.Weight(Math.Min(piece.NetWeight, left));
            used[p.Purity.Id] = used.GetValueOrDefault(p.Purity.Id) + lockedWeight;
            lockedRate = rateLock.RatePerGram;
            rate = boardRate;
            source = RateSources.Locked;
        }

        var description = string.IsNullOrWhiteSpace(p.Input.Description) ? line.Description : p.Input.Description.Trim();
        return new SalesInvoiceLineValues(
            InvoiceLineKinds.OrderPiece, piece.Id, piece.TagNo, piece.Huid, description, p.Category.Id, p.Category.Code, p.Purity.Id, p.Purity.Code,
            piece.PurityPercent ?? p.Purity.PurityPercent, piece.GrossWeight, piece.StoneWeight, piece.NetWeight, piece.FineWeight, source, boardRate, rate,
            line.WastagePercent ?? p.Category.WastagePercent ?? 0m, MakingBases.IsKnown(line.MakingBasis) ? line.MakingBasis! : MakingBases.PerGram,
            line.MakingValue ?? p.Category.MakingValue ?? 0m, 0m, 0m, 0m, p.Input.Discount ?? 0m, p.Input.StoneValue ?? line.EstStoneValue, line.HallmarkCharge, 0m, 0m, 0m,
            line.TaxCodeId ?? p.Category.TaxCodeId, null, 0m, line.HsnCode ?? p.Category.HsnCode, line.Id, lockedRate, lockedWeight);
    }

    /// <summary>C9b (SI-11): a repair line – the order line's service charge, tax code and HSN; no piece, weights or rate.</summary>
    private static SalesInvoiceLineValues Service(SalesInvoiceLineInput input, SalesOrderLine line)
    {
        var description = string.IsNullOrWhiteSpace(input.Description) ? line.Description : input.Description.Trim();
        return new SalesInvoiceLineValues(
            InvoiceLineKinds.Service, null, null, null, description, line.CategoryId, line.CategoryCode, null, null, null, 0m, 0m, 0m, 0m, RateSources.Board, null, null, 0m,
            MakingBases.Fixed, 0m, 0m, 0m, 0m, 0m, 0m, 0m, line.ServiceCharge ?? 0m, 0m, 0m, line.TaxCodeId, null, 0m, line.HsnCode, line.Id);
    }

    /// <summary>
    /// The price engine and output GST for the lines (rates as given; <c>Hallmarking</c> of the given values is the charge per piece): the priced
    /// line values and the totals.
    /// </summary>
    private async Task<(IReadOnlyList<SalesInvoiceLineValues> Lines, InvoiceTotals Totals)> PriceAsync(
        Guid organizationId, Guid unitId, DateOnly date, InvoiceCustomer customer, IReadOnlyList<SalesInvoiceLineValues> values, CancellationToken cancellationToken)
    {
        var inputs = values.Select((v, i) => new PricingLine(i + 1, new PriceLineInput(
            (i + 1).ToString(CultureInfo.InvariantCulture), v.Kind == InvoiceLineKinds.Service ? PriceLineKinds.Service : PriceLineKinds.Weight, v.NetWeight,
            v.PurityPercent ?? 0m, 1, v.Rate ?? 0m, v.WastagePercent, v.MakingBasis, v.MakingValue, v.Stones, v.Hallmarking, v.ServiceCharge, v.Discount, v.LockedWeight,
            v.LockedRate ?? 0m), v.HsnCode, v.TaxCodeId)).ToList();
        PricingResult result;
        try
        {
            result = await pricing.PriceAsync(organizationId, unitId, date, customer.Customer.StateCode, customer.Customer.RegistrationType, inputs, cancellationToken);
        }
        catch (DomainException ex) when (ex.Code == InvoiceErrors.DiscountInvalid)
        {
            throw SalesValidation.Invalid(ex.Code, "lines", ex.Message);
        }

        var lines = result.Lines.Select(r =>
        {
            var v = values[r.LineNo - 1];
            var p = r.Price;
            return v with
            {
                MetalValue = p.MetalValue, ValueAddition = p.ValueAddition, Making = p.Making, Discount = p.Discount, Stones = p.Stones, Hallmarking = p.Hallmarking,
                ServiceCharge = v.Kind == InvoiceLineKinds.Service ? p.LineValue : 0m, Taxable = p.LineValue, Tax = r.Tax?.Tax ?? 0m, TaxCodeId = r.Tax?.TaxCodeId ?? v.TaxCodeId,
                TaxCode = r.Tax?.TaxCode, TaxRatePercent = r.Tax?.RatePercent ?? 0m, FineWeight = v.FineWeight > 0m ? v.FineWeight : p.FineWeight,
            };
        }).ToList();
        var t = result.Totals;
        var totals = new InvoiceTotals(
            t.MetalValue, t.ValueAddition, t.Making, t.Discount, t.Stones, t.Hallmarking, lines.Sum(l => l.ServiceCharge), t.Taxable, t.Tax.Cgst, t.Tax.Sgst, t.Tax.Utgst,
            t.Tax.Igst, t.Tax.Cess, t.RoundOff, t.Total, result.InterState, result.RateVersionIds);
        return (lines, totals);
    }

    /// <summary>
    /// Tenders (SI-R5, SI-R11, SI-R12): a money tender's account is an active bank / cash account of the branch matching its mode (400
    /// <c>sales.invoice.account_invalid</c>); an <c>Advance</c> adjusts an open AR advance of this named customer up to its open amount (400
    /// <c>sales.invoice.advance_invalid</c>); <c>Credit</c> needs a named customer (400 <c>sales.invoice.credit_invalid</c>) and
    /// <c>sales.invoice.credit</c> (403) and is due after the customer's credit days.
    /// </summary>
    private async Task<IReadOnlyList<SalesInvoiceTenderValues>> TendersAsync(
        SalesOrganization company, SalesOrganization unit, PricedCustomer customer, DateOnly today, IReadOnlyList<SalesInvoiceTenderInput> tenders, SalesInvoice? existing,
        CancellationToken cancellationToken)
    {
        if (tenders.Count == 0)
        {
            return [];
        }

        var accountsTask = tenders.Any(t => TenderModes.IsMoney(t.Mode))
            ? bankAccounts.ListAsync(company.Id, unit.Id, cancellationToken)
            : Task.FromResult<IReadOnlyList<BankAccountFacts>>([]);
        var advancesTask = tenders.Any(t => t.Mode == TenderModes.Advance) && !customer.Customer.IsWalkIn
            ? openAdvances.ListAsync(company.Id, customer.Customer.Customer.Id, cancellationToken)
            : Task.FromResult<IReadOnlyList<OpenAdvanceFacts>>([]);
        await Task.WhenAll(accountsTask, advancesTask);
        var accounts = (await accountsTask).ToDictionary(a => a.Id);
        var advances = (await advancesTask).GroupBy(a => a.DocumentRef, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Sum(a => a.OpenAmount), StringComparer.OrdinalIgnoreCase);
        var adjusted = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var result = new List<SalesInvoiceTenderValues>();
        for (var i = 0; i < tenders.Count; i++)
        {
            var t = tenders[i];
            result.Add(t.Mode switch
            {
                TenderModes.Advance => await AdvanceAsync(company, customer, t, i, advances, adjusted, cancellationToken),
                TenderModes.Credit => await CreditAsync(customer, t, i, today, existing, cancellationToken),
                _ => Money(t, i, accounts),
            });
        }

        return result;
    }

    private static SalesInvoiceTenderValues Money(SalesInvoiceTenderInput t, int i, IReadOnlyDictionary<Guid, BankAccountFacts> accounts)
    {
        if (accounts.GetValueOrDefault(t.BankAccountId ?? Guid.Empty) is not { } found)
        {
            throw SalesValidation.Invalid(InvoiceErrors.AccountInvalid, $"tenders[{i}].bankAccountId", $"Tender {i + 1}: choose a bank or cash account of the branch.");
        }

        var cash = string.Equals(found.Kind, "Cash", StringComparison.Ordinal);
        if (cash != (t.Mode == TenderModes.Cash))
        {
            throw SalesValidation.Invalid(InvoiceErrors.AccountInvalid, $"tenders[{i}].bankAccountId",
                t.Mode == TenderModes.Cash ? $"Tender {i + 1}: cash goes to a cash account." : $"Tender {i + 1}: {t.Mode} goes to a bank account.");
        }

        var name = found.MaskedNumber is null ? found.Name : $"{found.Name} {found.MaskedNumber}";
        return new SalesInvoiceTenderValues(t.Mode!, t.Amount!.Value, new BankAccountRef(found.Id, name, found.Kind), t.Reference);
    }

    private async Task<SalesInvoiceTenderValues> AdvanceAsync(
        SalesOrganization company, PricedCustomer customer, SalesInvoiceTenderInput t, int i, IReadOnlyDictionary<string, decimal> open, Dictionary<string, decimal> adjusted,
        CancellationToken cancellationToken)
    {
        var field = $"tenders[{i}].advanceNumber";
        if (customer.Customer.IsWalkIn)
        {
            throw SalesValidation.Invalid(InvoiceErrors.AdvanceInvalid, field, $"Tender {i + 1}: advances are adjusted on invoices of named customers.");
        }

        var number = t.AdvanceNumber!.Trim();
        if (!open.TryGetValue(number, out var openAmount))
        {
            throw SalesValidation.Invalid(InvoiceErrors.AdvanceInvalid, field, $"Tender {i + 1}: {number} is not an open advance of customer {customer.Customer.Customer.Code}.");
        }

        var total = adjusted.GetValueOrDefault(number) + t.Amount!.Value;
        if (total > openAmount)
        {
            throw SalesValidation.Invalid(InvoiceErrors.AdvanceInvalid, field, $"Tender {i + 1}: {number} has {SalesFormat.Number(openAmount)} open; {SalesFormat.Number(total)} cannot be adjusted.");
        }

        adjusted[number] = total;
        var receipt = await orders.FindAdvanceByNumberAsync(company.Id, number, cancellationToken);
        return new SalesInvoiceTenderValues(TenderModes.Advance, t.Amount.Value, null, t.Reference, number, receipt?.Id);
    }

    private async Task<SalesInvoiceTenderValues> CreditAsync(
        PricedCustomer customer, SalesInvoiceTenderInput t, int i, DateOnly today, SalesInvoice? existing, CancellationToken cancellationToken)
    {
        if (customer.Customer.IsWalkIn)
        {
            throw SalesValidation.Invalid(InvoiceErrors.CreditInvalid, $"tenders[{i}].mode", $"Tender {i + 1}: credit is given to named customers only.");
        }

        var saved = existing?.Tenders.Any(s => s.Mode == TenderModes.Credit && s.Amount == t.Amount) ?? false;
        if (!saved && !await permissions.HasAsync(SalesPermissions.InvoiceCredit, cancellationToken))
        {
            throw new ForbiddenAccessException($"Tender {i + 1}: a credit sale needs {SalesPermissions.InvoiceCredit}.", InvoiceErrors.CreditDenied);
        }

        return new SalesInvoiceTenderValues(TenderModes.Credit, t.Amount!.Value, null, t.Reference, DueDate: today.AddDays(customer.CreditDays));
    }
}

/// <summary>Helpers on invoices for the application layer.</summary>
public static class SalesInvoiceExtensions
{
    public static decimal Tax(this SalesInvoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        return invoice.Cgst + invoice.Sgst + invoice.Utgst + invoice.Igst + invoice.Cess;
    }
}
