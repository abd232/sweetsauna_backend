using backend.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace backend.Features.Catalog;

/// <summary>Filtering and sorting rules ported from Django's filter_products_ajax (views.py).</summary>
public static class ProductQuery
{
    public const int PageSize = 9;

    public static class Sorts
    {
        public const string Newest = "newest";
        public const string LowToHigh = "low_to_high";
        public const string HighToLow = "high_to_low";

        public static readonly string[] All = [Newest, LowToHigh, HighToLow];
    }

    public static bool IsValidSort(string? sort) =>
        string.IsNullOrEmpty(sort) || Sorts.All.Contains(sort);

    public static IQueryable<Product> ApplyFilters(this IQueryable<Product> products, ProductListQuery q)
    {
        var search = q.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            // Django: arabic_name__icontains OR name__icontains
            var pattern = $"%{EscapeLike(search)}%";
            products = products.Where(p =>
                EF.Functions.ILike(p.Name, pattern, @"\") ||
                (p.ArabicName != null && EF.Functions.ILike(p.ArabicName, pattern, @"\")));
        }

        if (q.CategoryId is { } categoryId)
            products = products.Where(p => p.Categories.Any(c => c.CategoryId == categoryId));

        if (q.MinPrice is { } min)
            products = products.Where(p => p.Price >= min);

        if (q.MaxPrice is { } max)
            products = products.Where(p => p.Price <= max);

        if (q.TagIds is { Length: > 0 } tagIds)
            // Any() gives Django's tags__id__in + distinct() without duplicate rows.
            products = products.Where(p => p.Tags.Any(t => tagIds.Contains(t.TagId)));

        return products;
    }

    /// <summary>Out-of-stock products always come last, then the chosen sort.</summary>
    public static IQueryable<Product> ApplySort(this IQueryable<Product> products, string? sort)
    {
        var inStockFirst = products.OrderBy(p => p.Quantity <= 0); // false (in stock) sorts before true
        return sort switch
        {
            Sorts.Newest => inStockFirst.ThenByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id),
            Sorts.LowToHigh => inStockFirst.ThenBy(p => p.Price).ThenBy(p => p.Id),
            Sorts.HighToLow => inStockFirst.ThenByDescending(p => p.Price).ThenBy(p => p.Id),
            // Django left this unordered; use a stable order so pagination is deterministic.
            _ => inStockFirst.ThenBy(p => p.Id),
        };
    }

    private static string EscapeLike(string value) =>
        value.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
}
