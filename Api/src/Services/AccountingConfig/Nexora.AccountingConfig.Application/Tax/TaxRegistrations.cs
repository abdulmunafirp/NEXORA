using FluentValidation;
using Nexora.AccountingConfig.Application.Organizations;
using Nexora.AccountingConfig.Domain.Organizations;
using Nexora.AccountingConfig.Domain.Tax;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Domain;
using Nexora.BuildingBlocks.Domain.Tax;
using Nexora.Contracts.IntegrationEvents.Accounting;

namespace Nexora.AccountingConfig.Application.Tax;

/// <summary>A registration as the screens show it: the GSTIN is masked (reveal through <see cref="RevealTaxRegistrationGstin"/>).</summary>
public sealed record TaxRegistrationDto(
    Guid Id, Guid UnitId, string UnitCode, string UnitName, string GstinMasked, string StateCode, string StateName, string RegistrationType,
    string LegalName, string? TradeName, DateOnly EffectiveFrom, DateOnly? EffectiveTo, bool Active, uint RowVersion);

public sealed record TaxRegistrationGstinDto(Guid Id, string Gstin);

/// <summary>Editable attributes of a registration (the GSTIN and the unit are fixed after creation – T5).</summary>
public sealed record TaxRegistrationDetails(string RegistrationType, string LegalName, string? TradeName, DateOnly EffectiveFrom, DateOnly? EffectiveTo);

public sealed record ListTaxRegistrations;

public sealed record GetTaxRegistration(Guid Id);

public sealed record CreateTaxRegistration(Guid UnitId, string Gstin, string RegistrationType, string LegalName, string? TradeName, DateOnly EffectiveFrom, DateOnly? EffectiveTo)
{
    public TaxRegistrationDetails Details => new(RegistrationType, LegalName, TradeName, EffectiveFrom, EffectiveTo);
}

public sealed record UpdateTaxRegistration(Guid Id, TaxRegistrationDetails Registration, uint RowVersion);

public sealed record SetTaxRegistrationStatus(Guid Id, bool Active, uint RowVersion);

public sealed record RevealTaxRegistrationGstin(Guid Id);

public sealed class TaxRegistrationDetailsValidator : AbstractValidator<TaxRegistrationDetails>
{
    public TaxRegistrationDetailsValidator()
    {
        RuleFor(r => r.RegistrationType).Must(t => TaxRegistrationTypes.All.Contains(t)).WithErrorCode(TaxDomainErrors.RegistrationInvalid)
            .WithMessage("The registration type must be Regular or Composition.");
        RuleFor(r => r.LegalName).NotEmpty().MaximumLength(TaxRegistration.NameMaxLength);
        RuleFor(r => r.TradeName).MaximumLength(TaxRegistration.NameMaxLength);
        RuleFor(r => r.EffectiveFrom).NotEmpty();
        RuleFor(r => r.EffectiveTo).Must((r, to) => to is null || to >= r.EffectiveFrom).WithErrorCode(TaxDomainErrors.RegistrationInvalid)
            .WithMessage("The effective-to date cannot be before the effective-from date.");
    }
}

public sealed class CreateTaxRegistrationValidator : AbstractValidator<CreateTaxRegistration>
{
    public CreateTaxRegistrationValidator()
    {
        RuleFor(c => c.UnitId).NotEmpty();
        RuleFor(c => c.Gstin).NotEmpty();
        RuleFor(c => c.Details).SetValidator(new TaxRegistrationDetailsValidator());
    }
}

public sealed class UpdateTaxRegistrationValidator : AbstractValidator<UpdateTaxRegistration>
{
    public UpdateTaxRegistrationValidator() => RuleFor(c => c.Registration).NotNull().SetValidator(new TaxRegistrationDetailsValidator());
}

