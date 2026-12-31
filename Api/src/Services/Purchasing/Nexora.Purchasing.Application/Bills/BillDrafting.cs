using FluentValidation;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Purchasing.Application.Organizations;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.Organizations;

namespace Nexora.Purchasing.Application.Bills;

/// <summary>A line as entered (SupplierBills.md §1.3); the category decides the kind and the required fields.</summary>
/// <remarks>UseBoardRate: amount = round(fine × the board rate of the metal's basis purity on the bill date, 2) when a rate exists.
/// TaxCodeId: another tax code than the category default (<c>purchasing.bill.override-tax</c>).</remarks>
public sealed record BillLineInput(
    Guid? CategoryId, string? Description, Guid? PurityId, decimal? PurityPercent, decimal? GrossWeight, decimal? StoneWeight, decimal? Amount, bool UseBoardRate = false,
    Guid? TaxCodeId = null);

/// <summary>A bill as entered (SupplierBills.md §1.2); the header TaxCodeId applies one tax code to every taxed line (header *GST %*).</summary>
public sealed record BillInput(
    Guid? UnitId, Guid? PartyId, string? SupplierBillNo, DateOnly? BillDate, DateOnly? DueDate, Guid? LocationId, decimal? RoundOff, Guid? TaxCodeId, string? Note,
    IReadOnlyList<BillLineInput>? Lines);

public sealed class BillInputValidator : AbstractValidator<BillInput>
{
    public BillInputValidator()
    {
        RuleFor(b => b.SupplierBillNo).MaximumLength(PurchaseBill.SupplierBillNoMaxLength).WithErrorCode(BillErrors.LineInvalid);
        RuleFor(b => b.Note).MaximumLength(PurchaseBill.NoteMaxLength);
        RuleFor(b => b.Lines).Must(l => l is null || l.Count <= PurchaseBill.MaxLines).WithErrorCode(BillErrors.LineInvalid)
            .WithMessage($"A bill has at most {PurchaseBill.MaxLines} lines.");
        RuleForEach(b => b.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.CategoryId).NotNull().WithErrorCode(BillErrors.LineInvalid).WithMessage("Choose an item category.");
            line.RuleFor(l => l.Description).MaximumLength(PurchaseBillLine.DescriptionMaxLength).WithErrorCode(BillErrors.LineInvalid);
        });
    }
}

/// <summary>Save rules on top of <see cref="BillInputValidator"/>: supplier, supplier bill no. and 1–200 lines are required.</summary>
public sealed class BillSaveInputValidator : AbstractValidator<BillInput>
{
    public BillSaveInputValidator()
    {
        Include(new BillInputValidator());
        RuleFor(b => b.PartyId).NotNull().WithErrorCode(BillErrors.SupplierInvalid).WithMessage("Choose the supplier or karigar.");
        RuleFor(b => b.SupplierBillNo).NotEmpty().WithErrorCode(BillErrors.LineInvalid).WithMessage("Enter the supplier's bill number.");
        RuleFor(b => b.Lines).NotEmpty().WithErrorCode(BillErrors.LineInvalid).WithMessage("Add at least one line.");
    }
}

/// <summary>The board rate of a metal's basis purity on the bill date (the drawer's hint, Y21).</summary>
public sealed record BoardRateHint(Guid MetalId, string MetalCode, Guid? PurityId, string? PurityCode, decimal? RatePerGram, DateOnly? RateDate);

/// <summary>A bill computed from its input: header facts, the lines with weights and tax, totals and hints. Nothing is saved.</summary>
public sealed record DraftedBill(
    PurchasingOrganization Unit, SupplierFacts? Supplier, string SupplierBillNo, DateOnly BillDate, DateOnly DueDate, FinancialYearFacts Year, LocationFacts? Location,
    bool InterState, string TaxTreatment, decimal RoundOff, bool TaxOverridden, IReadOnlyList<Guid> RateVersionIds, string? Note, IReadOnlyList<BillLineValues> Lines,
    IReadOnlyList<BoardRateHint> BoardRates, bool TaxPending, IReadOnlyList<TaxOverride> Overrides)
{
    public decimal TaxableAmount => Lines.Sum(l => l.Amount);

    public decimal TaxAmount => Lines.Sum(l => l.Cgst + l.Sgst + l.Utgst + l.Igst + l.Cess);

    public decimal TotalAmount => TaxableAmount + TaxAmount + RoundOff;

    public BillHeader Header() => new(
        Supplier!.Id, Supplier.Name, Supplier.Code, SupplierBillNo, BillDate, DueDate, Year.YearId, Location?.Id, InterState, TaxTreatment, RoundOff, TaxOverridden, RateVersionIds, Note);
}

