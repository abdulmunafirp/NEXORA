using FluentValidation;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Numbering;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents.Sales;
using Nexora.Sales.Application.Organizations;
using Nexora.Sales.Application.Pricing;
using Nexora.Sales.Domain.Orders;
using Nexora.Sales.Domain.Organizations;

namespace Nexora.Sales.Application.Orders;

/// <summary>
/// A sales order as entered on the <i>New order</i> drawer (SalesOrders.md §2). <c>BookingDate</c> null = today; <c>RateOption</c> null =
/// <c>Fixed</c> (<c>NotApplicable</c> for repairs).
/// </summary>
public sealed record SalesOrderInput(
    Guid? UnitId, Guid? CustomerId, string? OrderType, DateOnly? BookingDate, DateOnly? PromisedDate, Guid? KarigarId, string? RateOption, string? Note,
    IReadOnlyList<SalesOrderLineInput>? Lines);

public sealed class SalesOrderInputValidator : AbstractValidator<SalesOrderInput>
{
    public SalesOrderInputValidator()
    {
        RuleFor(o => o.UnitId).NotNull().WithErrorCode(SalesErrors.UnitInvalid).WithMessage("Choose the branch.");
        RuleFor(o => o.CustomerId).NotNull().WithErrorCode(SalesErrors.CustomerInvalid).WithMessage("Choose the customer.");
        RuleFor(o => o.OrderType).NotEmpty().WithErrorCode(SalesErrors.TypeInvalid).WithMessage("Choose the order type.")
            .Must(t => t is null || SalesOrderTypes.All.Contains(t)).WithErrorCode(SalesErrors.TypeInvalid).WithMessage("The order type is Custom, StockReservation or Repair.");
        RuleFor(o => o.RateOption).Must(r => r is null || RateOptions.All.Contains(r)).WithErrorCode(SalesErrors.TypeInvalid)
            .WithMessage("The gold rate option is Fixed or Unfixed.");
        RuleFor(o => o.PromisedDate).NotNull().WithErrorCode(SalesErrors.DatesInvalid).WithMessage("Enter the promised delivery date.");
        RuleFor(o => o).Must(o => o.PromisedDate is null || o.BookingDate is null || o.PromisedDate >= o.BookingDate).WithName("promisedDate")
            .WithErrorCode(SalesErrors.DatesInvalid).WithMessage("The promised delivery is on or after the booking date.");
        RuleFor(o => o.Note).MaximumLength(SalesOrder.NoteMaxLength);
        RuleFor(o => o.Lines).NotEmpty().WithErrorCode(SalesErrors.LineInvalid).WithMessage("Add at least one item.")
            .Must(l => l is null || l.Count <= SalesOrder.MaxLines).WithErrorCode(SalesErrors.LineInvalid).WithMessage($"An order has at most {SalesOrder.MaxLines} items.");
        RuleForEach(o => o.Lines).SetValidator(new SalesOrderLineInputValidator());
    }
}

public sealed record CreateSalesOrder(SalesOrderInput Order);

public sealed record UpdateSalesOrder(Guid Id, SalesOrderInput Order, uint RowVersion);

/// <summary>Confirmation; <c>Advance</c> = <i>Receive a booking advance now</i> (C8b, needs <c>sales.order.advance</c>).</summary>
public sealed record ConfirmSalesOrder(Guid Id, uint RowVersion, SalesAdvanceInput? Advance = null);

public sealed record RescheduleSalesOrder(Guid Id, DateOnly? PromisedDate, string? Note, uint RowVersion);

public sealed record MarkSalesOrderReady(Guid Id, uint RowVersion);

public sealed class CreateSalesOrderValidator : AbstractValidator<CreateSalesOrder>
{
    public CreateSalesOrderValidator() => RuleFor(c => c.Order).NotNull().SetValidator(new SalesOrderInputValidator());
}

public sealed class UpdateSalesOrderValidator : AbstractValidator<UpdateSalesOrder>
{
    public UpdateSalesOrderValidator() => RuleFor(c => c.Order).NotNull().SetValidator(new SalesOrderInputValidator());
}

