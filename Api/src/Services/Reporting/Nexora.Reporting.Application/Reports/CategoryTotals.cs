namespace Nexora.Reporting.Application.Reports;

// Main category / subcategory filters and totals of the operational reports (OperationalReports.md §2.9). The main category is the current one of
// the item category (InventoryMasters.md §1.10), not the one at posting. Author: admin@nexroa.com · © 2026 NEXORA.

/// <summary>Sums of the document lines of a category (returns negative); a figure the report does not have is null.</summary>
public sealed record CategoryFiguresDto(
    long Lines, long? Pieces, decimal? GrossWeight, decimal NetWeight, decimal? FineWeight, decimal? Taxable, decimal? Tax, decimal? Total)
{
    public static CategoryFiguresDto Sum(IReadOnlyCollection<CategoryFiguresDto> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return new CategoryFiguresDto(items.Sum(i => i.Lines), Add(items, i => i.Pieces), Add(items, i => i.GrossWeight), items.Sum(i => i.NetWeight), Add(items, i => i.FineWeight),
            Add(items, i => i.Taxable), Add(items, i => i.Tax), Add(items, i => i.Total));
    }

    private static decimal? Add(IReadOnlyCollection<CategoryFiguresDto> items, Func<CategoryFiguresDto, decimal?> value) => items.Any(i => value(i) is null) ? null : items.Sum(value);

    private static long? Add(IReadOnlyCollection<CategoryFiguresDto> items, Func<CategoryFiguresDto, long?> value) => items.Any(i => value(i) is null) ? null : items.Sum(value);
}

/// <summary>Totals of an item category (subcategory); <see cref="Name"/> null while Reporting does not know the category.</summary>
public sealed record CategoryTotalDto(Guid? Id, string Code, string? Name, CategoryFiguresDto Figures);

/// <summary>Totals of a main category with its subcategories; <see cref="Id"/> null = the categories without a main category.</summary>
public sealed record MainCategoryTotalDto(Guid? Id, string? Code, string? Name, CategoryFiguresDto Figures, IReadOnlyList<CategoryTotalDto> Subcategories);

/// <summary>One category as the reader sums it.</summary>
public sealed record CategoryTotalRow(Guid? MainId, string? MainCode, string? MainName, int MainSortOrder, CategoryTotalDto Category);

public static class CategoryTotals
{
    /// <summary>Main categories in their display order (not grouped last), subcategories by code.</summary>
    public static IReadOnlyList<MainCategoryTotalDto> Build(IReadOnlyList<CategoryTotalRow> rows) =>
        [.. rows.GroupBy(r => r.MainId)
            .Select(g => (First: g.First(), Categories: g.Select(r => r.Category).OrderBy(c => c.Code, StringComparer.OrdinalIgnoreCase).ToList()))
            .OrderBy(g => g.First.MainId is null).ThenBy(g => g.First.MainSortOrder).ThenBy(g => g.First.MainCode, StringComparer.OrdinalIgnoreCase)
            .Select(g => new MainCategoryTotalDto(g.First.MainId, g.First.MainCode, g.First.MainName, CategoryFiguresDto.Sum([.. g.Categories.Select(c => c.Figures)]), g.Categories))];
}
