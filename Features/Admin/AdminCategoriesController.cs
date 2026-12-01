using backend.Data;
using backend.Data.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace backend.Features.Admin;

/// <summary>
/// Admin CRUD for categories. Deleting a category unlinks it from its products (cascade);
/// the products themselves stay. NOTE: no auth yet — restrict to admins before going live.
/// </summary>
[ApiController]
[Route("api/admin/categories")]
public class AdminCategoriesController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<AdminCategoryDto>> List(CancellationToken ct) =>
        await db.Categories.AsNoTracking().OrderBy(c => c.Id)
            .Select(c => new AdminCategoryDto(c.Id, c.Name, c.ArabicName, c.Description))
            .ToListAsync(ct);

    [HttpGet("{id:long}")]
    public async Task<ActionResult<AdminCategoryDto>> Get(long id, CancellationToken ct)
    {
        var c = await db.Categories.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        return c is null ? NotFound() : ToDto(c);
    }

    [HttpPost]
    public async Task<ActionResult<AdminCategoryDto>> Create(CategoryRequest request, CancellationToken ct)
    {
        var category = new Category();
        Apply(category, request);
        db.Categories.Add(category);
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(Get), new { id = category.Id }, ToDto(category));
    }

    [HttpPut("{id:long}")]
    public async Task<ActionResult<AdminCategoryDto>> Update(long id, CategoryRequest request, CancellationToken ct)
    {
        var category = await db.Categories.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (category is null) return NotFound();
        Apply(category, request);
        await db.SaveChangesAsync(ct);
        return ToDto(category);
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(long id, CancellationToken ct)
    {
        var deleted = await db.Categories.Where(x => x.Id == id).ExecuteDeleteAsync(ct);
        return deleted == 0 ? NotFound() : NoContent();
    }

    private static void Apply(Category c, CategoryRequest r)
    {
        c.Name = Text.Clean(r.Name);
        c.ArabicName = Text.CleanOptional(r.ArabicName);
        c.Description = Text.Clean(r.Description);
    }

    private static AdminCategoryDto ToDto(Category c) => new(c.Id, c.Name, c.ArabicName, c.Description);
}
