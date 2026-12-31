using FluentValidation;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Party.Application.Organizations;
using Nexora.Party.Application.Parties;
using Nexora.Party.Domain.Kyc;
using PartyEntity = Nexora.Party.Domain.Parties.Party;

namespace Nexora.Party.Application.Kyc;

/// <summary>Records (or replaces) the KYC document of one type for a party (PartyMaster.md §1.5).</summary>
public sealed record AddPartyKyc(Guid PartyId, Guid KycTypeId, string Number, Guid? DocumentId);

public sealed record VerifyPartyKyc(Guid PartyId, Guid KycId);

public sealed record ListPartyKyc(Guid PartyId);

/// <summary>The stored number of a KYC record (the full number, or the last 4 for Aadhaar); audited <c>Security</c>.</summary>
public sealed record RevealPartyKycNumber(Guid PartyId, Guid KycId);

public sealed record GetPartyKycStatus(Guid PartyId);

public sealed record PartyKycDto(Guid Id, Guid KycTypeId, string TypeCode, string TypeName, string NumberMasked, Guid? DocumentId, string? VerifiedBy, DateTimeOffset? VerifiedAt,
    bool Active, string? CreatedBy, DateTimeOffset CreatedAt);

public sealed record PartyKycNumberDto(Guid Id, string Number, bool IsFullNumber);

public sealed record PartyKycStatusDto(Guid PartyId, bool HasVerifiedId, IReadOnlyList<string> Types);

public sealed class AddPartyKycValidator : AbstractValidator<AddPartyKyc>
{
    public AddPartyKycValidator()
    {
        RuleFor(c => c.KycTypeId).NotEmpty().WithErrorCode(PartyErrors.KycTypeUnknown).WithMessage("Choose the KYC document type.");
        RuleFor(c => c.Number).NotEmpty().MaximumLength(PartyKyc.NumberMaxLength).WithErrorCode(PartyErrors.KycNumberInvalid);
    }
}

/// <summary>Loads a party for a KYC use case (visibility, view permission of its type).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class KycAccess(CompanyGuard guard, PartyRules rules, IPermissionGuard permissions)
{
    public async Task<PartyEntity> PartyAsync(Guid partyId, string permission, bool forChange, CancellationToken cancellationToken)
    {
        await permissions.EnsureAsync(permission, cancellationToken);
        var company = forChange ? await guard.RequireActiveCompanyAsync(cancellationToken) : await guard.RequireCompanyAsync(cancellationToken);
        var party = await rules.RequireVisibleAsync(company.Id, partyId, cancellationToken);
        await rules.EnsureAsync("view", cancellationToken, party.PartyType);
        if (forChange)
        {
            await rules.EnsureOwnedAsync(company.Id, cancellationToken);
        }

        return party;
    }

    public static AuditEntry Audit(string action, PartyEntity party, string summary, IReadOnlyDictionary<string, object?>? values, string category = AuditCategories.MasterData) =>
        PartyRules.Audit(action, party, summary, null, values, category);
}

