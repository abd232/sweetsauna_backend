namespace backend.Data.Entities;

public class Category : ITimestamped
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string? ArabicName { get; set; }
    public string Description { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public List<ProductCategory> Products { get; set; } = [];
}

public class Tag : ITimestamped
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string? ArabicName { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public List<ProductTag> Products { get; set; } = [];
}

public class SpecialMenu : ITimestamped
{
    public const int MinPriority = 1;
    public const int MaxPriority = 10;

    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string? ArabicName { get; set; }

    /// <summary>1–10; lower shows first on the home page.</summary>
    public int Priority { get; set; } = 1;

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public List<ProductSpecialMenu> Products { get; set; } = [];
}

/// <summary>Exists in Django but is never applied to prices. Kept for schema parity and data import.</summary>
public class Discount : ITimestamped
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string? ArabicName { get; set; }
    public decimal Percentage { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public List<ProductDiscount> Products { get; set; } = [];
}
