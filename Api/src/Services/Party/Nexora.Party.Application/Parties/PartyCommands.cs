using FluentValidation;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents.Accounting;
using Nexora.Party.Application.Organizations;
using Nexora.Party.Domain.Parties;
using PartyEntity = Nexora.Party.Domain.Parties.Party;

namespace Nexora.Party.Application.Parties;

public sealed record CreateParty(PartyInput Party);

public sealed record UpdateParty(Guid Id, PartyInput Party, uint RowVersion);

public sealed record SetPartyStatus(Guid Id, bool Active, uint RowVersion);

/// <summary>Walk-in customer of the company (no unit) or of one branch (PartyMaster.md §1.7).</summary>
public sealed record CreateWalkInParty(Guid? UnitId, Guid ReceivableAccountId);

public sealed class CreatePartyValidator : AbstractValidator<CreateParty>
{
    public CreatePartyValidator() => RuleFor(c => c.Party).NotNull().SetValidator(new PartyInputValidator());
}

public sealed class UpdatePartyValidator : AbstractValidator<UpdateParty>
{
    public UpdatePartyValidator()
    {
        RuleFor(c => c.Party).NotNull().SetValidator(new PartyInputValidator());
        RuleFor(c => c.Party.Code).NotEmpty().When(c => c.Party is not null).WithErrorCode(PartyErrors.CodeRequired).WithMessage("The code is required when editing a party.");
    }
}

public sealed class CreateWalkInPartyValidator : AbstractValidator<CreateWalkInParty>
{
    public CreateWalkInPartyValidator() => RuleFor(c => c.ReceivableAccountId).NotEmpty().WithErrorCode(PartyErrors.ControlAccountInvalid).WithMessage("Choose the receivable account.");
}

public static class CreatePartyHandler
{
    public static async Task<PartyDto> Handle(
        CreateParty command, CompanyGuard guard, PartyRules rules, IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork,
        PartyReader reader, CancellationToken cancellationToken)
    {
        try
        {
            return await HandleCoreAsync(command, guard, rules, publisher, audit, unitOfWork, reader, cancellationToken);
        }
        catch (DomainException ex) when (PartyErrors.IsInputRule(ex))
        {
            throw PartyErrors.AsValidation(ex);
        }
    }

