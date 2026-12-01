using Microsoft.EntityFrameworkCore;

namespace backend.Features.Admin;

/// <summary>
/// Makes a list of link rows (e.g. a product's ProductCategory rows) match the ids the admin selected:
/// removes links that were unticked and adds links that were ticked. Works from either side
/// (product → its discounts, or discount → its products).
/// </summary>
internal static class LinkSync
{
    /// <param name="db">The context, to delete removed link rows.</param>
    /// <param name="current">The loaded link collection (must be Include()-d).</param>
    /// <param name="desiredIds">Ids of the other side the admin selected.</param>
    /// <param name="otherId">Reads the other side's id from a link row.</param>
    /// <param name="create">Makes a new link row for an id.</param>
    public static void Sync<TLink>(
        DbContext db,
        List<TLink> current,
        IEnumerable<long> desiredIds,
        Func<TLink, long> otherId,
        Func<long, TLink> create)
        where TLink : class
    {
        var desired = desiredIds.ToHashSet();

        foreach (var link in current.Where(l => !desired.Contains(otherId(l))).ToList())
        {
            current.Remove(link);
            db.Remove(link);
        }

        var existing = current.Select(otherId).ToHashSet();
        foreach (var id in desired.Where(id => !existing.Contains(id)))
            current.Add(create(id));
    }

    /// <summary>
    /// Returns the ids that don't exist, so the controller can answer 400 instead of
    /// failing on a foreign key. Example: MissingIds(db.Categories.Select(c => c.Id), request.CategoryIds, ct)
    /// </summary>
    public static async Task<long[]> MissingIds(IQueryable<long> existingIds, long[] ids, CancellationToken ct)
    {
        if (ids.Length == 0) return [];
        var distinct = ids.Distinct().ToArray();
        var found = await existingIds.Where(id => distinct.Contains(id)).ToListAsync(ct);
        return distinct.Except(found).ToArray();
    }
}