/// <summary>Shared rules of the registration use cases.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class TaxRegistrationRules(ITaxRepository repository, TaxUnitChain units)
{
    public async Task<TaxRegistration> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        await repository.GetRegistrationAsync(organizationId, id, cancellationToken) ?? throw new NotFoundException("Tax registration", id);

    /// <summary>The unit must be the company or a unit below it (T4) → otherwise 400 <c>tax.unit_invalid</c>.</summary>
    public async Task<TaxUnit> UnitAsync(Guid companyId, Guid unitId, CancellationToken cancellationToken) =>
        (await units.ChainAsync(companyId, unitId, cancellationToken))?.FirstOrDefault()
        ?? throw TaxErrors.Invalid(TaxErrors.UnitInvalid, "unitId", "The unit must be the active company or one of its units.");

    /// <summary>Pattern, check character and an active region equal to the GSTIN's first two digits.</summary>
    public async Task<(string Gstin, TaxRegion Region)> CheckGstinAsync(string? value, CancellationToken cancellationToken)
    {
        var gstin = GstinValidator.Normalize(value);
        if (!GstinValidator.IsValid(gstin))
        {
            throw TaxErrors.Invalid(TaxErrors.GstinInvalid, "gstin", "The GSTIN is not valid (15 characters: state code, PAN, entity number, Z and the check character).");
        }

        var state = GstinValidator.StateCode(gstin!);
        var region = (await repository.ListRegionsAsync(ListTaxRegions.DefaultCountry, cancellationToken)).FirstOrDefault(r => r.Code == state && r.Active)
            ?? throw TaxErrors.Invalid(TaxErrors.StateInactive, "gstin", $"The GSTIN's state code {state} is not an active GST state or territory.");
        return (gstin!, region);
    }

    /// <summary>One active registration per unit for overlapping dates (409); the exclusion constraint is the backstop.</summary>
    public static void EnsureNoOverlap(IReadOnlyList<TaxRegistration> existing, Guid? exceptId, Guid unitId, DateOnly from, DateOnly? to)
    {
        if (existing.Any(r => r.Id != exceptId && r.Active && r.UnitId == unitId && TaxRegistration.Overlaps(r.EffectiveFrom, r.EffectiveTo, from, to)))
        {
            throw new ConflictException(TaxErrors.RegistrationOverlap, "The unit already has an active registration for these dates. Close it (effective-to date) first.");
        }
    }

    /// <summary>A GSTIN is unique among the company's active registrations (409); the partial unique index is the backstop.</summary>
    public static void EnsureGstinFree(IReadOnlyList<TaxRegistration> existing, Guid? exceptId, string gstin)
    {
        if (existing.Any(r => r.Id != exceptId && r.Active && r.Gstin == gstin))
        {
            throw new ConflictException(TaxErrors.GstinDuplicate, "Another active registration of this company has this GSTIN.");
        }
    }

    public async Task<TaxRegistrationDto> ToDtoAsync(TaxRegistration r, CancellationToken cancellationToken)
    {
        var unit = (await repository.GetUnitsAsync([r.UnitId], cancellationToken)).FirstOrDefault();
        var region = (await repository.ListRegionsAsync(ListTaxRegions.DefaultCountry, cancellationToken)).FirstOrDefault(x => x.Id == r.RegionId);
        return ToDto(r, unit, region);
    }

    public static TaxRegistrationDto ToDto(TaxRegistration r, TaxUnit? unit, TaxRegion? region) =>
        new(r.Id, r.UnitId, unit?.Code ?? string.Empty, unit?.Name ?? string.Empty, TaxSensitiveValues.Mask(r.Gstin) ?? string.Empty, region?.Code ?? string.Empty,
            region?.Name ?? string.Empty, r.RegistrationType, r.LegalName, r.TradeName, r.EffectiveFrom, r.EffectiveTo, r.Active, r.RowVersion);

    public static TaxRegistrationChangedV1 Changed(TaxRegistration r, string change) =>
        new(r.Id, r.UnitId, change, r.Active) { OrganizationId = r.OrganizationId };
}

/// <summary>A unit the registration screen and the test panel can choose: the company itself or a unit below it.</summary>
public sealed record TaxUnitDto(Guid Id, Guid? ParentId, string Code, string Name, bool IsCompany, bool Active);

public sealed record ListTaxUnits;

