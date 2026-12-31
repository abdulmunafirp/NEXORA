using FluentValidation;
using Nexora.AccountingConfig.Application.Chart;
using Nexora.AccountingConfig.Application.Organizations;
using Nexora.AccountingConfig.Domain.Tax;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Domain;

namespace Nexora.AccountingConfig.Application.Tax;

/// <summary>Directions of a supply (TaxConfiguration.md §1.5).</summary>
public static class TaxDirections
{
    public const string Outward = "Outward";
    public const string Inward = "Inward";

    public static IReadOnlyList<string> All { get; } = [Outward, Inward];
}

/// <summary>Counterparty registration types (the Party master's values) that change the resolution.</summary>
public static class CounterpartyTypes
{
    public const string Overseas = "Overseas";
}

/// <summary>One line to resolve: a tax code, or an HSN / SAC code whose default tax code applies.</summary>
public sealed record ResolveTaxLine(string LineRef, Guid? TaxCodeId, string? HsnCode, decimal TaxableAmount);

/// <summary>
/// <c>TaxService.Resolve</c> and <c>POST /tax/resolve-preview</c> (TaxConfiguration.md §1.5). Writes nothing.
/// <c>RevealGstin</c> is set by the gRPC method only (the seller GSTIN is printed on invoices); the REST preview masks it.
/// </summary>
public sealed record ResolveTax(
    Guid OrganizationId, Guid SellerUnitId, DateOnly DocumentDate, string Direction, string? CounterpartyStateCode, string? CounterpartyRegistrationType,
    IReadOnlyList<ResolveTaxLine> Lines, bool RevealGstin = false)
{
    public const int MaxLines = 1000;
}

public sealed record TaxComponentDto(string Component, decimal RatePercent, decimal Amount);

public sealed record ResolvedRegistrationDto(Guid Id, Guid UnitId, string Gstin, string LegalName, string? TradeName, string StateCode, string StateName, string RegistrationType);

public sealed record ResolvedTaxGroupDto(
    Guid TaxCodeId, string TaxCode, string Treatment, Guid RateVersionId, decimal RatePercent, decimal? CessPercent, decimal TaxableAmount,
    IReadOnlyList<TaxComponentDto> Components, decimal TaxAmount);

public sealed record ResolvedTaxLineDto(
    string LineRef, Guid TaxCodeId, string TaxCode, string? HsnCode, Guid RateVersionId, decimal TaxableAmount, IReadOnlyList<TaxComponentDto> Components, decimal TaxAmount);

public sealed record TaxResolutionDto(
    bool InterState, bool CompositionSeller, bool ExportTreatmentReview, string RoundingLevel, ResolvedRegistrationDto Registration,
    IReadOnlyList<ResolvedTaxGroupDto> Groups, IReadOnlyList<ResolvedTaxLineDto> Lines, decimal TaxableAmount, decimal TaxAmount, decimal TotalAmount,
    IReadOnlyList<Guid> RateVersionIds);

/// <summary>The registration of a unit on a date (<c>TaxService.GetRegistration</c>).</summary>
public sealed record GetTaxRegistrationForUnit(Guid OrganizationId, Guid UnitId, DateOnly Date);

/// <summary>A company's tax codes with their rate history and HSN / SAC codes (<c>TaxService.GetCodes</c>).</summary>
public sealed record GetTaxCodesForCompany(Guid OrganizationId);

public sealed record TaxCodesSnapshotDto(IReadOnlyList<TaxCodeSnapshot> Codes, IReadOnlyList<HsnSnapshot> HsnCodes);

public sealed class ResolveTaxValidator : AbstractValidator<ResolveTax>
{
    public ResolveTaxValidator()
    {
        RuleFor(q => q.OrganizationId).NotEmpty();
        RuleFor(q => q.SellerUnitId).NotEmpty();
        RuleFor(q => q.DocumentDate).NotEmpty();
        RuleFor(q => q.Direction).Must(d => TaxDirections.All.Contains(d)).WithMessage("The direction must be Outward or Inward.");
        RuleFor(q => q.CounterpartyStateCode).MaximumLength(10);
        RuleFor(q => q.Lines).NotEmpty().Must(l => l.Count <= ResolveTax.MaxLines).WithMessage($"Between 1 and {ResolveTax.MaxLines} lines.")
            .Must(l => l.Select(x => x.LineRef).Distinct(StringComparer.Ordinal).Count() == l.Count).WithMessage("Line references must be unique.");
        RuleForEach(q => q.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.LineRef).NotEmpty().MaximumLength(100);
            line.RuleFor(l => l.TaxableAmount).GreaterThanOrEqualTo(0m).PrecisionScale(19, 4, true);
            line.RuleFor(l => l).Must(l => l.TaxCodeId is not null || !string.IsNullOrWhiteSpace(l.HsnCode))
                .WithMessage("Every line needs a tax code or an HSN / SAC code.").OverridePropertyName("taxCodeId");
        });
    }
}

