using Microsoft.EntityFrameworkCore;

namespace Touchmark.Api.Platform;

// Records that are created and changed one at a time go through EF Core. Lists, reports and the
// checks are written in SQL. Both use the same transaction, and so the same row-level rules.
public abstract class Owned { public Guid TenantId { get; set; } public Guid Id { get; set; } = Guid.CreateVersion7(); }

public sealed class Supplier : Owned
{
    public required string Name { get; set; } public string? RegistrationNo { get; set; } public int TermsDays { get; set; } = 30;
    public string State { get; set; } = "good"; public string? BlockReason { get; set; } public decimal DeliveryAllowance { get; set; }
    public string? ContactName { get; set; } public string? ContactPhone { get; set; } public string? ContactEmail { get; set; } public string? ContactAddedBy { get; set; }
}
public sealed class PurchaseOrder : Owned
{
    public required string Number { get; set; } public Guid SupplierId { get; set; } public string State { get; set; } = "sent";
    public string CostCentre { get; set; } = "General stock"; public string AccountCode { get; set; } = "5000"; public DateOnly? NeededBy { get; set; } public DateOnly PlacedOn { get; set; }
    public Guid? RaisedBy { get; set; } public Guid? ApprovedBy { get; set; } public string? CloseReason { get; set; }
    public List<PurchaseOrderLine> Lines { get; set; } = [];
}
public sealed class PurchaseOrderLine : Owned
{
    public Guid OrderId { get; set; } public int LineNo { get; set; } public required string Item { get; set; } public string Unit { get; set; } = "unit"; public decimal Quantity { get; set; } public decimal UnitPrice { get; set; }
}
public sealed class GoodsReceipt : Owned
{
    public required string Number { get; set; } public Guid OrderId { get; set; } public DateTimeOffset ReceivedAt { get; set; } = DateTimeOffset.UtcNow; public Guid? ReceivedBy { get; set; } public string? Note { get; set; } public string? ClientKey { get; set; }
    public List<GoodsReceiptLine> Lines { get; set; } = [];
}
public sealed class GoodsReceiptLine : Owned
{
    public Guid ReceiptId { get; set; } public Guid OrderLineId { get; set; } public decimal Received { get; set; } public decimal Refused { get; set; } public string? Reason { get; set; }
}
public sealed class AppUser : Owned
{
    public required string Name { get; set; } public required string Initials { get; set; } public required string Email { get; set; } public required string Role { get; set; } public string State { get; set; } = "active"; public DateOnly? AccessEnds { get; set; } public DateTimeOffset? LastSeen { get; set; }
}
public sealed class Delegation : Owned { public Guid FromUser { get; set; } public Guid ToUser { get; set; } public DateOnly StartsOn { get; set; } public DateOnly EndsOn { get; set; } }
public sealed class InvoiceNote : Owned { public Guid InvoiceId { get; set; } public required string Text { get; set; } public Guid? UserId { get; set; } public required string Author { get; set; } public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow; }

public sealed class TouchmarkContext(DbContextOptions<TouchmarkContext> options, Guid tenant) : DbContext(options)
{
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<PurchaseOrder> Orders => Set<PurchaseOrder>();
    public DbSet<PurchaseOrderLine> OrderLines => Set<PurchaseOrderLine>();
    public DbSet<GoodsReceipt> Receipts => Set<GoodsReceipt>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<Delegation> Delegations => Set<Delegation>();
    public DbSet<InvoiceNote> Notes => Set<InvoiceNote>();

    protected override void OnModelCreating(ModelBuilder m)
    {
        m.Entity<PurchaseOrder>().HasMany(o => o.Lines).WithOne().HasForeignKey(l => new { l.TenantId, l.OrderId });
        m.Entity<GoodsReceipt>().HasMany(o => o.Lines).WithOne().HasForeignKey(l => new { l.TenantId, l.ReceiptId });
        foreach (var t in m.Model.GetEntityTypes().ToList())
        {
            m.Entity(t.ClrType).HasKey("TenantId", "Id");
            t.SetTableName(Snake(t.ClrType.Name));
            foreach (var p in t.GetProperties()) { p.SetColumnName(Snake(p.Name)); p.ValueGenerated = Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.Never; }
        }
    }

    public override Task<int> SaveChangesAsync(CancellationToken stop = default)
    {
        foreach (var e in ChangeTracker.Entries<Owned>().Where(e => e.State == EntityState.Added)) e.Entity.TenantId = tenant;
        return base.SaveChangesAsync(stop);
    }
    private static string Snake(string s) => string.Concat(s.Select((c, i) => i > 0 && char.IsUpper(c) ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));
}
