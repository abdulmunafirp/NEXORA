using FluentValidation;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Sales.Application.Organizations;
using Nexora.Sales.Domain.Orders;
using Nexora.Sales.Domain.Organizations;
using Nexora.Sales.Domain.Pricing;

namespace Nexora.Sales.Application.Pricing;

/// <summary>
/// An order line as entered on the <i>New order</i> drawer (also the input of the price preview). Empty making / wastage take the category's
/// defaults, an empty karat the category's purity, an empty description the category name. <c>Id</c> keeps an existing draft line (L15).
/// </summary>
public sealed record SalesOrderLineInput(
    Guid? Id = null, string? Description = null, Guid? CategoryId = null, Guid? PurityId = null, decimal? EstGrossWeight = null, decimal? EstNetWeight = null,
    int? Pieces = null, decimal? MakingValue = null, decimal? WastagePercent = null, string? StoneDetails = null, decimal? EstStoneValue = null, decimal? ServiceCharge = null,
    string? CustomerPiece = null, string? DesignRef = null, string? TagNo = null);

public sealed class SalesOrderLineInputValidator : AbstractValidator<SalesOrderLineInput>
{
    public SalesOrderLineInputValidator()
    {
        // A tagged line (stock reservation) takes its category from the piece; tags on other order types are refused by the service.
        RuleFor(l => l.CategoryId).NotNull().When(l => string.IsNullOrWhiteSpace(l.TagNo))
            .WithErrorCode(SalesErrors.LineInvalid).WithMessage("Choose the category.");
        RuleFor(l => l.Description).MaximumLength(SalesOrder.DescriptionMaxLength).WithErrorCode(SalesErrors.LineInvalid);
        RuleFor(l => l.StoneDetails).MaximumLength(SalesOrder.StoneDetailsMaxLength).WithErrorCode(SalesErrors.LineInvalid);
        RuleFor(l => l.CustomerPiece).MaximumLength(SalesOrder.CustomerPieceMaxLength).WithErrorCode(SalesErrors.LineInvalid);
        RuleFor(l => l.DesignRef).MaximumLength(SalesOrder.DesignRefMaxLength).WithErrorCode(SalesErrors.LineInvalid);
        RuleFor(l => l.TagNo).MaximumLength(40).WithErrorCode(SalesErrors.LineInvalid);
        RuleFor(l => l.Pieces).Must(p => p is null or (>= 1 and <= 1000)).WithErrorCode(SalesErrors.LineInvalid).WithMessage("1 to 1000 pieces.");
        RuleFor(l => l.EstGrossWeight).Must(w => w is null || (w >= 0 && PriceEngine.IsWeight(w.Value))).WithErrorCode(SalesErrors.LineInvalid)
            .WithMessage("Weights are grams with at most 3 decimals.");
        RuleFor(l => l.EstNetWeight).Must(w => w is null || (w > 0 && PriceEngine.IsWeight(w.Value))).WithErrorCode(SalesErrors.LineInvalid)
            .WithMessage("The net weight is above zero, in grams with at most 3 decimals.");
        RuleFor(l => l).Must(l => l.EstGrossWeight is null || l.EstNetWeight is null || l.EstNetWeight <= l.EstGrossWeight).WithName("estNetWeight")
            .WithErrorCode(SalesErrors.LineInvalid).WithMessage("The net weight is not above the gross weight.");
        RuleFor(l => l.MakingValue).Must(m => m is null || (m >= 0 && decimal.Round(m.Value, 4) == m.Value)).WithErrorCode(SalesErrors.LineInvalid)
            .WithMessage("The making charge is zero or more.");
        RuleFor(l => l.WastagePercent).Must(w => w is null || (w >= 0 && w <= PriceEngine.MaxWastagePercent && decimal.Round(w.Value, 4) == w.Value))
            .WithErrorCode(SalesErrors.LineInvalid).WithMessage($"The wastage is 0 to {PriceEngine.MaxWastagePercent} %.");
        RuleFor(l => l.EstStoneValue).Must(v => v is null || (v >= 0 && PriceEngine.IsMoney(v.Value))).WithErrorCode(SalesErrors.LineInvalid)
            .WithMessage("The stone value is zero or more, 2 decimals.");
        RuleFor(l => l.ServiceCharge).Must(v => v is null || (v > 0 && PriceEngine.IsMoney(v.Value))).WithErrorCode(SalesErrors.LineInvalid)
            .WithMessage("The service charge is above zero, 2 decimals.");
    }
}

