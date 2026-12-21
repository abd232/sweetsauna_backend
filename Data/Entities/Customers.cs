namespace backend.Data.Entities;

/// <summary>
/// A shopper. No password: they sign in with their phone number + an SMS code,
/// and each phone/browser is then remembered (CustomerDevice).
/// </summary>
public class Customer : ITimestamped
{
    public long Id { get; set; }
    public string Name { get; set; } = "";

    /// <summary>Normalized local mobile number: 10 digits starting with 05 (see PhoneNumbers).</summary>
    public string PhoneNumber { get; set; } = "";

    /// <summary>True once the phone number was confirmed with an SMS code.</summary>
    public bool IsVerified { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public List<CustomerAddress> Addresses { get; set; } = [];
    public List<CustomerDevice> Devices { get; set; } = [];
    public List<CartItem> CartItems { get; set; } = [];
    public List<Order> Orders { get; set; } = [];
}

/// <summary>
/// A delivery address saved by a customer ("البيت", "العمل"…). One of them is the main one (IsDefault);
/// the database allows only one main address per customer.
/// Orders copy the address text when placed, so editing or deleting an address never changes old orders.
/// </summary>
public class CustomerAddress : ITimestamped
{
    public const int MaxPerCustomer = 10;

    public long Id { get; set; }
    public long CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;

    /// <summary>Short name shown in the dropdown, e.g. "البيت".</summary>
    public string Label { get; set; } = "";

    /// <summary>The address itself (city, street, building…).</summary>
    public string Text { get; set; } = "";

    public bool IsDefault { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>
/// A phone/browser where the customer signed in. The sign-in cookie points to this row,
/// so revoking it (logout, or the admin blocking the customer) signs that device out.
/// </summary>
public class CustomerDevice
{
    public long Id { get; set; }
    public long CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public string? UserAgent { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime LastSeenAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}

/// <summary>A 6-digit SMS code sent to a phone number. Only a hash of the code is stored.</summary>
public class PhoneVerification
{
    public long Id { get; set; }
    public string PhoneNumber { get; set; } = "";
    public string CodeHash { get; set; } = "";
    public string Salt { get; set; } = "";
    public string? IpAddress { get; set; }
    public int Attempts { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
}

/// <summary>
/// A phone number that can't sign in or register. Kept separately from customers,
/// so the ban stays even if the customer record changes.
/// </summary>
public class BlockedPhoneNumber
{
    public long Id { get; set; }
    public string PhoneNumber { get; set; } = "";
    /// <summary>The customer's name when they were blocked (for the admin list).</summary>
    public string? CustomerName { get; set; }
    public string? BlockedBy { get; set; }
    public DateTime BlockedAt { get; set; }
}

/// <summary>A product in a customer's cart (saved on the server, like Django's CartItem).</summary>
public class CartItem : ITimestamped
{
    public long Id { get; set; }
    public long CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public long ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public int Quantity { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public static class OrderStatuses
{
    public const string Pending = "pending";
    public const string Shipping = "shipping";
    public const string Delivered = "delivered";
    public const string Cancelled = "cancelled";

    public static readonly string[] All = [Pending, Shipping, Delivered, Cancelled];
}

/// <summary>
/// A placed order. Name, phone, address and item prices are COPIED at order time,
/// so later changes to the customer or products don't rewrite past orders.
/// </summary>
public class Order : ITimestamped
{
    public long Id { get; set; }
    public long CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public string Status { get; set; } = OrderStatuses.Pending;

    public string CustomerName { get; set; } = "";
    public string PhoneNumber { get; set; } = "";
    public string Address { get; set; } = "";
    /// <summary>Optional note from the shopper ("size L please", "deliver after 5"…), max 300 characters.</summary>
    public string? Note { get; set; }
    public decimal Total { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public List<OrderItem> Items { get; set; } = [];
}

public class OrderItem
{
    public long Id { get; set; }
    public long OrderId { get; set; }
    public Order Order { get; set; } = null!;

    /// <summary>Null if the product was deleted later; the copied name/price stay.</summary>
    public long? ProductId { get; set; }
    public Product? Product { get; set; }

    public string ProductName { get; set; } = "";
    public string? ProductArabicName { get; set; }
    /// <summary>Price per item actually charged (after discount).</summary>
    public decimal UnitPrice { get; set; }
    public int Quantity { get; set; }
}
