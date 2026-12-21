using backend.Data;
using backend.Data.Entities;
using backend.Features.Customers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace backend.Features.Admin;

public sealed record AdminUserDto(
    long Id, string Name, string PhoneNumber, string Address,
    bool IsAuthenticated, bool IsBlocked, int OrderCount, DateTime CreatedAt);

public sealed record BlockedPhoneDto(string PhoneNumber, string? UserName, string? BlockedBy, DateTime BlockedAt);

public sealed record OrderStatusRequest(string? Status);

/// <summary>
/// Admin view of shoppers (read-only: shoppers create their own accounts) + blocking.
///   GET  /api/admin/users
///   POST /api/admin/users/{id}/block     ban the phone number + sign out all their devices
///   POST /api/admin/users/{id}/unblock
///   GET  /api/admin/blocked-phones
///   POST /api/admin/blocked-phones/{phoneNumber}/unblock   (also for numbers without a user)
/// Admins only (AdminControllerBase).
/// </summary>
[Route("api/admin")]
public class AdminCustomersController(AppDbContext db, ILogger<AdminCustomersController> log) : AdminControllerBase
{
    [HttpGet("users")]
    public async Task<IReadOnlyList<AdminUserDto>> Users(CancellationToken ct)
    {
        var blocked = db.BlockedPhoneNumbers.Select(b => b.PhoneNumber);
        return await db.Customers.AsNoTracking().OrderBy(c => c.Id)
            .Select(c => new AdminUserDto(
                c.Id, c.Name, c.PhoneNumber,
                c.Addresses.Where(a => a.IsDefault).Select(a => a.Text).FirstOrDefault() ?? "", // main address
                c.IsVerified,
                blocked.Contains(c.PhoneNumber), c.Orders.Count, c.CreatedAt))
            .ToListAsync(ct);
    }

    [HttpPost("users/{id:long}/block")]
    public async Task<IActionResult> Block(long id, CancellationToken ct)
    {
        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (customer is null) return NotFound();

        if (!await db.BlockedPhoneNumbers.AnyAsync(b => b.PhoneNumber == customer.PhoneNumber, ct))
        {
            db.BlockedPhoneNumbers.Add(new BlockedPhoneNumber
            {
                PhoneNumber = customer.PhoneNumber,
                CustomerName = customer.Name,
                BlockedBy = User.Identity?.Name,
                BlockedAt = DateTime.UtcNow,
            });
        }

        // Sign them out everywhere right away.
        await db.CustomerDevices.Where(d => d.CustomerId == id && d.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.RevokedAt, DateTime.UtcNow), ct);
        await db.SaveChangesAsync(ct);

        log.LogInformation("Admin {Admin} blocked customer {CustomerId}", User.Identity?.Name, id);
        return NoContent();
    }

    [HttpPost("users/{id:long}/unblock")]
    public async Task<IActionResult> Unblock(long id, CancellationToken ct)
    {
        var phone = await db.Customers.Where(c => c.Id == id).Select(c => c.PhoneNumber).FirstOrDefaultAsync(ct);
        if (phone is null) return NotFound();
        return await UnblockPhone(phone, ct);
    }

    [HttpGet("blocked-phones")]
    public async Task<IReadOnlyList<BlockedPhoneDto>> BlockedPhones(CancellationToken ct) =>
        await db.BlockedPhoneNumbers.AsNoTracking().OrderByDescending(b => b.BlockedAt)
            .Select(b => new BlockedPhoneDto(b.PhoneNumber, b.CustomerName, b.BlockedBy, b.BlockedAt))
            .ToListAsync(ct);

    [HttpPost("blocked-phones/{phoneNumber}/unblock")]
    public async Task<IActionResult> UnblockPhone(string phoneNumber, CancellationToken ct)
    {
        var phone = PhoneNumbers.Normalize(phoneNumber);
        if (phone is null) return NotFound();

        var removed = await db.BlockedPhoneNumbers.Where(b => b.PhoneNumber == phone).ExecuteDeleteAsync(ct);
        if (removed > 0) log.LogInformation("Admin {Admin} unblocked {Phone}", User.Identity?.Name, phone);
        // Their old devices stay signed out; they sign in again with an SMS code.
        return NoContent();
    }
}

/// <summary>
/// Admin view of orders.
///   GET /api/admin/orders            all orders with items, newest first
///   PUT /api/admin/orders/{id}/status {status}   pending / shipping / delivered / cancelled
/// Admins only (AdminControllerBase).
/// </summary>
[Route("api/admin/orders")]
public class AdminOrdersController(AppDbContext db) : AdminControllerBase
{
    public sealed record AdminOrderDto(
        long Id, long UserId, string Status, DateTime CreatedAt, decimal Total,
        string CustomerName, string PhoneNumber, string Address, string? Note,
        IReadOnlyList<OrdersController.OrderItemDto> Items);

    [HttpGet]
    public async Task<IReadOnlyList<AdminOrderDto>> List(CancellationToken ct)
    {
        var orders = await db.Orders.AsNoTracking().Include(o => o.Items)
            .OrderByDescending(o => o.CreatedAt).ToListAsync(ct);
        return orders.Select(ToDto).ToList();
    }

    [HttpPut("{id:long}/status")]
    public async Task<ActionResult<AdminOrderDto>> SetStatus(long id, OrderStatusRequest request, CancellationToken ct)
    {
        if (request.Status is null || !OrderStatuses.All.Contains(request.Status))
        {
            ModelState.AddModelError("status", $"Status must be one of: {string.Join(", ", OrderStatuses.All)}.");
            return ValidationProblem(ModelState);
        }

        var order = await db.Orders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == id, ct);
        if (order is null) return NotFound();

        var wasCancelled = order.Status == OrderStatuses.Cancelled;
        var isCancelled = request.Status == OrderStatuses.Cancelled;

        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // Stock was taken when the order was placed:
        //   cancelling gives it back; re-opening a cancelled order takes it again (if there's enough).
        if (isCancelled && !wasCancelled)
        {
            await Stock.ReturnAsync(db, OrdersController.StockLines(order), ct);
        }
        else if (wasCancelled && !isCancelled)
        {
            var notEnough = await Stock.TryTakeAsync(db, OrdersController.StockLines(order), ct);
            if (notEnough is not null)
            {
                await transaction.RollbackAsync(ct);
                var left = await Stock.LeftAsync(db, notEnough.ProductId, ct);
                return Conflict(new ProblemDetails
                {
                    Title = $"Not enough stock to re-open this order: {notEnough.Name} needs {notEnough.Quantity}, only {left} left.",
                    Status = StatusCodes.Status409Conflict,
                });
            }
        }

        order.Status = request.Status;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ToDto(order);
    }

    private static AdminOrderDto ToDto(Order o)
    {
        var dto = OrdersController.ToDto(o);
        return new AdminOrderDto(o.Id, o.CustomerId, dto.Status, dto.CreatedAt, dto.Total,
            dto.CustomerName, dto.PhoneNumber, dto.Address, dto.Note, dto.Items);
    }
}
