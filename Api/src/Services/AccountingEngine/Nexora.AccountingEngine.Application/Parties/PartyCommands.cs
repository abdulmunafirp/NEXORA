using System.Text.Json;
using FluentValidation;
using Nexora.AccountingEngine.Application.Journals;
using Nexora.AccountingEngine.Application.Organizations;
using Nexora.AccountingEngine.Domain.Parties;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Addresses;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Domain.Addresses;
using Nexora.Contracts.IntegrationEvents.Accounting;

namespace Nexora.AccountingEngine.Application.Parties;

public sealed record CreateParty(PartyInput Party);

public sealed record UpdateParty(Guid Id, PartyInput Party, uint RowVersion);

public sealed record SetPartyStatus(Guid Id, bool Active, uint RowVersion);

public sealed class CreatePartyValidator : AbstractValidator<CreateParty>
{
    public CreatePartyValidator() => RuleFor(c => c.Party).NotNull().SetValidator(new PartyInputValidator());
}

public sealed class UpdatePartyValidator : AbstractValidator<UpdateParty>
{
    public UpdatePartyValidator() => RuleFor(c => c.Party).NotNull().SetValidator(new PartyInputValidator());
}

/// <summary>Checks and mappings shared by the party use cases.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class PartyRules(IPartyRepository repository, IChartLookup chart)
{
    public IPartyRepository Repository => repository;

    public async Task<Party> RequireAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        await repository.GetAsync(organizationId, id, cancellationToken) ?? throw new NotFoundException("Party", id);

    public async Task EnsureUniqueCodeAsync(Guid organizationId, string code, Guid? exceptId, CancellationToken cancellationToken)
    {
        if (await repository.CodeExistsAsync(organizationId, code.Trim(), exceptId, cancellationToken))
        {
            throw new ConflictException(PartyErrors.CodeExists, $"The party code '{code.Trim()}' is already used in this company (codes are compared ignoring case).");
        }
    }

    /// <summary>
    /// The control accounts – the defaults and every additional account – must exist, be active, allow postings and have
    /// the right control kind (Receivable for receivable accounts, Payable for payable accounts) – read through
    /// <c>AccountLookup</c>.
    /// </summary>
    public async Task EnsureControlAccountsAsync(Guid organizationId, PartyInput input, CancellationToken cancellationToken)
    {
        var wanted = new List<(Guid Id, string Kind, string Field)>();
        if (PartyTypes.IsCustomer(input.PartyType) && input.ReceivableAccountId is { } receivable)
        {
            wanted.Add((receivable, PartyControlKinds.Receivable, "receivableAccountId"));
            wanted.AddRange((input.ReceivableAccountIds ?? []).Select(id => (id, PartyControlKinds.Receivable, "receivableAccountIds")));
        }

        if (PartyTypes.IsSupplier(input.PartyType) && input.PayableAccountId is { } payable)
        {
            wanted.Add((payable, PartyControlKinds.Payable, "payableAccountId"));
            wanted.AddRange((input.PayableAccountIds ?? []).Select(id => (id, PartyControlKinds.Payable, "payableAccountIds")));
        }

        var facts = await chart.GetAccountsAsync(organizationId, wanted.Select(w => w.Id).Distinct().ToList(), cancellationToken);
        foreach (var (id, kind, field) in wanted)
        {
            if (facts.GetValueOrDefault(id) is not { Found: true, Active: true, IsPostingAllowed: true } account || account.ControlKind != kind)
            {
                throw PartyErrors.Invalid(PartyErrors.ControlAccountInvalid, field, $"The {kind.ToLowerInvariant()} account must be an active, posting-allowed ledger account with control kind {kind}.");
            }
        }
    }

    /// <summary>Applies the address list; type codes must be active address types for parties (400 <c>address.type_unknown</c>).</summary>
    public async Task ApplyAddressesAsync(Party party, IReadOnlyList<AddressInput>? inputs, CancellationToken cancellationToken)
    {
        var list = inputs ?? [];
        var allowed = (await repository.ListAddressTypesAsync(cancellationToken))
            .Where(t => t.Active && t.AppliesToOwner(AddressOwnerKinds.Party)).Select(t => t.Code)
            .Concat(party.Addresses.Select(a => a.AddressTypeCode)).ToHashSet(StringComparer.Ordinal);
        if (list.Select(i => i.AddressTypeCode.Trim().ToUpperInvariant()).FirstOrDefault(code => !allowed.Contains(code)) is { } unknown)
        {
            throw PartyErrors.Invalid("address.type_unknown", "addresses", $"'{unknown}' is not an address type for parties.");
        }

        repository.RemoveAddresses(party.ReplaceAddresses(list.Select(i => new PartyAddressInput(i.AddressTypeCode, i.ToDetails())).ToList()));
    }

    public static AuditEntry Audit(string action, Party party, string summary, IReadOnlyDictionary<string, object?>? previous, IReadOnlyDictionary<string, object?>? current) => new()
    {
        Category = AuditCategories.MasterData,
        Action = action,
        Summary = summary,
        EntityType = "Party",
        EntityId = party.Id.ToString(),
        PreviousValues = previous,
        NewValues = current,
    };

    /// <summary>Audit values of a party (tax id masked, Phase2B_Overview.md §4.7).</summary>
    public static Dictionary<string, object?> Snapshot(Party party) => new()
    {
        ["code"] = party.Code,
        ["name"] = party.Name,
        ["partyType"] = party.PartyType,
        ["category"] = party.Category,
        ["taxId"] = SensitiveValues.Mask(party.TaxId),
        ["email"] = party.Email,
        ["phone"] = party.Phone,
        ["creditDays"] = party.CreditDays,
        ["receivableAccountId"] = party.ReceivableAccountId,
        ["payableAccountId"] = party.PayableAccountId,
        ["receivableAccountIds"] = JoinIds(party.ControlAccountsOf(PartyControlKinds.Receivable)),
        ["payableAccountIds"] = JoinIds(party.ControlAccountsOf(PartyControlKinds.Payable)),
        ["addresses"] = party.Addresses.Count == 0 ? null : JsonSerializer.Serialize(party.Addresses.OrderBy(a => a.AddressTypeCode, StringComparer.Ordinal)
            .Select(a => new { type = a.AddressTypeCode, a.Address.Line1, a.Address.Line2, a.Address.City, a.Address.Region, a.Address.PostalCode, a.Address.CountryCode })),
        ["active"] = party.Active,
    };

    private static string? JoinIds(IReadOnlyList<Guid> ids) => ids.Count == 0 ? null : string.Join(",", ids);
}

