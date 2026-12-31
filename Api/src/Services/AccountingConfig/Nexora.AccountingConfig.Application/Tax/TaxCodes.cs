using FluentValidation;
using Nexora.AccountingConfig.Application.Organizations;
using Nexora.AccountingConfig.Domain.Tax;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents.Accounting;

namespace Nexora.AccountingConfig.Application.Tax;

public sealed record TaxRateVersionDto(Guid Id, DateOnly EffectiveFrom, decimal RatePercent, decimal? CessPercent, bool InEffect);

/// <summary>A tax code with its rate history; <c>CurrentRate</c> is the version in force on the company's today.</summary>
public sealed record TaxCodeDto(
    Guid Id, string Code, string Name, string Kind, string Treatment, bool Active, uint RowVersion, TaxRateVersionDto? CurrentRate, IReadOnlyList<TaxRateVersionDto> Rates);

public sealed record HsnCodeDto(Guid Id, string Code, string Kind, string Description, Guid DefaultTaxCodeId, string DefaultTaxCode, bool Active, uint RowVersion);

public sealed record TaxTemplateResultDto(int CodesCreated, IReadOnlyList<string> CodesSkipped, int HsnCreated, IReadOnlyList<string> HsnSkipped);

public sealed record ListTaxCodes;

public sealed record GetTaxCode(Guid Id);

public sealed record CreateTaxCode(string Code, string Name, string Kind, string Treatment, DateOnly EffectiveFrom, decimal RatePercent, decimal? CessPercent);

public sealed record TaxCodeDetails(string Code, string Name, string Kind, string Treatment);

public sealed record UpdateTaxCode(Guid Id, TaxCodeDetails TaxCode, uint RowVersion);

public sealed record SetTaxCodeStatus(Guid Id, bool Active, uint RowVersion);

public sealed record TaxRateInput(DateOnly EffectiveFrom, decimal RatePercent, decimal? CessPercent);

public sealed record AddTaxRate(Guid TaxCodeId, TaxRateInput Rate);

public sealed record ChangeTaxRate(Guid TaxCodeId, Guid RateId, TaxRateInput Rate);

public sealed record RemoveTaxRate(Guid TaxCodeId, Guid RateId);

public sealed record ListHsnCodes;

public sealed record HsnCodeDetails(string Code, string Kind, string Description, Guid DefaultTaxCodeId);

public sealed record CreateHsnCode(HsnCodeDetails Hsn);

public sealed record UpdateHsnCode(Guid Id, HsnCodeDetails Hsn, uint RowVersion);

public sealed record SetHsnCodeStatus(Guid Id, bool Active, uint RowVersion);

public sealed record ApplyTaxTemplate;

public sealed class TaxCodeDetailsValidator : AbstractValidator<TaxCodeDetails>
{
    public TaxCodeDetailsValidator()
    {
        RuleFor(c => c.Code).NotEmpty().MaximumLength(TaxCode.CodeMaxLength);
        RuleFor(c => c.Name).NotEmpty().MaximumLength(TaxCode.NameMaxLength);
        RuleFor(c => c.Kind).Must(k => TaxCodeKinds.All.Contains(k)).WithErrorCode(TaxDomainErrors.CodeInvalid).WithMessage("The kind must be Goods or Service.");
        RuleFor(c => c.Treatment).Must(t => TaxTreatments.All.Contains(t)).WithErrorCode(TaxDomainErrors.CodeInvalid)
            .WithMessage($"The treatment must be one of {string.Join(", ", TaxTreatments.All)}.");
    }
}

public sealed class TaxRateInputValidator : AbstractValidator<TaxRateInput>
{
    public TaxRateInputValidator()
    {
        RuleFor(r => r.EffectiveFrom).NotEmpty();
        RuleFor(r => r.RatePercent).InclusiveBetween(0m, 100m).PrecisionScale(7, 4, true).WithErrorCode(TaxDomainErrors.RateInvalid);
        RuleFor(r => r.CessPercent).InclusiveBetween(0m, 100m).PrecisionScale(7, 4, true).WithErrorCode(TaxDomainErrors.RateInvalid);
    }
}

