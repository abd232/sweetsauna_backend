using System.ComponentModel.DataAnnotations;

namespace backend.Features.Admin;

// Requests and responses for /api/admin/*.
// Property names (camelCase in JSON) match the admin frontend fields in
// frontend/src/admin/resources.js, so form values can be sent as-is.
//
// Validation errors come back as 400 ValidationProblemDetails:
//   { "errors": { "name": ["Name is required."] } }
// and the admin form shows each message under its field.

// ---------- Products ----------

public sealed class ProductRequest
{
    [Required(ErrorMessage = "Name is required.")]
    [MaxLength(100, ErrorMessage = "Name must be at most 100 characters.")]
    public string Name { get; set; } = "";

    [MaxLength(100, ErrorMessage = "Arabic name must be at most 100 characters.")]
    public string? ArabicName { get; set; }

    [Required(ErrorMessage = "Price is required.")]
    [Range(typeof(decimal), "0", "99999999.99", ErrorMessage = "Price can't be less than 0.")]
    public decimal? Price { get; set; }

    [Required(ErrorMessage = "Stock quantity is required.")]
    [Range(0, int.MaxValue, ErrorMessage = "Stock quantity can't be less than 0.")]
    public int? Quantity { get; set; }

    [Required(ErrorMessage = "Description is required.")]
    public string Description { get; set; } = "";

    public long[] CategoryIds { get; set; } = [];
    public long[] TagIds { get; set; } = [];
    public long[] SpecialMenuIds { get; set; } = [];
    public long[] DiscountIds { get; set; } = [];
}

public sealed record AdminProductDto(
    long Id,
    string Name,
    string? ArabicName,
    decimal Price,
    int Quantity,
    string Description,
    string? ImageUrl,
    IReadOnlyList<long> CategoryIds,
    IReadOnlyList<long> TagIds,
    IReadOnlyList<long> SpecialMenuIds,
    IReadOnlyList<long> DiscountIds);

// ---------- Categories ----------

public sealed class CategoryRequest
{
    [Required(ErrorMessage = "Name is required.")]
    [MaxLength(100, ErrorMessage = "Name must be at most 100 characters.")]
    public string Name { get; set; } = "";

    [MaxLength(100, ErrorMessage = "Arabic name must be at most 100 characters.")]
    public string? ArabicName { get; set; }

    [Required(ErrorMessage = "Description is required.")]
    public string Description { get; set; } = "";
}

public sealed record AdminCategoryDto(long Id, string Name, string? ArabicName, string Description);

// ---------- Tags ----------

public sealed class TagRequest
{
    [Required(ErrorMessage = "Name is required.")]
    [MaxLength(100, ErrorMessage = "Name must be at most 100 characters.")]
    public string Name { get; set; } = "";

    [MaxLength(100, ErrorMessage = "Arabic name must be at most 100 characters.")]
    public string? ArabicName { get; set; }
}

public sealed record AdminTagDto(long Id, string Name, string? ArabicName);

// ---------- Special menus ----------

public sealed class SpecialMenuRequest
{
    [Required(ErrorMessage = "Name is required.")]
    [MaxLength(100, ErrorMessage = "Name must be at most 100 characters.")]
    public string Name { get; set; } = "";

    [MaxLength(100, ErrorMessage = "Arabic name must be at most 100 characters.")]
    public string? ArabicName { get; set; }

    [Required(ErrorMessage = "Priority is required.")]
    [Range(1, 10, ErrorMessage = "Priority must be between 1 and 10.")]
    public int? Priority { get; set; }

    public long[] ProductIds { get; set; } = [];
}

public sealed record AdminSpecialMenuDto(long Id, string Name, string? ArabicName, int Priority, IReadOnlyList<long> ProductIds);

// ---------- Discounts ----------

public sealed class DiscountRequest
{
    [Required(ErrorMessage = "Name is required.")]
    [MaxLength(100, ErrorMessage = "Name must be at most 100 characters.")]
    public string Name { get; set; } = "";

    [MaxLength(100, ErrorMessage = "Arabic name must be at most 100 characters.")]
    public string? ArabicName { get; set; }

    [Required(ErrorMessage = "Percentage is required.")]
    [Range(typeof(decimal), "0", "100", ErrorMessage = "Percentage must be between 0 and 100.")]
    public decimal? Percentage { get; set; }

    public long[] ProductIds { get; set; } = [];
}

public sealed record AdminDiscountDto(long Id, string Name, string? ArabicName, decimal Percentage, IReadOnlyList<long> ProductIds);

/// <summary>Trims text from the admin forms; empty optional text becomes null.</summary>
internal static class Text
{
    public static string Clean(string value) => value.Trim();
    public static string? CleanOptional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