/// <summary>Categories and purities of the company needed by a set of lines.</summary>
public sealed record PricingCatalogue(IReadOnlyDictionary<Guid, CategoryFacts> Categories, IReadOnlyDictionary<Guid, PurityFacts> Purities);

/// <summary>A line to price with its tax inputs.</summary>
public sealed record PricingLine(int LineNo, PriceLineInput Input, string? HsnCode, Guid? TaxCodeId);

/// <summary>A priced line with its tax (null tax = nothing taxable).</summary>
public sealed record PricedLine(int LineNo, PriceLineResult Price, TaxLineResult? Tax);

/// <summary>The priced lines, the totals and the suggested advance.</summary>
public sealed record PricingResult(IReadOnlyList<PricedLine> Lines, PriceTotals Totals, bool InterState, IReadOnlyList<Guid> RateVersionIds, decimal SuggestedAdvance);

/// <summary>
/// The pricing steps shared by the preview and the order estimate (SalesOrders.md §1, L10): category and karat facts from Inventory, the line
/// values with the category defaults, the board rates of a time, the price engine and output GST from Accounting Configuration.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class PricingCore(IInventoryCatalogue inventory, ITaxResolver taxes, ISalesSettings settings)
{
    public async Task<PricingCatalogue> CatalogueAsync(Guid organizationId, IReadOnlyList<SalesOrderLineInput> lines, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var ids = lines.Where(l => l.CategoryId is not null).Select(l => l.CategoryId!.Value).Distinct().ToList();
        var categoriesTask = inventory.GetCategoriesAsync(organizationId, ids, cancellationToken);
        var puritiesTask = inventory.GetPuritiesAsync(organizationId, cancellationToken);
        await Task.WhenAll(categoriesTask, puritiesTask);
        return new PricingCatalogue((await categoriesTask).ToDictionary(c => c.Id), (await puritiesTask).ToDictionary(p => p.Id));
    }

    /// <summary>
    /// The values of line <paramref name="index"/>: an active category (jewellery / metal for weight lines, service for repair lines), a karat of its
    /// metal, the category's making basis, making, wastage, hallmark and tax defaults (400 <c>sales.order.line_invalid</c> on the field).
    /// </summary>
    public static SalesOrderLineValues Build(int index, SalesOrderLineInput input, PricingCatalogue catalogue)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(catalogue);
        var no = index + 1;
        var category = input.CategoryId is { } cid ? catalogue.Categories.GetValueOrDefault(cid) : null;
        if (category is not { Active: true } || category.Kind is not (CategoryKinds.Jewellery or CategoryKinds.Metal or CategoryKinds.Service))
        {
            throw SalesValidation.Invalid(SalesErrors.LineInvalid, $"lines[{index}].categoryId", $"Line {no}: choose an active jewellery, metal or service category.");
        }

        var description = string.IsNullOrWhiteSpace(input.Description) ? category.Name : input.Description.Trim();
        if (category.Kind == CategoryKinds.Service)
        {
            return new SalesOrderLineValues(
                input.Id, description, category.Id, category.Code, category.Kind, null, null, null, null, null, null, input.Pieces ?? 1, null, null, null, null, null, 0m,
                input.StoneDetails, 0m, input.ServiceCharge, input.CustomerPiece, input.DesignRef, category.HsnCode, category.TaxCodeId);
        }

        var purityId = input.PurityId ?? category.PurityId;
        var purity = purityId is { } pid ? catalogue.Purities.GetValueOrDefault(pid) : null;
        if (purity is not { Active: true } || purity.MetalId != category.MetalId)
        {
            throw SalesValidation.Invalid(SalesErrors.LineInvalid, $"lines[{index}].purityId", $"Line {no}: choose a karat of the category's metal ({category.MetalCode}).");
        }

        if (input.EstNetWeight is not > 0m)
        {
            throw SalesValidation.Invalid(SalesErrors.LineInvalid, $"lines[{index}].estNetWeight", $"Line {no}: enter the estimated net weight.");
        }

        var basis = MakingBases.IsKnown(category.MakingBasis) ? category.MakingBasis! : MakingBases.PerGram;
        var defaultMaking = category.MakingValue ?? 0m;
        var defaultWastage = category.WastagePercent ?? 0m;
        return new SalesOrderLineValues(
            input.Id, description, category.Id, category.Code, category.Kind, purity.MetalId, purity.Id, purity.Code, purity.PurityPercent, input.EstGrossWeight, input.EstNetWeight,
            input.Pieces ?? 1, basis, input.MakingValue ?? defaultMaking, defaultMaking, input.WastagePercent ?? defaultWastage, defaultWastage, category.HallmarkCharge,
            input.StoneDetails, input.EstStoneValue ?? 0m, null, input.CustomerPiece, input.DesignRef, category.HsnCode, category.TaxCodeId);
    }

    /// <summary>The price-engine input of a line at <paramref name="ratePerGram"/> (0 for service lines).</summary>
    public static PricingLine Line(int lineNo, SalesOrderLineValues v, decimal ratePerGram)
    {
        ArgumentNullException.ThrowIfNull(v);
        var input = v.IsService
            ? new PriceLineInput(lineNo.ToString(System.Globalization.CultureInfo.InvariantCulture), PriceLineKinds.Service, 0m, 0m, v.Pieces, 0m, 0m, MakingBases.PerGram, 0m, 0m, 0m,
                v.ServiceCharge ?? 0m)
            : new PriceLineInput(lineNo.ToString(System.Globalization.CultureInfo.InvariantCulture), PriceLineKinds.Weight, v.EstNetWeight ?? 0m, v.PurityPercent ?? 0m, v.Pieces,
                ratePerGram, v.WastagePercent ?? 0m, v.MakingBasis ?? MakingBases.PerGram, v.MakingValue ?? 0m, v.EstStoneValue, v.HallmarkCharge, 0m);
        return new PricingLine(lineNo, input, v.HsnCode, v.TaxCodeId);
    }

    /// <summary>The rate per purity in force at <paramref name="at"/>; a weight line whose karat has none → 422 <c>rate.missing</c>.</summary>
    public async Task<IReadOnlyDictionary<Guid, decimal>> BoardRatesAsync(
        Guid organizationId, DateTimeOffset at, IReadOnlyList<SalesOrderLineValues> lines, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var needed = lines.Where(l => l.PurityId is not null).Select(l => l.PurityId!.Value).Distinct().ToList();
        if (needed.Count == 0)
        {
            return new Dictionary<Guid, decimal>();
        }

        var rates = (await inventory.GetRatesAsync(organizationId, at, cancellationToken)).ToDictionary(r => r.PurityId);
        var result = new Dictionary<Guid, decimal>();
        foreach (var purityId in needed)
        {
            if (rates.GetValueOrDefault(purityId) is not { RatePerGram: { } rate } || rate <= 0m)
            {
                var code = lines.First(l => l.PurityId == purityId).PurityCode;
                throw new DomainException(SalesErrors.RateMissing, $"There is no board rate for {code} at the pricing time; enter today's rate first.");
            }

            result[purityId] = rate;
        }

        return result;
    }

    /// <summary>Prices the lines, resolves output GST for the customer's state (own state when none) and adds the suggested advance.</summary>
    public async Task<PricingResult> PriceAsync(
        Guid organizationId, Guid unitId, DateOnly date, string? stateCode, string? registrationType, IReadOnlyList<PricingLine> lines, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var priced = lines.Select(l => (l.LineNo, Price: PriceEngine.Price(l.Input), l.HsnCode, l.TaxCodeId)).ToList();
        if (priced.FirstOrDefault(p => p.Price.LineValue > 0m && p.TaxCodeId is null && string.IsNullOrWhiteSpace(p.HsnCode)) is { Price: not null } untaxed)
        {
            throw new DomainException(SalesErrors.TaxCodeMissing, $"Line {untaxed.LineNo}: the category has no tax code or HSN code; complete it in Inventory.");
        }

        var taxable = priced.Where(p => p.Price.LineValue > 0m)
            .Select(p => new TaxLineRequest(p.LineNo.ToString(System.Globalization.CultureInfo.InvariantCulture), p.TaxCodeId, p.HsnCode, p.Price.LineValue)).ToList();
        var settingsTask = settings.GetAsync(organizationId, cancellationToken);
        var resolution = taxable.Count == 0
            ? new TaxResolution(false, [], [])
            : await taxes.ResolveOutwardAsync(organizationId, unitId, date, stateCode, registrationType, taxable, cancellationToken);
        var company = await settingsTask;
        var byRef = resolution.Lines.ToDictionary(l => l.LineRef);
        var result = priced.Select(p => new PricedLine(p.LineNo, p.Price, byRef.GetValueOrDefault(p.LineNo.ToString(System.Globalization.CultureInfo.InvariantCulture)))).ToList();
        var tax = new PriceTax(
            result.Sum(r => r.Tax?.Cgst ?? 0m), result.Sum(r => r.Tax?.Sgst ?? 0m), result.Sum(r => r.Tax?.Utgst ?? 0m), result.Sum(r => r.Tax?.Igst ?? 0m),
            result.Sum(r => r.Tax?.Cess ?? 0m));
        var totals = PriceEngine.Totals(result.Select(r => r.Price).ToList(), tax, company.RoundOff);
        return new PricingResult(result, totals, resolution.InterState, resolution.RateVersionIds, PriceEngine.Percent(totals.Total, company.SuggestedAdvancePercent));
    }

    /// <summary>
    /// The time whose board rates price a document of <paramref name="date"/>: now for today, the end of the day (company time zone) for an
    /// earlier date. A later date → 400 <c>sales.order.dates_invalid</c>.
    /// </summary>
    public async Task<(DateOnly Today, DateTimeOffset At)> PricingTimeAsync(Guid organizationId, DateOnly? date, DateTimeOffset now, string property, CancellationToken cancellationToken)
    {
        var company = await settings.GetAsync(organizationId, cancellationToken);
        var today = company.LocalDate(now);
        var value = date ?? today;
        if (value > today)
        {
            throw SalesValidation.Invalid(SalesErrors.DatesInvalid, property, "The date cannot be in the future.");
        }

        if (value == today)
        {
            return (today, now);
        }

        var endOfDay = value.ToDateTime(new TimeOnly(23, 59, 59), DateTimeKind.Unspecified);
        return (today, new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(endOfDay, company.TimeZone), TimeSpan.Zero));
    }
}

