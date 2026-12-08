using System.ComponentModel.DataAnnotations;
using backend.Data;
using backend.Data.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace backend.Features.Customers;

/// <summary>
/// The signed-in shopper's saved delivery addresses ("عناويني").
///   GET    /api/customer/addresses                → [{ id, label, text, isDefault }]  main first
///   POST   /api/customer/addresses                {label, text, makeDefault?} → the new address
///   PUT    /api/customer/addresses/{id}           {label, text}
///   POST   /api/customer/addresses/{id}/default   make it the main address
///   DELETE /api/customer/addresses/{id}           (if it was the main one, the oldest remaining becomes main)
///
/// Every call only touches the signed-in customer's own addresses (another customer's id → 404).
/// Orders copy the address text when placed, so changes here never affect old orders.
/// </summary>
[ApiController]
[Route("api/customer/addresses")]
[Authorize(Policy = CustomerAuth.Policy)]
public class AddressesController(AppDbContext db) : ControllerBase
{
    public sealed class AddressRequest
    {
        [Required(ErrorMessage = "اسم العنوان مطلوب.")]
        [MaxLength(50, ErrorMessage = "اسم العنوان طويل جداً (50 حرف كحد أقصى).")]
        public string Label { get; set; } = "";

        [Required(ErrorMessage = "العنوان مطلوب.")]
        [MaxLength(300, ErrorMessage = "العنوان طويل جداً (300 حرف كحد أقصى).")]
        public string Text { get; set; } = "";

        /// <summary>Only for POST: make the new address the main one.</summary>
        public bool MakeDefault { get; set; }
    }

    public sealed record AddressDto(long Id, string Label, string Text, bool IsDefault);

    private long CustomerId => CustomerAuth.Ids(User)!.Value.CustomerId;

    private IQueryable<CustomerAddress> Mine => db.CustomerAddresses.Where(a => a.CustomerId == CustomerId);

    [HttpGet]
    public async Task<IReadOnlyList<AddressDto>> List(CancellationToken ct) =>
        await Mine.AsNoTracking()
            .OrderByDescending(a => a.IsDefault).ThenBy(a => a.CreatedAt)
            .Select(a => new AddressDto(a.Id, a.Label, a.Text, a.IsDefault))
            .ToListAsync(ct);

    [HttpPost]
    public async Task<IActionResult> Create(AddressRequest request, CancellationToken ct)
    {
        var count = await Mine.CountAsync(ct);
        if (count >= CustomerAddress.MaxPerCustomer)
            return BadRequest(new ProblemDetails { Title = $"يمكنك حفظ {CustomerAddress.MaxPerCustomer} عناوين كحد أقصى. احذف عنواناً قديماً أولاً." });

        var makeDefault = request.MakeDefault || count == 0; // the first address is always the main one

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (makeDefault) await ClearDefault(ct);

        var address = new CustomerAddress
        {
            CustomerId = CustomerId,
            Label = request.Label.Trim(),
            Text = request.Text.Trim(),
            IsDefault = makeDefault,
        };
        db.CustomerAddresses.Add(address);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return Ok(ToDto(address));
    }

    [HttpPut("{id:long}")]
    public async Task<IActionResult> Update(long id, AddressRequest request, CancellationToken ct)
    {
        var address = await Mine.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (address is null) return NotFound(new ProblemDetails { Title = "العنوان غير موجود." });

        address.Label = request.Label.Trim();
        address.Text = request.Text.Trim();
        await db.SaveChangesAsync(ct);
        return Ok(ToDto(address));
    }

    [HttpPost("{id:long}/default")]
    public async Task<IActionResult> MakeDefault(long id, CancellationToken ct)
    {
        var address = await Mine.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (address is null) return NotFound(new ProblemDetails { Title = "العنوان غير موجود." });
        if (address.IsDefault) return Ok(ToDto(address));

        // Unset the old main address first: the database allows only one main address at a time.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await ClearDefault(ct);
        address.IsDefault = true;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Ok(ToDto(address));
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(long id, CancellationToken ct)
    {
        var address = await Mine.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (address is null) return NotFound(new ProblemDetails { Title = "العنوان غير موجود." });

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        db.CustomerAddresses.Remove(address);
        await db.SaveChangesAsync(ct);

        // Deleted the main one → the oldest remaining address becomes main (if any are left).
        if (address.IsDefault)
        {
            var next = await Mine.OrderBy(a => a.CreatedAt).FirstOrDefaultAsync(ct);
            if (next is not null)
            {
                next.IsDefault = true;
                await db.SaveChangesAsync(ct);
            }
        }
        await transaction.CommitAsync(ct);
        return NoContent();
    }

    private Task ClearDefault(CancellationToken ct) =>
        Mine.Where(a => a.IsDefault).ExecuteUpdateAsync(s => s.SetProperty(a => a.IsDefault, false), ct);

    private static AddressDto ToDto(CustomerAddress a) => new(a.Id, a.Label, a.Text, a.IsDefault);
}
