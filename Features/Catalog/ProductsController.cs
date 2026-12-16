using backend.Common;
using backend.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace backend.Features.Catalog;

[ApiController]
[Route("api/products")]
public class ProductsController(AppDbContext db) : ControllerBase
{
    /// <summary>Store listing: search, filter, sort and paginate (9 per page).</summary>
    [HttpGet]
    [ProducesResponseType<PagedResponse<ProductCardDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResponse<ProductCardDto>>> List(
        [FromQuery] ProductListQuery query, CancellationToken ct)
    {
        if (!ProductQuery.IsValidSort(query.Sort))
        {
            ModelState.AddModelError(nameof(query.Sort),
                $"Sort must be one of: {string.Join(", ", ProductQuery.Sorts.All)}.");
            return ValidationProblem(ModelState);
        }

        var filtered = db.Products.AsNoTracking().ApplyFilters(query);

        var totalCount = await filtered.CountAsync(ct);
        var (page, totalPages) = PagedResponse<ProductCardDto>.Clamp(query.Page, totalCount, ProductQuery.PageSize);

        var rows = await filtered
            .ApplySort(query.Sort)
            .Skip((page - 1) * ProductQuery.PageSize)
            .Take(ProductQuery.PageSize)
            .Select(p => new
            {
                p.Id, p.Name, p.ArabicName, p.Price, p.ImagePath, p.Quantity,
                MaxDiscount = p.Discounts.Max(d => (decimal?)d.Discount.Percentage),
            })
            .ToListAsync(ct);

        var items = rows
            .Select(p => ProductCards.Create(p.Id, p.Name, p.ArabicName, p.Price, p.ImagePath, p.MaxDiscount, p.Quantity))
            .ToList();

        return new PagedResponse<ProductCardDto>(items, page, ProductQuery.PageSize, totalCount, totalPages);
    }

    /// <summary>One product for its own page (/product/:id). Price, discount and stock work like the cards.</summary>
    [HttpGet("{id:long}")]
    [ProducesResponseType<ProductDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductDetailDto>> Get(long id, CancellationToken ct)
    {
        var product = await ProductDetails.FindAsync(db, id, ct);
        return product is null ? NotFound() : product;
    }
}
