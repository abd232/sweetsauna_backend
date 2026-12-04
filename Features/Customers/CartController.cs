using System.ComponentModel.DataAnnotations;
using backend.Data;
using backend.Data.Entities;
using backend.Features.Catalog;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace backend.Features.Customers;

/// <summary>
/// The signed-in shopper's cart, saved on the server.
///   GET    /api/cart                       → { items, count, total }
///   POST   /api/cart/items  {productId, quantity}  add (adds to the quantity if already there)
///   PUT    /api/cart/items/{productId} {quantity}  set quantity (0 removes it)
///   DELETE /api/cart/items/{productId}
/// Every call returns the whole cart. Prices (incl. discounts) always come from the server.
/// </summary>
[ApiController]
[Route("api/cart")]
[Authorize(Policy = CustomerAuth.Policy)]
public class CartController(AppDbContext db) : ControllerBase
{
    private const int MaxQuantity = 99;

    public sealed record AddRequest(long ProductId, [Range(1, MaxQuantity, ErrorMessage = "الكمية غير صحيحة.")] int Quantity = 1);
    public sealed record SetRequest([Range(0, MaxQuantity, ErrorMessage = "الكمية غير صحيحة.")] int Quantity);

    public sealed record CartLineDto(
        long ProductId, string Name, string? ArabicName, decimal Price, decimal OriginalPrice, string? ImageUrl, int Quantity);

    public sealed record CartDto(IReadOnlyList<CartLineDto> Items, int Count, decimal Total);

    private long CustomerId => CustomerAuth.Ids(User)!.Value.CustomerId;

    [HttpGet]
    public Task<CartDto> Get(CancellationToken ct) => LoadCart(db, CustomerId, ct);

    [HttpPost("items")]
    public async Task<ActionResult<CartDto>> Add(AddRequest request, CancellationToken ct)
    {
        if (!await db.Products.AnyAsync(p => p.Id == request.ProductId, ct))
            return NotFound(new ProblemDetails { Title = "هذا المنتج لم يعد متوفراً." });

        var item = await db.CartItems.FirstOrDefaultAsync(i => i.CustomerId == CustomerId && i.ProductId == request.ProductId, ct);
        if (item is null)
            db.CartItems.Add(new CartItem { CustomerId = CustomerId, ProductId = request.ProductId, Quantity = request.Quantity });
        else
            item.Quantity = Math.Min(MaxQuantity, item.Quantity + request.Quantity);

        await db.SaveChangesAsync(ct);
        return await LoadCart(db, CustomerId, ct);
    }

    [HttpPut("items/{productId:long}")]
    public async Task<ActionResult<CartDto>> Set(long productId, SetRequest request, CancellationToken ct)
    {
        var item = await db.CartItems.FirstOrDefaultAsync(i => i.CustomerId == CustomerId && i.ProductId == productId, ct);
        if (item is null) return NotFound(new ProblemDetails { Title = "المنتج غير موجود في السلة." });

        if (request.Quantity == 0) db.CartItems.Remove(item);
        else item.Quantity = request.Quantity;

        await db.SaveChangesAsync(ct);
        return await LoadCart(db, CustomerId, ct);
    }

    [HttpDelete("items/{productId:long}")]
    public async Task<CartDto> Remove(long productId, CancellationToken ct)
    {
        await db.CartItems.Where(i => i.CustomerId == CustomerId && i.ProductId == productId).ExecuteDeleteAsync(ct);
        return await LoadCart(db, CustomerId, ct);
    }

    /// <summary>The cart with current prices (biggest discount applied). Also used by OrdersController.</summary>
    internal static async Task<CartDto> LoadCart(AppDbContext db, long customerId, CancellationToken ct)
    {
        var rows = await db.CartItems.AsNoTracking()
            .Where(i => i.CustomerId == customerId)
            .OrderBy(i => i.CreatedAt).ThenBy(i => i.Id)
            .Select(i => new
            {
                i.Quantity,
                i.Product.Id, i.Product.Name, i.Product.ArabicName, i.Product.Price, i.Product.ImagePath,
                MaxDiscount = i.Product.Discounts.Max(d => (decimal?)d.Discount.Percentage),
            })
            .ToListAsync(ct);

        var items = rows.Select(r =>
        {
            var card = ProductCards.Create(r.Id, r.Name, r.ArabicName, r.Price, r.ImagePath, r.MaxDiscount);
            return new CartLineDto(r.Id, r.Name, r.ArabicName, card.DiscountedPrice ?? r.Price, r.Price, card.ImageUrl, r.Quantity);
        }).ToList();

        return new CartDto(items, items.Sum(i => i.Quantity), items.Sum(i => i.Price * i.Quantity));
    }
}
