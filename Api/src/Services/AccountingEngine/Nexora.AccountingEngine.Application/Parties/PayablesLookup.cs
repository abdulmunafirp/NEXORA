using Nexora.AccountingEngine.Application.Banking;
using Nexora.AccountingEngine.Domain.Banking;
using Nexora.AccountingEngine.Domain.Parties;

namespace Nexora.AccountingEngine.Application.Parties;

/// <summary>Open items of a party for an operational payment screen (SupplierPayments.md §1.6); empty unit list = every branch.</summary>
/// <param name="OrganizationId">Company.</param>
/// <param name="PartyId">Party (Engine id = Party service id).</param>
/// <param name="Side"><c>Dr</c> / <c>Cr</c>, or null for both sides.</param>
/// <param name="UnitIds">Branches the caller's user may see.</param>
public sealed record ListPartyOpenItems(Guid OrganizationId, Guid PartyId, string? Side, IReadOnlyList<Guid> UnitIds);

public sealed record PartyOpenItems(bool PartyFound, IReadOnlyList<OpenItem> Items);

/// <summary>Active bank and cash accounts of the company (bank accounts are company-wide).</summary>
public sealed record ListActiveBankAccounts(Guid OrganizationId);

/// <summary>
/// Reads for the Purchasing payment screen through gRPC (C6 Z5): the caller is a service client with
/// <c>accounts.payables.lookup</c>; data scope is off for the call and the caller passes its user's branches.
/// </summary>
public static class PayablesLookupHandler
{
    public static async Task<PartyOpenItems> Handle(ListPartyOpenItems query, IPartyRepository parties, IAllocationRepository allocations, CancellationToken cancellationToken)
    {
        if (!(await parties.GetManyAsync(query.OrganizationId, [query.PartyId], cancellationToken)).ContainsKey(query.PartyId))
        {
            return new PartyOpenItems(false, []);
        }

        var sides = query.Side is { Length: > 0 } side ? [side] : new[] { OpenItemSides.Debit, OpenItemSides.Credit };
        var units = query.UnitIds.ToHashSet();
        var items = new List<OpenItem>();
        foreach (var s in sides)
        {
            items.AddRange((await allocations.OpenItemsOnSideAsync(query.OrganizationId, query.PartyId, null, s, cancellationToken))
                .Where(i => units.Count == 0 || units.Contains(i.OrganizationUnitId)));
        }

        return new PartyOpenItems(true, items.OrderBy(i => i.DueDate).ThenBy(i => i.DocumentDate).ThenBy(i => i.JournalNumber).ToList());
    }

    public static async Task<IReadOnlyList<BankAccount>> Handle(ListActiveBankAccounts query, IBankAccountRepository banks, CancellationToken cancellationToken) =>
        (await banks.ListAsync(query.OrganizationId, cancellationToken)).Where(a => a.Active).OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
}