/// <summary>Body of <c>POST /api/v1/sales/price/preview</c>; <c>Date</c> null = today; <c>OrderId</c> prices at the order's locked rates.</summary>
public sealed record PreviewPrice(Guid? UnitId, Guid? CustomerId, DateOnly? Date, Guid? OrderId, IReadOnlyList<SalesOrderLineInput>? Lines);

public sealed class PreviewPriceValidator : AbstractValidator<PreviewPrice>
{
    public PreviewPriceValidator()
    {
        RuleFor(p => p.UnitId).NotNull().WithErrorCode(SalesErrors.UnitInvalid).WithMessage("Choose the branch.");
        RuleFor(p => p.Lines).NotEmpty().WithErrorCode(SalesErrors.LineInvalid).WithMessage("Add at least one line.")
            .Must(l => l is null || l.Count <= SalesOrder.MaxLines).WithErrorCode(SalesErrors.LineInvalid).WithMessage($"At most {SalesOrder.MaxLines} lines.");
        RuleForEach(p => p.Lines).SetValidator(new SalesOrderLineInputValidator());
        // The preview does not look up pieces: every line names its category (a reservation's form fills it from the piece).
        RuleForEach(p => p.Lines).Must(l => l.CategoryId is not null).WithName("lines").WithErrorCode(SalesErrors.LineInvalid).WithMessage("Choose the category.");
    }
}

