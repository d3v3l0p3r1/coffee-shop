using CoffeeShop.Barista.Features.Tickets;
using CoffeeShop.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Barista;

internal sealed class BaristaDbContext(DbContextOptions<BaristaDbContext> options) : CoffeeShopDbContext(options)
{
    public override string Schema => BaristaModule.Name;

    public DbSet<Ticket> Tickets => Set<Ticket>();

    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Ticket>(ticket =>
        {
            ticket.ToTable("tickets");
            ticket.HasKey(t => t.Id);
            ticket.Property(t => t.Id).ValueGeneratedNever();
            ticket.HasIndex(t => t.OrderId).IsUnique();
            ticket.HasIndex(t => new { t.StoreId, t.Status, t.ReceivedAt });
            ticket.HasIndex(t => t.ReceivedAt);
            ticket.Property(t => t.TicketLabel).HasMaxLength(20);
            ticket.Property(t => t.Channel).HasConversion<string>().HasMaxLength(20);
            ticket.Property(t => t.ConsumptionMode).HasConversion<string>().HasMaxLength(20);
            ticket.Property(t => t.Status).HasConversion<string>().HasMaxLength(20);
            ticket.Property(t => t.LastAction).HasConversion<string>().HasMaxLength(20);
            ticket.Property(t => t.Lines).HasColumnType("jsonb");
            ticket.Property(t => t.Stations).HasColumnType("text[]");
            ticket.Ignore(t => t.LineList);
        });
}
