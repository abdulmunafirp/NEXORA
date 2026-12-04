using Nexora.AccountingConfig.Domain.Chart;
using Nexora.BuildingBlocks.Application.Exceptions;

namespace Nexora.AccountingConfig.Application.Chart;

/// <summary>
/// The Opening balance difference and Retained earnings flags of ledger accounts (OpeningBalances.md §1.1): each is
/// carried by at most one account per company, only by a suitable account, and cannot be removed while the account has
/// a balance.
/// </summary>
public static class AccountFlags
{
    public const string FlagTaken = "coa.flag_taken";
    public const string FlagInUse = "coa.flag_in_use";
    public const string FlagInvalid = "coa.flag_invalid";

    /// <summary>Applies the requested flags (null = unchanged) after checking suitability, uniqueness and – when a flag is removed – the balance.</summary>
    public static async Task ApplyAsync(LedgerAccount account, bool? openingDifference, bool? retainedEarnings, IChartRepository repository, IAccountActivityChecker? activity, CancellationToken cancellationToken)
    {
        var opening = openingDifference ?? account.IsOpeningDifference;
        var retained = retainedEarnings ?? account.IsRetainedEarnings;
        if (account.FlagProblem(opening, retained) is { } problem)
        {
            throw ChartErrors.Invalid(FlagInvalid, opening && !account.IsOpeningDifference ? "isOpeningDifference" : "isRetainedEarnings", problem);
        }

        await EnsureFreeAsync(account, opening && !account.IsOpeningDifference, retained && !account.IsRetainedEarnings, repository, cancellationToken);
        if (account.IsRetainedEarnings && !retained && await repository.YearCloseUsedAsync(account.OrganizationId, cancellationToken))
        {
            throw new ConflictException(FlagInUse, $"Account {account.Code} is the retained earnings account of a closing or closed year; the flag cannot be removed.");
        }

        if ((account.IsOpeningDifference && !opening) || (account.IsRetainedEarnings && !retained))
        {
            await EnsureNoBalanceAsync(account, activity, cancellationToken);
        }

        account.SetFlags(opening, retained);
    }

    private static async Task EnsureFreeAsync(LedgerAccount account, bool addOpening, bool addRetained, IChartRepository repository, CancellationToken cancellationToken)
    {
        if (!addOpening && !addRetained)
        {
            return;
        }

        var others = (await repository.ListAccountsAsync(account.OrganizationId, cancellationToken)).Where(a => a.Id != account.Id).ToList();
        if (addOpening && others.FirstOrDefault(a => a.IsOpeningDifference) is { } opening)
        {
            throw new ConflictException(FlagTaken, $"Account {opening.Code} is already the opening balance difference account; remove its flag first.");
        }

        if (addRetained && others.FirstOrDefault(a => a.IsRetainedEarnings) is { } retained)
        {
            throw new ConflictException(FlagTaken, $"Account {retained.Code} is already the retained earnings account; remove its flag first.");
        }
    }

    private static async Task EnsureNoBalanceAsync(LedgerAccount account, IAccountActivityChecker? activity, CancellationToken cancellationToken)
    {
        if (activity is null)
        {
            return;
        }

        var facts = await activity.GetAsync(account.OrganizationId, [account.Id], cancellationToken);
        if (facts.TryGetValue(account.Id, out var fact) && !fact.BalanceIsZero)
        {
            throw new ConflictException(FlagInUse, $"Account {account.Code} has a balance; clear it before removing the flag.");
        }
    }
}