/// <summary>The active company and every unit below it (walked through <c>ParentId</c>, T4), company first, then by code.</summary>
public static class ListTaxUnitsHandler
{
    public static async Task<IReadOnlyList<TaxUnitDto>> Handle(ListTaxUnits query, FinancialEntityGuard guard, ITaxRepository repository, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var units = await repository.ListUnitsAsync(cancellationToken);
        var children = units.Where(u => u.ParentId is not null).ToLookup(u => u.ParentId!.Value);
        var result = new List<TaxUnitDto> { new(company.Id, company.ParentId, company.Code, company.Name, true, company.Active) };
        var pending = new Queue<Guid>([company.Id]);
        var seen = new HashSet<Guid> { company.Id };
        var below = new List<TaxUnit>();
        while (pending.Count > 0)
        {
            foreach (var child in children[pending.Dequeue()].Where(c => seen.Add(c.Id)))
            {
                below.Add(child);
                pending.Enqueue(child.Id);
            }
        }

        result.AddRange(below.OrderBy(u => u.Code, StringComparer.OrdinalIgnoreCase).Select(u => new TaxUnitDto(u.Id, u.ParentId, u.Code, u.Name, false, u.Active)));
        return result;
    }
}

public static class ListTaxRegistrationsHandler
{
    public static async Task<IReadOnlyList<TaxRegistrationDto>> Handle(ListTaxRegistrations query, FinancialEntityGuard guard, ITaxRepository repository, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var registrations = await repository.ListRegistrationsAsync(company.Id, cancellationToken);
        var units = (await repository.GetUnitsAsync(registrations.Select(r => r.UnitId).Distinct().ToList(), cancellationToken)).ToDictionary(u => u.Id);
        var regions = (await repository.ListRegionsAsync(ListTaxRegions.DefaultCountry, cancellationToken)).ToDictionary(r => r.Id);
        return registrations
            .OrderBy(r => units.GetValueOrDefault(r.UnitId)?.Code ?? string.Empty, StringComparer.OrdinalIgnoreCase).ThenByDescending(r => r.EffectiveFrom)
            .Select(r => TaxRegistrationRules.ToDto(r, units.GetValueOrDefault(r.UnitId), regions.GetValueOrDefault(r.RegionId)))
            .ToList();
    }
}

public static class GetTaxRegistrationHandler
{
    public static async Task<TaxRegistrationDto> Handle(GetTaxRegistration query, FinancialEntityGuard guard, TaxRegistrationRules rules, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        return await rules.ToDtoAsync(await rules.GetAsync(company.Id, query.Id, cancellationToken), cancellationToken);
    }
}