public sealed class RescheduleSalesOrderValidator : AbstractValidator<RescheduleSalesOrder>
{
    public RescheduleSalesOrderValidator()
    {
        RuleFor(c => c.PromisedDate).NotNull().WithErrorCode(SalesErrors.DatesInvalid).WithMessage("Enter the promised delivery date.");
        RuleFor(c => c.Note).MaximumLength(SalesOrder.NoteMaxLength);
    }
}

/// <summary>A draft checked and priced: header, line values and the estimate.</summary>
internal sealed record DraftedOrder(SalesOrganization Unit, SalesOrderHeader Header, IReadOnlyList<SalesOrderLineValues> Lines, OrderEstimate Estimate);

/// <summary>
/// Sales orders (SalesOrders.md §2): drafts with the category defaults and the estimate of the price engine, confirmation (rate locks of
/// rate-fixed orders, reserved pieces of stock reservations, gapless <c>SO/</c> number, frozen terms, the job order request and the first
/// advance), reschedule and mark ready; every change audited. Cancellation: <see cref="SalesOrderCancellationService"/>.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class SalesOrderService(
    CompanyGuard guard, SalesOrganizationResolver organizations, IOrderRepository orders, IPartyDirectory parties, IFinancialYears years, ISalesSettings settings,
    IDocumentSequences sequences, IInventoryCatalogue inventory, IStockReservations stock, PricingCore pricing, IPermissionProbe permissions, IDataScope dataScope,
    ICurrentUser currentUser, SalesOrderQueryService queries, SalesOrderAdvanceService advances, IIntegrationEventPublisher publisher, IAuditPublisher audit,
    IUnitOfWork unitOfWork, TimeProvider clock)
{
    public const string EntityType = "SalesOrder";
    public const string LockOwnerType = "sales.order";
    public const string JobWorker = "JobWorker";

    private string Actor => currentUser.UserId ?? "system";

    public Task<SalesOrderDto> CreateAsync(CreateSalesOrder command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var draft = await DraftAsync(company, command.Order, null, cancellationToken);
        var order = SalesOrder.Draft(company.Id, draft.Header, draft.Lines);
        order.SetEstimate(draft.Estimate);
        orders.Add(order);
        await audit.RecordAsync(Entry("sales.order.created", order), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(order, cancellationToken);
    });

    public Task<SalesOrderDto> UpdateAsync(UpdateSalesOrder command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var order = await RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        order.EnsureStatus(SalesOrderStatuses.Draft);
        var draft = await DraftAsync(company, command.Order, order, cancellationToken);
        if (order.OrderType == SalesOrderTypes.StockReservation)
        {
            // A confirmation that failed after its reservation leaves the pieces held for this draft: the save hands them back.
            await stock.ReleaseAsync(company.Id, LockOwnerType, order.Id, cancellationToken);
        }

        var before = Values(order);
        order.Apply(draft.Header, draft.Lines);
        order.SetEstimate(draft.Estimate);
        await audit.RecordAsync(SalesAudit.Entry("sales.order.updated", $"Sales order {order.DraftRef} changed.", order.Id, before, Values(order)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(order, cancellationToken);
    });

    /// <summary>
    /// Confirms a draft (SalesOrders.md §2.2 step 3): the customer, karigar, period and catalogue are checked again; a rate-fixed order locks the
    /// rate of each karat now (booking date must be today, L6) and is estimated at the locks; then number <c>SO/…</c> and confirm in one transaction.
    /// </summary>
    public Task<SalesOrderDto> ConfirmAsync(ConfirmSalesOrder command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var order = await RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        order.EnsureStatus(SalesOrderStatuses.Draft);
        var input = InputOf(order);
        var now = clock.GetUtcNow();
        var companySettings = await settings.GetAsync(company.Id, cancellationToken);
        if (order.RateOption == RateOptions.Fixed && order.BookingDate != companySettings.LocalDate(now))
        {
            throw new DomainException(SalesErrors.LockDate, "A rate-fixed order locks today's rate: set the booking date to today to confirm it.");
        }

        var (unit, header, values, year) = await CheckAsync(company, input, order, checkOverride: false, cancellationToken);
        PreparedAdvance? advance = null;
        if (command.Advance is { } advanceInput)
        {
            if (!await permissions.HasAsync(SalesPermissions.OrderAdvance, cancellationToken))
            {
                throw new ForbiddenAccessException($"Receiving an advance needs {SalesPermissions.OrderAdvance}.");
            }

            advance = await advances.PrepareAsync(company, order, advanceInput, cancellationToken);
        }

        if (order.OrderType == SalesOrderTypes.StockReservation)
        {
            // Idempotent per owner: a retried confirmation keeps its pieces (L25, no expiry).
            await stock.ReserveAsync(company.Id, LockOwnerType, order.Id, values.Where(v => v.PieceId is not null).Select(v => v.PieceId!.Value).ToList(), cancellationToken);
        }

        var locks = new List<RateLockValues>();
        IReadOnlyDictionary<Guid, decimal> rates;
        if (order.RateOption == RateOptions.Fixed)
        {
            foreach (var purityId in values.Where(v => v.PurityId is not null).Select(v => v.PurityId!.Value).Distinct())
            {
                var taken = await inventory.LockRateAsync(company.Id, purityId, now, LockOwnerType, order.Id, cancellationToken);
                locks.Add(new RateLockValues(purityId, taken.MetalId, taken.LockId, taken.RateId, taken.RatePerGram, taken.LockedAt, 0m, companySettings.RateLockTolerancePercent));
            }

            rates = locks.ToDictionary(l => l.PurityId, l => l.RatePerGram);
        }
        else
        {
            rates = await pricing.BoardRatesAsync(company.Id, now, values, cancellationToken);
        }

        var estimate = await EstimateAsync(company, unit, header, values, rates, cancellationToken);
        var customer = header.Customer;
        await using (var transaction = await orders.BeginTransactionAsync(cancellationToken))
        {
            await orders.LockAsync(order.Id, cancellationToken);
            var number = await NumberAsync(company, unit, companySettings.OrderFormat, year, order.BookingDate, cancellationToken);
            // Two saves in one transaction: the lines get their final estimate while the order is still a draft (the line guard
            // refuses changes to lines of a confirmed order), then the order is confirmed.
            order.Apply(header, values);
            order.SetEstimate(estimate);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            order.Confirm(number, customer, locks, Actor, now);
            if (order.NeedsJobOrder)
            {
                await publisher.PublishAsync(Confirmed(order));
            }

            await audit.RecordAsync(Entry("sales.order.confirmed", order), cancellationToken);
            if (advance is not null)
            {
                await advances.AddAsync(company, order, advance, Actor, now, cancellationToken);
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return await queries.DetailAsync(order, cancellationToken);
    });

    public Task<SalesOrderDto> RescheduleAsync(RescheduleSalesOrder command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var order = await RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        var before = Values(order);
        order.Reschedule(command.PromisedDate ?? order.PromisedDate, command.Note);
        await audit.RecordAsync(SalesAudit.Entry(
            "sales.order.rescheduled", $"Sales order {order.Number ?? order.DraftRef}: promised delivery and notes changed.", order.Id, before, Values(order)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(order, cancellationToken);
    });

    public Task<SalesOrderDto> MarkReadyAsync(MarkSalesOrderReady command, CancellationToken cancellationToken) => SalesFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var order = await RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        order.MarkReady(Actor, clock.GetUtcNow());
        await audit.RecordAsync(Entry("sales.order.ready", order), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(order, cancellationToken);
    });

    /// <summary>The order of the user's company and branch scope, at the version the client read.</summary>
    public Task<SalesOrder> RequireAsync(SalesOrganization company, Guid id, uint rowVersion, CancellationToken cancellationToken) =>
        OrderAccess.RequireAsync(orders, company, id, rowVersion, cancellationToken);

    /// <summary>
    /// <c>SalesOrderConfirmedV1</c> (L20): the karigar and the metal lines of a custom order; Purchasing answers with the Draft job order or a
    /// refusal. Service lines are not made by the karigar.
    /// </summary>
    public static SalesOrderConfirmedV1 Confirmed(SalesOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        var lines = order.Lines.Where(l => l.PurityId is not null).OrderBy(l => l.LineNo).Select(l => new SalesOrderJobLine(
            l.Id, l.LineNo, l.CategoryId, l.PurityId, l.Description, l.DesignRef, l.StoneDetails, l.EstGrossWeight, l.EstNetWeight, l.Pieces)).ToList();
        return new SalesOrderConfirmedV1(order.Id, order.Number!, order.OrganizationUnitId, order.BookingDate, order.PromisedDate, order.KarigarId!.Value, order.CustomerName,
            lines) { OrganizationId = order.OrganizationId };
    }

    public static AuditEntry Entry(string action, SalesOrder order)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(order);
        return SalesAudit.Entry(action, $"Sales order {order.Number ?? order.DraftRef} {action[(action.LastIndexOf('.') + 1)..]}.", order.Id, null, Values(order));
    }

    /// <summary>Audit values: no GSTIN (sensitive), no customer contact; pricing overrides are visible per line.</summary>
    public static Dictionary<string, object?> Values(SalesOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        return new Dictionary<string, object?>
        {
            ["number"] = order.Number,
            ["draftRef"] = order.DraftRef,
            ["status"] = order.Status,
            ["orderType"] = order.OrderType,
            ["rateOption"] = order.RateOption,
            ["unitId"] = order.OrganizationUnitId,
            ["customerId"] = order.CustomerId,
            ["customerCode"] = order.CustomerCode,
            ["karigarCode"] = order.KarigarCode,
            ["bookingDate"] = SalesFormat.Date(order.BookingDate),
            ["promisedDate"] = SalesFormat.Date(order.PromisedDate),
            ["note"] = order.Note,
            ["estTotal"] = SalesFormat.Number(order.EstTotal),
            ["cancelReason"] = order.CancelReason,
            ["advanceHeld"] = SalesFormat.Number(order.AdvanceHeld),
            ["refundAmount"] = order.RefundAmount > 0m ? SalesFormat.Number(order.RefundAmount) : null,
            ["forfeitAmount"] = order.ForfeitAmount > 0m ? SalesFormat.Number(order.ForfeitAmount) : null,
            ["refundBankAccountId"] = order.RefundBankAccountId,
            ["rejectionReason"] = order.RejectionReason,
            ["jobOrderStatus"] = order.JobOrderStatus,
            ["locks"] = order.RateLocks.Select(l => new { l.PurityId, RatePerGram = SalesFormat.Number(l.RatePerGram), LockedNetWeight = SalesFormat.Number(l.LockedNetWeight) }).ToList(),
            ["lines"] = order.Lines.OrderBy(l => l.LineNo).Select(l => new
            {
                l.LineNo,
                l.CategoryCode,
                l.PurityCode,
                EstNetWeight = l.EstNetWeight is { } n ? SalesFormat.Number(n) : null,
                MakingValue = l.MakingValue is { } m ? SalesFormat.Number(m) : null,
                WastagePercent = l.WastagePercent is { } w ? SalesFormat.Number(w) : null,
                l.PricingOverridden,
                l.TagNo,
            }).ToList(),
        };
    }

    /// <summary>The input a stored draft was saved with (confirmation re-checks it against today's masters).</summary>
    private static SalesOrderInput InputOf(SalesOrder order) => new(
        order.OrganizationUnitId, order.CustomerId, order.OrderType, order.BookingDate, order.PromisedDate, order.KarigarId, order.RateOption, order.Note,
        order.Lines.OrderBy(l => l.LineNo).Select(l => new SalesOrderLineInput(
            l.Id, l.Description, l.CategoryId, l.PurityId, l.EstGrossWeight, l.EstNetWeight, l.Pieces, l.MakingValue, l.WastagePercent, l.StoneDetails, l.EstStoneValue,
            l.ServiceCharge, l.CustomerPiece, l.DesignRef, l.TagNo)).ToList());

    private async Task<DraftedOrder> DraftAsync(SalesOrganization company, SalesOrderInput input, SalesOrder? existing, CancellationToken cancellationToken)
    {
        var (unit, header, values, _) = await CheckAsync(company, input, existing, checkOverride: true, cancellationToken);
        var (_, at) = await pricing.PricingTimeAsync(company.Id, header.BookingDate, clock.GetUtcNow(), "bookingDate", cancellationToken);
        var rates = await pricing.BoardRatesAsync(company.Id, at, values, cancellationToken);
        return new DraftedOrder(unit, header, values, await EstimateAsync(company, unit, header, values, rates, cancellationToken));
    }

    /// <summary>
    /// Branch (in the user's scope), customer (SO-R1), karigar (SO-R4), booking date and year (SO-R2), type (Stock Reservation with C8b), rate
    /// option, lines with category defaults and the pricing-override key (SO-R6, only for values that changed).
    /// </summary>
    private async Task<(SalesOrganization Unit, SalesOrderHeader Header, IReadOnlyList<SalesOrderLineValues> Lines, FinancialYearFacts Year)> CheckAsync(
        SalesOrganization company, SalesOrderInput input, SalesOrder? existing, bool checkOverride, CancellationToken cancellationToken)
    {
        var unit = await organizations.RequireUnitAsync(company, input.UnitId ?? Guid.Empty, "unitId", cancellationToken);
        if (!(dataScope.IsIgnored || (dataScope.Current is { Granted: true } scope && (scope.AllUnits || scope.UnitIds.Contains(unit.Id)))))
        {
            throw new DataScopeDeniedException(EntityType, company.Id, unit.Id);
        }

        var type = input.OrderType ?? SalesOrderTypes.Custom;
        var customerTask = RequireCustomerAsync(company, unit, input.CustomerId, cancellationToken);
        var karigarTask = RequireKarigarAsync(company, unit, input.KarigarId, type, cancellationToken);
        var today = (await settings.GetAsync(company.Id, cancellationToken)).LocalDate(clock.GetUtcNow());
        var booking = input.BookingDate ?? today;
        if (booking > today)
        {
            throw SalesValidation.Invalid(SalesErrors.DatesInvalid, "bookingDate", "The booking date cannot be in the future.");
        }

        var yearTask = years.ForDateAsync(company.Id, booking, cancellationToken);
        var lineInputs = await PiecesAsync(company, unit, type, input.Lines ?? [], existing, cancellationToken);
        var catalogueTask = pricing.CatalogueAsync(company.Id, lineInputs.Select(l => l.Input).ToList(), cancellationToken);
        await Task.WhenAll(customerTask, karigarTask, yearTask, catalogueTask);
        var year = await yearTask ?? throw new DomainException(SalesErrors.PeriodNotFound, $"No financial year covers {SalesFormat.Date(booking)}.");
        var catalogue = await catalogueTask;
        var values = lineInputs.Select((l, i) => l.Piece is { } piece
            ? PricingCore.Build(i, l.Input, catalogue) with { PieceId = piece.Id, TagNo = piece.TagNo }
            : PricingCore.Build(i, l.Input, catalogue)).ToList();
        if (checkOverride)
        {
            await RequireOverrideAsync(values, existing, cancellationToken);
        }

        var rateOption = type == SalesOrderTypes.Repair ? RateOptions.NotApplicable : input.RateOption ?? RateOptions.Fixed;
        var header = new SalesOrderHeader(
            unit.Id, await customerTask, type, booking, input.PromisedDate ?? booking, year.YearId, await karigarTask, rateOption, input.Note);
        return (unit, header, values, year);
    }

    /// <summary>
    /// Stock Reservation lines (SO-R13): each names the tag of a piece of the branch in stock (or already reserved for this order); category,
    /// karat and weights come from the piece. Other order types carry no tag.
    /// </summary>
    private async Task<IReadOnlyList<(SalesOrderLineInput Input, StockPieceFacts? Piece)>> PiecesAsync(
        SalesOrganization company, SalesOrganization unit, string type, IReadOnlyList<SalesOrderLineInput> lines, SalesOrder? existing, CancellationToken cancellationToken)
    {
        if (type != SalesOrderTypes.StockReservation)
        {
            var tagged = lines.Select((l, i) => (l, i)).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x.l.TagNo));
            return tagged.l is not null
                ? throw SalesValidation.Invalid(SalesErrors.LineInvalid, $"lines[{tagged.i}].tagNo", "Only stock reservation orders name tagged pieces.")
                : lines.Select(l => (l, (StockPieceFacts?)null)).ToList();
        }

        var tags = lines.Select(l => l.TagNo?.Trim() ?? string.Empty).ToList();
        for (var i = 0; i < tags.Count; i++)
        {
            if (tags[i].Length == 0 || tags.FindIndex(t => string.Equals(t, tags[i], StringComparison.OrdinalIgnoreCase)) != i)
            {
                throw SalesValidation.Invalid(SalesErrors.LineInvalid, $"lines[{i}].tagNo",
                    tags[i].Length == 0 ? $"Line {i + 1}: enter the tag number of the piece." : $"Line {i + 1}: tag {tags[i]} is already on the order.");
            }
        }

        var pieces = (await stock.GetPiecesAsync(company.Id, tags, cancellationToken)).ToDictionary(p => p.TagNo, StringComparer.OrdinalIgnoreCase);
        return lines.Select((l, i) => Piece(l, i, tags[i], pieces, unit, existing)).ToList();
    }

    private static (SalesOrderLineInput Input, StockPieceFacts? Piece) Piece(
        SalesOrderLineInput line, int index, string tag, Dictionary<string, StockPieceFacts> pieces, SalesOrganization unit, SalesOrder? existing)
    {
        if (!pieces.TryGetValue(tag, out var piece) || piece.UnitId != unit.Id)
        {
            throw SalesValidation.Invalid(SalesErrors.LineInvalid, $"lines[{index}].tagNo", $"Line {index + 1}: tag {tag} is not a piece of this branch.");
        }

        var ours = existing is not null && piece.ReservedById == existing.Id && piece.ReservedByType == LockOwnerType;
        if (!ours && (piece.ReservedById is not null || !string.Equals(piece.Status, "InStock", StringComparison.Ordinal)))
        {
            throw new ConflictException(SalesErrors.PieceReserved,
                $"Line {index + 1}: piece {piece.TagNo} is {(piece.ReservedById is not null ? "reserved by another document" : piece.Status)}.");
        }

        var input = line with
        {
            CategoryId = piece.CategoryId,
            PurityId = piece.PurityId,
            EstGrossWeight = piece.GrossWeight,
            EstNetWeight = piece.NetWeight,
            Pieces = 1,
            Description = string.IsNullOrWhiteSpace(line.Description) ? piece.Description : line.Description,
            TagNo = piece.TagNo,
        };
        return (input, piece);
    }

    private async Task RequireOverrideAsync(IReadOnlyList<SalesOrderLineValues> values, SalesOrder? existing, CancellationToken cancellationToken)
    {
        var stored = existing?.Lines.ToDictionary(l => l.Id) ?? [];
        var changed = values.Select((v, i) => (v, i)).Where(x => x.v.PricingOverridden
            && !(x.v.Id is { } id && stored.TryGetValue(id, out var line) && line.MakingValue == x.v.MakingValue && line.WastagePercent == x.v.WastagePercent)).ToList();
        if (changed.Count > 0 && !await permissions.HasAsync(SalesPermissions.OrderOverridePricing, cancellationToken))
        {
            var (_, index) = changed[0];
            throw new ForbiddenAccessException(
                $"Line {index + 1}: a making charge or wastage different from the category default needs {SalesPermissions.OrderOverridePricing}.",
                SalesErrors.PricingOverrideDenied);
        }
    }

    private async Task<CustomerSnapshot> RequireCustomerAsync(SalesOrganization company, SalesOrganization unit, Guid? customerId, CancellationToken cancellationToken)
    {
        var id = customerId ?? throw SalesValidation.Invalid(SalesErrors.CustomerInvalid, "customerId", "Choose the customer.");
        var customer = await parties.GetAsync(company.Id, id, cancellationToken);
        if (!customer.Found || customer.PartyType is not ("Customer" or "Both"))
        {
            throw SalesValidation.Invalid(SalesErrors.CustomerInvalid, "customerId", "Choose a customer of the company.");
        }

        if (customer.IsWalkIn)
        {
            throw SalesValidation.Invalid(SalesErrors.CustomerInvalid, "customerId", "Orders need a contactable customer; the walk-in customer cannot place orders.");
        }

        if (!customer.Active)
        {
            throw SalesValidation.Invalid(SalesErrors.CustomerInvalid, "customerId", $"Customer {customer.Code} is inactive.");
        }

        if (customer.BranchUnitIds.Count > 0 && !customer.BranchUnitIds.Intersect(SalesOrganizationResolver.PathIds(unit)).Any())
        {
            throw SalesValidation.Invalid(SalesErrors.CustomerInvalid, "customerId", $"Customer {customer.Code} is not served by this branch.");
        }

        return new CustomerSnapshot(customer.Id, customer.Name, customer.Code, customer.Gstin, customer.StateCode, customer.RegistrationType);
    }

    private async Task<KarigarRef?> RequireKarigarAsync(SalesOrganization company, SalesOrganization unit, Guid? karigarId, string orderType, CancellationToken cancellationToken)
    {
        if (karigarId is not { } id)
        {
            return null;
        }

        if (orderType != SalesOrderTypes.Custom)
        {
            throw SalesValidation.Invalid(SalesErrors.KarigarInvalid, "karigarId", "Only custom orders are assigned to a karigar.");
        }

        var karigar = await parties.GetAsync(company.Id, id, cancellationToken);
        if (!karigar.Found || karigar.PartyType is not ("Supplier" or "Both") || !string.Equals(karigar.SupplierType, JobWorker, StringComparison.Ordinal) || !karigar.Active)
        {
            throw SalesValidation.Invalid(SalesErrors.KarigarInvalid, "karigarId", "Choose an active karigar (a supplier of type job worker) of the company.");
        }

        if (karigar.BranchUnitIds.Count > 0 && !karigar.BranchUnitIds.Intersect(SalesOrganizationResolver.PathIds(unit)).Any())
        {
            throw SalesValidation.Invalid(SalesErrors.KarigarInvalid, "karigarId", $"Karigar {karigar.Code} is not used by this branch.");
        }

        return new KarigarRef(karigar.Id, karigar.Name, karigar.Code);
    }

    private async Task<OrderEstimate> EstimateAsync(
        SalesOrganization company, SalesOrganization unit, SalesOrderHeader header, IReadOnlyList<SalesOrderLineValues> values, IReadOnlyDictionary<Guid, decimal> rates,
        CancellationToken cancellationToken)
    {
        var lines = values.Select((v, i) => PricingCore.Line(i + 1, v, v.PurityId is { } p ? rates.GetValueOrDefault(p) : 0m)).ToList();
        var result = await pricing.PriceAsync(company.Id, unit.Id, header.BookingDate, header.Customer.StateCode, header.Customer.RegistrationType, lines, cancellationToken);
        var estimates = result.Lines.Select(r =>
        {
            var v = values[r.LineNo - 1];
            return new LineEstimate(r.LineNo, v.PurityId is { } p ? rates.GetValueOrDefault(p) : null, r.Price, r.Tax?.TaxCodeId ?? v.TaxCodeId, r.Tax?.TaxCode, r.Tax?.Tax ?? 0m);
        }).ToList();
        var t = result.Totals;
        return new OrderEstimate(t.Taxable, t.Tax.Total, t.Total, result.SuggestedAdvance, result.InterState, result.RateVersionIds, estimates);
    }

    private async Task<string> NumberAsync(
        SalesOrganization company, SalesOrganization unit, string pattern, FinancialYearFacts year, DateOnly date, CancellationToken cancellationToken)
    {
        var scope = DocumentNumber.IsPerBranch(pattern) ? unit.Id : company.Id;
        var value = await sequences.NextValueAsync(company.Id, SalesDocumentTypes.SalesOrder, scope, year.YearId, cancellationToken);
        return DocumentNumber.Format(pattern, new DocumentNumberContext(SalesDocumentTypes.SalesOrder, year.YearCode, year.StartDate, year.EndDate, date, unit.Code, value));
    }
}

public static class SalesOrderHandler
{
    public static Task<SalesOrderDto> Handle(CreateSalesOrder command, SalesOrderService service, CancellationToken cancellationToken) =>
        service.CreateAsync(command, cancellationToken);

    public static Task<SalesOrderDto> Handle(UpdateSalesOrder command, SalesOrderService service, CancellationToken cancellationToken) =>
        service.UpdateAsync(command, cancellationToken);

    public static Task<SalesOrderDto> Handle(ConfirmSalesOrder command, SalesOrderService service, CancellationToken cancellationToken) =>
        service.ConfirmAsync(command, cancellationToken);

    public static Task<SalesOrderDto> Handle(RescheduleSalesOrder command, SalesOrderService service, CancellationToken cancellationToken) =>
        service.RescheduleAsync(command, cancellationToken);

    public static Task<SalesOrderDto> Handle(MarkSalesOrderReady command, SalesOrderService service, CancellationToken cancellationToken) =>
        service.MarkReadyAsync(command, cancellationToken);
}
