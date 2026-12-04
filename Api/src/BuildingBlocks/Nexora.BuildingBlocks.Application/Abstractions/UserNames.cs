namespace Nexora.BuildingBlocks.Application.Abstractions;

/// <summary>Labels shown instead of a user reference that is not a person of the company.</summary>
public static class UserNameLabels
{
    /// <summary>Reference written by the approval workflow (journal approval answers).</summary>
    public const string WorkflowReference = "system:workflow";

    public const string Workflow = "Approval workflow";

    /// <summary>Reference of automatic postings from accounting events (AccountingEventMapping.md §1.4).</summary>
    public const string AccountingEventsReference = "system:accounting-events";

    public const string AccountingEvents = "Accounting events";

    /// <summary>Reference of the year-end close (YearEndClosing.md §1.2).</summary>
    public const string YearCloseReference = "system:year-close";

    public const string YearClose = "Year-end close";

    /// <summary>The label of a non-user reference.</summary>
    public static string ForSystem(string reference) => reference switch
    {
        WorkflowReference => Workflow,
        AccountingEventsReference => AccountingEvents,
        YearCloseReference => YearClose,
        _ => System,
    };

    /// <summary>Any other non-user reference (<c>system</c>, background jobs).</summary>
    public const string System = "System";

    /// <summary>A user id User Administration does not know in the company.</summary>
    public const string Unknown = "Unknown user";

    /// <summary>User Administration did not answer; the record is still shown.</summary>
    public const string Unavailable = "Name unavailable";
}

/// <summary>
/// Display names of the users referenced in records (<c>created_by</c>, <c>changed_by</c> …), read from User
/// Administration with the caller's token (company of the token only) and cached briefly. Best effort: every
/// reference gets a label (<see cref="UserNameLabels"/>); the lookup never fails the request.
/// </summary>
public interface IUserNameResolver
{
    /// <returns>A label for every non-empty reference (keys as given, ordinal).</returns>
    Task<IReadOnlyDictionary<string, string>> ResolveAsync(Guid organizationId, IEnumerable<string?> references, CancellationToken cancellationToken);
}

/// <summary>Lookup helpers for resolved names.</summary>
public static class UserNameLookup
{
    /// <summary>The label of a reference, or null when the reference is empty.</summary>
    public static string? NameOf(this IReadOnlyDictionary<string, string> names, string? reference) =>
        string.IsNullOrWhiteSpace(reference) ? null : names.GetValueOrDefault(reference, UserNameLabels.Unknown);

    /// <summary>The label of a user id, or null when the id is absent.</summary>
    public static string? NameOf(this IReadOnlyDictionary<string, string> names, Guid? userId) =>
        userId is { } id ? names.NameOf(id.ToString()) : null;
}
