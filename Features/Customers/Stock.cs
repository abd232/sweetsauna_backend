using backend.Data;
using Microsoft.EntityFrameworkCore;

namespace backend.Features.Customers;

/// <summary>
/// Taking stock when an order is placed (or re-opened by the admin), and giving it back when it's cancelled.
///
/// Taking uses one conditional UPDATE per product:
///   UPDATE products SET quantity = quantity - @n WHERE id = @id AND quantity >= @n
/// The database checks and reduces in one step, so two shoppers can never both buy the last piece.
/// Call these inside a transaction: if one product fails, roll back so nothing was taken.
/// </summary>
public static class Stock
{
    /// <summary>One product line. Name is only for error messages.</summary>
    public sealed record Line(long ProductId, int Quantity, string Name);

    /// <summary>Takes every line, or returns the first line that didn't have enough (nothing else is rolled back here).</summary>
    public static async Task<Line?> TryTakeAsync(AppDbContext db, IEnumerable<Line> lines, CancellationToken ct)
    {
        foreach (var line in lines)
        {
            var updated = await db.Products
                .Where(p => p.Id == line.ProductId && p.Quantity >= line.Quantity)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Quantity, p => p.Quantity - line.Quantity), ct);
            if (updated == 0) return line;
        }
        return null;
    }

    /// <summary>Puts the pieces back (products deleted since the order are skipped by the WHERE).</summary>
    public static async Task ReturnAsync(AppDbContext db, IEnumerable<Line> lines, CancellationToken ct)
    {
        foreach (var line in lines)
        {
            await db.Products
                .Where(p => p.Id == line.ProductId)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Quantity, p => p.Quantity + line.Quantity), ct);
        }
    }

    /// <summary>How many are left right now (for the error message after a failed take).</summary>
    public static async Task<int> LeftAsync(AppDbContext db, long productId, CancellationToken ct) =>
        Math.Max(0, await db.Products.Where(p => p.Id == productId).Select(p => p.Quantity).FirstOrDefaultAsync(ct));
}