public static class AddPartyKycHandler
{
    public static async Task<PartyKycDto> Handle(AddPartyKyc command, KycAccess access, IKycRepository repository, IAuditPublisher audit, IUnitOfWork unitOfWork,
        CancellationToken cancellationToken)
    {
        var party = await access.PartyAsync(command.PartyId, PartyPermissions.KycEdit, true, cancellationToken);
        if (party.IsWalkIn)
        {
            throw PartyErrors.Invalid(PartyErrors.WalkInRule, "partyId", "A walk-in customer has no KYC; record the sale against a named customer.");
        }

        var type = await repository.GetTypeAsync(command.KycTypeId, cancellationToken);
        if (type is not { Active: true })
        {
            throw PartyErrors.Invalid(PartyErrors.KycTypeUnknown, "kycTypeId", "The KYC document type is unknown or inactive.");
        }

        var number = new string(command.Number.Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();
        if (!type.Accepts(number))
        {
            throw PartyErrors.Invalid(PartyErrors.KycNumberInvalid, "number", $"The number does not match the {type.Name} format.");
        }

        var records = await repository.ListAsync(party.Id, true, cancellationToken);
        var replaced = records.Where(r => r.Active && r.KycTypeId == type.Id).ToList();
        foreach (var old in replaced)
        {
            old.Retire();
        }

        var kyc = PartyKyc.Create(party.Id, type, number, command.DocumentId);
        repository.Add(kyc);
        await audit.RecordAsync(KycAccess.Audit(replaced.Count > 0 ? "parties.kyc.replaced" : "parties.kyc.added", party,
            $"{type.Name} recorded for party {party.Code}.", new Dictionary<string, object?> { ["type"] = type.Code, ["number"] = SensitiveValues.Mask(kyc.Number) }), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return KycReader.ToDto(kyc, type);
    }
}

public static class VerifyPartyKycHandler
{
    public static async Task<PartyKycDto> Handle(VerifyPartyKyc command, KycAccess access, IKycRepository repository, IPartySettings settings, ICurrentUser user,
        TimeProvider time, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var party = await access.PartyAsync(command.PartyId, PartyPermissions.KycEdit, true, cancellationToken);
        var kyc = (await repository.ListAsync(party.Id, true, cancellationToken)).FirstOrDefault(k => k.Id == command.KycId)
            ?? throw new NotFoundException("KYC record", command.KycId);
        var userId = user.UserId ?? throw new ForbiddenAccessException("No signed-in user.");
        if ((await settings.GetAsync(party.OrganizationId, cancellationToken)).KycIndependent && string.Equals(kyc.CreatedBy, userId, StringComparison.Ordinal))
        {
            throw PartyErrors.Invalid(PartyErrors.KycVerifierSame, "kycId", "Another user must verify this KYC record (independent verification is required).");
        }

        kyc.Verify(userId, time.GetUtcNow());
        var type = await repository.GetTypeAsync(kyc.KycTypeId, cancellationToken);
        await audit.RecordAsync(KycAccess.Audit("parties.kyc.verified", party, $"{type?.Name ?? "KYC"} of party {party.Code} verified.",
            new Dictionary<string, object?> { ["type"] = type?.Code }), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return KycReader.ToDto(kyc, type!);
    }
}

public static class ListPartyKycHandler
{
    public static async Task<IReadOnlyList<PartyKycDto>> Handle(ListPartyKyc query, KycAccess access, IKycRepository repository, CancellationToken cancellationToken)
    {
        var party = await access.PartyAsync(query.PartyId, PartyPermissions.KycView, false, cancellationToken);
        var types = (await repository.ListTypesAsync(cancellationToken)).ToDictionary(t => t.Id);
        return (await repository.ListAsync(party.Id, false, cancellationToken)).Select(k => KycReader.ToDto(k, types[k.KycTypeId])).ToList();
    }
}

public static class RevealPartyKycNumberHandler
{
    public static async Task<PartyKycNumberDto> Handle(RevealPartyKycNumber query, KycAccess access, IKycRepository repository, IAuditPublisher audit, IUnitOfWork unitOfWork,
        CancellationToken cancellationToken)
    {
        var party = await access.PartyAsync(query.PartyId, PartyPermissions.KycEdit, false, cancellationToken);
        var kyc = (await repository.ListAsync(party.Id, false, cancellationToken)).FirstOrDefault(k => k.Id == query.KycId)
            ?? throw new NotFoundException("KYC record", query.KycId);
        var type = await repository.GetTypeAsync(kyc.KycTypeId, cancellationToken);
        await audit.RecordAsync(KycAccess.Audit("parties.kyc.revealed", party, $"{type?.Name ?? "KYC"} number of party {party.Code} revealed.",
            new Dictionary<string, object?> { ["type"] = type?.Code }, AuditCategories.Security), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new PartyKycNumberDto(kyc.Id, kyc.Number, type?.StoreFullNumber ?? true);
    }
}

public static class GetPartyKycStatusHandler
{
    public static async Task<PartyKycStatusDto> Handle(GetPartyKycStatus query, KycAccess access, IKycRepository repository, CancellationToken cancellationToken)
    {
        var party = await access.PartyAsync(query.PartyId, PartyPermissions.KycView, false, cancellationToken);
        var types = (await repository.ListTypesAsync(cancellationToken)).ToDictionary(t => t.Id, t => t.Code);
        var active = (await repository.ListAsync(party.Id, false, cancellationToken)).Where(k => k.Active).ToList();
        return new PartyKycStatusDto(party.Id, active.Any(k => k.IsVerified), active.Select(k => types[k.KycTypeId]).Distinct().OrderBy(c => c, StringComparer.Ordinal).ToList());
    }
}

internal static class KycReader
{
    public static PartyKycDto ToDto(PartyKyc k, KycDocumentType type) =>
        new(k.Id, k.KycTypeId, type.Code, type.Name, type.StoreFullNumber ? SensitiveValues.Mask(k.Number) ?? string.Empty : $"••••{k.Number}", k.DocumentId, k.VerifiedBy, k.VerifiedAt, k.Active, k.CreatedBy, k.CreatedAt);
}
