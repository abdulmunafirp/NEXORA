using System.Linq.Expressions;
using FluentValidation;

namespace Nexora.BuildingBlocks.Application.Paging;

/// <summary>Sort directions accepted by list and export endpoints (<c>sortDirection</c> query parameter).</summary>
public static class SortDirections
{
    public const string Ascending = "asc";
    public const string Descending = "desc";

    /// <summary>Whether the (validated) direction is descending; <paramref name="defaultDescending"/> when none was sent.</summary>
    public static bool IsDescending(string? direction, bool defaultDescending) =>
        direction is null ? defaultDescending : string.Equals(direction, Descending, StringComparison.OrdinalIgnoreCase);
}

/// <summary>A validated sort request: a whitelisted field (null = the list's default) and the direction.</summary>
public sealed record ListSort(string? Field, bool Descending);

/// <summary>Limits of the free-text parameters of list endpoints.</summary>
public static class ListQueryLimits
{
    /// <summary>Maximum length of a table search or column search value.</summary>
    public const int MaxSearchLength = 200;
}

/// <summary>
/// Whitelist of sortable fields of one list, mapped to key selectors. Only names registered here can be sorted on, so a
/// client can never order by an arbitrary column. Callers append a unique tie-breaker (<c>ThenBy(id)</c>) so that paging
/// never repeats or skips rows.
/// </summary>
/// <typeparam name="T">Entity type of the query.</typeparam>
public sealed class SortMap<T>
{
    private readonly Dictionary<string, Func<IQueryable<T>, bool, IOrderedQueryable<T>>> fields = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Registers a sortable field.</summary>
    public SortMap<T> Add<TKey>(string name, Expression<Func<T, TKey>> key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(key);
        fields[name] = (query, descending) => descending ? query.OrderByDescending(key) : query.OrderBy(key);
        return this;
    }

    /// <summary>Orders by <paramref name="field"/>, or by <paramref name="defaultField"/> when none (or an unknown one) is given.</summary>
    public IOrderedQueryable<T> Apply(IQueryable<T> query, string? field, string defaultField, bool descending)
    {
        ArgumentNullException.ThrowIfNull(query);
        var name = field is not null && fields.ContainsKey(field) ? field : defaultField;
        return fields[name](query, descending);
    }
}

/// <summary>Validation rules for sort and search parameters, reusable in any list-query validator.</summary>
public static class ListQueryValidationExtensions
{
    /// <summary><c>sortBy</c> must be empty or one of <paramref name="fields"/> (case-insensitive).</summary>
    public static IRuleBuilderOptions<T, string?> ValidSortBy<T>(this IRuleBuilder<T, string?> rule, IReadOnlyCollection<string> fields) =>
        rule.Must(value => value is null || fields.Contains(value, StringComparer.OrdinalIgnoreCase))
            .WithErrorCode("sort_invalid")
            .WithMessage($"sortBy must be one of: {string.Join(", ", fields)}.");

    /// <summary><c>sortDirection</c> must be empty, <c>asc</c> or <c>desc</c>.</summary>
    public static IRuleBuilderOptions<T, string?> ValidSortDirection<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Must(value => value is null
                || string.Equals(value, SortDirections.Ascending, StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, SortDirections.Descending, StringComparison.OrdinalIgnoreCase))
            .WithErrorCode("sort_invalid")
            .WithMessage("sortDirection must be 'asc' or 'desc'.");

    /// <summary>A table or column search value: at most <see cref="ListQueryLimits.MaxSearchLength"/> characters.</summary>
    public static IRuleBuilderOptions<T, string?> ValidSearchText<T>(this IRuleBuilder<T, string?> rule) =>
        rule.MaximumLength(ListQueryLimits.MaxSearchLength);
}

/// <summary>Helpers for case-insensitive "contains" searches (PostgreSQL <c>ILIKE</c>).</summary>
public static class SearchPatterns
{
    /// <summary>
    /// <c>%value%</c> with <c>\</c>, <c>%</c> and <c>_</c> escaped, so user input is always matched literally; null for an
    /// empty value (no filter).
    /// </summary>
    public static string? Contains(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return $"%{value.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";
    }
}
