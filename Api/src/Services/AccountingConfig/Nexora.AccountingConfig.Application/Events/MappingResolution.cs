using Nexora.AccountingConfig.Application.Chart;
using Nexora.AccountingConfig.Domain.Events;

namespace Nexora.AccountingConfig.Application.Events;

/// <summary>
/// Deterministic resolution of an event (AccountingEventMapping.md §1.3, P2B-Q8): for each component with a non-zero
/// amount and each side it needs, the active rule whose conditions all match with the highest specificity. Every
/// required side must resolve and Σ Dr = Σ Cr; fixed accounts come with their facts so the Engine needs no second call.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class EventResolver(IEventMappingRepository repository, IChartRepository chart)
{
    public async Task<ResolutionResult> ResolveAsync(Guid organizationId, string eventCode, IReadOnlyDictionary<string, decimal> amounts, EventDimensions dimensions, CancellationToken cancellationToken)
    {
        if (await repository.GetActiveDefinitionAsync(eventCode, cancellationToken) is not { } definition)
        {
            return new ResolutionResult(false, 0, [], [], MappingErrors.EventUnknown, $"The accounting event '{eventCode}' is not in the catalogue.");
        }

        var rules = (await repository.ListMappingsAsync(organizationId, eventCode, cancellationToken)).Where(r => r.Active).ToList();
        var picks = Pick(definition, rules, amounts, dimensions, out var unresolved);
        var accounts = (await chart.GetAccountsAsync(organizationId, picks.Where(p => p.Rule.LedgerAccountId is not null).Select(p => p.Rule.LedgerAccountId!.Value).Distinct().ToList(), cancellationToken))
            .ToDictionary(a => a.Id);
        var lines = picks.Select(p => Line(p.Component, p.Side, p.Amount, p.Rule, p.Rule.LedgerAccountId is { } id ? accounts.GetValueOrDefault(id) : null)).ToList();
        return new ResolutionResult(true, definition.Version, lines, unresolved, Problem(lines, unresolved), Message(lines, unresolved));
    }

    /// <summary>The most specific matching rule per component side; sides without one are reported.</summary>
    private static List<(string Component, string Side, decimal Amount, AccountingEventMapping Rule)> Pick(
        AccountingEventDefinition definition, List<AccountingEventMapping> rules, IReadOnlyDictionary<string, decimal> amounts, EventDimensions dimensions, out List<UnresolvedSide> unresolved)
    {
        var picks = new List<(string, string, decimal, AccountingEventMapping)>();
        unresolved = [];
        foreach (var component in definition.Components.Where(c => amounts.GetValueOrDefault(c.Code) != 0))
        {
            foreach (var side in component.Sides)
            {
                var rule = rules.Where(r => r.Component == component.Code && r.Side == side && r.Matches(dimensions.BranchId, dimensions.PartyCategory, dimensions.PaymentMethod))
                    .OrderByDescending(r => r.Specificity).FirstOrDefault();
                if (rule is null)
                {
                    unresolved.Add(new UnresolvedSide(component.Code, side));
                }
                else
                {
                    picks.Add((component.Code, side, amounts[component.Code], rule));
                }
            }
        }

        return picks;
    }

    private static ResolvedLine Line(string component, string side, decimal amount, AccountingEventMapping rule, Domain.Chart.LedgerAccount? account) =>
        new(component, side, amount, rule.AccountSource, rule.LedgerAccountId, rule.AccountRole, rule.Id, account?.Code, account?.Name,
            account?.Active ?? false, account?.IsPostingAllowed ?? false, account?.ControlKind);

    private static string? Problem(IReadOnlyList<ResolvedLine> lines, IReadOnlyList<UnresolvedSide> unresolved) =>
        unresolved.Count > 0 ? MappingErrors.Missing : Balance(lines) != 0 ? MappingErrors.Unbalanced : null;

    private static string? Message(IReadOnlyList<ResolvedLine> lines, IReadOnlyList<UnresolvedSide> unresolved) =>
        unresolved.Count > 0
            ? $"No mapping for {string.Join(", ", unresolved.Select(u => $"{u.Component} {u.Side}"))}."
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
