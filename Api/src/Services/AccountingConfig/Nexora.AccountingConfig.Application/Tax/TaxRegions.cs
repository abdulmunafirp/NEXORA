using FluentValidation;
using Nexora.AccountingConfig.Domain.Tax;

namespace Nexora.AccountingConfig.Application.Tax;

/// <summary>Tax regions are global reference data (TaxConfiguration.md §1.1); the seeder is their only writer.</summary>
public interface ITaxRegionRepository
{
    Task<IReadOnlyList<TaxRegion>> ListAsync(string countryCode, CancellationToken cancellationToken);
}

public sealed record TaxRegionDto(Guid Id, string CountryCode, string Code, string Name, string IntraStateComponent, bool Active);

/// <summary>
/// <c>GET /api/v1/accounts/tax/regions</c> and gRPC <c>TaxService.GetRegions</c>: the regions of a country, inactive
/// included (a party may still carry a retired code), ordered by code. Null or empty country = <c>IN</c>.
/// </summary>
public sealed record ListTaxRegions(string? CountryCode = null)
{
    public const string DefaultCountry = "IN";

    public string Country => string.IsNullOrWhiteSpace(CountryCode) ? DefaultCountry : CountryCode.Trim().ToUpperInvariant();
}

public sealed class ListTaxRegionsValidator : AbstractValidator<ListTaxRegions>
{
    public ListTaxRegionsValidator() =>
        RuleFor(q => q.Country).Matches("^[A-Z]{2}$").WithMessage("The country code must be two letters (ISO 3166-1 alpha-2).");
}

public static class ListTaxRegionsHandler
{
    public static async Task<IReadOnlyList<TaxRegionDto>> Handle(ListTaxRegions query, ITaxRegionRepository repository, CancellationToken cancellationToken) =>
        (await repository.ListAsync(query.Country, cancellationToken))
            .OrderBy(r => r.Code, StringComparer.Ordinal)
            .Select(r => new TaxRegionDto(r.Id, r.CountryCode, r.Code, r.Name, r.IntraStateComponent, r.Active))
            .ToList();
}
