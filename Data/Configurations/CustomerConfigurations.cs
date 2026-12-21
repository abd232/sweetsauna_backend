using backend.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace backend.Data.Configurations;

public class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> b)
    {
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.PhoneNumber).HasMaxLength(10);
        b.HasIndex(x => x.PhoneNumber).IsUnique(); // one account per number
    }
}

public class CustomerAddressConfiguration : IEntityTypeConfiguration<CustomerAddress>
{
    public void Configure(EntityTypeBuilder<CustomerAddress> b)
    {
        b.Property(x => x.Label).HasMaxLength(50);
        b.Property(x => x.Text).HasMaxLength(300);
        b.HasOne(x => x.Customer).WithMany(c => c.Addresses).HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Cascade);
        // At most one main address per customer (PostgreSQL partial unique index).
        b.HasIndex(x => x.CustomerId, "OneDefault").IsUnique().HasFilter("is_default")
            .HasDatabaseName("ix_customer_addresses_one_default");
        b.HasIndex(x => x.CustomerId, "ByCustomer") // "this customer's addresses"
            .HasDatabaseName("ix_customer_addresses_customer_id");
    }
}

public class CustomerDeviceConfiguration : IEntityTypeConfiguration<CustomerDevice>
{
    public void Configure(EntityTypeBuilder<CustomerDevice> b)
    {
        b.Property(x => x.UserAgent).HasMaxLength(300);
        b.HasOne(x => x.Customer).WithMany(c => c.Devices).HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class PhoneVerificationConfiguration : IEntityTypeConfiguration<PhoneVerification>
{
    public void Configure(EntityTypeBuilder<PhoneVerification> b)
    {
        b.Property(x => x.PhoneNumber).HasMaxLength(10);
        b.Property(x => x.CodeHash).HasMaxLength(64);
        b.Property(x => x.Salt).HasMaxLength(32);
        b.Property(x => x.IpAddress).HasMaxLength(64);
        b.HasIndex(x => new { x.PhoneNumber, x.CreatedAt }); // "codes sent to this number in the last hour"
        b.HasIndex(x => new { x.IpAddress, x.CreatedAt });   // "codes requested from this IP in the last hour"
    }
}

public class BlockedPhoneNumberConfiguration : IEntityTypeConfiguration<BlockedPhoneNumber>
{
    public void Configure(EntityTypeBuilder<BlockedPhoneNumber> b)
    {
        b.Property(x => x.PhoneNumber).HasMaxLength(10);
        b.Property(x => x.CustomerName).HasMaxLength(100);
        b.Property(x => x.BlockedBy).HasMaxLength(256);
        b.HasIndex(x => x.PhoneNumber).IsUnique();
    }
}

public class CartItemConfiguration : IEntityTypeConfiguration<CartItem>
{
    public void Configure(EntityTypeBuilder<CartItem> b)
    {
        b.HasOne(x => x.Customer).WithMany(c => c.CartItems).HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Cascade);
        // Deleting a product removes it from carts.
        b.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.CustomerId, x.ProductId }).IsUnique();
        b.ToTable(t => t.HasCheckConstraint("ck_cart_items_quantity", "quantity > 0"));
    }
}

public class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> b)
    {
        b.Property(x => x.Status).HasMaxLength(20);
        b.Property(x => x.CustomerName).HasMaxLength(100);
        b.Property(x => x.PhoneNumber).HasMaxLength(10);
        b.Property(x => x.Address).HasMaxLength(300);
        b.Property(x => x.Note).HasMaxLength(300); // = OrdersController.NoteMaxLength
        b.Property(x => x.Total).HasPrecision(10, 2);
        // Orders are records: a customer with orders can't be deleted by accident.
        b.HasOne(x => x.Customer).WithMany(c => c.Orders).HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.CreatedAt);
        b.HasIndex(x => x.Status);
        b.ToTable(t => t.HasCheckConstraint(
            "ck_orders_status", "status IN ('pending', 'shipping', 'delivered', 'cancelled')"));
    }
}

public class OrderItemConfiguration : IEntityTypeConfiguration<OrderItem>
{
    public void Configure(EntityTypeBuilder<OrderItem> b)
    {
        b.Property(x => x.ProductName).HasMaxLength(100);
        b.Property(x => x.ProductArabicName).HasMaxLength(100);
        b.Property(x => x.UnitPrice).HasPrecision(10, 2);
        b.HasOne(x => x.Order).WithMany(o => o.Items).HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
        // Deleting a product keeps past orders (name/price were copied).
        b.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.SetNull);
        b.ToTable(t => t.HasCheckConstraint("ck_order_items_quantity", "quantity > 0"));
    }
}