public static class CreatePartyHandler
{
    public static async Task<PartyDto> Handle(
        CreateParty command, FinancialEntityGuard guard, PartyRules rules, IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork,
        PartyReader reader, PartyMasterGuard master, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        await using var transaction = await master.BeginEngineWriteAsync(company.Id, cancellationToken);
        var input = command.Party;
        await rules.EnsureUniqueCodeAsync(company.Id, input.Code, null, cancellationToken);
        await rules.EnsureControlAccountsAsync(company.Id, input, cancellationToken);
        var party = Party.Create(company.Id, input.ToDetails());
        await rules.ApplyAddressesAsync(party, input.Addresses, cancellationToken);
        rules.Repository.Add(party);
        await publisher.PublishAsync(new PartyCreatedV1(party.Id, party.Code, party.Name, party.PartyType, party.Category, party.ReceivableAccountId, party.PayableAccountId) { OrganizationId = company.Id });
        await audit.RecordAsync(PartyRules.Audit("accounts.party.created", party, $"Party {party.Code} ({party.PartyType}) created.", null, PartyRules.Snapshot(party)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return await reader.ReadAsync(party, cancellationToken);
    }
}

public static class UpdatePartyHandler
{
    public static async Task<PartyDto> Handle(
        UpdateParty command, FinancialEntityGuard guard, PartyRules rules, IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork,
        PartyReader reader, PartyMasterGuard master, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        await using var transaction = await master.BeginEngineWriteAsync(company.Id, cancellationToken);
        var party = await rules.RequireAsync(company.Id, command.Id, cancellationToken);
        PartyStatus.ExpectVersion(rules.Repository, party, command.RowVersion);
        var input = command.Party;
        if (!string.Equals(input.Code.Trim(), party.Code, StringComparison.Ordinal))
        {
            if (await rules.Repository.IsUsedAsync(party.Id, cancellationToken))
            {
                throw new ConflictException(PartyErrors.CodeLocked, "The party code cannot change once the party is used on a journal.");
            }

            await rules.EnsureUniqueCodeAsync(company.Id, input.Code, party.Id, cancellationToken);
        }

        await rules.EnsureControlAccountsAsync(company.Id, input, cancellationToken);
        var before = PartyRules.Snapshot(party);
        party.Update(input.ToDetails());
        await rules.ApplyAddressesAsync(party, input.Addresses, cancellationToken);
        var (previous, current) = AuditChanges.Diff(before, PartyRules.Snapshot(party));
        if (current is { Count: > 0 })
        {
            await publisher.PublishAsync(new PartyUpdatedV1(party.Id, party.Code, party.Name, current.Keys.ToList()) { OrganizationId = company.Id });
            await audit.RecordAsync(PartyRules.Audit("accounts.party.updated", party, $"Party {party.Code} updated.", previous, current), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);

        return await reader.ReadAsync(party, cancellationToken);
    }
}

public static class SetPartyStatusHandler
{
    public static async Task<PartyDto> Handle(
        SetPartyStatus command, FinancialEntityGuard guard, PartyRules rules, IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork,
        PartyReader reader, PartyMasterGuard master, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        await using var transaction = await master.BeginEngineWriteAsync(company.Id, cancellationToken);
        var party = await rules.RequireAsync(company.Id, command.Id, cancellationToken);
        PartyStatus.ExpectVersion(rules.Repository, party, command.RowVersion);
        if (party.Active == command.Active)
        {
            throw new ConflictException("party.status_unchanged", command.Active ? "The party is already active." : "The party is already inactive.");
        }

        party.SetActive(command.Active);
        await publisher.PublishAsync(new PartyStatusChangedV1(party.Id, party.Active) { OrganizationId = company.Id });
        await audit.RecordAsync(PartyRules.Audit("accounts.party.status-changed", party, $"Party {party.Code} {(party.Active ? "reactivated" : "deactivated")}.",
            new Dictionary<string, object?> { ["active"] = !party.Active }, new Dictionary<string, object?> { ["active"] = party.Active }), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return await reader.ReadAsync(party, cancellationToken);
    }
}

internal static class PartyStatus
{
    public static void ExpectVersion(IPartyRepository repository, Party party, uint rowVersion)
    {
        if (party.RowVersion != rowVersion)
        {
            throw new ConflictException("concurrency_conflict", "The party was changed by someone else. Reload it and try again.");
        }

        repository.ExpectVersion(party, rowVersion);
    }
}
