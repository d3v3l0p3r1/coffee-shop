using CoffeeShop.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Payments;

internal enum PaymentStatus { Pending, Succeeded, Failed, Refunded }

internal sealed class Payment
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OrderId { get; set; }
    public Guid StoreId { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "USD";
    public PaymentStatus Status { get; set; } = PaymentStatus.Pending;
    public string? ProviderReference { get; set; }
    public string? FailureReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

internal sealed class PaymentsDbContext(DbContextOptions<PaymentsDbContext> options) : CoffeeShopDbContext(options)
{
    public override string Schema => PaymentsModule.Name;

    public DbSet<Payment> Payments => Set<Payment>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Payment>(payment =>
        {
            payment.HasIndex(x => x.OrderId).IsUnique(); // one charge per order, makes redelivery safe
            payment.Property(x => x.Amount).HasPrecision(12, 2);
            payment.Property(x => x.Currency).HasMaxLength(3);
            payment.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            payment.Property(x => x.ProviderReference).HasMaxLength(100);
        });
    }
}