/// <summary>
/// The resolution steps of TaxConfiguration.md §1.5: own registration on the unit chain (nearest ancestor), place of supply,
/// tax code and rate version per line, then <see cref="TaxCalculator"/>. Resolution errors are <see cref="DomainException"/>s
/// (REST 422, gRPC <c>FailedPrecondition</c>).
/// </summary>
public static class ResolveTaxHandler
{
    public static async Task<TaxResolutionDto> Handle(
        ResolveTax query, ICurrentUser currentUser, TaxUnitChain units, TaxConfigurationReader reader, ITaxRepository repository, ITaxSettings settings,
        CancellationToken cancellationToken)
    {
        LookupScope.EnsureCallerOrganization(currentUser, query.OrganizationId);
        var registration = await TaxResolutionSteps.RegistrationAsync(query.OrganizationId, query.SellerUnitId, query.DocumentDate, units, reader, cancellationToken);
        var config = await reader.GetAsync(query.OrganizationId, cancellationToken);

        var overseas = string.Equals(query.CounterpartyRegistrationType, CounterpartyTypes.Overseas, StringComparison.OrdinalIgnoreCase);
        var counterpartyState = string.IsNullOrWhiteSpace(query.CounterpartyStateCode) ? null : query.CounterpartyStateCode.Trim();
        if (counterpartyState is not null && !overseas
            && !(await repository.ListRegionsAsync(ListTaxRegions.DefaultCountry, cancellationToken)).Any(r => r.Code == counterpartyState))
        {
            throw new DomainException(TaxErrors.StateUnknown, $"The counterparty state code {counterpartyState} is not a GST state or territory.");
        }

        var interState = overseas || (counterpartyState is not null && counterpartyState != registration.StateCode);
        var composition = query.Direction == TaxDirections.Outward && registration.RegistrationType == TaxRegistrationTypes.Composition;

        var codes = config.Codes.ToDictionary(c => c.Id);
        var hsn = config.HsnCodes.Where(h => h.Active).ToDictionary(h => h.Code, StringComparer.Ordinal);
        var resolved = new List<(ResolveTaxLine Line, TaxCodeSnapshot Code, TaxRateSnapshot Rate, string? Hsn)>();
        foreach (var line in query.Lines)
        {
            var hsnCode = string.IsNullOrWhiteSpace(line.HsnCode) ? null : line.HsnCode.Trim();
            Guid codeId;
            if (line.TaxCodeId is { } given)
            {
                codeId = given;
            }
            else if (hsnCode is not null && hsn.TryGetValue(hsnCode, out var h))
            {
                codeId = h.DefaultTaxCodeId;
            }
            else
            {
                throw new DomainException(TaxErrors.HsnUnknown, $"Line {line.LineRef}: the HSN / SAC code {hsnCode} is not an active code of this company.");
            }

            if (!codes.TryGetValue(codeId, out var code) || !code.Active)
            {
                throw new DomainException(TaxErrors.CodeUnknown, $"Line {line.LineRef}: the tax code is not an active code of this company.");
            }

            var rate = code.RateOn(query.DocumentDate)
                ?? throw new DomainException(TaxErrors.RateMissing, $"Line {line.LineRef}: tax code {code.Code} has no rate in force on {query.DocumentDate:yyyy-MM-dd}.");
            resolved.Add((line, code, rate, hsnCode));
        }

        var rounding = await settings.RoundingLevelAsync(query.OrganizationId, cancellationToken);
        var result = TaxCalculator.Calculate(
            resolved.Select(r => new TaxCalculationLine(r.Line.LineRef, r.Code.Id, r.Code.Treatment == TaxTreatments.Taxable, r.Rate.RatePercent, r.Rate.CessPercent, r.Line.TaxableAmount)).ToList(),
            interState, registration.IntraStateComponent, composition, rounding);

        var byCode = resolved.GroupBy(r => r.Code.Id).ToDictionary(g => g.Key, g => g.First());
        var byLine = resolved.ToDictionary(r => r.Line.LineRef, StringComparer.Ordinal);
        var groups = result.Groups.Select(g =>
        {
            var r = byCode[g.TaxCodeId];
            return new ResolvedTaxGroupDto(g.TaxCodeId, r.Code.Code, r.Code.Treatment, r.Rate.Id, r.Rate.RatePercent, r.Rate.CessPercent, g.TaxableAmount, Components(g.Components), g.TaxAmount);
        }).ToList();
        var lines = result.Lines.Select(l =>
        {
            var r = byLine[l.LineRef];
            return new ResolvedTaxLineDto(l.LineRef, l.TaxCodeId, r.Code.Code, r.Hsn, r.Rate.Id, l.TaxableAmount, Components(l.Components), l.TaxAmount);
        }).ToList();

        var own = new ResolvedRegistrationDto(registration.Id, registration.UnitId, query.RevealGstin ? registration.Gstin : TaxSensitiveValues.Mask(registration.Gstin) ?? string.Empty,
            registration.LegalName, registration.TradeName, registration.StateCode, registration.StateName, registration.RegistrationType);
        return new TaxResolutionDto(interState, composition, overseas, rounding, own, groups, lines, result.TaxableAmount, result.TaxAmount,
            result.TaxableAmount + result.TaxAmount, groups.Select(g => g.RateVersionId).Distinct().ToList());
    }

