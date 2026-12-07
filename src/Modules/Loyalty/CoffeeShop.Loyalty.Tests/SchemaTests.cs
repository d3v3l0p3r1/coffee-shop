using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Loyalty.Tests;

public sealed class SchemaTests
{
    [Fact]
    public void Every_table_lives_in_the_loyalty_schema()
    {
        var options = new DbContextOptionsBuilder<LoyaltyDbContext>()
            .UseNpgsql("Host=localhost;Database=coffeeshop")
            .Options;
        using var db = new LoyaltyDbContext(options);

        var schemas = db.Model.GetEntityTypes().Select(e => e.GetSchema()).Distinct().ToList();

        Assert.Equal(["loyalty"], schemas);
    }
}
