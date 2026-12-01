using backend.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace backend.Features.Catalog;

[ApiController]
[Route("api/categories")]
public class CategoriesController(AppDbContext db) : ControllerBase
{
    /// <summary>Category filter options for the store page.</summary>
    [HttpGet]
    public async Task<IReadOnlyList<CategoryDto>> List(CancellationToken ct) { 
        return await db.Categories.AsNoTracking()
            .OrderBy(c => c.Id)
            .Select(c => new CategoryDto(c.Id, c.Name, c.ArabicName, c.Description))
            .ToListAsync(ct);
    }

}
