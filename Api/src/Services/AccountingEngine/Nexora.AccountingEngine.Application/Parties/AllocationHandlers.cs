using Microsoft.Extensions.Options;
using Nexora.AccountingEngine.Application.Organizations;
using Nexora.AccountingEngine.Application.Posting;
using Nexora.AccountingEngine.Domain.Parties;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;

namespace Nexora.AccountingEngine.Application.Parties;

/// <summary>Applies manual allocations in one transaction with the open items locked (ReceivablesPayables.md §1.4 step 2).</summary>
public static class CreateAllocationsHandler
{
    public static async Task<IReadOnlyList<AllocationDto>> Handle(
        CreateAllocations command, FinancialEntityGuard guard, AllocationRules rules, IPartyRepository parties, IOptions<AllocationOptions> options, IAuditPublisher audit, IUnitOfWork unitOfWork,
        CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        if (command.Items.Count > options.Value.MaxPerRequest)
        {
            throw AllocationRules.Invalid("allocation.too_many", "items", $"At most {options.Value.MaxPerRequest} allocations per request.");
        }

        var party = (await parties.GetManyAsync(company.Id, [command.PartyId], cancellationToken)).GetValueOrDefault(command.PartyId) ?? throw new NotFoundException("Party", command.PartyId);
        await using var transaction = await rules.Repository.BeginAsync(cancellationToken);
        var items = await rules.LockAsync(company.Id, command.Items.SelectMany(i => new[] { i.DebitOpenItemId, i.CreditOpenItemId }).ToList(), cancellationToken);
        var allocations = rules.Apply(party.Id, command.Items, items, AllocationSources.Manual, null);
        foreach (var allocation in allocations)
        {
            rules.Repository.Add(allocation);
        }

        await audit.RecordAsync(AllocationRules.Audit("accounts.allocation.created", "Party", party.Id, $"{allocations.Count} allocation(s) for {party.Code} ({allocations.Sum(a => a.Amount)}).", AllocationRules.Pairs(allocations)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return await rules.ToDtosAsync(company.Id, allocations, cancellationToken);
    }
}

/// <summary>Reverses an allocation: both open amounts restored, the row kept with the reason (step 3).</summary>
public static class ReverseAllocationHandler
{
    public static async Task<AllocationDto> Handle(
        ReverseAllocation command, FinancialEntityGuard guard, AllocationRules rules, ICurrentUser currentUser, IAuditPublisher audit, IUnitOfWork unitOfWork, TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var allocation = await rules.Repository.GetAsync(company.Id, command.Id, cancellationToken) ?? throw new NotFoundException("Allocation", command.Id);
        if (allocation.IsReversed)
        {
            throw new ConflictException(AllocationErrors.AlreadyReversed, "The allocation is already reversed.");
        }

        await using var transaction = await rules.Repository.BeginAsync(cancellationToken);
        var items = await rules.LockAsync(company.Id, [allocation.DebitOpenItemId, allocation.CreditOpenItemId], cancellationToken);
        if (items.Values.Any(i => i.IsReversed))
        {
            throw new ConflictException(AllocationErrors.ItemReversed, "An open item of this allocation was reversed.");
        }

        allocation.Reverse(items[allocation.DebitOpenItemId], items[allocation.CreditOpenItemId], currentUser.UserId ?? "unknown", timeProvider.GetUtcNow(), command.Reason);
        await audit.RecordAsync(AllocationRules.Audit("accounts.allocation.reversed", "Allocation", allocation.Id, $"Allocation of {allocation.Amount} reversed: {allocation.ReverseReason}",
            new Dictionary<string, object?> { ["amount"] = allocation.Amount, ["reason"] = allocation.ReverseReason, ["debitOpenItemId"] = allocation.DebitOpenItemId, ["creditOpenItemId"] = allocation.CreditOpenItemId }), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (await rules.ToDtosAsync(company.Id, [allocation], cancellationToken))[0];
    }
}

/// <summary>Suggested pairs for one open item, oldest due first (step 1).</summary>
public static class SuggestAllocationsHandler
{
    public static async Task<AllocationSuggestionDto> Handle(SuggestAllocations query, FinancialEntityGuard guard, AllocationRules rules, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var item = (await rules.Repository.GetOpenItemsAsync(company.Id, [query.OpenItemId], cancellationToken)).FirstOrDefault(i => i.PartyId == query.PartyId)
            ?? throw new NotFoundException("Open item", query.OpenItemId);
        return await rules.SuggestAsync(item, cancellationToken);
    }
}

/// <summary>Allocations of a party or one open item, newest first (reversed ones included).</summary>
public static class ListAllocationsHandler
{
    public static async Task<IReadOnlyList<AllocationDto>> Handle(ListAllocations query, FinancialEntityGuard guard, AllocationRules rules, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var list = await rules.Repository.ListAsync(company.Id, query.PartyId, query.OpenItemId, cancellationToken);
        return await rules.ToDtosAsync(company.Id, list.OrderByDescending(a => a.CreatedAt).ToList(), cancellationToken);
    }
}

/// <summary>Open items a Receipt (customer debits) or Payment (supplier credits) voucher may settle, with the auto-suggest setting.</summary>
public sealed record GetVoucherOpenItems(Guid PartyId, string VoucherType);

public static class GetVoucherOpenItemsHandler
{
    public static async Task<VoucherOpenItemsDto> Handle(GetVoucherOpenItems query, FinancialEntityGuard guard, AllocationRules rules, IPartyRepository parties, IPostingSettings settings, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var party = (await parties.GetManyAsync(company.Id, [query.PartyId], cancellationToken)).GetValueOrDefault(query.PartyId) ?? throw new NotFoundException("Party", query.PartyId);
        var side = query.VoucherType == Domain.Journals.JournalTypes.Payment ? OpenItemSides.Credit : OpenItemSides.Debit;
        var items = await rules.Repository.OpenItemsOnSideAsync(company.Id, party.Id, null, side, cancellationToken);
        var config = await settings.GetAsync(company.Id, cancellationToken);
        return new VoucherOpenItemsDto(config.AutoSuggestAllocations, items.Select(i => new OpenItemDto(i.Id, i.PartyId, party.Code, party.Name, i.LedgerAccountId, i.OrganizationUnitId, i.JournalId,
            i.JournalNumber, i.Kind, i.Side, i.DocumentRef, i.DocumentDate, i.DueDate, i.OriginalAmount, i.OpenAmount, i.Status, i.RowVersion)).ToList());
    }
}
