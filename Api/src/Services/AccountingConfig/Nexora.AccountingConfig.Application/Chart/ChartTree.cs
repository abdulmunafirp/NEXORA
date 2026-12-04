using Nexora.AccountingConfig.Application.Organizations;
using Nexora.AccountingConfig.Domain.Chart;

namespace Nexora.AccountingConfig.Application.Chart;

public static class GetChartTreeHandler
{
    public static async Task<ChartTreeDto> Handle(GetChartTree query, FinancialEntityGuard guard, IChartRepository repository, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var types = await repository.ListAccountTypesAsync(cancellationToken);
        var groups = (await repository.ListGroupsAsync(company.Id, cancellationToken)).Where(g => query.IncludeInactive || g.Active).ToList();
        var accounts = (await repository.ListAccountsAsync(company.Id, cancellationToken)).Where(a => query.IncludeInactive || a.Active).ToList();
        var nodes = ChartTreeBuilder.Build(types, groups, accounts);
        var isEmpty = !await repository.HasAnyNodeAsync(company.Id, cancellationToken);
        return new ChartTreeDto(company.Id, isEmpty, groups.Count, accounts.Count, nodes);
    }
}

/// <summary>Builds the tree: the five types (fixed top nodes), root groups below their type, children by parent, accounts as leaves.</summary>
public static class ChartTreeBuilder
{
    public static IReadOnlyList<ChartTreeNodeDto> Build(IReadOnlyList<AccountType> types, IReadOnlyList<AccountGroup> groups, IReadOnlyList<LedgerAccount> accounts)
    {
        var childGroups = groups.ToLookup(g => g.ParentId);
        var groupAccounts = accounts.ToLookup(a => a.GroupId);
        return types.OrderBy(t => t.SortOrder)
            .Select(t => new ChartTreeNodeDto(ChartNodeKinds.Type, $"type:{t.Code}", null, t.Code, t.Name, t.Code, true, null, null, t.NormalBalance, null,
                Groups(childGroups[null].Where(g => g.AccountTypeCode == t.Code), childGroups, groupAccounts)))
            .ToList();
    }

    private static List<ChartTreeNodeDto> Groups(IEnumerable<AccountGroup> level, ILookup<Guid?, AccountGroup> childGroups, ILookup<Guid, LedgerAccount> groupAccounts) =>
        level.OrderBy(g => g.SortOrder).ThenBy(g => g.Code, StringComparer.OrdinalIgnoreCase)
            .Select(g => new ChartTreeNodeDto(ChartNodeKinds.Group, $"group:{g.Id}", g.Id, g.Code, g.Name, g.AccountTypeCode, g.Active, null, null, null, null,
                [.. Groups(childGroups[g.Id], childGroups, groupAccounts), .. Accounts(groupAccounts[g.Id])]))
            .ToList();

    private static IEnumerable<ChartTreeNodeDto> Accounts(IEnumerable<LedgerAccount> accounts) =>
        accounts.OrderBy(a => a.SortOrder).ThenBy(a => a.Code, StringComparer.OrdinalIgnoreCase)
            .Select(a => new ChartTreeNodeDto(ChartNodeKinds.Account, $"account:{a.Id}", a.Id, a.Code, a.Name, a.AccountTypeCode, a.Active,
                a.IsPostingAllowed, a.ControlKind, a.NormalBalance, a.IsContra, []));
}