    private static async Task<PartyDto> HandleCoreAsync(
        CreateParty command, CompanyGuard guard, PartyRules rules, IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork,
        PartyReader reader, CancellationToken cancellationToken)
    {
        var input = command.Party;
        await rules.EnsureAsync("create", cancellationToken, input.PartyType);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        await rules.EnsureOwnedAsync(company.Id, cancellationToken);
        var settings = await rules.SettingsAsync(company.Id, cancellationToken);
        var code = await rules.ResolveCodeAsync(company.Id, input.Code, input.PartyType, settings, cancellationToken);
        var party = PartyEntity.Create(company.Id, input.ToDetails(code));
        await rules.ApplyAddressesAsync(party, input.Addresses, cancellationToken);
        party.EnsureBillingAddress();
        await rules.EnsureTaxDetailsAsync(company.Id, party, settings, cancellationToken);
        await rules.EnsureControlAccountsAsync(company.Id, party, cancellationToken);
        await rules.EnsureBranchesAsync(company, party, cancellationToken);
        rules.Repository.Add(party);
        await publisher.PublishAsync(PartyRules.SnapshotEvent(party));
        await publisher.PublishAsync(PartyRules.CreatedEvent(party));
        await audit.RecordAsync(PartyRules.Audit("parties.party.created", party, $"Party {party.Code} ({party.PartyType}) created.", null, PartyRules.Snapshot(party)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await reader.ReadAsync(party, cancellationToken);
    }
}

public static class UpdatePartyHandler
{
    public static async Task<PartyDto> Handle(
        UpdateParty command, CompanyGuard guard, PartyRules rules, IPartyUsage usage, IIntegrationEventPublisher publisher, IAuditPublisher audit,
        IUnitOfWork unitOfWork, PartyReader reader, CancellationToken cancellationToken)
    {
        try
        {
            return await HandleCoreAsync(command, guard, rules, usage, publisher, audit, unitOfWork, reader, cancellationToken);
        }
        catch (DomainException ex) when (PartyErrors.IsInputRule(ex))
        {
            throw PartyErrors.AsValidation(ex);
        }
    }

    private static async Task<PartyDto> HandleCoreAsync(
        UpdateParty command, CompanyGuard guard, PartyRules rules, IPartyUsage usage, IIntegrationEventPublisher publisher, IAuditPublisher audit,
        IUnitOfWork unitOfWork, PartyReader reader, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var party = await rules.RequireVisibleAsync(company.Id, command.Id, cancellationToken);
        var input = command.Party;
        await rules.EnsureAsync("edit", cancellationToken, party.PartyType, input.PartyType);
        await rules.EnsureOwnedAsync(company.Id, cancellationToken);
        PartyConcurrency.ExpectVersion(rules.Repository, party, command.RowVersion);
        if (party.IsWalkIn && (input.PartyType != PartyTypes.Customer || !string.Equals(input.Code?.Trim(), party.Code, StringComparison.Ordinal)))
        {
            throw PartyErrors.Invalid(PartyErrors.WalkInRule, "party", "Only the name, category and receivable account of a walk-in customer can change.");
        }

        var code = input.Code!.Trim();
        var codeChanges = !string.Equals(code, party.Code, StringComparison.Ordinal);
        var dropsCustomer = PartyTypes.IsCustomer(party.PartyType) && !PartyTypes.IsCustomer(input.PartyType);
        var dropsSupplier = PartyTypes.IsSupplier(party.PartyType) && !PartyTypes.IsSupplier(input.PartyType);
        if (codeChanges || dropsCustomer || dropsSupplier)
        {
            var used = await usage.GetAsync(company.Id, party.Id, cancellationToken);
            if (codeChanges && used.Used)
            {
                throw new ConflictException(PartyErrors.CodeLocked, "The party code cannot change once the party is used on a journal or document.");
            }

            if ((dropsCustomer && used.UsedAsCustomer) || (dropsSupplier && used.UsedAsSupplier))
            {
                throw new ConflictException(PartyErrors.TypeInUse, "The party type cannot drop a side that is already used on journals or documents.");
            }

            if (codeChanges)
            {
                await rules.EnsureUniqueCodeAsync(company.Id, code, party.Id, cancellationToken);
            }
        }

        var settings = await rules.SettingsAsync(company.Id, cancellationToken);
        var before = PartyRules.Snapshot(party);
        var details = input.ToDetails(code);
        if (party.IsWalkIn)
        {
            // A walk-in keeps its fixed fields (§1.7): only name, category and the receivable account change.
            details = details with
            {
                RegistrationType = RegistrationTypes.Consumer, Gstin = null, Pan = null, Terms = new PartyTermsDetails(0, 0m, null, null, null), SupplierType = null,
            };
        }

        party.Update(details);
        await rules.ApplyAddressesAsync(party, input.Addresses, cancellationToken);
        party.EnsureBillingAddress();
        await rules.EnsureTaxDetailsAsync(company.Id, party, settings, cancellationToken);
        await rules.EnsureControlAccountsAsync(company.Id, party, cancellationToken);
        await rules.EnsureBranchesAsync(company, party, cancellationToken);
        var (previous, current) = AuditChanges.Diff(before, PartyRules.Snapshot(party));
        if (current is { Count: > 0 })
        {
            party.NextVersion();
            await publisher.PublishAsync(PartyRules.SnapshotEvent(party));
            await publisher.PublishAsync(new PartyUpdatedV1(party.Id, party.Code, party.Name, current.Keys.ToList()) { OrganizationId = company.Id });
            await audit.RecordAsync(PartyRules.Audit("parties.party.updated", party, $"Party {party.Code} updated.", previous, current), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return await reader.ReadAsync(party, cancellationToken);
    }
}

public static class SetPartyStatusHandler
{
    public static async Task<PartyDto> Handle(
        SetPartyStatus command, CompanyGuard guard, PartyRules rules, IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork,
        PartyReader reader, CancellationToken cancellationToken)
    {
        try
        {
            return await HandleCoreAsync(command, guard, rules, publisher, audit, unitOfWork, reader, cancellationToken);
        }
        catch (DomainException ex) when (PartyErrors.IsInputRule(ex))
        {
            throw PartyErrors.AsValidation(ex);
        }
    }

    private static async Task<PartyDto> HandleCoreAsync(
        SetPartyStatus command, CompanyGuard guard, PartyRules rules, IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork,
        PartyReader reader, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var party = await rules.RequireVisibleAsync(company.Id, command.Id, cancellationToken);
        await rules.EnsureAsync("deactivate", cancellationToken, party.PartyType);
        await rules.EnsureOwnedAsync(company.Id, cancellationToken);
        PartyConcurrency.ExpectVersion(rules.Repository, party, command.RowVersion);
        if (party.Active == command.Active)
        {
            throw new ConflictException(PartyErrors.StatusUnchanged, command.Active ? "The party is already active." : "The party is already inactive.");
        }

        party.SetActive(command.Active);
        if (command.Active)
        {
            // A GSTIN is unique among active parties: reactivating must not create a second active holder.
            await rules.EnsureTaxDetailsAsync(company.Id, party, await rules.SettingsAsync(company.Id, cancellationToken) with { GstinRequired = false }, cancellationToken);
        }

        party.NextVersion();
        await publisher.PublishAsync(PartyRules.SnapshotEvent(party));
        await publisher.PublishAsync(new PartyStatusChangedV1(party.Id, party.Active) { OrganizationId = company.Id });
        await audit.RecordAsync(PartyRules.Audit("parties.party.status-changed", party, $"Party {party.Code} {(party.Active ? "reactivated" : "deactivated")}.",
            new Dictionary<string, object?> { ["active"] = !party.Active }, new Dictionary<string, object?> { ["active"] = party.Active }), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await reader.ReadAsync(party, cancellationToken);
    }
}

public static class CreateWalkInPartyHandler
{
    public static async Task<PartyDto> Handle(
        CreateWalkInParty command, CompanyGuard guard, PartyOrganizationResolver organizations, PartyRules rules, IIntegrationEventPublisher publisher, IAuditPublisher audit,
        IUnitOfWork unitOfWork, PartyReader reader, CancellationToken cancellationToken)
    {
        try
        {
            return await HandleCoreAsync(command, guard, organizations, rules, publisher, audit, unitOfWork, reader, cancellationToken);
        }
        catch (DomainException ex) when (PartyErrors.IsInputRule(ex))
        {
            throw PartyErrors.AsValidation(ex);
        }
    }

    private static async Task<PartyDto> HandleCoreAsync(
        CreateWalkInParty command, CompanyGuard guard, PartyOrganizationResolver organizations, PartyRules rules, IIntegrationEventPublisher publisher, IAuditPublisher audit,
        IUnitOfWork unitOfWork, PartyReader reader, CancellationToken cancellationToken)
    {
        await rules.EnsureAsync("create", cancellationToken, PartyTypes.Customer);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        await rules.EnsureOwnedAsync(company.Id, cancellationToken);
        var code = "WALKIN";
        if (command.UnitId is { } unitId)
        {
            var unit = await organizations.FindAsync(unitId, cancellationToken);
            if (unit is null || unit.Id == company.Id || !company.Contains(unit.Path))
            {
                throw PartyErrors.Invalid("party.branch_invalid", "unitId", "Choose a branch of the active company.");
            }

            code = WalkInCode(unit.Code);
        }

        if (await rules.Repository.WalkInExistsAsync(company.Id, command.UnitId, cancellationToken))
        {
            throw new ConflictException(PartyErrors.WalkInExists, command.UnitId is null ? "The company already has a walk-in customer." : "The branch already has a walk-in customer.");
        }

        await rules.EnsureUniqueCodeAsync(company.Id, code, null, cancellationToken);
        var party = PartyEntity.CreateWalkIn(company.Id, command.UnitId, code, command.ReceivableAccountId);
        await rules.EnsureControlAccountsAsync(company.Id, party, cancellationToken);
        await rules.EnsureBranchesAsync(company, party, cancellationToken);
        rules.Repository.Add(party);
        await publisher.PublishAsync(PartyRules.SnapshotEvent(party));
        await publisher.PublishAsync(PartyRules.CreatedEvent(party));
        await audit.RecordAsync(PartyRules.Audit("parties.party.created", party, $"Walk-in customer {party.Code} created.", null, PartyRules.Snapshot(party)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await reader.ReadAsync(party, cancellationToken);
    }

    /// <summary><c>WALKIN-{BRANCH}</c> with the branch code reduced to valid code characters (max 30).</summary>
    public static string WalkInCode(string unitCode)
    {
        var clean = new string(unitCode.Where(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_').ToArray()).ToUpperInvariant();
        var code = $"WALKIN-{clean}";
        return code.Length > PartyEntity.CodeMaxLength ? code[..PartyEntity.CodeMaxLength] : code;
    }
}

internal static class PartyConcurrency
{
    public static void ExpectVersion(IPartyRepository repository, PartyEntity party, uint rowVersion)
    {
        if (party.RowVersion != rowVersion)
        {
            throw new ConflictException("concurrency_conflict", "The party was changed by someone else. Reload it and try again.");
        }

        repository.ExpectVersion(party, rowVersion);
    }
}
