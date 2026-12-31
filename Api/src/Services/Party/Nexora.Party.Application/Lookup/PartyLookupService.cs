using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.Party.Domain.Parties;
using PartyEntity = Nexora.Party.Domain.Parties.Party;

namespace Nexora.Party.Application.Lookup;

/// <summary>
/// Who asks a lookup: a service client (no branch filter, GSTIN included) or a user (view permission of the party's type,
/// branch restriction of the data scope, GSTIN only with <c>parties.taxid.reveal</c>).
/// </summary>
public sealed record LookupCaller(bool IsService, bool CanViewCustomers, bool CanViewSuppliers, bool CanRevealTaxId, IReadOnlyList<Guid>? VisibleUnitIds);

/// <summary>A party as answered by <c>PartyLookup</c> (PartyMaster.md §1.9).</summary>
public sealed record PartyLookupItem(PartyEntity Party, string? Gstin, bool HasVerifiedKyc);

/// <summary>Reads behind the <c>PartyLookup</c> gRPC contract (no writes, no audit).</summary>
public sealed class PartyLookupService(IPartyRepository repository)
{
    public const int MaxIds = 500;

    public async Task<IReadOnlyList<PartyLookupItem>> GetManyAsync(Guid organizationId, IReadOnlyCollection<Guid> ids, LookupCaller caller, CancellationToken cancellationToken)
    {
        var parties = (await repository.GetManyAsync(organizationId, ids.Take(MaxIds).ToList(), cancellationToken)).Where(p => Visible(p, caller)).ToList();
        return await ItemsAsync(parties, caller, cancellationToken);
    }

    public async Task<IReadOnlyList<PartyLookupItem>> SearchAsync(Guid organizationId, string? text, string? kind, string? supplierType, Guid? unitId, bool includeInactive,
        int take, LookupCaller caller, CancellationToken cancellationToken)
    {
        var side = kind;
        if (!caller.IsService)
        {
            if (side is null && caller.CanViewCustomers != caller.CanViewSuppliers)
            {
                side = caller.CanViewCustomers ? PartyTypes.Customer : PartyTypes.Supplier;
            }
            else if ((side == PartyTypes.Customer && !caller.CanViewCustomers) || (side == PartyTypes.Supplier && !caller.CanViewSuppliers))
            {
                return [];
            }
        }

        var parties = await repository.LookupAsync(organizationId, text, side, supplierType, unitId, includeInactive, Math.Clamp(take, 1, 100), caller.VisibleUnitIds, cancellationToken);
        return await ItemsAsync(parties.Where(p => Visible(p, caller)).ToList(), caller, cancellationToken);
    }

    private async Task<IReadOnlyList<PartyLookupItem>> ItemsAsync(IReadOnlyList<PartyEntity> parties, LookupCaller caller, CancellationToken cancellationToken)
    {
        var verified = await repository.WithVerifiedKycAsync(parties.Select(p => p.Id).ToList(), cancellationToken);
        return parties.Select(p => new PartyLookupItem(p, caller.IsService || caller.CanRevealTaxId ? p.Gstin : null, verified.Contains(p.Id))).ToList();
    }

    /// <summary>A user sees a party when one of its sides is viewable and the branch restriction allows it.</summary>
    private static bool Visible(PartyEntity party, LookupCaller caller) =>
        caller.IsService
        || (((PartyTypes.IsCustomer(party.PartyType) && caller.CanViewCustomers) || (PartyTypes.IsSupplier(party.PartyType) && caller.CanViewSuppliers))
            && (caller.VisibleUnitIds is not { } units || party.VisibleTo(units)));
}
