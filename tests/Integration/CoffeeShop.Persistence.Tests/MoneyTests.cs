namespace CoffeeShop.Persistence.Tests;

public sealed class MoneyTests
{
    [Theory]
    [InlineData(1.005, 1.01)]
    [InlineData(1.004, 1.00)]
    [InlineData(2.675, 2.68)]
    [InlineData(-1.005, -1.01)]
    public void Usd_rounds_half_away_from_zero_to_cents(decimal input, decimal expected) =>
        Assert.Equal(new Money(expected, "USD"), Money.Usd(input));

    [Fact]
    public void Arithmetic_keeps_the_currency()
    {
        var latte = Money.Usd(5.25m);
        var cookie = Money.Usd(3.50m);

        Assert.Equal(Money.Usd(8.75m), latte + cookie);
        Assert.Equal(Money.Usd(1.75m), latte - cookie);
        Assert.Equal(Money.Usd(15.75m), latte * 3);
        Assert.Equal(Money.Usd(15.75m), 3 * latte);
    }

    [Fact]
    public void Mixing_currencies_throws()
    {
        var usd = Money.Usd(1m);
        var eur = new Money(1m, "EUR");

        Assert.Throws<InvalidOperationException>(() => usd + eur);
        Assert.Throws<InvalidOperationException>(() => usd - eur);
    }

    [Fact]
    public void Entity_ids_are_uuid_v7_and_sort_by_creation()
    {
        var ids = Enumerable.Range(0, 100).Select(_ => new Sample().Id).ToList();

        Assert.All(ids, id => Assert.Equal(7, id.Version));
        // The first 48 bits are the Unix time in milliseconds: never decreasing in creation order.
        var timestamps = ids.Select(id => id.ToString("N")[..12]).ToList();
        Assert.Equal(timestamps, timestamps.Order(StringComparer.Ordinal));
    }

    private sealed class Sample : Entity;
}
