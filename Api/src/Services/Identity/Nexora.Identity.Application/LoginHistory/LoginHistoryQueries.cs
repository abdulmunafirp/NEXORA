using FluentValidation;
using FluentValidation.Results;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Identity.Domain.LoginHistory;

namespace Nexora.Identity.Application.LoginHistory;

/// <summary>One login-history row (IdentityAndAuthentication.md §1.10). Never contains a password.</summary>
public sealed record LoginAttemptDto(
    Guid Id,
    Guid? UserId,
    string UsernameAttempted,
    string Result,
    string? ClientIp,
    string? UserAgent,
    Guid? SessionId,
    string? CorrelationId,
    DateTimeOffset OccurredAt);

/// <summary>Filters of a login-history search.</summary>
/// <param name="UserId">Only this user.</param>
/// <param name="Username">Only this attempted username (exact, lower-case). Required to see attempts with an unknown username.</param>
/// <param name="Result">Only this result, e.g. <c>Locked</c>.</param>
/// <param name="From">Inclusive start (UTC).</param>
/// <param name="To">Exclusive end (UTC).</param>
/// <param name="OrganizationScope">Only users assigned to this organisation (null: no organisation filter, used for own history).</param>
/// <param name="PageNumber">Page number, starting at 1.</param>
/// <param name="PageSize">Rows per page (1–100; the export cap for exports).</param>
/// <param name="Search">Table search: part of the IP address or browser (user agent).</param>
/// <param name="Sort">Order (<see cref="LoginHistorySortFields"/>; null field = newest first).</param>
public sealed record LoginHistorySearch(
    Guid? UserId,
    string? Username,
    string? Result,
    DateTimeOffset From,
    DateTimeOffset To,
    Guid? OrganizationScope,
    int PageNumber,
    int PageSize,
    string? Search = null,
    ListSort? Sort = null);

/// <summary>Sortable fields of the own login history (<c>sortBy</c>); the default is <see cref="OccurredAt"/> descending.</summary>
public static class LoginHistorySortFields
{
    public const string OccurredAt = "occurredAt";
    public const string Result = "result";
    public const string ClientIp = "clientIp";

    public static IReadOnlyList<string> All { get; } = [OccurredAt, Result, ClientIp];
}

/// <summary>Filters and order of the own login history (list and export).</summary>
/// <param name="Result">Only this result, e.g. <c>Succeeded</c>.</param>
/// <param name="Search">Table search: part of the IP address or browser.</param>
/// <param name="SortBy">One of <see cref="LoginHistorySortFields"/> (default: occurredAt).</param>
/// <param name="SortDirection"><c>asc</c> or <c>desc</c> (default).</param>
public sealed record MyLoginHistoryCriteria(
    string? Result = null,
    string? Search = null,
    string? SortBy = null,
    string? SortDirection = null);

/// <summary>Read access to <c>login_attempts</c>.</summary>
public interface ILoginHistoryReader
{
    /// <summary>Newest first unless <see cref="LoginHistorySearch.Sort"/> says otherwise (ties broken by id).</summary>
    Task<PagedResult<LoginAttemptDto>> SearchAsync(LoginHistorySearch search, CancellationToken cancellationToken);
}

