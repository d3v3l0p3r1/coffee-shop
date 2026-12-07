using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Inventory.Tests;

public sealed class SchemaTests
{
    [Fact]
    public void Every_table_lives_in_the_inventory_schema()
    {
        var options = new DbContextOptionsBuilder<InventoryDbContext>()
            .UseNpgsql("Host=localhost;Database=coffeeshop")
            .Options;
        using var db = new InventoryDbContext(options);

        var schemas = db.Model.GetEntityTypes().Select(e => e.GetSchema()).Distinct().ToList();

        Assert.Equal(["inventory"], schemas);
    }
}