    private static List<TaxComponentDto> Components(IReadOnlyList<TaxComponentAmount> components) =>
        components.Select(c => new TaxComponentDto(c.Component, c.RatePercent, c.Amount)).ToList();
}

/// <summary>Steps shared by Resolve and GetRegistration.</summary>
public static class TaxResolutionSteps
{
    /// <summary>The registration of the unit or its nearest ancestor in force on the date (TaxConfiguration.md §1.2 step 2).</summary>
    public static async Task<TaxRegistrationSnapshot> RegistrationAsync(
        Guid organizationId, Guid unitId, DateOnly date, TaxUnitChain units, TaxConfigurationReader reader, CancellationToken cancellationToken)
    {
        var chain = await units.ChainAsync(organizationId, unitId, cancellationToken)
            ?? throw new DomainException(TaxErrors.UnitInvalid, "The selling / buying unit is not the company or one of its units.");
        var config = await reader.GetAsync(organizationId, cancellationToken);
        foreach (var unit in chain)
        {
            if (config.Registrations.FirstOrDefault(r => r.UnitId == unit.Id && r.InForceOn(date)) is { } registration)
            {
                return registration;
            }
        }

        throw new DomainException(TaxErrors.RegistrationMissing, $"Neither the unit nor any unit above it has a GST registration in force on {date:yyyy-MM-dd}.");
    }
}

public static class GetTaxRegistrationForUnitHandler
{
    public static async Task<ResolvedRegistrationDto> Handle(
        GetTaxRegistrationForUnit query, ICurrentUser currentUser, TaxUnitChain units, TaxConfigurationReader reader, CancellationToken cancellationToken)
    {
        LookupScope.EnsureCallerOrganization(currentUser, query.OrganizationId);
        var r = await TaxResolutionSteps.RegistrationAsync(query.OrganizationId, query.UnitId, query.Date, units, reader, cancellationToken);
        return new ResolvedRegistrationDto(r.Id, r.UnitId, r.Gstin, r.LegalName, r.TradeName, r.StateCode, r.StateName, r.RegistrationType);
    }
}

public static class GetTaxCodesForCompanyHandler
{
    public static async Task<TaxCodesSnapshotDto> Handle(GetTaxCodesForCompany query, ICurrentUser currentUser, TaxConfigurationReader reader, CancellationToken cancellationToken)
    {
        LookupScope.EnsureCallerOrganization(currentUser, query.OrganizationId);
        var config = await reader.GetAsync(query.OrganizationId, cancellationToken);
        return new TaxCodesSnapshotDto(config.Codes, config.HsnCodes);
    }
}

/// <summary>The REST test panel: <see cref="ResolveTax"/> for the session's company, GSTIN masked.</summary>
public sealed record PreviewTax(
    Guid SellerUnitId, DateOnly DocumentDate, string Direction, string? CounterpartyStateCode, string? CounterpartyRegistrationType, IReadOnlyList<ResolveTaxLine> Lines);

public static class PreviewTaxHandler
{
    public static async Task<TaxResolutionDto> Handle(
        PreviewTax query, FinancialEntityGuard guard, ICurrentUser currentUser, TaxUnitChain units, TaxConfigurationReader reader, ITaxRepository repository,
        ITaxSettings settings, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var resolve = new ResolveTax(company.Id, query.SellerUnitId, query.DocumentDate, query.Direction, query.CounterpartyStateCode,
            query.CounterpartyRegistrationType, query.Lines ?? []);
        await new ResolveTaxValidator().ValidateAndThrowAsync(resolve, cancellationToken);
        return await ResolveTaxHandler.Handle(resolve, currentUser, units, reader, repository, settings, cancellationToken);
    }
}
