using backend.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace backend.Features.Catalog;

[ApiController]
[Route("api/tags")]
public class TagsController(AppDbContext db) : ControllerBase
{
    /// <summary>Tag filter options for the store page.</summary>
    [HttpGet]
    public async Task<IReadOnlyList<TagDto>> List(CancellationToken ct) { 
        return await db.Tags.AsNoTracking()
            .OrderBy(t => t.Id)
            .Select(t => new TagDto(t.Id, t.Name, t.ArabicName))
            .ToListAsync(ct);
    }
}
