using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Catalog.Tests;

public sealed class SchemaTests
{
    [Fact]
    public void Every_table_lives_in_the_catalog_schema()
    {
        var options = new DbContextOptionsBuilder<CatalogDbContext>()
            .UseNpgsql("Host=localhost;Database=coffeeshop")
            .Options;
        using var db = new CatalogDbContext(options);

        var schemas = db.Model.GetEntityTypes().Select(e => e.GetSchema()).Distinct().ToList();

        Assert.Equal(["catalog"], schemas);
    }
}
