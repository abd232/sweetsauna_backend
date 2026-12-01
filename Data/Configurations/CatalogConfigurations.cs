using backend.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace backend.Data.Configurations;

public class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> b)
    {
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.ArabicName).HasMaxLength(100);
        b.Property(x => x.Price).HasPrecision(10, 2);
        b.Property(x => x.ImagePath).HasMaxLength(255);
        b.HasIndex(x => x.Price);
        b.HasIndex(x => x.CreatedAt);
    }
}

public class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> b)
    {
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.ArabicName).HasMaxLength(100);
    }
}

public class TagConfiguration : IEntityTypeConfiguration<Tag>
{
    public void Configure(EntityTypeBuilder<Tag> b)
    {
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.ArabicName).HasMaxLength(100);
    }
}

public class SpecialMenuConfiguration : IEntityTypeConfiguration<SpecialMenu>
{
    public void Configure(EntityTypeBuilder<SpecialMenu> b)
    {
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.ArabicName).HasMaxLength(100);
        b.Property(x => x.Priority).HasDefaultValue(1);
        // Django enforces this only through form choices; enforce it in the database here.
        b.ToTable(t => t.HasCheckConstraint(
            "ck_special_menus_priority",
            $"priority BETWEEN {SpecialMenu.MinPriority} AND {SpecialMenu.MaxPriority}"));
    }
}

public class DiscountConfiguration : IEntityTypeConfiguration<Discount>
{
    public void Configure(EntityTypeBuilder<Discount> b)
    {
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.ArabicName).HasMaxLength(100);
        b.Property(x => x.Percentage).HasPrecision(5, 2);
    }
}

// Join tables: Django has no uniqueness on these pairs; we add it.
// NOTE: the Django data has one duplicate product_category pair, so the import must dedupe.

public class ProductCategoryConfiguration : IEntityTypeConfiguration<ProductCategory>
{
    public void Configure(EntityTypeBuilder<ProductCategory> b)
    {
        b.HasOne(x => x.Product).WithMany(p => p.Categories).HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Category).WithMany(c => c.Products).HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.ProductId, x.CategoryId }).IsUnique();
    }
}

public class ProductTagConfiguration : IEntityTypeConfiguration<ProductTag>
{
    public void Configure(EntityTypeBuilder<ProductTag> b)
    {
        b.HasOne(x => x.Product).WithMany(p => p.Tags).HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Tag).WithMany(t => t.Products).HasForeignKey(x => x.TagId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.ProductId, x.TagId }).IsUnique();
    }
}

public class ProductSpecialMenuConfiguration : IEntityTypeConfiguration<ProductSpecialMenu>
{
    public void Configure(EntityTypeBuilder<ProductSpecialMenu> b)
    {
        b.HasOne(x => x.Product).WithMany(p => p.SpecialMenus).HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.SpecialMenu).WithMany(m => m.Products).HasForeignKey(x => x.SpecialMenuId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.ProductId, x.SpecialMenuId }).IsUnique();
    }
}

public class ProductDiscountConfiguration : IEntityTypeConfiguration<ProductDiscount>
{
    public void Configure(EntityTypeBuilder<ProductDiscount> b)
    {
        b.HasOne(x => x.Product).WithMany(p => p.Discounts).HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Discount).WithMany(d => d.Products).HasForeignKey(x => x.DiscountId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.ProductId, x.DiscountId }).IsUnique();
    }
}
