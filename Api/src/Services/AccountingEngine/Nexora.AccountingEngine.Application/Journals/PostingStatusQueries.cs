using Nexora.AccountingEngine.Domain.Journals;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;

namespace Nexora.AccountingEngine.Application.Journals;

/// <summary>Pending journals of a period (FinancialPeriods.md §1.3 close check).</summary>
public sealed record GetPendingForPeriod(Guid OrganizationId, Guid PeriodId);

/// <summary>Activity of an account (ChartOfAccounts.md §1.4 code change / deactivation check).</summary>
public sealed record GetAccountActivity(Guid OrganizationId, Guid AccountId);

public sealed record PendingForPeriodDto(int Submitted, int UnderApproval, int Approved, int OpenExceptions = 0);

public sealed record AccountActivityDto(bool HasPostings, bool BalanceIsZero, int PendingJournalCount);

/// <summary>
/// <c>PostingStatus</c> answers for Accounting Configuration. Counts cover the whole company: branch data scopes do not
/// apply (a close or a deactivation concerns every branch); the caller's token must belong to the organisation.
/// Postings and balance come from the GL rows of the whole company (Phase 2B C6: the placeholder "no postings" answer replaced).
/// </summary>
public static class PostingStatusQueryHandler
{
    /// <remarks>Open posting exceptions dated in the period also block a close (P2B-Q10).</remarks>
    public static async Task<PendingForPeriodDto> Handle(
        GetPendingForPeriod query, IJournalRepository repository, Ledger.IPeriodReader periods, AutoPosting.IAutoPostingRepository exceptions, ICurrentUser currentUser, CancellationToken cancellationToken)
    {
        EnsureOwnOrganization(query.OrganizationId, currentUser);
        var counts = await repository.CountPendingByStatusAsync(query.OrganizationId, query.PeriodId, cancellationToken);
        var period = await periods.GetAsync(query.OrganizationId, query.PeriodId, cancellationToken);
        var open = period is null ? 0 : await exceptions.CountOpenAsync(query.OrganizationId, period.StartDate, period.EndDate, cancellationToken);
        return new PendingForPeriodDto(counts.GetValueOrDefault(JournalStatuses.Submitted), counts.GetValueOrDefault(JournalStatuses.UnderApproval), counts.GetValueOrDefault(JournalStatuses.Approved), open);
    }

    public static async Task<AccountActivityDto> Handle(GetAccountActivity query, IJournalRepository repository, ICurrentUser currentUser, CancellationToken cancellationToken)
    {
        EnsureOwnOrganization(query.OrganizationId, currentUser);
        var pending = await repository.CountPendingWithAccountAsync(query.OrganizationId, query.AccountId, cancellationToken);
        var (hasPostings, balance) = await repository.AccountPostingsAsync(query.OrganizationId, query.AccountId, cancellationToken);
        return new AccountActivityDto(hasPostings, balance == 0, pending);
    }

    private static void EnsureOwnOrganization(Guid organizationId, ICurrentUser currentUser)
    {
        if (currentUser.OrganizationId != organizationId)
        {
            throw new ForbiddenAccessException("Posting status is answered only for the caller's active organisation.");
        }
    }
}