/// <summary>A line whose tax code differs from its category default (audited as <c>purchasing.bill.tax-overridden</c>).</summary>
public sealed record TaxOverride(int LineNo, Guid? DefaultTaxCodeId, string? DefaultTaxCode, Guid TaxCodeId, string TaxCode);

/// <summary>
/// Computes a bill from its input (task plan §2.2): supplier (<c>PartyLookup</c>), categories / purities / locations / rates
/// (<c>CategoryLookup</c>, <c>RateService</c>), financial year (<c>PeriodService</c>), weights, the board-rate amount, GST
/// (<c>TaxService.Resolve</c> Inward, or not charged) and totals. Input rules answer 400 on their field; party and period rules 422;
/// an unanswered service 503. Used by save, preview and the posting re-check.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class BillDrafter(
    PurchasingOrganizationResolver organizations, IPartyDirectory parties, IInventoryCatalogue inventory, ITaxResolver tax, IFinancialYears years,
    IPurchasingSettings settings, IPermissionProbe permissions, TimeProvider clock)
{
    public const string PartyInactive = "party.inactive";
    public const string PeriodNotFound = "period.not_found";

    /// <summary>Registration types of suppliers who charge no GST (Y10).</summary>
    public static IReadOnlySet<string> NotChargingTypes { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Composition", "Unregistered", "Overseas" };

    /// <summary>Location types a bill cannot receive into (§1.2).</summary>
    public static IReadOnlySet<string> RefusedLocationTypes { get; } = new HashSet<string>(StringComparer.Ordinal) { "Karigar", "InTransit", "Melting" };

    public TimeProvider Clock => clock;

    /// <param name="company">The active company.</param>
    /// <param name="input">The bill as entered.</param>
    /// <param name="forSave">Save and posting: the supplier and (with stock lines) the location are required; preview tolerates them missing.</param>
    /// <param name="checkOverridePermission">False when the system re-checks a submitted bill (the override was allowed at save).</param>
    /// <param name="cancellationToken">Cancels the calls.</param>
    public async Task<DraftedBill> DraftAsync(PurchasingOrganization company, BillInput input, bool forSave, bool checkOverridePermission, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(input);
        var unit = await organizations.RequireUnitAsync(company, input.UnitId ?? Guid.Empty, "unitId", cancellationToken);
        var companySettings = await settings.GetAsync(company.Id, cancellationToken);
        var now = clock.GetUtcNow();
        var today = companySettings.LocalDate(now);
        var billDate = input.BillDate ?? today;
        if (billDate > today)
        {
            throw PurchasingValidation.Invalid(BillErrors.DateInvalid, "billDate", "The bill date cannot be in the future.");
        }

        var supplier = input.PartyId is { } partyId ? await SupplierAsync(company, unit, partyId, cancellationToken) : null;
        var year = await years.ForDateAsync(company.Id, billDate, cancellationToken)
            ?? throw new DomainException(PeriodNotFound, $"No financial year covers {PurchasingFormat.Date(billDate)}.");

        var lineInputs = input.Lines ?? [];
        var categoryIds = lineInputs.Where(l => l.CategoryId is not null).Select(l => l.CategoryId!.Value).Distinct().ToList();
        var categoriesTask = categoryIds.Count == 0 ? Task.FromResult<IReadOnlyList<CategoryFacts>>([]) : inventory.GetCategoriesAsync(company.Id, categoryIds, cancellationToken);
        var puritiesTask = inventory.GetPuritiesAsync(company.Id, null, cancellationToken);
        var rateAt = billDate == today ? now : EndOfDay(billDate, companySettings.TimeZone);
        var ratesTask = inventory.GetRatesAsync(company.Id, rateAt, cancellationToken);
        var charged = supplier is not null && !NotChargingTypes.Contains(supplier.RegistrationType ?? string.Empty);
        var codesTask = lineInputs.Count == 0 ? Task.FromResult(new TaxCodeCatalogue([], [])) : tax.GetCodesAsync(company.Id, cancellationToken);
        await Task.WhenAll(categoriesTask, puritiesTask, ratesTask, codesTask);
        var categories = (await categoriesTask).ToDictionary(c => c.Id);
        var purities = (await puritiesTask).ToDictionary(p => p.Id);
        var rates = await ratesTask;
        var codes = await codesTask;
        var codesById = codes.Codes.ToDictionary(c => c.Id);
        var hsnDefaults = codes.HsnCodes.Where(h => h.Active).GroupBy(h => h.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().DefaultTaxCodeId, StringComparer.OrdinalIgnoreCase);

        var drafts = new List<LineDraft>();
        for (var i = 0; i < lineInputs.Count; i++)
        {
            drafts.Add(Line(i, lineInputs[i], input.TaxCodeId, categories, purities, rates, hsnDefaults));
        }

        var location = await LocationAsync(company, unit, input.LocationId, drafts.Any(d => BillLineKinds.IsStock(d.Category.Kind)), forSave, cancellationToken);
        var roundOff = input.RoundOff ?? 0m;
        if (!BillMath.IsMoney(roundOff) || Math.Abs(roundOff) > companySettings.MaxRoundOff)
        {
            throw PurchasingValidation.Invalid(BillErrors.RoundOffInvalid, "roundOff",
                $"The round-off has at most 2 decimals and is at most {PurchasingFormat.Number(companySettings.MaxRoundOff)} either way.");
        }

        var dueDate = input.DueDate ?? billDate.AddDays(supplier?.CreditDays ?? 0);
        if (dueDate < billDate)
        {
            throw PurchasingValidation.Invalid(BillErrors.DateInvalid, "dueDate", "The due date cannot be before the bill date.");
        }

        // Tax: the category default, or the chosen code (override); a supplier not charging GST has none (Y10).
        var overrides = new List<TaxOverride>();
        var interState = false;
        IReadOnlyList<Guid> rateVersions = [];
        var results = new Dictionary<string, TaxLineResult>(StringComparer.Ordinal);
        if (charged)
        {
            foreach (var d in drafts.Where(d => d.Chosen is { } chosen && chosen != d.DefaultTaxCodeId))
            {
                if (!codesById.TryGetValue(d.Chosen!.Value, out var code) || !code.Active)
                {
                    throw PurchasingValidation.Invalid(BillErrors.LineInvalid, $"lines[{d.Index}].taxCodeId", "Choose an active tax code.");
                }

                var original = d.DefaultTaxCodeId is { } dc && codesById.TryGetValue(dc, out var def) ? def.Code : null;
                overrides.Add(new TaxOverride(d.Index + 1, d.DefaultTaxCodeId, original, code.Id, code.Code));
            }

            if (overrides.Count > 0 && checkOverridePermission && !await permissions.HasAsync(PurchasingPermissions.BillOverrideTax, cancellationToken))
            {
                throw new ForbiddenAccessException($"Changing the tax code of a line needs '{PurchasingPermissions.BillOverrideTax}'.");
            }

            if (drafts.Count > 0)
            {
                var resolution = await tax.ResolveInwardAsync(company.Id, unit.Id, billDate, supplier!.StateCode, supplier.RegistrationType,
                    drafts.Select(d => new TaxLineRequest(d.Index.ToString(System.Globalization.CultureInfo.InvariantCulture), d.Chosen ?? d.DefaultTaxCodeId, d.Category.HsnCode, d.Amount))
                        .ToList(),
                    cancellationToken);
                interState = resolution.InterState;
                rateVersions = resolution.RateVersionIds;
                foreach (var r in resolution.Lines)
                {
                    results[r.LineRef] = r;
                }
            }
        }

        var lines = drafts.Select(d =>
        {
            var r = charged ? results.GetValueOrDefault(d.Index.ToString(System.Globalization.CultureInfo.InvariantCulture)) : null;
            return new BillLineValues(
                d.Category.Kind, d.Category.Id, d.Category.Code, d.MetalId, d.PurityId, d.PurityPercent, d.Description, d.Gross, d.Stone, d.Net, d.Fine, d.Amount,
                d.Category.HsnCode, r?.TaxCodeId, r?.TaxCode, d.DefaultTaxCodeId, r?.RateVersionId, r?.RatePercent,
                r?.Cgst ?? 0m, r?.Sgst ?? 0m, r?.Utgst ?? 0m, r?.Igst ?? 0m, r?.Cess ?? 0m);
        }).ToList();

        var note = input.Note?.Trim();
        return new DraftedBill(
            unit, supplier, input.SupplierBillNo?.Trim() ?? string.Empty, billDate, dueDate, year, location, interState,
            supplier is not null && !charged ? TaxTreatments.NotCharged : TaxTreatments.Charged, roundOff, overrides.Count > 0, rateVersions,
            string.IsNullOrEmpty(note) ? null : note, lines, Hints(drafts, purities, rates), supplier is null, overrides);
    }

    /// <summary>The supplier rules of §1.2: type Supplier / Both, active, payable account, allowed for the branch.</summary>
    private Task<SupplierFacts> SupplierAsync(PurchasingOrganization company, PurchasingOrganization unit, Guid partyId, CancellationToken cancellationToken) =>
        RequireSupplierAsync(parties, company, unit, partyId, cancellationToken);

    /// <summary>An active supplier, karigar or <c>Both</c> party of the company with a payable account, usable in the branch (400 / 422 otherwise).</summary>
    /// <param name="parties">The Party service.</param>
    /// <param name="company">The company.</param>
    /// <param name="unit">The document's branch.</param>
    /// <param name="partyId">The chosen party.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public static async Task<SupplierFacts> RequireSupplierAsync(
        IPartyDirectory parties, PurchasingOrganization company, PurchasingOrganization unit, Guid partyId, CancellationToken cancellationToken)
    {
        var supplier = await parties.GetAsync(company.Id, partyId, cancellationToken);
        if (!supplier.Found || supplier.PartyType is not ("Supplier" or "Both"))
        {
            throw PurchasingValidation.Invalid(BillErrors.SupplierInvalid, "partyId", "Choose a supplier or karigar of the company.");
        }

        if (!supplier.Active)
        {
            throw new DomainException(PartyInactive, $"Supplier {supplier.Code} is inactive.");
        }

        if (supplier.PayableAccountId is null)
        {
            throw PurchasingValidation.Invalid(BillErrors.SupplierInvalid, "partyId", $"Supplier {supplier.Code} has no payable control account; complete the party first.");
        }

        if (supplier.BranchUnitIds.Count > 0 && !supplier.BranchUnitIds.Intersect(PurchasingOrganizationResolver.PathIds(unit)).Any())
        {
            throw PurchasingValidation.Invalid(BillErrors.SupplierInvalid, "partyId", $"Supplier {supplier.Code} is not used by this branch.");
        }

        return supplier;
    }

    private async Task<LocationFacts?> LocationAsync(
        PurchasingOrganization company, PurchasingOrganization unit, Guid? locationId, bool hasStockLines, bool required, CancellationToken cancellationToken)
    {
        if (locationId is not { } id)
        {
            return hasStockLines && required
                ? throw PurchasingValidation.Invalid(BillErrors.LocationInvalid, "locationId", "Choose the location the metal and jewellery are received into.")
                : null;
        }

        var location = (await inventory.GetLocationsAsync(company.Id, null, [id], cancellationToken)).FirstOrDefault(l => l.Id == id);
        if (location is null || !location.Active || location.UnitId != unit.Id || RefusedLocationTypes.Contains(location.LocationType))
        {
            throw PurchasingValidation.Invalid(BillErrors.LocationInvalid, "locationId",
                "Choose an active location of the bill's branch (not a karigar, in-transit or melting location).");
        }

        return location;
    }

    private static LineDraft Line(
        int index, BillLineInput input, Guid? headerTaxCode, Dictionary<Guid, CategoryFacts> categories, Dictionary<Guid, PurityFacts> purities, IReadOnlyList<BoardRateFacts> rates,
        Dictionary<string, Guid?> hsnDefaults)
    {
        var field = $"lines[{index}]";
        if (input.CategoryId is not { } categoryId || !categories.TryGetValue(categoryId, out var category) || !category.Active || !BillLineKinds.All.Contains(category.Kind))
        {
            throw PurchasingValidation.Invalid(BillErrors.LineInvalid, $"{field}.categoryId", "Choose an active item category.");
        }

        var description = string.IsNullOrWhiteSpace(input.Description) ? category.Name : input.Description.Trim();
        if (description.Length > PurchaseBillLine.DescriptionMaxLength)
        {
            description = description[..PurchaseBillLine.DescriptionMaxLength];
        }

        var defaultTax = category.TaxCodeId ?? (category.HsnCode is { } hsn ? hsnDefaults.GetValueOrDefault(hsn) : null);
        var chosen = input.TaxCodeId ?? headerTaxCode;
        if (!BillLineKinds.IsStock(category.Kind))
        {
            if (input.GrossWeight is not null || input.StoneWeight is not null || input.PurityId is not null || input.PurityPercent is not null)
            {
                throw PurchasingValidation.Invalid(BillErrors.LineInvalid, $"{field}.grossWeight", $"A {category.Kind.ToLowerInvariant()} line has no purity or weights.");
            }

            return new LineDraft(index, category, null, null, null, description, null, null, null, null, Amount(field, input.Amount), defaultTax, chosen);
        }

        var purityId = input.PurityId ?? category.PurityId;
        if (purityId is not { } pid || !purities.TryGetValue(pid, out var purity) || !purity.Active || purity.MetalId != category.MetalId)
        {
            throw PurchasingValidation.Invalid(BillErrors.LineInvalid, $"{field}.purityId", "Choose an active purity of the category's metal.");
        }

        var percent = input.PurityPercent ?? purity.PurityPercent;
        if (percent <= 0 || percent > 100 || decimal.Round(percent, 4) != percent)
        {
            throw PurchasingValidation.Invalid(BillErrors.LineInvalid, $"{field}.purityPercent", "The purity % is above 0 and at most 100 (4 decimals).");
        }

        if (input.GrossWeight is not { } gross || gross <= 0 || !BillMath.IsWeight(gross))
        {
            throw PurchasingValidation.Invalid(BillErrors.LineInvalid, $"{field}.grossWeight", "Enter the gross weight in grams (above zero, 3 decimals).");
        }

        decimal stone;
        if (category.Kind == BillLineKinds.Metal)
        {
            if (input.StoneWeight is { } s && s != 0)
            {
                throw PurchasingValidation.Invalid(BillErrors.LineInvalid, $"{field}.stoneWeight", "A metal line has no stone weight.");
            }

            stone = 0m;
        }
        else
        {
            stone = input.StoneWeight ?? 0m;
            if (stone < 0 || stone >= gross || !BillMath.IsWeight(stone))
            {
                throw PurchasingValidation.Invalid(BillErrors.LineInvalid, $"{field}.stoneWeight", "The stone weight is zero or more and below the gross weight (3 decimals).");
            }
        }

        var net = gross - stone;
        var fine = BillMath.Fine(net, percent);
        if (fine <= 0)
        {
            throw PurchasingValidation.Invalid(BillErrors.LineInvalid, $"{field}.grossWeight", "The fine weight must be above zero.");
        }

        var amountInput = input.Amount;
        if (input.UseBoardRate && BasisRate(category.MetalId, purities, rates)?.RatePerGram is { } rate)
        {
            amountInput = BillMath.Money(fine * rate);
        }

        return new LineDraft(index, category, category.MetalId, purity.Id, percent, description, gross, stone, net, fine, Amount(field, amountInput), defaultTax, chosen);
    }

    private static decimal Amount(string field, decimal? amount) =>
        amount is { } a && a > 0 && BillMath.IsMoney(a)
            ? a
            : throw PurchasingValidation.Invalid(BillErrors.LineInvalid, $"{field}.amount", "Enter the amount (above zero, 2 decimals).");

    private static BoardRateFacts? BasisRate(Guid? metalId, Dictionary<Guid, PurityFacts> purities, IReadOnlyList<BoardRateFacts> rates)
    {
        var basis = purities.Values.FirstOrDefault(p => p.MetalId == metalId && p.IsRateBasis && p.Active);
        return basis is null ? null : rates.FirstOrDefault(r => r.PurityId == basis.Id);
    }

    private static List<BoardRateHint> Hints(List<LineDraft> drafts, Dictionary<Guid, PurityFacts> purities, IReadOnlyList<BoardRateFacts> rates) =>
        drafts.Where(d => d.MetalId is not null).Select(d => d.MetalId!.Value).Distinct().Select(metalId =>
        {
            var basis = purities.Values.FirstOrDefault(p => p.MetalId == metalId && p.IsRateBasis && p.Active);
            var rate = basis is null ? null : rates.FirstOrDefault(r => r.PurityId == basis.Id);
            var metalCode = basis?.MetalCode ?? purities.Values.FirstOrDefault(p => p.MetalId == metalId)?.MetalCode ?? string.Empty;
            return new BoardRateHint(metalId, metalCode, basis?.Id, basis?.Code, rate?.RatePerGram, rate?.RateDate);
        }).ToList();

    /// <summary>The last moment of a business date in the company's time zone (rates in force at the end of the bill date).</summary>
    private static DateTimeOffset EndOfDay(DateOnly date, TimeZoneInfo zone)
    {
        var local = date.ToDateTime(new TimeOnly(23, 59, 59));
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), zone), TimeSpan.Zero);
    }

    private sealed record LineDraft(
        int Index, CategoryFacts Category, Guid? MetalId, Guid? PurityId, decimal? PurityPercent, string Description, decimal? Gross, decimal? Stone, decimal? Net, decimal? Fine,
        decimal Amount, Guid? DefaultTaxCodeId, Guid? Chosen);
}
