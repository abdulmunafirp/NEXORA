using FluentValidation;
using Nexora.AccountingConfig.Domain.Chart;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;

namespace Nexora.AccountingConfig.Application.Chart;

/// <summary>Facts of up to <see cref="MaxIds"/> accounts for gRPC <c>AccountLookup.GetAccounts</c> (Engine journal validation).</summary>
public sealed record LookupAccounts(Guid OrganizationId, IReadOnlyList<Guid> AccountIds)
{
    public const int MaxIds = 1000;
}

/// <summary>The whole chart of a company for gRPC <c>AccountLookup.GetChart</c>.</summary>
public sealed record LookupChart(Guid OrganizationId);

/// <summary>Facts of one requested account; <c>Found</c> is false for an id the company does not have.</summary>
public sealed record AccountFactsDto(Guid Id, bool Found, string Code, string Name, bool Active, bool IsPostingAllowed, string AccountTypeCode, string NormalBalance, string? ControlKind, string CurrencyCode, bool IsOpeningDifference = false, bool IsRetainedEarnings = false);

/// <summary>A company's chart; <paramref name="Classifications"/> is the seeded reference list (Phase 3, for the Reporting service).</summary>
public sealed record ChartSnapshotDto(IReadOnlyList<AccountGroup> Groups, IReadOnlyList<LedgerAccount> Accounts, IReadOnlyList<StatementClassification> Classifications);

public sealed class LookupAccountsValidator : AbstractValidator<LookupAccounts>
{
    public LookupAccountsValidator() => RuleFor(q => q.AccountIds).NotNull().Must(ids => ids.Count <= LookupAccounts.MaxIds)
        .WithMessage($"At most {LookupAccounts.MaxIds} account ids per call.");
}

/// <summary>Only the caller's token organisation may be read (like the Configuration service's gRPC).</summary>
public static class LookupScope
{
    /// <remarks>A service client (P2B-Q17) has no organisation: its permission was checked by the gRPC method and every read filters by the requested organisation.</remarks>
    public static void EnsureCallerOrganization(ICurrentUser currentUser, Guid organizationId)
    {
        if (currentUser.ClientId is not null)
        {
            return;
        }

        if (currentUser.OrganizationId != organizationId)
        {
            throw new ForbiddenAccessException("Accounts can only be read for the caller's active organisation.");
        }
    }
}

public static class LookupAccountsHandler
{
    public static async Task<IReadOnlyList<AccountFactsDto>> Handle(LookupAccounts query, ICurrentUser currentUser, IChartRepository repository, CancellationToken cancellationToken)
    {
        LookupScope.EnsureCallerOrganization(currentUser, query.OrganizationId);
        var known = (await repository.GetAccountsAsync(query.OrganizationId, query.AccountIds.Distinct().ToList(), cancellationToken)).ToDictionary(a => a.Id);
        return query.AccountIds
            .Select(id => known.TryGetValue(id, out var a)
                ? new AccountFactsDto(a.Id, true, a.Code, a.Name, a.Active, a.IsPostingAllowed, a.AccountTypeCode, a.NormalBalance, a.ControlKind, a.CurrencyCode, a.IsOpeningDifference, a.IsRetainedEarnings)
                : new AccountFactsDto(id, false, string.Empty, string.Empty, false, false, string.Empty, string.Empty, null, string.Empty))
            .ToList();
    }
}

public static class LookupChartHandler
{
    public static async Task<ChartSnapshotDto> Handle(LookupChart query, ICurrentUser currentUser, IChartRepository repository, CancellationToken cancellationToken)
    {
        LookupScope.EnsureCallerOrganization(currentUser, query.OrganizationId);
        return new ChartSnapshotDto(
            await repository.ListGroupsAsync(query.OrganizationId, cancellationToken),
            await repository.ListAccountsAsync(query.OrganizationId, cancellationToken),
            await repository.ListClassificationsAsync(cancellationToken));
    }
}
