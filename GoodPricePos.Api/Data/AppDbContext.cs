using GoodPricePos.Api.Domain;
using GoodPricePos.Api.Sync;
using Microsoft.EntityFrameworkCore;

namespace GoodPricePos.Api.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<StockItem> StockItems => Set<StockItem>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<Sale> Sales => Set<Sale>();
    public DbSet<SaleLine> SaleLines => Set<SaleLine>();
    public DbSet<SyncOutboxItem> SyncOutbox => Set<SyncOutboxItem>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        // Unique filtered index — allows many NULL barcodes, but barcodes must be unique
        b.Entity<StockItem>(e =>
        {
            e.ToTable("StockItems", tb => tb.UseSqlOutputClause(false));

            e.HasIndex(x => x.Barcode)
                .IsUnique()
                .HasFilter("[Barcode] IS NOT NULL");

            e.HasIndex(x => x.InternalSku)
                .IsUnique();
        });

        b.Entity<StockMovement>(e =>
        {
            e.ToTable("StockMovements", tb => tb.UseSqlOutputClause(false));

            e.HasIndex(x => x.CaptureId)
                .IsUnique()
                .HasFilter("[CaptureId] IS NOT NULL");
        });

        b.Entity<Sale>(e =>
        {
            e.ToTable("Sales", tb => tb.UseSqlOutputClause(false));

            e.HasMany(x => x.Lines)
                .WithOne(x => x.Sale)
                .HasForeignKey(x => x.SaleId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<SaleLine>(e =>
        {
            e.ToTable("SaleLines", tb => tb.UseSqlOutputClause(false));
            e.Ignore(x => x.LineTotal);
        });

        b.Entity<SyncOutboxItem>(e =>
        {
            e.ToTable("SyncOutbox", tb => tb.UseSqlOutputClause(false));
        });
    }
}