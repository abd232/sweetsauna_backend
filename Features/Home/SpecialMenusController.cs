using backend.Common;
using backend.Data;
using backend.Features.Catalog;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace backend.Features.Home;

public sealed record SpecialMenuDto(
    long Id, string Name, string? ArabicName, int Priority, IReadOnlyList<ProductCardDto> Products);

[ApiController]
[Route("api/special-menus")]
public class SpecialMenusController(AppDbContext db) : ControllerBase
{
    /// <summary>Home page sections: menus by priority (1 first), each with its products.</summary>
    [HttpGet]
    public async Task<IReadOnlyList<SpecialMenuDto>> List(CancellationToken ct)
    {
        var menus = await db.SpecialMenus.AsNoTracking()
            .OrderBy(m => m.Priority).ThenBy(m => m.Id)
            .Select(m => new
            {
                m.Id, m.Name, m.ArabicName, m.Priority,
                Products = m.Products
                    .OrderBy(link => link.Product.Quantity <= 0) // out of stock last
                    .ThenBy(link => link.Id)
                    .Select(link => new
                    {
                        link.Product.Id, link.Product.Name, link.Product.ArabicName,
                        link.Product.Price, link.Product.ImagePath, link.Product.Quantity,
                        MaxDiscount = link.Product.Discounts.Max(d => (decimal?)d.Discount.Percentage),
                    })
                    .ToList(),
            })
            .AsSplitQuery()
            .ToListAsync(ct);

        return menus
            .Select(m => new SpecialMenuDto(m.Id, m.Name, m.ArabicName, m.Priority,
                m.Products
                    .Select(p => ProductCards.Create(p.Id, p.Name, p.ArabicName, p.Price, p.ImagePath, p.MaxDiscount, p.Quantity))
                    .ToList()))
            .ToList();
    }
}
