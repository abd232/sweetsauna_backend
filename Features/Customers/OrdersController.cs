using backend.Data;
using backend.Data.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace backend.Features.Customers;

/// <summary>
/// The signed-in shopper's orders.
///   POST /api/orders   {addressId, note?}  place an order from the server cart (prices from the server), take the stock,
///                                   then empty the cart. Not enough stock → 409 with an Arabic message, nothing changes.
///   GET  /api/orders   my orders, newest first
///   POST /api/orders/{id}/cancel   cancel my own order while it's still pending; the stock goes back
/// </summary>
[ApiController]
[Route("api/orders")]
[Authorize(Policy = CustomerAuth.Policy)]
public class OrdersController(AppDbContext db, ILogger<OrdersController> log) : ControllerBase
{
    public sealed record OrderItemDto(long? ProductId, string Name, string? ArabicName, decimal Price, int Quantity);

    public sealed record OrderDto(
        long Id, string Status, DateTime CreatedAt, decimal Total,
        string CustomerName, string PhoneNumber, string Address, string? Note, IReadOnlyList<OrderItemDto> Items);

    public const int NoteMaxLength = 300;

    private long CustomerId => CustomerAuth.Ids(User)!.Value.CustomerId;

    [HttpGet]
    public async Task<IReadOnlyList<OrderDto>> List(CancellationToken ct)
    {
        var orders = await db.Orders.AsNoTracking().Include(o => o.Items)
            .Where(o => o.CustomerId == CustomerId)
            .OrderByDescending(o => o.CreatedAt)
            .ToListAsync(ct);
        return orders.Select(ToDto).ToList();
    }

    /// <summary>Which saved address to deliver to (chosen in the cart), and an optional note.</summary>
    public sealed record PlaceOrderRequest(long? AddressId, string? Note);

    [HttpPost]
    public async Task<ActionResult<OrderDto>> Place(PlaceOrderRequest request, CancellationToken ct)
    {
        var customer = await db.Customers.FirstAsync(c => c.Id == CustomerId, ct);
        var cart = await CartController.LoadCart(db, customer.Id, ct);
        if (cart.Items.Count == 0)
            return BadRequest(new ProblemDetails { Title = "السلة فارغة." });

        // Only one of this customer's own addresses.
        var address = await db.CustomerAddresses.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == request.AddressId && a.CustomerId == customer.Id, ct);
        if (address is null)
            return BadRequest(new ProblemDetails { Title = "اختر عنوان التوصيل." });

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note?.Length > NoteMaxLength)
            return BadRequest(new ProblemDetails { Title = $"الملاحظة طويلة جداً (الحد {NoteMaxLength} حرفاً)." });

        var order = new Order
        {
            CustomerId = customer.Id,
            Status = OrderStatuses.Pending,
            // Copies: the order keeps these even if the customer or products change later.
            CustomerName = customer.Name,
            PhoneNumber = customer.PhoneNumber,
            Address = address.Text, // the text is copied: editing/deleting the address later doesn't change this order
            Note = note,
            Total = cart.Total,
            Items = cart.Items.Select(i => new OrderItem
            {
                ProductId = i.ProductId,
                ProductName = i.Name,
                ProductArabicName = i.ArabicName,
                UnitPrice = i.Price,
                Quantity = i.Quantity,
            }).ToList(),
        };

        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // Take the stock first. Not enough of something → undo everything (nothing taken, no order).
        var notEnough = await Stock.TryTakeAsync(db, StockLines(order), ct);
        if (notEnough is not null)
        {
            await transaction.RollbackAsync(ct);
            var left = await Stock.LeftAsync(db, notEnough.ProductId, ct);
            var message = left == 0
                ? $"نفدت كمية «{notEnough.Name}». احذفه من السلة لإكمال الطلب."
                : $"الكمية المتوفرة من «{notEnough.Name}» هي {left} فقط. عدّل السلة.";
            return Conflict(new ProblemDetails { Title = message, Status = StatusCodes.Status409Conflict });
        }

        db.Orders.Add(order);
        await db.SaveChangesAsync(ct);
        await db.CartItems.Where(i => i.CustomerId == customer.Id).ExecuteDeleteAsync(ct);
        await transaction.CommitAsync(ct);

        log.LogInformation("Order {OrderId} placed by customer {CustomerId}, total {Total}", order.Id, customer.Id, order.Total);
        return CreatedAtAction(nameof(List), null, ToDto(order));
    }

    [HttpPost("{id:long}/cancel")]
    public async Task<ActionResult<OrderDto>> Cancel(long id, CancellationToken ct)
    {
        // Only this customer's own order (someone else's → 404, as if it doesn't exist).
        var order = await db.Orders.Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == id && o.CustomerId == CustomerId, ct);
        if (order is null) return NotFound();

        if (order.Status == OrderStatuses.Cancelled)
            return Conflict(new ProblemDetails { Title = "هذا الطلب ملغي بالفعل.", Status = StatusCodes.Status409Conflict });
        if (order.Status != OrderStatuses.Pending)
            return Conflict(new ProblemDetails { Title = "لا يمكن إلغاء الطلب بعد شحنه.", Status = StatusCodes.Status409Conflict });

        // Change the status and give the stock back together: both are saved, or neither.
        // "WHERE status = pending" makes sure the admin didn't ship it a moment ago.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var changed = await db.Orders
            .Where(o => o.Id == order.Id && o.Status == OrderStatuses.Pending)
            .ExecuteUpdateAsync(u => u
                .SetProperty(o => o.Status, OrderStatuses.Cancelled)
                .SetProperty(o => o.UpdatedAt, DateTime.UtcNow), ct);
        if (changed == 0)
        {
            await transaction.RollbackAsync(ct);
            return Conflict(new ProblemDetails { Title = "لا يمكن إلغاء الطلب بعد شحنه.", Status = StatusCodes.Status409Conflict });
        }
        await Stock.ReturnAsync(db, StockLines(order), ct);
        await transaction.CommitAsync(ct);
        order.Status = OrderStatuses.Cancelled;

        log.LogInformation("Order {OrderId} cancelled by customer {CustomerId}", order.Id, order.CustomerId);
        return ToDto(order);
    }

    /// <summary>The order's products as stock lines (items whose product was deleted are skipped).</summary>
    internal static List<Stock.Line> StockLines(Order o) =>
        o.Items.Where(i => i.ProductId is not null)
            .Select(i => new Stock.Line(i.ProductId!.Value, i.Quantity, i.ProductArabicName ?? i.ProductName))
            .ToList();

    internal static OrderDto ToDto(Order o) => new(
        o.Id, o.Status, o.CreatedAt, o.Total, o.CustomerName, o.PhoneNumber, o.Address, o.Note,
        o.Items.OrderBy(i => i.Id)
            .Select(i => new OrderItemDto(i.ProductId, i.ProductName, i.ProductArabicName, i.UnitPrice, i.Quantity))
            .ToList());
}