/// <summary>One priced line of the preview (or of an order's estimate).</summary>
public sealed record PriceLineDto(
    int LineNo, string Description, Guid CategoryId, string CategoryCode, string CategoryKind, Guid? PurityId, string? PurityCode, decimal? PurityPercent, decimal? NetWeight,
    decimal FineWeight, int Pieces, decimal? RatePerGram, string? MakingBasis, decimal? MakingValue, decimal? WastagePercent, decimal MetalValue, decimal ValueAddition,
    decimal Making, decimal Stones, decimal Hallmarking, decimal LineValue, string? TaxCode, decimal TaxRatePercent, decimal Cgst, decimal Sgst, decimal Utgst, decimal Igst,
    decimal Cess);

/// <summary>The live summary of the client screens: lines, components, GST, round-off, total and the suggested advance.</summary>
public sealed record PricePreviewDto(
    DateOnly Date, bool InterState, bool RatesLocked, IReadOnlyList<PriceLineDto> Lines, decimal MetalValue, decimal ValueAddition, decimal Making, decimal Stones,
    decimal Hallmarking, decimal Taxable, decimal Cgst, decimal Sgst, decimal Utgst, decimal Igst, decimal Cess, decimal Tax, decimal RoundOff, decimal Total,
    decimal SuggestedAdvance, IReadOnlyList<Guid> RateVersionIds);

