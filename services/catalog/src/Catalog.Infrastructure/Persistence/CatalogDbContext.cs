using Catalog.Domain.Categories;
using Catalog.Domain.Products;
using Catalog.Domain.Shops;
using HiveSpace.BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Catalog.Infrastructure.Persistence;

public sealed class CatalogDbContext(DbContextOptions<CatalogDbContext> options) : DbContext(options)
{
    public DbSet<Category> Categories => Set<Category>();

    public DbSet<AttributeDefinition> Attributes => Set<AttributeDefinition>();

    public DbSet<AttributeValue> AttributeValues => Set<AttributeValue>();

    public DbSet<CategoryAttribute> CategoryAttributes => Set<CategoryAttribute>();

    public DbSet<ShopSnapshot> ShopSnapshots => Set<ShopSnapshot>();

    public DbSet<Product> Products => Set<Product>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Ids are the source (Tiki) keys from the load file, never generated (FEAT-014 D-9).
        modelBuilder.Entity<Category>(e =>
        {
            e.ToTable("categories", t => t.HasCheckConstraint("CK_categories_ImageUrl_TopLevel", "\"ImageUrl\" IS NULL OR \"ParentId\" IS NULL"));
            e.HasKey(c => c.Id);
            e.Property(c => c.Id).ValueGeneratedNever();
            e.ComplexProperty(c => c.Name, n =>
            {
                n.Property(x => x.Vi).HasColumnName("NameVi").HasMaxLength(200);
                n.Property(x => x.En).HasColumnName("NameEn").HasMaxLength(200);
            });
            e.Property(c => c.ImageUrl).HasMaxLength(500);
            e.HasOne<Category>().WithMany().HasForeignKey(c => c.ParentId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(c => new { c.ParentId, c.Position });
        });

        // List settings live on the attribute, shared by every category that links it (D-11).
        modelBuilder.Entity<AttributeDefinition>(e =>
        {
            e.ToTable("attributes", t =>
            {
                t.HasCheckConstraint("CK_attributes_Kind", "\"Kind\" IN ('list', 'text')");
                t.HasCheckConstraint(
                    "CK_attributes_MaxValues",
                    "(\"Kind\" = 'text' AND \"MaxValues\" = 1 AND NOT \"AllowsMultiple\") OR " +
                    "(\"Kind\" = 'list' AND ((\"AllowsMultiple\" AND \"MaxValues\" >= 2) OR (NOT \"AllowsMultiple\" AND \"MaxValues\" = 1)))");
                t.HasCheckConstraint("CK_attributes_AllowsCustomValue", "NOT \"AllowsCustomValue\" OR \"Kind\" = 'list'");
            });
            e.HasKey(a => a.Id);
            e.Property(a => a.Id).ValueGeneratedNever();
            e.ComplexProperty(a => a.Name, n =>
            {
                n.Property(x => x.Vi).HasColumnName("NameVi").HasMaxLength(200);
                n.Property(x => x.En).HasColumnName("NameEn").HasMaxLength(200);
            });
            e.Property(a => a.Kind).HasMaxLength(8).HasConversion(new ValueConverter<AttributeKind, string>(
                k => k == AttributeKind.List ? "list" : "text",
                s => s == "list" ? AttributeKind.List : AttributeKind.Text));
        });

        modelBuilder.Entity<AttributeValue>(e =>
        {
            e.ToTable("attribute_values");
            e.HasKey(v => v.Id);
            e.Property(v => v.Id).ValueGeneratedNever();
            e.ComplexProperty(v => v.Name, n =>
            {
                n.Property(x => x.Vi).HasColumnName("NameVi").HasMaxLength(300);
                n.Property(x => x.En).HasColumnName("NameEn").HasMaxLength(300);
            });
            e.HasOne<AttributeDefinition>().WithMany().HasForeignKey(v => v.AttributeId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(v => new { v.AttributeId, v.Position }).IsUnique();
        });

        modelBuilder.Entity<CategoryAttribute>(e =>
        {
            e.ToTable("category_attributes");
            e.HasKey(l => new { l.CategoryId, l.AttributeId });
            e.HasOne<Category>().WithMany().HasForeignKey(l => l.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AttributeDefinition>().WithMany().HasForeignKey(l => l.AttributeId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(l => l.AttributeId);
        });

        // FEAT-012 §4.1: the shop snapshot fed by Identity's events (D-2).
        // Title search ignores accents (FEAT-013 D-8).
        modelBuilder.HasPostgresExtension("unaccent");

        modelBuilder.Entity<ShopSnapshot>(e =>
        {
            e.ToTable("shop_snapshots", t => t.HasCheckConstraint("CK_shop_snapshots_SellerType", "\"SellerType\" IN ('individual', 'business')"));
            e.HasKey(s => s.ShopId);
            e.Property(s => s.ShopId).ValueGeneratedNever();
            e.Property(s => s.Name).HasMaxLength(60);
            e.Property(s => s.SellerType).HasMaxLength(16);
            e.HasIndex(s => s.OwnerUserId).IsUnique();
        });

        modelBuilder.Entity<Product>(e =>
        {
            e.ToTable("products", t => t.HasCheckConstraint("CK_products_Status", "\"Status\" IN ('active', 'inactive')"));
            e.HasKey(p => p.Id);
            e.Property(p => p.Id).ValueGeneratedNever();
            e.Property(p => p.Title).HasMaxLength(120);
            e.Property(p => p.Description).HasMaxLength(5000);
            e.Property(p => p.Status).HasMaxLength(16).HasConversion(new ValueConverter<ProductStatus, string>(
                s => s == ProductStatus.Inactive ? "inactive" : "active",
                s => s == "inactive" ? ProductStatus.Inactive : ProductStatus.Active));
            e.Ignore(p => p.LiveVariants);
            e.Ignore(p => p.TotalStock);
            // Restrict: a category load never removes a category a product uses (BR-014-7).
            e.HasOne<Category>().WithMany().HasForeignKey(p => p.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(p => new { p.ShopId, p.IdempotencyKey }).IsUnique();
            e.HasIndex(p => p.CategoryId);
            // The seller's list, newest change first (BR-013-12).
            e.HasIndex(p => new { p.ShopId, p.UpdatedAt, p.Id }).IsDescending(false, true, true).HasDatabaseName("IX_products_ShopId_UpdatedAt");
            e.HasMany(p => p.Options).WithOne().HasForeignKey(o => o.ProductId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(p => p.Variants).WithOne().HasForeignKey(v => v.ProductId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(p => p.Attributes).WithOne().HasForeignKey(a => a.ProductId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ProductOption>(e =>
        {
            e.ToTable("product_options", t => t.HasCheckConstraint("CK_product_options_Position", "\"Position\" IN (0, 1)"));
            e.HasKey(o => new { o.ProductId, o.Position });
            e.Property(o => o.Name).HasMaxLength(20);
            e.Property(o => o.Values).HasColumnType("character varying(30)[]");
        });

        modelBuilder.Entity<Variant>(e =>
        {
            e.ToTable("variants", t => t.HasCheckConstraint("CK_variants_PriceAmount", "\"PriceAmount\" > 0"));
            e.HasKey(v => v.Id);
            e.Property(v => v.Id).ValueGeneratedNever();
            e.Property(v => v.OptionValues).HasColumnType("character varying(30)[]").HasDefaultValueSql("'{}'");
            e.ComplexProperty(v => v.Price, m =>
            {
                m.Property(x => x.Amount).HasColumnName("PriceAmount");
                m.Property(x => x.Currency).HasColumnName("PriceCurrency").HasColumnType("character(3)");
            });
            e.Ignore(v => v.InitialStock);
            e.Ignore(v => v.IsLive);
            // Not unique: removed variants keep their old positions, and the domain owns the order of the live ones.
            e.HasIndex(v => new { v.ProductId, v.Position });
        });

        modelBuilder.Entity<ProductAttributeValue>(e =>
        {
            e.ToTable("product_attribute_values", t => t.HasCheckConstraint(
                "CK_product_attribute_values_OneOf", "(\"ValueId\" IS NULL) <> (\"Text\" IS NULL)"));
            e.HasKey(a => new { a.ProductId, a.AttributeId, a.Position });
            e.Property(a => a.Text).HasMaxLength(100);
            e.HasOne<AttributeDefinition>().WithMany().HasForeignKey(a => a.AttributeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AttributeValue>().WithMany().HasForeignKey(a => a.ValueId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(a => a.ValueId);
        });

        modelBuilder.AddOutboxAndInbox();
    }
}
