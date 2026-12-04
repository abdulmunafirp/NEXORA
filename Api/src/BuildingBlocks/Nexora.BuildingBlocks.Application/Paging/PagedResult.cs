using FluentValidation;

namespace Nexora.BuildingBlocks.Application.Paging;

/// <summary>A page of results with paging metadata.</summary>
/// <typeparam name="T">Item type.</typeparam>
public sealed record PagedResult<T>(IReadOnlyList<T> Items, int PageNumber, int PageSize, long TotalCount)
{
    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}

/// <summary>Paging limits shared by every list endpoint.</summary>
public static class PagingLimits
{
    public const int MinPageNumber = 1;
    public const int MinPageSize = 1;
    public const int MaxPageSize = 100;
    public const int DefaultPageSize = 20;

    /// <summary>Number of rows to skip for the given page.</summary>
    public static int Skip(int pageNumber, int pageSize) => (pageNumber - 1) * pageSize;
}

/// <summary>Validation rules for paging parameters, reusable in any list-query validator.</summary>
public static class PagingValidationExtensions
{
    public static IRuleBuilderOptions<T, int> ValidPageNumber<T>(this IRuleBuilder<T, int> rule) =>
        rule.GreaterThanOrEqualTo(PagingLimits.MinPageNumber);

    public static IRuleBuilderOptions<T, int> ValidPageSize<T>(this IRuleBuilder<T, int> rule) =>
        rule.InclusiveBetween(PagingLimits.MinPageSize, PagingLimits.MaxPageSize);
}