public static class CreateTaxRegistrationHandler
{
    public static async Task<TaxRegistrationDto> Handle(
        CreateTaxRegistration command, FinancialEntityGuard guard, TaxRegistrationRules rules, ITaxRepository repository, TaxConfigurationReader reader,
        IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        await rules.UnitAsync(company.Id, command.UnitId, cancellationToken);
        var (gstin, region) = await rules.CheckGstinAsync(command.Gstin, cancellationToken);
        var existing = await repository.ListRegistrationsAsync(company.Id, cancellationToken);
        var d = command.Details;
        TaxRegistrationRules.EnsureNoOverlap(existing, null, command.UnitId, d.EffectiveFrom, d.EffectiveTo);
        TaxRegistrationRules.EnsureGstinFree(existing, null, gstin);
        TaxRegistration registration;
        try
        {
            registration = TaxRegistration.Create(company.Id, command.UnitId, gstin, region.Id, d.RegistrationType, d.LegalName, d.TradeName, d.EffectiveFrom, d.EffectiveTo);
        }
        catch (DomainException ex)
        {
            throw TaxErrors.AsValidation(ex, "registration");
        }

        repository.Add(registration);
        await publisher.PublishAsync(TaxRegistrationRules.Changed(registration, "Created"));
        await audit.RecordAsync(TaxAudit.Entry("accounts.tax.registration.created", $"Tax registration {TaxSensitiveValues.Mask(gstin)} created.", "TaxRegistration",
            registration.Id, null, TaxAudit.Snapshot(registration)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await reader.InvalidateAsync(company.Id, cancellationToken);
        return await rules.ToDtoAsync(registration, cancellationToken);
    }
}

public static class UpdateTaxRegistrationHandler
{
    public static async Task<TaxRegistrationDto> Handle(
        UpdateTaxRegistration command, FinancialEntityGuard guard, TaxRegistrationRules rules, ITaxRepository repository, TaxConfigurationReader reader,
        IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var registration = await rules.GetAsync(company.Id, command.Id, cancellationToken);
        TaxVersions.Expect(repository, registration, registration.RowVersion, command.RowVersion);
        var d = command.Registration;
        if (registration.Active)
        {
            TaxRegistrationRules.EnsureNoOverlap(await repository.ListRegistrationsAsync(company.Id, cancellationToken), registration.Id, registration.UnitId, d.EffectiveFrom, d.EffectiveTo);
        }

        var before = TaxAudit.Snapshot(registration);
        try
        {
            registration.Apply(d.RegistrationType, d.LegalName, d.TradeName, d.EffectiveFrom, d.EffectiveTo);
        }
        catch (DomainException ex)
        {
            throw TaxErrors.AsValidation(ex, "registration");
        }

        var (previous, current) = AuditChanges.Diff(before, TaxAudit.Snapshot(registration));
        if (current is { Count: > 0 })
        {
            await publisher.PublishAsync(TaxRegistrationRules.Changed(registration, "Updated"));
            await audit.RecordAsync(TaxAudit.Entry("accounts.tax.registration.updated", $"Tax registration {TaxSensitiveValues.Mask(registration.Gstin)} updated.", "TaxRegistration",
                registration.Id, previous, current), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await reader.InvalidateAsync(company.Id, cancellationToken);
        }

        return await rules.ToDtoAsync(registration, cancellationToken);
    }
}

public static class SetTaxRegistrationStatusHandler
{
    public static async Task<TaxRegistrationDto> Handle(
        SetTaxRegistrationStatus command, FinancialEntityGuard guard, TaxRegistrationRules rules, ITaxRepository repository, TaxConfigurationReader reader,
        IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var registration = await rules.GetAsync(company.Id, command.Id, cancellationToken);
        TaxVersions.Expect(repository, registration, registration.RowVersion, command.RowVersion);
        if (registration.Active == command.Active)
        {
            return await rules.ToDtoAsync(registration, cancellationToken);
        }

        if (command.Active)
        {
            var existing = await repository.ListRegistrationsAsync(company.Id, cancellationToken);
            TaxRegistrationRules.EnsureNoOverlap(existing, registration.Id, registration.UnitId, registration.EffectiveFrom, registration.EffectiveTo);
            TaxRegistrationRules.EnsureGstinFree(existing, registration.Id, registration.Gstin);
            await rules.CheckGstinAsync(registration.Gstin, cancellationToken);
        }

        registration.SetActive(command.Active);
        var change = command.Active ? "Reactivated" : "Deactivated";
        await publisher.PublishAsync(TaxRegistrationRules.Changed(registration, change));
        await audit.RecordAsync(TaxAudit.Entry("accounts.tax.registration.status-changed", $"Tax registration {TaxSensitiveValues.Mask(registration.Gstin)} {change.ToLowerInvariant()}.",
            "TaxRegistration", registration.Id, new Dictionary<string, object?> { ["active"] = !command.Active }, new Dictionary<string, object?> { ["active"] = command.Active }), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await reader.InvalidateAsync(company.Id, cancellationToken);
        return await rules.ToDtoAsync(registration, cancellationToken);
    }
}

/// <summary>The full GSTIN of a registration for a user with <c>accounts.tax.configure</c>; every reveal is a <c>Security</c> audit record.</summary>
public static class RevealTaxRegistrationGstinHandler
{
    public static async Task<TaxRegistrationGstinDto> Handle(
        RevealTaxRegistrationGstin query, FinancialEntityGuard guard, TaxRegistrationRules rules, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var registration = await rules.GetAsync(company.Id, query.Id, cancellationToken);
        await audit.RecordAsync(new AuditEntry
        {
            Category = AuditCategories.Security,
            Action = "accounts.tax.registration.gstin-revealed",
            Summary = $"GSTIN of tax registration {TaxSensitiveValues.Mask(registration.Gstin)} revealed.",
            EntityType = "TaxRegistration",
            EntityId = registration.Id.ToString(),
        }, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new TaxRegistrationGstinDto(registration.Id, registration.Gstin);
    }
}

/// <summary>Optimistic concurrency of tax edits: 409 <c>tax.concurrency_conflict</c> when the client's row version is stale.</summary>
public static class TaxVersions
{
    public static void Expect(ITaxRepository repository, object entity, uint current, uint expected)
    {
        if (current != expected)
        {
            throw new ConflictException(TaxErrors.ConcurrencyConflict, "The record was changed by someone else. Reload it and try again.");
        }

        repository.ExpectVersion(entity, expected);
    }
}
