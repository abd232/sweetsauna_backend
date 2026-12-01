using backend.Data;
using backend.Data.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace backend.Features.Admin;

/// <summary>
/// Admin CRUD for tags. Deleting a tag unlinks it from its products (cascade).
/// NOTE: no auth yet — restrict to admins before going live.
/// </summary>
[ApiController]
[Route("api/admin/tags")]
public class AdminTagsController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<AdminTagDto>> List(CancellationToken ct) =>
        await db.Tags.AsNoTracking().OrderBy(t => t.Id)
            .Select(t => new AdminTagDto(t.Id, t.Name, t.ArabicName))
            .ToListAsync(ct);

    [HttpGet("{id:long}")]
    public async Task<ActionResult<AdminTagDto>> Get(long id, CancellationToken ct)
    {
        var t = await db.Tags.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        return t is null ? NotFound() : ToDto(t);
    }

    [HttpPost]
    public async Task<ActionResult<AdminTagDto>> Create(TagRequest request, CancellationToken ct)
    {
        var tag = new Tag();
        Apply(tag, request);
        db.Tags.Add(tag);
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(Get), new { id = tag.Id }, ToDto(tag));
    }

    [HttpPut("{id:long}")]
    public async Task<ActionResult<AdminTagDto>> Update(long id, TagRequest request, CancellationToken ct)
    {
        var tag = await db.Tags.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (tag is null) return NotFound();
        Apply(tag, request);
        await db.SaveChangesAsync(ct);
        return ToDto(tag);
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(long id, CancellationToken ct)
    {
        var deleted = await db.Tags.Where(x => x.Id == id).ExecuteDeleteAsync(ct);
        return deleted == 0 ? NotFound() : NoContent();
    }

    private static void Apply(Tag t, TagRequest r)
    {
        t.Name = Text.Clean(r.Name);
        t.ArabicName = Text.CleanOptional(r.ArabicName);
    }

    private static AdminTagDto ToDto(Tag t) => new(t.Id, t.Name, t.ArabicName);
}
