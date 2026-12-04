using Microsoft.EntityFrameworkCore;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Identity.Application.LoginHistory;
using Nexora.Identity.Domain.LoginHistory;

namespace Nexora.Identity.Infrastructure.Persistence;

/// <summary>EF Core implementation of <see cref="ILoginHistoryReader"/> (read-only, no tracking).</summary>
public sealed class LoginHistoryReader(IdentityDbContext context) : ILoginHistoryReader
{
    /// <summary>Sortable columns (whitelist, <see cref="LoginHistorySortFields"/>).</summary>
    private static readonly SortMap<LoginAttempt> AttemptSort = new SortMap<LoginAttempt>()
        .Add(LoginHistorySortFields.OccurredAt, a => a.OccurredAt)
        .Add(LoginHistorySortFields.Result, a => a.Result)
        .Add(LoginHistorySortFields.ClientIp, a => a.ClientIp);

    public async Task<PagedResult<LoginAttemptDto>> SearchAsync(LoginHistorySearch search, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(search);
        var attempts = Filter(search);
        var sort = search.Sort ?? new ListSort(null, Descending: true);
        var total = await attempts.LongCountAsync(cancellationToken);
        var ordered = AttemptSort.Apply(attempts, sort.Field, LoginHistorySortFields.OccurredAt, sort.Descending);
        var items = await (sort.Descending ? ordered.ThenByDescending(a => a.Id) : ordered.ThenBy(a => a.Id))
            .Skip(PagingLimits.Skip(search.PageNumber, search.PageSize))
            .Take(search.PageSize)
            .Select(a => new LoginAttemptDto(a.Id, a.UserId, a.UsernameAttempted, a.Result, a.ClientIp, a.UserAgent, a.SessionId, a.CorrelationId, a.OccurredAt))
            .ToListAsync(cancellationToken);
        return new PagedResult<LoginAttemptDto>(items, search.PageNumber, search.PageSize, total);
    }

    private IQueryable<LoginAttempt> Filter(LoginHistorySearch search)
    {
        var attempts = context.LoginAttempts.AsNoTracking()
            .Where(a => a.OccurredAt >= search.From && a.OccurredAt < search.To);
        if (SearchPatterns.Contains(search.Search) is { } text)
        {
            attempts = attempts.Where(a => (a.ClientIp != null && EF.Functions.ILike(a.ClientIp, text)) || (a.UserAgent != null && EF.Functions.ILike(a.UserAgent, text)));
        }

        if (search.UserId is { } userId)
        {
            attempts = attempts.Where(a => a.UserId == userId);
        }

        if (search.Username is { } username)
        {
            attempts = attempts.Where(a => a.UsernameAttempted == username);
        }

        if (search.Result is { } result)
        {
            attempts = attempts.Where(a => a.Result == result);
        }

        if (search.OrganizationScope is { } organizationId)
        {
            // Users assigned to the organisation (Identity's local copy); attempts without a user only when the caller
            // searched for that username explicitly (S3-Q1).
            var includeUnknown = search.Username is not null;
            attempts = attempts.Where(a => a.UserId == null
                ? includeUnknown
                : context.Users.Any(u => u.Id == a.UserId && u.OrganizationIds.Contains(organizationId)));
        }

        return attempts;
    }
}
