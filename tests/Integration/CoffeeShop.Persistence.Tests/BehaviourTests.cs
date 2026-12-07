using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace CoffeeShop.Persistence.Tests;

[Trait("Category", "Integration")]
public sealed class BehaviourTests(PostgresFixture postgres)
{
    private static readonly Guid StoreA = Guid.CreateVersion7();
    private static readonly Guid StoreB = Guid.CreateVersion7();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Queries_only_see_the_current_store()
    {
        var name = $"latte-{Guid.NewGuid():N}";
        using var services = postgres.BuildServices();
        await SaveAsync(services, StoreA, new MenuPrice { StoreId = StoreA, ItemName = name, UnitPrice = Money.Usd(5) });
        await SaveAsync(services, StoreB, new MenuPrice { StoreId = StoreB, ItemName = name, UnitPrice = Money.Usd(6) });

        Assert.Equal([5m], await PricesAsync(services, StoreA, name));
        Assert.Equal([6m], await PricesAsync(services, StoreB, name));
        Assert.Empty(await PricesAsync(services, store: null, name));
    }

    [Fact]
    public async Task New_rows_get_the_current_store_and_audit_columns()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 7, 15, 0, 0, TimeSpan.Zero));
        using var services = postgres.BuildServices(clock);
        await using var scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ScopeContext>();
        context.StoreId = StoreA;
        context.UserId = "staff-7";
        var db = scope.ServiceProvider.GetRequiredService<AlphaDbContext>();
        var price = new MenuPrice { ItemName = "mocha", UnitPrice = Money.Usd(5.5m) };

        db.Prices.Add(price);
        await db.SaveChangesAsync(Ct);

        Assert.Equal(StoreA, price.StoreId);
        Assert.Equal(clock.GetUtcNow(), price.CreatedAt);
        Assert.Equal(clock.GetUtcNow(), price.UpdatedAt);
        Assert.Equal("staff-7", price.UpdatedBy);
    }

    [Fact]
    public async Task Saving_a_non_utc_timestamp_throws()
    {
        using var services = postgres.BuildServices();
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AlphaDbContext>();
        db.Prices.Add(new MenuPrice
        {
            StoreId = StoreA,
            ItemName = "cortado",
            UnitPrice = Money.Usd(4),
            ValidFrom = new DateTimeOffset(2026, 12, 7, 9, 0, 0, TimeSpan.FromHours(-5)),
        });

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(Ct));
        Assert.Contains("ValidFrom", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Concurrent_update_of_an_aggregate_fails()
    {
        using var services = postgres.BuildServices();
        var price = new MenuPrice { StoreId = StoreA, ItemName = "flat white", UnitPrice = Money.Usd(5) };
        await SaveAsync(services, StoreA, price);

        await using var first = services.CreateAsyncScope();
        await using var second = services.CreateAsyncScope();
        first.ServiceProvider.GetRequiredService<ScopeContext>().StoreId = StoreA;
        second.ServiceProvider.GetRequiredService<ScopeContext>().StoreId = StoreA;
        var db1 = first.ServiceProvider.GetRequiredService<AlphaDbContext>();
        var db2 = second.ServiceProvider.GetRequiredService<AlphaDbContext>();
        var copy1 = await db1.Prices.SingleAsync(p => p.Id == price.Id, Ct);
        var copy2 = await db2.Prices.SingleAsync(p => p.Id == price.Id, Ct);

        copy1.UnitPrice = Money.Usd(5.25m);
        await db1.SaveChangesAsync(Ct);
        copy2.UnitPrice = Money.Usd(5.50m);

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => db2.SaveChangesAsync(Ct));
    }

    private static async Task SaveAsync(ServiceProvider services, Guid store, MenuPrice price)
    {
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ScopeContext>().StoreId = store;
        var db = scope.ServiceProvider.GetRequiredService<AlphaDbContext>();
        db.Prices.Add(price);
        await db.SaveChangesAsync(Ct);
    }

    private static async Task<List<decimal>> PricesAsync(ServiceProvider services, Guid? store, string name)
    {
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ScopeContext>().StoreId = store;
        var db = scope.ServiceProvider.GetRequiredService<AlphaDbContext>();
        return await db.Prices.Where(p => p.ItemName == name).Select(p => p.UnitPrice.Amount).ToListAsync(Ct);
    }
}
