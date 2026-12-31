using Nexora.AccountingConfig.Application.Chart;
using Nexora.AccountingConfig.Domain.Events;

namespace Nexora.AccountingConfig.Application.Events;

/// <summary>
/// Deterministic resolution of an event (AccountingEventMapping.md §1.3, P2B-Q8): for each component amount that is not zero
/// (per item category when the event gives one, W2) and each side the component needs, the active rule whose conditions all match
/// with the highest specificity. Every required side must resolve and Σ Dr = Σ Cr; fixed accounts come with their facts so the
/// Engine needs no second call.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class EventResolver(IEventMappingRepository repository, IChartRepository chart)
{
    public async Task<ResolutionResult> ResolveAsync(Guid organizationId, string eventCode, IReadOnlyList<EventAmountLine> amounts, EventDimensions dimensions, CancellationToken cancellationToken)
    {
        if (await repository.GetActiveDefinitionAsync(eventCode, cancellationToken) is not { } definition)
        {
            return new ResolutionResult(false, 0, [], [], MappingErrors.EventUnknown, $"The accounting event '{eventCode}' is not in the catalogue.");
        }

        var rules = (await repository.ListMappingsAsync(organizationId, eventCode, cancellationToken)).Where(r => r.Active).ToList();
        var picks = Pick(definition, rules, amounts, dimensions, out var unresolved);
        var accounts = (await chart.GetAccountsAsync(organizationId, picks.Where(p => p.Rule.LedgerAccountId is not null).Select(p => p.Rule.LedgerAccountId!.Value).Distinct().ToList(), cancellationToken))
            .ToDictionary(a => a.Id);
        var lines = picks.Select(p => Line(p.Component, p.Side, p.Amount, p.ItemCategory, p.Rule, p.Rule.LedgerAccountId is { } id ? accounts.GetValueOrDefault(id) : null)).ToList();
        return new ResolutionResult(true, definition.Version, lines, unresolved, Problem(lines, unresolved), Message(lines, unresolved));
    }

    /// <summary>Amounts without a category (the shape of events before W2).</summary>
    public static IReadOnlyList<EventAmountLine> Uncategorised(IReadOnlyDictionary<string, decimal> components) =>
        components.Select(c => new EventAmountLine(c.Key, c.Value)).ToList();

    /// <summary>The most specific matching rule per component (and item category) side; sides without one are reported.</summary>
    private static List<(string Component, string Side, decimal Amount, string? ItemCategory, AccountingEventMapping Rule)> Pick(
        AccountingEventDefinition definition, List<AccountingEventMapping> rules, IReadOnlyList<EventAmountLine> amounts, EventDimensions dimensions, out List<UnresolvedSide> unresolved)
    {
        var picks = new List<(string, string, decimal, string?, AccountingEventMapping)>();
        unresolved = [];
        var groups = amounts
            .GroupBy(a => (a.Component, Category: Category(a.ItemCategory)?.ToUpperInvariant()))
            .Select(g => (g.Key.Component, ItemCategory: Category(g.First().ItemCategory), Amount: g.Sum(a => a.Amount)))
            .Where(g => g.Amount != 0)
            .ToList();
        foreach (var component in definition.Components)
        {
            foreach (var amount in groups.Where(g => g.Component == component.Code).OrderBy(g => g.ItemCategory, StringComparer.OrdinalIgnoreCase))
            {
                foreach (var side in component.Sides)
                {
                    var rule = rules.Where(r => r.Component == component.Code && r.Side == side && r.Matches(dimensions.BranchId, dimensions.PartyCategory, dimensions.PaymentMethod, amount.ItemCategory))
                        .OrderByDescending(r => r.Specificity).FirstOrDefault();
                    if (rule is null)
                    {
                        unresolved.Add(new UnresolvedSide(component.Code, side, amount.ItemCategory));
                    }
                    else
                    {
                        picks.Add((component.Code, side, amount.Amount, amount.ItemCategory, rule));
                    }
                }
            }
        }

        return picks;
    }

    private static string? Category(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static ResolvedLine Line(string component, string side, decimal amount, string? itemCategory, AccountingEventMapping rule, Domain.Chart.LedgerAccount? account) =>
        new(component, side, amount, rule.AccountSource, rule.LedgerAccountId, rule.AccountRole, rule.Id, account?.Code, account?.Name,
            account?.Active ?? false, account?.IsPostingAllowed ?? false, account?.ControlKind, itemCategory);
    private static string? Problem(IReadOnlyList<ResolvedLine> lines, IReadOnlyList<UnresolvedSide> unresolved) =>
        unresolved.Count > 0 ? MappingErrors.Missing : Balance(lines) != 0 ? MappingErrors.Unbalanced : null;

    private static string? Message(IReadOnlyList<ResolvedLine> lines, IReadOnlyList<UnresolvedSide> unresolved) =>
        unresolved.Count > 0
            ? $"No mapping for {string.Join(", ", unresolved.Select(u => u.ItemCategory is null ? $"{u.Component} {u.Side}" : $"{u.Component} {u.Side} ({u.ItemCategory})"))}."
            : Balance(lines) is var difference && difference != 0 ? $"The resolved lines do not balance (difference {difference}); check the event amounts." : null;

    private static decimal Balance(IReadOnlyList<ResolvedLine> lines) =>
        lines.Where(l => l.Side == MappingSides.Debit).Sum(l => l.Amount) - lines.Where(l => l.Side == MappingSides.Credit).Sum(l => l.Amount);

    /// <summary>Required component sides without an active company-wide rule (no conditions).</summary>
    public static IReadOnlyList<string> Gaps(AccountingEventDefinition definition, IReadOnlyList<AccountingEventMapping> rules) =>
        definition.Components.Where(c => c.Required)
            .SelectMany(c => c.Sides.Select(s => (c.Code, Side: s)))
            .Where(x => !rules.Any(r => r.Active && r.Specificity == 0 && r.Component == x.Code && r.Side == x.Side))
            .Select(x => $"{x.Code} {x.Side}")
            .ToList();
}