public sealed class CreateTaxCodeValidator : AbstractValidator<CreateTaxCode>
{
    public CreateTaxCodeValidator()
    {
        RuleFor(c => new TaxCodeDetails(c.Code, c.Name, c.Kind, c.Treatment)).SetValidator(new TaxCodeDetailsValidator()).OverridePropertyName("taxCode");
        RuleFor(c => new TaxRateInput(c.EffectiveFrom, c.RatePercent, c.CessPercent)).SetValidator(new TaxRateInputValidator()).OverridePropertyName("rate");
    }
}

public sealed class UpdateTaxCodeValidator : AbstractValidator<UpdateTaxCode>
{
    public UpdateTaxCodeValidator() => RuleFor(c => c.TaxCode).NotNull().SetValidator(new TaxCodeDetailsValidator());
}

public sealed class AddTaxRateValidator : AbstractValidator<AddTaxRate>
{
    public AddTaxRateValidator() => RuleFor(c => c.Rate).NotNull().SetValidator(new TaxRateInputValidator());
}

public sealed class ChangeTaxRateValidator : AbstractValidator<ChangeTaxRate>
{
    public ChangeTaxRateValidator() => RuleFor(c => c.Rate).NotNull().SetValidator(new TaxRateInputValidator());
}

public sealed class HsnCodeDetailsValidator : AbstractValidator<HsnCodeDetails>
{
    public HsnCodeDetailsValidator()
    {
        RuleFor(h => h.Code).Must(c => HsnCode.IsValidCode(c?.Trim())).WithErrorCode(TaxDomainErrors.HsnInvalid).WithMessage("HSN / SAC codes are 4-8 digits.");
        RuleFor(h => h.Kind).Must(k => HsnKinds.All.Contains(k)).WithErrorCode(TaxDomainErrors.HsnInvalid).WithMessage("The kind must be HSN or SAC.");
        RuleFor(h => h.Code).Must((h, c) => h.Kind != HsnKinds.Sac || (c ?? string.Empty).Trim().StartsWith("99", StringComparison.Ordinal))
            .WithErrorCode(TaxDomainErrors.HsnInvalid).WithMessage("SAC codes start with 99.");
        RuleFor(h => h.Description).NotEmpty().MaximumLength(HsnCode.DescriptionMaxLength);
        RuleFor(h => h.DefaultTaxCodeId).NotEmpty();
    }
}

public sealed class CreateHsnCodeValidator : AbstractValidator<CreateHsnCode>
{
    public CreateHsnCodeValidator() => RuleFor(c => c.Hsn).NotNull().SetValidator(new HsnCodeDetailsValidator());
}

public sealed class UpdateHsnCodeValidator : AbstractValidator<UpdateHsnCode>
{
    public UpdateHsnCodeValidator() => RuleFor(c => c.Hsn).NotNull().SetValidator(new HsnCodeDetailsValidator());
}

