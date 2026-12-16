using backend.Data;
using Microsoft.EntityFrameworkCore;

namespace backend.Features.Catalog;

/// <summary>Loads one product with its price/discount/stock worked out like the cards (ProductCards.Create).</summary>
public static class ProductDetails
{
    /// <returns>The product, or null if there is no product with this id.</returns>
    public static async Task<ProductDetailDto?> FindAsync(AppDbContext db, long id, CancellationToken ct)
    {
        var row = await db.Products.AsNoTracking()
            .Where(p => p.Id == id)
            .Select(p => new
            {
                p.Id, p.Name, p.ArabicName, p.Price, p.ImagePath, p.Quantity, p.Description,
                MaxDiscount = p.Discounts.Max(d => (decimal?)d.Discount.Percentage),
            })
            .FirstOrDefaultAsync(ct);
        if (row is null) return null;

        var card = ProductCards.Create(row.Id, row.Name, row.ArabicName, row.Price, row.ImagePath, row.MaxDiscount, row.Quantity);
        return new ProductDetailDto(card.Id, card.Name, card.ArabicName, card.Price, card.ImageUrl,
            card.DiscountPercentage, card.DiscountedPrice, card.Stock, row.Description);
    }
}
