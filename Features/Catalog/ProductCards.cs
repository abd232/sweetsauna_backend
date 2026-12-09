using backend.Common;

namespace backend.Features.Catalog;

/// <summary>Builds the shop's product cards, including the discounted price.</summary>
public static class ProductCards
{
    /// <param name="maxDiscountPercentage">The biggest discount linked to the product, or null.</param>
    /// <param name="stock">Pieces left (Product.Quantity); negatives are shown as 0.</param>
    public static ProductCardDto Create(
        long id, string name, string? arabicName, decimal price, string? imagePath, decimal? maxDiscountPercentage, int stock)
    {
        decimal? percentage = maxDiscountPercentage > 0 ? maxDiscountPercentage : null;
        decimal? discounted = percentage is { } pct
            ? Math.Round(price * (100 - pct) / 100, 2, MidpointRounding.AwayFromZero)
            : null;

        return new ProductCardDto(id, name, arabicName, price, MediaUrls.ToUrl(imagePath), percentage, discounted, Math.Max(0, stock));
    }
}
