using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Ordering.Tests;

public sealed class SchemaTests
{
    [Fact]
    public void Every_table_lives_in_the_ordering_schema()
    {
        var options = new DbContextOptionsBuilder<OrderingDbContext>()
            .UseNpgsql("Host=localhost;Database=coffeeshop")
            .Options;
        using var db = new OrderingDbContext(options);

        var schemas = db.Model.GetEntityTypes().Select(e => e.GetSchema()).Distinct().ToList();

        Assert.Equal(["ordering"], schemas);
    }
}
