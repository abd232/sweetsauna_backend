using backend.Data;
using backend.Data.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace backend.Features.Admin;

/// <summary>
/// Admin CRUD for special menus (home page product rows), including which products are in each.
/// NOTE: no auth yet — restrict to admins before going live.
/// </summary>
[ApiController]
[Route("api/admin/special-menus")]
public class AdminSpecialMenusController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<AdminSpecialMenuDto>> List(CancellationToken ct)
    {
        var menus = await db.SpecialMenus.AsNoTracking().Include(m => m.Products).OrderBy(m => m.Id).ToListAsync(ct);
        return menus.Select(ToDto).ToList();
    }

    [HttpGet("{id:long}")]
    public async Task<ActionResult<AdminSpecialMenuDto>> Get(long id, CancellationToken ct)
    {
        var menu = await db.SpecialMenus.AsNoTracking().Include(m => m.Products).FirstOrDefaultAsync(m => m.Id == id, ct);
        return menu is null ? NotFound() : ToDto(menu);
    }

    [HttpPost]
    public async Task<ActionResult<AdminSpecialMenuDto>> Create(SpecialMenuRequest request, CancellationToken ct)
    {
        if (!await ProductsExist(request.ProductIds, ct)) return ValidationProblem(ModelState);

        var menu = new SpecialMenu();
        db.SpecialMenus.Add(menu);
        Apply(menu, request);
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(Get), new { id = menu.Id }, ToDto(menu));
    }

    [HttpPut("{id:long}")]
    public async Task<ActionResult<AdminSpecialMenuDto>> Update(long id, SpecialMenuRequest request, CancellationToken ct)
    {
        var menu = await db.SpecialMenus.Include(m => m.Products).FirstOrDefaultAsync(m => m.Id == id, ct);
        if (menu is null) return NotFound();
        if (!await ProductsExist(request.ProductIds, ct)) return ValidationProblem(ModelState);

        Apply(menu, request);
        await db.SaveChangesAsync(ct);
        return ToDto(menu);
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(long id, CancellationToken ct)
    {
        var deleted = await db.SpecialMenus.Where(m => m.Id == id).ExecuteDeleteAsync(ct);
        return deleted == 0 ? NotFound() : NoContent();
    }

    private void Apply(SpecialMenu menu, SpecialMenuRequest r)
    {
        menu.Name = Text.Clean(r.Name);
        menu.ArabicName = Text.CleanOptional(r.ArabicName);
        menu.Priority = r.Priority!.Value;
        LinkSync.Sync(db, menu.Products, r.ProductIds, l => l.ProductId, id => new ProductSpecialMenu { ProductId = id });
    }

    private async Task<bool> ProductsExist(long[] ids, CancellationToken ct)
    {
        var missing = await LinkSync.MissingIds(db.Products.Select(p => p.Id), ids, ct);
        if (missing.Length > 0)
            ModelState.AddModelError("productIds", $"These products no longer exist: {string.Join(", ", missing)}. Reload the page.");
        return ModelState.IsValid;
    }

    private static AdminSpecialMenuDto ToDto(SpecialMenu m) =>
        new(m.Id, m.Name, m.ArabicName, m.Priority, m.Products.Select(l => l.ProductId).Order().ToList());
}