/// <summary>Shared rules of the tax code, rate and HSN use cases.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class TaxCodeRules(ITaxRepository repository, ITaxSettings settings)
{
    public async Task<TaxCode> CodeAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        await repository.GetCodeAsync(organizationId, id, cancellationToken) ?? throw new NotFoundException("Tax code", id);

    public async Task<HsnCode> HsnAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        await repository.GetHsnAsync(organizationId, id, cancellationToken) ?? throw new NotFoundException("HSN / SAC code", id);

    public Task<DateOnly> TodayAsync(Guid organizationId, CancellationToken cancellationToken) => settings.TodayAsync(organizationId, cancellationToken);

    public static void EnsureUniqueCode(IReadOnlyList<TaxCode> codes, Guid? exceptId, string code)
    {
        if (codes.Any(c => c.Id != exceptId && string.Equals(c.Code, code.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            throw new ConflictException(TaxErrors.CodeDuplicate, "The tax code is already used by this company (codes are compared ignoring case).");
        }
    }

    public static void EnsureUniqueHsn(IReadOnlyList<HsnCode> codes, Guid? exceptId, string code)
    {
        if (codes.Any(h => h.Id != exceptId && h.Code == code.Trim()))
        {
            throw new ConflictException(TaxErrors.HsnDuplicate, "The HSN / SAC code is already used by this company.");
        }
    }

    /// <summary>A version takes effect after the company's today: one in effect is immutable (409), a new one cannot be back-dated (400).</summary>
    public static void EnsureFuture(DateOnly effectiveFrom, DateOnly today, bool existing)
    {
        if (effectiveFrom > today)
        {
            return;
        }

        throw existing
            ? new ConflictException(TaxErrors.RateInEffect, "The rate version is already in effect; documents may use it. Add a new version with a future date instead.")
            : TaxErrors.Invalid(TaxErrors.RateBackdated, "effectiveFrom", "A new rate version must take effect after today (versions in effect are never changed).");
    }

    /// <summary>The default tax code of an HSN / SAC code: active and of the matching kind (400 <c>tax.hsn_kind_mismatch</c>).</summary>
    public async Task<TaxCode> DefaultCodeAsync(Guid organizationId, HsnCodeDetails details, CancellationToken cancellationToken)
    {
        var code = await repository.GetCodeAsync(organizationId, details.DefaultTaxCodeId, cancellationToken)
            ?? throw TaxErrors.Invalid(TaxErrors.CodeUnknown, "defaultTaxCodeId", "The default tax code does not exist in this company.");
        if (!code.Active)
        {
            throw TaxErrors.Invalid(TaxErrors.TaxCodeInactive, "defaultTaxCodeId", "The default tax code is inactive.");
        }

        return code.Kind == HsnKinds.TaxCodeKindFor(details.Kind)
            ? code
            : throw TaxErrors.Invalid(TaxErrors.HsnKindMismatch, "defaultTaxCodeId", "HSN codes take a Goods tax code and SAC codes a Service tax code.");
    }

    public static TaxCodeDto ToDto(TaxCode c, DateOnly today)
    {
        var rates = c.Rates.OrderByDescending(r => r.EffectiveFrom).Select(r => new TaxRateVersionDto(r.Id, r.EffectiveFrom, r.RatePercent, r.CessPercent, r.EffectiveFrom <= today)).ToList();
        return new TaxCodeDto(c.Id, c.Code, c.Name, c.Kind, c.Treatment, c.Active, c.RowVersion, rates.FirstOrDefault(r => r.InEffect), rates);
    }

    public static HsnCodeDto ToDto(HsnCode h, IReadOnlyDictionary<Guid, string> codes) =>
        new(h.Id, h.Code, h.Kind, h.Description, h.DefaultTaxCodeId, codes.GetValueOrDefault(h.DefaultTaxCodeId) ?? string.Empty, h.Active, h.RowVersion);

    public static TaxCodeChangedV1 Changed(TaxCode c, string change, TaxRateVersion? rate = null) =>
        new(c.Id, c.Code, change, rate?.Id, rate?.EffectiveFrom) { OrganizationId = c.OrganizationId };

    public static HsnCodeChangedV1 Changed(HsnCode h, string change) => new(h.Id, h.Code, change, h.Active) { OrganizationId = h.OrganizationId };
}

public static class ListTaxCodesHandler
{
    public static async Task<IReadOnlyList<TaxCodeDto>> Handle(ListTaxCodes query, FinancialEntityGuard guard, ITaxRepository repository, TaxCodeRules rules, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var today = await rules.TodayAsync(company.Id, cancellationToken);
        return (await repository.ListCodesAsync(company.Id, cancellationToken)).OrderBy(c => c.Code, StringComparer.Ordinal).Select(c => TaxCodeRules.ToDto(c, today)).ToList();
    }
}

public static class GetTaxCodeHandler
{
    public static async Task<TaxCodeDto> Handle(GetTaxCode query, FinancialEntityGuard guard, TaxCodeRules rules, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var code = await rules.CodeAsync(company.Id, query.Id, cancellationToken);
        return TaxCodeRules.ToDto(code, await rules.TodayAsync(company.Id, cancellationToken));
    }
}

public static class CreateTaxCodeHandler
{
    public static async Task<TaxCodeDto> Handle(
        CreateTaxCode command, FinancialEntityGuard guard, TaxCodeRules rules, ITaxRepository repository, TaxConfigurationReader reader,
        IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        TaxCodeRules.EnsureUniqueCode(await repository.ListCodesAsync(company.Id, cancellationToken), null, command.Code);
        TaxCode code;
        try
        {
            code = TaxCode.Create(company.Id, command.Code, command.Name, command.Kind, command.Treatment, command.EffectiveFrom, command.RatePercent, command.CessPercent);
        }
        catch (DomainException ex)
        {
            throw TaxErrors.AsValidation(ex, "taxCode");
        }

        repository.Add(code);
        await publisher.PublishAsync(TaxCodeRules.Changed(code, "Created", code.Rates[0]));
        var values = TaxAudit.Snapshot(code);
        values["rate"] = TaxAudit.Snapshot(code.Rates[0]);
        await audit.RecordAsync(TaxAudit.Entry("accounts.tax.code.created", $"Tax code {code.Code} created.", "TaxCode", code.Id, null, values), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await reader.InvalidateAsync(company.Id, cancellationToken);
        return TaxCodeRules.ToDto(code, await rules.TodayAsync(company.Id, cancellationToken));
    }
}

public static class UpdateTaxCodeHandler
{
    public static async Task<TaxCodeDto> Handle(
        UpdateTaxCode command, FinancialEntityGuard guard, TaxCodeRules rules, ITaxRepository repository, TaxConfigurationReader reader,
        IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var code = await rules.CodeAsync(company.Id, command.Id, cancellationToken);
        TaxVersions.Expect(repository, code, code.RowVersion, command.RowVersion);
        var d = command.TaxCode;
        TaxCodeRules.EnsureUniqueCode(await repository.ListCodesAsync(company.Id, cancellationToken), code.Id, d.Code);
        if (d.Kind != code.Kind && (await repository.ListHsnAsync(company.Id, cancellationToken)).Any(h => h.DefaultTaxCodeId == code.Id))
        {
            throw new ConflictException(TaxErrors.CodeInUse, "HSN / SAC codes use this tax code as their default; its kind cannot change.");
        }

        var before = TaxAudit.Snapshot(code);
        try
        {
            code.Apply(d.Code, d.Name, d.Kind, d.Treatment);
        }
        catch (DomainException ex)
        {
            throw TaxErrors.AsValidation(ex, "taxCode");
        }

        var (previous, current) = AuditChanges.Diff(before, TaxAudit.Snapshot(code));
        if (current is { Count: > 0 })
        {
            await publisher.PublishAsync(TaxCodeRules.Changed(code, "Updated"));
            await audit.RecordAsync(TaxAudit.Entry("accounts.tax.code.updated", $"Tax code {code.Code} updated.", "TaxCode", code.Id, previous, current), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await reader.InvalidateAsync(company.Id, cancellationToken);
        }

        return TaxCodeRules.ToDto(code, await rules.TodayAsync(company.Id, cancellationToken));
    }
}

public static class SetTaxCodeStatusHandler
{
    public static async Task<TaxCodeDto> Handle(
        SetTaxCodeStatus command, FinancialEntityGuard guard, TaxCodeRules rules, ITaxRepository repository, TaxConfigurationReader reader,
        IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var code = await rules.CodeAsync(company.Id, command.Id, cancellationToken);
        TaxVersions.Expect(repository, code, code.RowVersion, command.RowVersion);
        if (code.Active != command.Active)
        {
            if (!command.Active && (await repository.ListHsnAsync(company.Id, cancellationToken)).Any(h => h.Active && h.DefaultTaxCodeId == code.Id))
            {
                throw new ConflictException(TaxErrors.CodeInUse, "An active HSN / SAC code uses this tax code as its default; change or deactivate it first.");
            }

            // Item categories of Inventory, from the usage projection (InventoryMasters.md §1.6, Phase4_C3_Task_Plan.md V5).
            if (!command.Active && await repository.IsTaxCodeUsedByCategoryAsync(company.Id, code.Id, cancellationToken))
            {
                throw new ConflictException(TaxErrors.CodeInUse, "An active item category uses this tax code; change or deactivate the category first.");
            }

            code.SetActive(command.Active);
            var change = command.Active ? "Reactivated" : "Deactivated";
            await publisher.PublishAsync(TaxCodeRules.Changed(code, change));
            await audit.RecordAsync(TaxAudit.Entry("accounts.tax.code.status-changed", $"Tax code {code.Code} {change.ToLowerInvariant()}.", "TaxCode", code.Id,
                new Dictionary<string, object?> { ["active"] = !command.Active }, new Dictionary<string, object?> { ["active"] = command.Active }), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await reader.InvalidateAsync(company.Id, cancellationToken);
        }

        return TaxCodeRules.ToDto(code, await rules.TodayAsync(company.Id, cancellationToken));
    }
}

public static class AddTaxRateHandler
{
    public static async Task<TaxCodeDto> Handle(
        AddTaxRate command, FinancialEntityGuard guard, TaxCodeRules rules, TaxConfigurationReader reader,
        IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var code = await rules.CodeAsync(company.Id, command.TaxCodeId, cancellationToken);
        var today = await rules.TodayAsync(company.Id, cancellationToken);
        TaxCodeRules.EnsureFuture(command.Rate.EffectiveFrom, today, existing: false);
        if (code.Rates.Any(r => r.EffectiveFrom == command.Rate.EffectiveFrom))
        {
            throw new ConflictException(TaxErrors.RateDuplicate, "The tax code already has a rate version with this effective-from date.");
        }

        TaxRateVersion rate;
        try
        {
            rate = code.AddRate(command.Rate.EffectiveFrom, command.Rate.RatePercent, command.Rate.CessPercent);
        }
        catch (DomainException ex)
        {
            throw TaxErrors.AsValidation(ex, "rate");
        }

        await publisher.PublishAsync(TaxCodeRules.Changed(code, "RateAdded", rate));
        await audit.RecordAsync(TaxAudit.Entry("accounts.tax.rate.added", $"Rate version {rate.EffectiveFrom:yyyy-MM-dd} added to tax code {code.Code}.", "TaxCode", code.Id,
            null, TaxAudit.Snapshot(rate)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await reader.InvalidateAsync(company.Id, cancellationToken);
        return TaxCodeRules.ToDto(code, today);
    }
}

public static class ChangeTaxRateHandler
{
    public static async Task<TaxCodeDto> Handle(
        ChangeTaxRate command, FinancialEntityGuard guard, TaxCodeRules rules, ITaxRepository repository, TaxConfigurationReader reader,
        IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var code = await rules.CodeAsync(company.Id, command.TaxCodeId, cancellationToken);
        var rate = code.Rates.FirstOrDefault(r => r.Id == command.RateId) ?? throw new NotFoundException("Tax rate version", command.RateId);
        var today = await rules.TodayAsync(company.Id, cancellationToken);
        TaxCodeRules.EnsureFuture(rate.EffectiveFrom, today, existing: true);
        TaxCodeRules.EnsureFuture(command.Rate.EffectiveFrom, today, existing: false);
        if (code.Rates.Any(r => r.Id != rate.Id && r.EffectiveFrom == command.Rate.EffectiveFrom))
        {
            throw new ConflictException(TaxErrors.RateDuplicate, "The tax code already has a rate version with this effective-from date.");
        }

        var before = TaxAudit.Snapshot(rate);
        try
        {
            code.ChangeRate(rate, command.Rate.EffectiveFrom, command.Rate.RatePercent, command.Rate.CessPercent);
        }
        catch (DomainException ex)
        {
            throw TaxErrors.AsValidation(ex, "rate");
        }

        var (previous, current) = AuditChanges.Diff(before, TaxAudit.Snapshot(rate));
        if (current is { Count: > 0 })
        {
            await using var transaction = await repository.BeginRateChangeAsync(today, cancellationToken);
            await publisher.PublishAsync(TaxCodeRules.Changed(code, "RateChanged", rate));
            await audit.RecordAsync(TaxAudit.Entry("accounts.tax.rate.changed", $"Rate version of tax code {code.Code} changed.", "TaxCode", code.Id, previous, current), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            await reader.InvalidateAsync(company.Id, cancellationToken);
        }

        return TaxCodeRules.ToDto(code, today);
    }
}

public static class RemoveTaxRateHandler
{
    public static async Task<TaxCodeDto> Handle(
        RemoveTaxRate command, FinancialEntityGuard guard, TaxCodeRules rules, ITaxRepository repository, TaxConfigurationReader reader,
        IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var code = await rules.CodeAsync(company.Id, command.TaxCodeId, cancellationToken);
        var rate = code.Rates.FirstOrDefault(r => r.Id == command.RateId) ?? throw new NotFoundException("Tax rate version", command.RateId);
        var today = await rules.TodayAsync(company.Id, cancellationToken);
        TaxCodeRules.EnsureFuture(rate.EffectiveFrom, today, existing: true);
        var before = TaxAudit.Snapshot(rate);
        try
        {
            code.RemoveRate(rate);
        }
        catch (DomainException ex)
        {
            throw TaxErrors.AsValidation(ex, "rateId");
        }

        await using var transaction = await repository.BeginRateChangeAsync(today, cancellationToken);
        await publisher.PublishAsync(TaxCodeRules.Changed(code, "RateRemoved", rate));
        await audit.RecordAsync(TaxAudit.Entry("accounts.tax.rate.removed", $"Rate version {rate.EffectiveFrom:yyyy-MM-dd} removed from tax code {code.Code}.", "TaxCode", code.Id,
            before, null), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await reader.InvalidateAsync(company.Id, cancellationToken);
        return TaxCodeRules.ToDto(code, today);
    }
}

public static class ListHsnCodesHandler
{
    public static async Task<IReadOnlyList<HsnCodeDto>> Handle(ListHsnCodes query, FinancialEntityGuard guard, ITaxRepository repository, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var codes = (await repository.ListCodesAsync(company.Id, cancellationToken)).ToDictionary(c => c.Id, c => c.Code);
        return (await repository.ListHsnAsync(company.Id, cancellationToken)).OrderBy(h => h.Code, StringComparer.Ordinal).Select(h => TaxCodeRules.ToDto(h, codes)).ToList();
    }
}

public static class CreateHsnCodeHandler
{
    public static async Task<HsnCodeDto> Handle(
        CreateHsnCode command, FinancialEntityGuard guard, TaxCodeRules rules, ITaxRepository repository, TaxConfigurationReader reader,
        IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var d = command.Hsn;
        TaxCodeRules.EnsureUniqueHsn(await repository.ListHsnAsync(company.Id, cancellationToken), null, d.Code);
        var taxCode = await rules.DefaultCodeAsync(company.Id, d, cancellationToken);
        HsnCode hsn;
        try
        {
            hsn = HsnCode.Create(company.Id, d.Code, d.Kind, d.Description, taxCode);
        }
        catch (DomainException ex)
        {
            throw TaxErrors.AsValidation(ex, "hsn");
        }

        repository.Add(hsn);
        await publisher.PublishAsync(TaxCodeRules.Changed(hsn, "Created"));
        await audit.RecordAsync(TaxAudit.Entry("accounts.tax.hsn.created", $"{hsn.Kind} code {hsn.Code} created.", "HsnCode", hsn.Id, null, TaxAudit.Snapshot(hsn)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await reader.InvalidateAsync(company.Id, cancellationToken);
        return TaxCodeRules.ToDto(hsn, new Dictionary<Guid, string> { [taxCode.Id] = taxCode.Code });
    }
}

public static class UpdateHsnCodeHandler
{
    public static async Task<HsnCodeDto> Handle(
        UpdateHsnCode command, FinancialEntityGuard guard, TaxCodeRules rules, ITaxRepository repository, TaxConfigurationReader reader,
        IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var hsn = await rules.HsnAsync(company.Id, command.Id, cancellationToken);
        TaxVersions.Expect(repository, hsn, hsn.RowVersion, command.RowVersion);
        var d = command.Hsn;
        TaxCodeRules.EnsureUniqueHsn(await repository.ListHsnAsync(company.Id, cancellationToken), hsn.Id, d.Code);
        var taxCode = await rules.DefaultCodeAsync(company.Id, d, cancellationToken);
        var before = TaxAudit.Snapshot(hsn);
        try
        {
            hsn.Apply(d.Code, d.Kind, d.Description, taxCode);
        }
        catch (DomainException ex)
        {
            throw TaxErrors.AsValidation(ex, "hsn");
        }

        var (previous, current) = AuditChanges.Diff(before, TaxAudit.Snapshot(hsn));
        if (current is { Count: > 0 })
        {
            await publisher.PublishAsync(TaxCodeRules.Changed(hsn, "Updated"));
            await audit.RecordAsync(TaxAudit.Entry("accounts.tax.hsn.updated", $"{hsn.Kind} code {hsn.Code} updated.", "HsnCode", hsn.Id, previous, current), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await reader.InvalidateAsync(company.Id, cancellationToken);
        }

        return TaxCodeRules.ToDto(hsn, new Dictionary<Guid, string> { [taxCode.Id] = taxCode.Code });
    }
}

public static class SetHsnCodeStatusHandler
{
    public static async Task<HsnCodeDto> Handle(
        SetHsnCodeStatus command, FinancialEntityGuard guard, TaxCodeRules rules, ITaxRepository repository, TaxConfigurationReader reader,
        IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var hsn = await rules.HsnAsync(company.Id, command.Id, cancellationToken);
        TaxVersions.Expect(repository, hsn, hsn.RowVersion, command.RowVersion);
        var taxCode = await rules.CodeAsync(company.Id, hsn.DefaultTaxCodeId, cancellationToken);
        if (hsn.Active != command.Active)
        {
            // A reactivated code needs an active default tax code.
            if (command.Active && !taxCode.Active)
            {
                throw TaxErrors.Invalid(TaxErrors.TaxCodeInactive, "defaultTaxCodeId", "The default tax code is inactive; reactivate it or choose another first.");
            }

            // Item categories of Inventory, from the usage projection (InventoryMasters.md §1.6, Phase4_C3_Task_Plan.md V5).
            if (!command.Active && await repository.IsHsnUsedByCategoryAsync(company.Id, hsn.Code, cancellationToken))
            {
                throw new ConflictException(TaxErrors.HsnInUse, $"An active item category uses {hsn.Kind} code {hsn.Code}; change or deactivate the category first.");
            }

            hsn.SetActive(command.Active);
            var change = command.Active ? "reactivated" : "deactivated";
            await publisher.PublishAsync(TaxCodeRules.Changed(hsn, command.Active ? "Reactivated" : "Deactivated"));
            await audit.RecordAsync(TaxAudit.Entry("accounts.tax.hsn.status-changed", $"{hsn.Kind} code {hsn.Code} {change}.", "HsnCode", hsn.Id,
                new Dictionary<string, object?> { ["active"] = !command.Active }, new Dictionary<string, object?> { ["active"] = command.Active }), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await reader.InvalidateAsync(company.Id, cancellationToken);
        }

        return TaxCodeRules.ToDto(hsn, new Dictionary<Guid, string> { [taxCode.Id] = taxCode.Code });
    }
}

/// <summary>
/// Copies the GST template (<c>Tax:TemplateFiles</c>) into the active company (T2: only on request). Codes and HSN / SAC codes
/// the company already has (same code, case ignored) are skipped and listed; a template HSN whose tax code is missing is skipped.
/// </summary>
public static class ApplyTaxTemplateHandler
{
    public static async Task<TaxTemplateResultDto> Handle(
        ApplyTaxTemplate command, FinancialEntityGuard guard, ITaxRepository repository, ITaxTemplateSource source, TaxConfigurationReader reader,
        IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        TaxTemplate template;
        try
        {
            template = await source.GetAsync(cancellationToken);
        }
        catch (InvalidOperationException ex)
        {
            throw new DependencyUnavailableException("The GST template could not be read. Please contact the administrator.", ex);
        }

        var codes = (await repository.ListCodesAsync(company.Id, cancellationToken)).ToDictionary(c => c.Code, StringComparer.OrdinalIgnoreCase);
        var hsnCodes = (await repository.ListHsnAsync(company.Id, cancellationToken)).Select(h => h.Code).ToHashSet(StringComparer.Ordinal);
        var created = new Dictionary<string, TaxCode>(StringComparer.OrdinalIgnoreCase);
        var codesSkipped = new List<string>();
        foreach (var t in template.Codes)
        {
            if (codes.ContainsKey(t.Code) || created.ContainsKey(t.Code))
            {
                codesSkipped.Add(t.Code);
                continue;
            }

            var code = TaxCode.Create(company.Id, t.Code, t.Name, t.Kind, t.Treatment, t.EffectiveFrom, t.RatePercent, t.CessPercent);
            repository.Add(code);
            created[code.Code] = code;
            await publisher.PublishAsync(TaxCodeRules.Changed(code, "Created", code.Rates[0]));
        }

        var hsnCreated = 0;
        var hsnSkipped = new List<string>();
        foreach (var h in template.HsnCodes)
        {
            var taxCode = created.GetValueOrDefault(h.TaxCode) ?? codes.GetValueOrDefault(h.TaxCode);
            if (hsnCodes.Contains(h.Code) || taxCode is null || !taxCode.Active || taxCode.Kind != HsnKinds.TaxCodeKindFor(h.Kind))
            {
                hsnSkipped.Add(h.Code);
                continue;
            }

            var hsn = HsnCode.Create(company.Id, h.Code, h.Kind, h.Description, taxCode);
            repository.Add(hsn);
            await publisher.PublishAsync(TaxCodeRules.Changed(hsn, "Created"));
            hsnCodes.Add(h.Code);
            hsnCreated++;
        }

        var result = new TaxTemplateResultDto(created.Count, codesSkipped, hsnCreated, hsnSkipped);
        if (created.Count > 0 || hsnCreated > 0)
        {
            await audit.RecordAsync(TaxAudit.Entry("accounts.tax.template-applied", $"GST template applied: {created.Count} tax codes and {hsnCreated} HSN / SAC codes created.",
                "Organization", company.Id, null, new Dictionary<string, object?>
                {
                    ["codesCreated"] = created.Count,
                    ["codesSkipped"] = codesSkipped.Count,
                    ["hsnCreated"] = hsnCreated,
                    ["hsnSkipped"] = hsnSkipped.Count,
                }), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await reader.InvalidateAsync(company.Id, cancellationToken);
        }

        return result;
    }
}
