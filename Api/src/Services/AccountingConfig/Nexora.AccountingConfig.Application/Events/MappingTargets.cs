using FluentValidation;
using Nexora.AccountingConfig.Application.Chart;
using Nexora.AccountingConfig.Domain.Events;
using Nexora.BuildingBlocks.Application.Abstractions;

namespace Nexora.AccountingConfig.Application.Events;

/// <summary>One mapping slot: an event's component on one side.</summary>
public sealed record MappingSlotKey(string EventCode, string Component, string Side);

/// <summary>
/// Phase 4 C11b (E-C11-2 b, O15): the distinct fixed ledger accounts of the organisation's rules – active and inactive, every
/// condition – for each slot. The Reporting reconciliation reads its stock, metal payable and accrual accounts here
/// (gRPC <c>MappingResolver.ListTargets</c>, service token <c>accounts.event.resolve</c>).
/// </summary>
public sealed record ListMappingTargets(Guid OrganizationId, IReadOnlyList<MappingSlotKey> Slots);

/// <summary>A fixed account of a slot; <c>Active</c> when at least one active rule of the slot targets it.</summary>
public sealed record MappingTarget(Guid LedgerAccountId, string? AccountCode, bool Active);

public sealed record MappingSlotTargets(MappingSlotKey Slot, IReadOnlyList<MappingTarget> Accounts);

public sealed class ListMappingTargetsValidator : AbstractValidator<ListMappingTargets>
{
    /// <summary>The largest slot list one call accepts.</summary>
    public const int MaxSlots = 200;

    public ListMappingTargetsValidator()
    {
        RuleFor(q => q.OrganizationId).NotEmpty();
        RuleFor(q => q.Slots).NotEmpty().Must(s => s.Count <= MaxSlots && s.Distinct().Count() == s.Count).WithMessage($"Give 1 to {MaxSlots} different slots.");
        RuleForEach(q => q.Slots).ChildRules(slot =>
        {
            slot.RuleFor(s => s.EventCode).NotEmpty().MaximumLength(AccountingEventDefinition.CodeMaxLength);
            slot.RuleFor(s => s.Component).NotEmpty().MaximumLength(40);
            slot.RuleFor(s => s.Side).Must(s => MappingSides.All.Contains(s)).WithErrorCode(MappingErrors.SideInvalid).WithMessage("Side must be Dr or Cr.");
        });
    }
}

public static class ListMappingTargetsHandler
{
    public static async Task<IReadOnlyList<MappingSlotTargets>> Handle(
        ListMappingTargets query, ICurrentUser currentUser, IEventMappingRepository repository, IChartRepository chart, CancellationToken cancellationToken)
    {
        LookupScope.EnsureCallerOrganization(currentUser, query.OrganizationId);
        var rules = (await repository.ListMappingsAsync(query.OrganizationId, null, cancellationToken))
            .Where(r => r.AccountSource == AccountSources.Fixed && r.LedgerAccountId is not null)
            .ToList();
        var bySlot = query.Slots.ToDictionary(s => s, s => rules.Where(r => Matches(r, s)).ToList());
        var accountIds = bySlot.Values.SelectMany(r => r).Select(r => r.LedgerAccountId!.Value).Distinct().ToList();
        var codes = (await chart.GetAccountsAsync(query.OrganizationId, accountIds, cancellationToken)).ToDictionary(a => a.Id, a => a.Code);
        return query.Slots.Select(slot => new MappingSlotTargets(slot, bySlot[slot]
                .GroupBy(r => r.LedgerAccountId!.Value)
                .Select(g => new MappingTarget(g.Key, codes.GetValueOrDefault(g.Key), g.Any(r => r.Active)))
                .OrderBy(t => t.AccountCode, StringComparer.Ordinal)
                .ToList()))
            .ToList();
    }

    private static bool Matches(AccountingEventMapping rule, MappingSlotKey slot) =>
        string.Equals(rule.EventCode, slot.EventCode, StringComparison.Ordinal)
        && string.Equals(rule.Component, slot.Component, StringComparison.Ordinal)
        && string.Equals(rule.Side, slot.Side, StringComparison.Ordinal);
}