/// <summary>
/// <c>POST /sales/price/preview</c> (SalesOrders.md §1.4): prices lines for a branch and an optional customer on a date (or at an order's locked
/// rates). Needs <c>sales.order.create</c>, <c>sales.order.edit</c> or (C9) <c>sales.invoice.create</c>; stores and numbers nothing.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class PricePreviewService(
    CompanyGuard guard, SalesOrganizationResolver organizations, PricingCore core, IPartyDirectory parties, IOrderRepository orders, IPermissionProbe permissions,
    IDataScope dataScope, TimeProvider clock)
{
    public async Task<PricePreviewDto> PreviewAsync(PreviewPrice command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!await permissions.HasAsync(SalesPermissions.OrderCreate, cancellationToken) && !await permissions.HasAsync(SalesPermissions.OrderEdit, cancellationToken)
            && !await permissions.HasAsync(SalesPermissions.InvoiceCreate, cancellationToken))
        {
            throw new ForbiddenAccessException(
                $"Previewing prices needs {SalesPermissions.OrderCreate}, {SalesPermissions.OrderEdit} or {SalesPermissions.InvoiceCreate}.");
        }

        var company = await guard.RequireCompanyAsync(cancellationToken);
        var unit = await organizations.RequireUnitAsync(company, command.UnitId ?? Guid.Empty, "unitId", cancellationToken);
        RequireVisible(company, unit);
        var (state, registration) = await CustomerTaxFactsAsync(company, command.CustomerId, cancellationToken);
        var (today, at) = await core.PricingTimeAsync(company.Id, command.Date, clock.GetUtcNow(), "date", cancellationToken);
        var date = command.Date ?? today;
        var inputs = command.Lines ?? [];
        var catalogue = await core.CatalogueAsync(company.Id, inputs, cancellationToken);
        var values = inputs.Select((l, i) => PricingCore.Build(i, l, catalogue)).ToList();
        var (rates, locked) = await RatesAsync(company, command.OrderId, at, values, cancellationToken);
        var lines = values.Select((v, i) => PricingCore.Line(i + 1, v, v.PurityId is { } p ? rates.GetValueOrDefault(p) : 0m)).ToList();
        var result = await core.PriceAsync(company.Id, unit.Id, date, state, registration, lines, cancellationToken);
        return Dto(date, locked, values, rates, result);
    }

    public static PricePreviewDto Dto(DateOnly date, bool locked, IReadOnlyList<SalesOrderLineValues> values, IReadOnlyDictionary<Guid, decimal> rates, PricingResult result)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(rates);
        ArgumentNullException.ThrowIfNull(result);
        var t = result.Totals;
        var lines = result.Lines.Select(r =>
        {
            var v = values[r.LineNo - 1];
            var p = r.Price;
            return new PriceLineDto(
                r.LineNo, v.Description, v.CategoryId, v.CategoryCode, v.CategoryKind, v.PurityId, v.PurityCode, v.PurityPercent, v.EstNetWeight, p.FineWeight, v.Pieces,
                v.PurityId is { } pid ? rates.GetValueOrDefault(pid) : null, v.MakingBasis, v.MakingValue, v.WastagePercent, p.MetalValue, p.ValueAddition, p.Making, p.Stones,
                p.Hallmarking, p.LineValue, r.Tax?.TaxCode, r.Tax?.RatePercent ?? 0m, r.Tax?.Cgst ?? 0m, r.Tax?.Sgst ?? 0m, r.Tax?.Utgst ?? 0m, r.Tax?.Igst ?? 0m, r.Tax?.Cess ?? 0m);
        }).ToList();
        return new PricePreviewDto(
            date, result.InterState, locked, lines, t.MetalValue, t.ValueAddition, t.Making, t.Stones, t.Hallmarking, t.Taxable, t.Tax.Cgst, t.Tax.Sgst, t.Tax.Utgst, t.Tax.Igst,
            t.Tax.Cess, t.Tax.Total, t.RoundOff, t.Total, result.SuggestedAdvance, result.RateVersionIds);
    }

    /// <summary>The customer's state and registration type for the place of supply (own state when no customer).</summary>
    private async Task<(string? State, string? Registration)> CustomerTaxFactsAsync(SalesOrganization company, Guid? customerId, CancellationToken cancellationToken)
    {
        if (customerId is not { } id)
        {
            return (null, null);
        }

        var customer = await parties.GetAsync(company.Id, id, cancellationToken);
        return customer.Found && customer.PartyType is "Customer" or "Both"
            ? (customer.StateCode, customer.RegistrationType)
            : throw SalesValidation.Invalid(SalesErrors.CustomerInvalid, "customerId", "Choose a customer of the company.");
    }

    private async Task<(IReadOnlyDictionary<Guid, decimal> Rates, bool Locked)> RatesAsync(
        SalesOrganization company, Guid? orderId, DateTimeOffset at, IReadOnlyList<SalesOrderLineValues> values, CancellationToken cancellationToken)
    {
        if (orderId is { } id)
        {
            var order = await orders.GetAsync(company.Id, id, cancellationToken) ?? throw new NotFoundException("Sales order", id);
            if (order.RateLocks.Count > 0)
            {
                var locks = order.RateLocks.ToDictionary(l => l.PurityId, l => l.RatePerGram);
                var board = values.Any(v => v.PurityId is { } p && !locks.ContainsKey(p)) ? await core.BoardRatesAsync(company.Id, at, values, cancellationToken) : locks;
                return (values.Where(v => v.PurityId is not null).Select(v => v.PurityId!.Value).Distinct()
                    .ToDictionary(p => p, p => locks.TryGetValue(p, out var rate) ? rate : board[p]), true);
            }
        }

        return (await core.BoardRatesAsync(company.Id, at, values, cancellationToken), false);
    }

    private void RequireVisible(SalesOrganization company, SalesOrganization unit)
    {
        if (!(dataScope.IsIgnored || (dataScope.Current is { Granted: true } scope && (scope.AllUnits || scope.UnitIds.Contains(unit.Id)))))
        {
            throw new DataScopeDeniedException("SalesOrder", company.Id, unit.Id);
        }
    }
}

public static class PricePreviewHandler
{
    public static Task<PricePreviewDto> Handle(PreviewPrice command, PricePreviewService service, CancellationToken cancellationToken) =>
        SalesFailures.RunAsync(() => service.PreviewAsync(command, cancellationToken));
}
