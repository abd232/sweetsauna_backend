using backend.Data;
using backend.Data.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace backend.Features.Admin;

/// <summary>
/// Admin CRUD for discounts, including which products they apply to (the dual listbox).
/// The shop shows the biggest discount linked to a product (see Catalog/ProductCards.cs).
/// NOTE: no auth yet — restrict to admins before going live.
/// </summary>
[ApiController]
[Route("api/admin/discounts")]
public class AdminDiscountsController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<AdminDiscountDto>> List(CancellationToken ct)
    {
        var discounts = await db.Discounts.AsNoTracking().Include(d => d.Products).OrderBy(d => d.Id).ToListAsync(ct);
        return discounts.Select(ToDto).ToList();
    }

    [HttpGet("{id:long}")]
    public async Task<ActionResult<AdminDiscountDto>> Get(long id, CancellationToken ct)
    {
        var discount = await db.Discounts.AsNoTracking().Include(d => d.Products).FirstOrDefaultAsync(d => d.Id == id, ct);
        return discount is null ? NotFound() : ToDto(discount);
    }

    [HttpPost]
    public async Task<ActionResult<AdminDiscountDto>> Create(DiscountRequest request, CancellationToken ct)
    {
        if (!await ProductsExist(request.ProductIds, ct)) return ValidationProblem(ModelState);

        var discount = new Discount();
        db.Discounts.Add(discount);
        Apply(discount, request);
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(Get), new { id = discount.Id }, ToDto(discount));
    }

    [HttpPut("{id:long}")]
    public async Task<ActionResult<AdminDiscountDto>> Update(long id, DiscountRequest request, CancellationToken ct)
    {
        var discount = await db.Discounts.Include(d => d.Products).FirstOrDefaultAsync(d => d.Id == id, ct);
        if (discount is null) return NotFound();
        if (!await ProductsExist(request.ProductIds, ct)) return ValidationProblem(ModelState);

        Apply(discount, request);
        await db.SaveChangesAsync(ct);
        return ToDto(discount);
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(long id, CancellationToken ct)
    {
        var deleted = await db.Discounts.Where(d => d.Id == id).ExecuteDeleteAsync(ct);
        return deleted == 0 ? NotFound() : NoContent();
    }

    private void Apply(Discount discount, DiscountRequest r)
    {
        discount.Name = Text.Clean(r.Name);
        discount.ArabicName = Text.CleanOptional(r.ArabicName);
        discount.Percentage = r.Percentage!.Value;
        LinkSync.Sync(db, discount.Products, r.ProductIds, l => l.ProductId, id => new ProductDiscount { ProductId = id });
    }

    private async Task<bool> ProductsExist(long[] ids, CancellationToken ct)
    {
        var missing = await LinkSync.MissingIds(db.Products.Select(p => p.Id), ids, ct);
        if (missing.Length > 0)
            ModelState.AddModelError("productIds", $"These products no longer exist: {string.Join(", ", missing)}. Reload the page.");
        return ModelState.IsValid;
    }

    private static AdminDiscountDto ToDto(Discount d) =>
        new(d.Id, d.Name, d.ArabicName, d.Percentage, d.Products.Select(l => l.ProductId).Order().ToList());
}