/// <summary>
/// Login-history queries (§1.10). Administrators (<c>admin.login-history.view</c>) see the attempts of users assigned to
/// their active organisation; attempts with an unknown username only when they filter by that username (S3-Q1, until
/// data scopes arrive in Sprint 5). Every user sees their own history of the last 90 days.
/// </summary>
public sealed class LoginHistoryQueries(
    ILoginHistoryReader reader,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    IAuditPublisher audit,
    IUnitOfWork unitOfWork,
    IOptions<ExportOptions> exportOptions)
{
    public const int DefaultRangeDays = 30;
    public const int MaxRangeDays = 366;
    public const int OwnHistoryDays = 90;

    private static readonly HashSet<string> Results =
    [
        LoginResults.Succeeded, LoginResults.InvalidCredentials, LoginResults.Locked, LoginResults.Disabled,
        LoginResults.PasswordNotSet, LoginResults.NoOrganization, LoginResults.PasswordChangeRequired,
        LoginResults.LoggedOut, LoginResults.RefreshReuseDetected,
    ];

    /// <summary>Administrator search.</summary>
    public Task<PagedResult<LoginAttemptDto>> SearchAsync(
        Guid? userId,
        string? username,
        string? result,
        DateTimeOffset? from,
        DateTimeOffset? to,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var end = to ?? timeProvider.GetUtcNow();
        var start = from ?? end.AddDays(-DefaultRangeDays);
        var failures = new List<ValidationFailure>();
        if (start >= end || (end - start).TotalDays > MaxRangeDays)
        {
            failures.Add(new ValidationFailure("from", $"'from' must be before 'to' and the range at most {MaxRangeDays} days.") { ErrorCode = "login_history.range_invalid" });
        }

        if (result is not null && !Results.Contains(result))
        {
            failures.Add(new ValidationFailure("result", "Unknown login result.") { ErrorCode = "login_history.result_invalid" });
        }

        AddPagingFailures(failures, pageNumber, pageSize);
        if (failures.Count > 0)
        {
            throw new ValidationException(failures);
        }

        var name = string.IsNullOrWhiteSpace(username) ? null : username.Trim().ToLowerInvariant();
        return currentUser.OrganizationId is { } organization
            ? reader.SearchAsync(new LoginHistorySearch(userId, name, result, start, end, organization, pageNumber, pageSize), cancellationToken)
            : Task.FromResult(new PagedResult<LoginAttemptDto>([], pageNumber, pageSize, 0));
    }

    /// <summary>The signed-in user's own history of the last 90 days.</summary>
    public Task<PagedResult<LoginAttemptDto>> MineAsync(MyLoginHistoryCriteria criteria, int pageNumber, int pageSize, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(criteria);
        var failures = CriteriaFailures(criteria);
        AddPagingFailures(failures, pageNumber, pageSize);
        if (failures.Count > 0)
        {
            throw new ValidationException(failures);
        }

        return Guid.TryParse(currentUser.UserId, out var userId)
            ? reader.SearchAsync(OwnSearch(userId, criteria, pageNumber, pageSize), cancellationToken)
            : Task.FromResult(new PagedResult<LoginAttemptDto>([], pageNumber, pageSize, 0));
    }

    /// <summary>
    /// Export of the own history (any signed-in user, own rows only), up to <c>Export:MaxRows</c>. Audited
    /// (<c>auth.login-history.exported</c>).
    /// </summary>
    public async Task<ExportResult<LoginAttemptDto>> ExportMineAsync(MyLoginHistoryCriteria criteria, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(criteria);
        var failures = CriteriaFailures(criteria);
        if (failures.Count > 0)
        {
            throw new ValidationException(failures);
        }

        var maxRows = exportOptions.Value.MaxRows;
        if (!Guid.TryParse(currentUser.UserId, out var userId))
        {
            return new ExportResult<LoginAttemptDto>([], 0, false, maxRows);
        }

        var page = await reader.SearchAsync(OwnSearch(userId, criteria, PagingLimits.MinPageNumber, maxRows), cancellationToken);
        var result = ExportResult<LoginAttemptDto>.FromPage(page, maxRows);
        var filters = new Dictionary<string, object?> { ["result"] = criteria.Result, ["search"] = criteria.Search, ["sortBy"] = criteria.SortBy, ["sortDirection"] = criteria.SortDirection };
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.Security, "auth.login-history.exported", "LoginAttempt", result, filters), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }

    private LoginHistorySearch OwnSearch(Guid userId, MyLoginHistoryCriteria criteria, int pageNumber, int pageSize)
    {
        var now = timeProvider.GetUtcNow();
        var sort = new ListSort(criteria.SortBy, SortDirections.IsDescending(criteria.SortDirection, defaultDescending: true));
        return new LoginHistorySearch(userId, null, criteria.Result, now.AddDays(-OwnHistoryDays), now.AddSeconds(1), null, pageNumber, pageSize, criteria.Search?.Trim(), sort);
    }

    private static List<ValidationFailure> CriteriaFailures(MyLoginHistoryCriteria criteria)
    {
        var failures = new List<ValidationFailure>();
        if (criteria.Result is not null && !Results.Contains(criteria.Result))
        {
            failures.Add(new ValidationFailure("result", "Unknown login result.") { ErrorCode = "login_history.result_invalid" });
        }

        if (criteria.Search is { Length: > ListQueryLimits.MaxSearchLength })
        {
            failures.Add(new ValidationFailure("search", $"search may not exceed {ListQueryLimits.MaxSearchLength} characters.") { ErrorCode = "invalid_request" });
        }

        if (criteria.SortBy is not null && !LoginHistorySortFields.All.Contains(criteria.SortBy, StringComparer.OrdinalIgnoreCase))
        {
            failures.Add(new ValidationFailure("sortBy", $"sortBy must be one of: {string.Join(", ", LoginHistorySortFields.All)}.") { ErrorCode = "sort_invalid" });
        }

        if (criteria.SortDirection is not null && criteria.SortDirection.ToLowerInvariant() is not (SortDirections.Ascending or SortDirections.Descending))
        {
            failures.Add(new ValidationFailure("sortDirection", "sortDirection must be 'asc' or 'desc'.") { ErrorCode = "sort_invalid" });
        }

        return failures;
    }

    private static void AddPagingFailures(List<ValidationFailure> failures, int pageNumber, int pageSize)
    {
        if (pageNumber < PagingLimits.MinPageNumber || pageSize is < PagingLimits.MinPageSize or > PagingLimits.MaxPageSize)
        {
            failures.Add(new ValidationFailure("pageSize", $"pageNumber must be at least 1 and pageSize between 1 and {PagingLimits.MaxPageSize}.") { ErrorCode = "paging_invalid" });
        }
    }
}
