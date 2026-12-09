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
/// Stock: adding or raising a quantity is capped at the pieces left; the cap is saved and a 400 explains it
/// (the shop then reloads the cart, so it shows the capped amount).
/// </summary>
[ApiController]
[Route("api/cart")]
[Authorize(Policy = CustomerAuth.Policy)]
public class CartController(AppDbContext db) : ControllerBase
{
    private const int MaxQuantity = 99;

    public sealed record AddRequest(long ProductId, [Range(1, MaxQuantity, ErrorMessage = "الكمية غير صحيحة.")] int Quantity = 1);
    public sealed record SetRequest([Range(0, MaxQuantity, ErrorMessage = "الكمية غير صحيحة.")] int Quantity);

    /// <summary>Stock = pieces left now; if Quantity &gt; Stock the cart asks the shopper to lower it before ordering.</summary>
    public sealed record CartLineDto(
        long ProductId, string Name, string? ArabicName, decimal Price, decimal OriginalPrice, string? ImageUrl, int Quantity, int Stock);

    public sealed record CartDto(IReadOnlyList<CartLineDto> Items, int Count, decimal Total);

    private long CustomerId => CustomerAuth.Ids(User)!.Value.CustomerId;

    [HttpGet]
    public Task<CartDto> Get(CancellationToken ct) => LoadCart(db, CustomerId, ct);

    [HttpPost("items")]
    public async Task<ActionResult<CartDto>> Add(AddRequest request, CancellationToken ct)
    {
        var product = await db.Products.AsNoTracking()
            .Where(p => p.Id == request.ProductId)
            .Select(p => new { Name = p.ArabicName ?? p.Name, p.Quantity })
            .FirstOrDefaultAsync(ct);
        if (product is null)
            return NotFound(new ProblemDetails { Title = "هذا المنتج لم يعد متوفراً." });
        if (product.Quantity <= 0)
            return BadRequest(new ProblemDetails { Title = $"نفدت كمية «{product.Name}»." });

        var item = await db.CartItems.FirstOrDefaultAsync(i => i.CustomerId == CustomerId && i.ProductId == request.ProductId, ct);
        var wanted = Math.Min(MaxQuantity, (item?.Quantity ?? 0) + request.Quantity);
        var allowed = Math.Min(wanted, product.Quantity);

        if (item is null)
            db.CartItems.Add(new CartItem { CustomerId = CustomerId, ProductId = request.ProductId, Quantity = allowed });
        else
            item.Quantity = allowed;
        await db.SaveChangesAsync(ct);

        // Asked for more than is left: the cart keeps the most we have, and the shopper is told why.
        if (allowed < wanted)
            return BadRequest(new ProblemDetails { Title = OnlyLeft(product.Quantity, product.Name) });
        return await LoadCart(db, CustomerId, ct);
    }

    [HttpPut("items/{productId:long}")]
    public async Task<ActionResult<CartDto>> Set(long productId, SetRequest request, CancellationToken ct)
    {
        var item = await db.CartItems.Include(i => i.Product)
            .FirstOrDefaultAsync(i => i.CustomerId == CustomerId && i.ProductId == productId, ct);
        if (item is null) return NotFound(new ProblemDetails { Title = "المنتج غير موجود في السلة." });

        var stock = Math.Max(0, item.Product.Quantity);
        var name = item.Product.ArabicName ?? item.Product.Name;

        // Lowering is always allowed (even above the stock, e.g. 5 → 4 when only 2 are left);
        // raising is capped at the stock.
        var tooMany = request.Quantity > item.Quantity && request.Quantity > stock;
        var quantity = tooMany ? stock : request.Quantity;

        if (quantity == 0) db.CartItems.Remove(item);
        else item.Quantity = quantity;
        await db.SaveChangesAsync(ct);

        if (tooMany)
            return BadRequest(new ProblemDetails { Title = stock == 0 ? $"نفدت كمية «{name}»." : OnlyLeft(stock, name) });
        return await LoadCart(db, CustomerId, ct);
    }

    internal static string OnlyLeft(int stock, string name) => $"متوفر {stock} فقط من «{name}».";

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
                Stock = i.Product.Quantity,
                MaxDiscount = i.Product.Discounts.Max(d => (decimal?)d.Discount.Percentage),
            })
            .ToListAsync(ct);

        var items = rows.Select(r =>
        {
            var card = ProductCards.Create(r.Id, r.Name, r.ArabicName, r.Price, r.ImagePath, r.MaxDiscount, r.Stock);
            return new CartLineDto(
                r.Id, r.Name, r.ArabicName, card.DiscountedPrice ?? r.Price, r.Price, card.ImageUrl, r.Quantity, card.Stock);
        }).ToList();

        return new CartDto(items, items.Sum(i => i.Quantity), items.Sum(i => i.Price * i.Quantity));
    }
}
