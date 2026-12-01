using backend.Common;
using backend.Data;
using backend.Data.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace backend.Features.Admin;

/// <summary>
/// Admin CRUD for products, including their links (categories, tags, special menus, discounts)
/// and their image.
/// NOTE: no auth yet — must be restricted to admins before going live.
/// </summary>
[ApiController]
[Route("api/admin/products")]
public class AdminProductsController(AppDbContext db, ImageStorage images) : ControllerBase
{
    /// <summary>All products (the shop is small, so no paging; the admin searches client-side).</summary>
    [HttpGet]
    public async Task<IReadOnlyList<AdminProductDto>> List(CancellationToken ct)
    {
        var products = await WithLinks().AsNoTracking().OrderBy(p => p.Id).ToListAsync(ct);
        return products.Select(ToDto).ToList();
    }

    [HttpGet("{id:long}")]
    public async Task<ActionResult<AdminProductDto>> Get(long id, CancellationToken ct)
    {
        var product = await WithLinks().AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);
        return product is null ? NotFound() : ToDto(product);
    }

    [HttpPost]
    public async Task<ActionResult<AdminProductDto>> Create(ProductRequest request, CancellationToken ct)
    {
        if (!await LinksExist(request, ct)) return ValidationProblem(ModelState);

        var product = new Product();
        db.Products.Add(product);
        Apply(product, request);
        await db.SaveChangesAsync(ct);

        return CreatedAtAction(nameof(Get), new { id = product.Id }, ToDto(product));
    }

    [HttpPut("{id:long}")]
    public async Task<ActionResult<AdminProductDto>> Update(long id, ProductRequest request, CancellationToken ct)
    {
        var product = await WithLinks().FirstOrDefaultAsync(p => p.Id == id, ct);
        if (product is null) return NotFound();
        if (!await LinksExist(request, ct)) return ValidationProblem(ModelState);

        Apply(product, request);
        await db.SaveChangesAsync(ct);
        return ToDto(product);
    }

    /// <summary>Deletes the product, its links (cascade) and its image file.</summary>
    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(long id, CancellationToken ct)
    {
        var product = await db.Products.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (product is null) return NotFound();

        db.Products.Remove(product);
        await db.SaveChangesAsync(ct);
        images.Delete(product.ImagePath);
        return NoContent();
    }

    /// <summary>Uploads (or replaces) the product image. Form field name: "file".</summary>
    [HttpPost("{id:long}/image")]
    [RequestSizeLimit(ImageStorage.MaxBytes + 64 * 1024)]
    public async Task<ActionResult<AdminProductDto>> UploadImage(long id, IFormFile? file, CancellationToken ct)
    {
        var product = await WithLinks().FirstOrDefaultAsync(p => p.Id == id, ct);
        if (product is null) return NotFound();

        if (file is null)
        {
            ModelState.AddModelError("image", "Choose an image to upload.");
            return ValidationProblem(ModelState);
        }

        var result = await images.SaveAsync(file, ct);
        if (result.Error is not null)
        {
            ModelState.AddModelError("image", result.Error);
            return ValidationProblem(ModelState);
        }

        var oldPath = product.ImagePath;
        product.ImagePath = result.RelativePath;
        await db.SaveChangesAsync(ct);
        images.Delete(oldPath); // only after the new path is saved

        return ToDto(product);
    }

    [HttpDelete("{id:long}/image")]
    public async Task<ActionResult<AdminProductDto>> DeleteImage(long id, CancellationToken ct)
    {
        var product = await WithLinks().FirstOrDefaultAsync(p => p.Id == id, ct);
        if (product is null) return NotFound();

        var oldPath = product.ImagePath;
        product.ImagePath = null;
        await db.SaveChangesAsync(ct);
        images.Delete(oldPath);

        return ToDto(product);
    }

    // ---------- helpers ----------

    private IQueryable<Product> WithLinks() => db.Products
        .Include(p => p.Categories)
        .Include(p => p.Tags)
        .Include(p => p.SpecialMenus)
        .Include(p => p.Discounts)
        .AsSplitQuery();

    /// <summary>Copies the form values onto the product and syncs its four link lists.</summary>
    private void Apply(Product product, ProductRequest r)
    {
        product.Name = Text.Clean(r.Name);
        product.ArabicName = Text.CleanOptional(r.ArabicName);
        product.Price = r.Price!.Value;
        product.Quantity = r.Quantity!.Value;
        product.Description = Text.Clean(r.Description);

        LinkSync.Sync(db, product.Categories, r.CategoryIds, l => l.CategoryId, id => new ProductCategory { CategoryId = id });
        LinkSync.Sync(db, product.Tags, r.TagIds, l => l.TagId, id => new ProductTag { TagId = id });
        LinkSync.Sync(db, product.SpecialMenus, r.SpecialMenuIds, l => l.SpecialMenuId, id => new ProductSpecialMenu { SpecialMenuId = id });
        LinkSync.Sync(db, product.Discounts, r.DiscountIds, l => l.DiscountId, id => new ProductDiscount { DiscountId = id });
    }

    /// <summary>Adds a field error for every selected id that doesn't exist. Returns true when all exist.</summary>
    private async Task<bool> LinksExist(ProductRequest r, CancellationToken ct)
    {
        await Check("categoryIds", "categories", db.Categories.Select(x => x.Id), r.CategoryIds);
        await Check("tagIds", "tags", db.Tags.Select(x => x.Id), r.TagIds);
        await Check("specialMenuIds", "special menus", db.SpecialMenus.Select(x => x.Id), r.SpecialMenuIds);
        await Check("discountIds", "discounts", db.Discounts.Select(x => x.Id), r.DiscountIds);
        return ModelState.IsValid;

        async Task Check(string field, string label, IQueryable<long> ids, long[] selected)
        {
            var missing = await LinkSync.MissingIds(ids, selected, ct);
            if (missing.Length > 0)
                ModelState.AddModelError(field, $"These {label} no longer exist: {string.Join(", ", missing)}. Reload the page.");
        }
    }

    private static AdminProductDto ToDto(Product p) => new(
        p.Id, p.Name, p.ArabicName, p.Price, p.Quantity, p.Description, MediaUrls.ToUrl(p.ImagePath),
        p.Categories.Select(l => l.CategoryId).Order().ToList(),
        p.Tags.Select(l => l.TagId).Order().ToList(),
        p.SpecialMenus.Select(l => l.SpecialMenuId).Order().ToList(),
        p.Discounts.Select(l => l.DiscountId).Order().ToList());
}
