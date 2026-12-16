namespace backend.Features.Catalog;

/// <summary>
/// A product as shown on the shop's cards. DiscountPercentage/DiscountedPrice are null when the product
/// has no discount; otherwise they come from the biggest discount linked to it (see ProductCards.Create).
/// Stock: pieces left (0 = out of stock; the shop shows "متبقي n فقط" when it's low).
/// </summary>
public sealed record ProductCardDto(
    long Id,
    string Name,
    string? ArabicName,
    decimal Price,
    string? ImageUrl,
    decimal? DiscountPercentage,
    decimal? DiscountedPrice,
    int Stock);

/// <summary>One product for its own page (/product/:id): the same fields as the card, plus the description.</summary>
public sealed record ProductDetailDto(
    long Id,
    string Name,
    string? ArabicName,
    decimal Price,
    string? ImageUrl,
    decimal? DiscountPercentage,
    decimal? DiscountedPrice,
    int Stock,
    string Description);

public sealed record CategoryDto(long Id, string Name, string? ArabicName, string Description);

public sealed record TagDto(long Id, string Name, string? ArabicName);

/// <summary>Query string for GET /api/products. Mirrors Django's filter_products_ajax parameters.</summary>
public sealed class ProductListQuery
{
    public string? Search { get; set; }
    public long? CategoryId { get; set; }
    public decimal? MinPrice { get; set; }
    public decimal? MaxPrice { get; set; }

    /// <summary>Repeatable: ?tagIds=1&amp;tagIds=2. A product matches if it has any of them.</summary>
    public long[]? TagIds { get; set; }

    /// <summary>"newest", "low_to_high", "high_to_low", or empty for the default (id ascending).</summary>
    public string? Sort { get; set; }

    public int Page { get; set; } = 1;
}
