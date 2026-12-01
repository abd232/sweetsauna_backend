namespace backend.Data.Entities;

public class Product : ITimestamped
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string? ArabicName { get; set; }
    public decimal Price { get; set; }

    /// <summary>Stock count. Django stores it but never reads or decrements it.</summary>
    public int Quantity { get; set; }

    public string Description { get; set; } = "";

    /// <summary>Path relative to the media root, e.g. "products/x.jpg" (same as Django's ImageField value).</summary>
    public string? ImagePath { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public List<ProductCategory> Categories { get; set; } = [];
    public List<ProductTag> Tags { get; set; } = [];
    public List<ProductSpecialMenu> SpecialMenus { get; set; } = [];
    public List<ProductDiscount> Discounts { get; set; } = [];
}
