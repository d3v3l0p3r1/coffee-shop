using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Barista.Tests;

public sealed class BaristaModuleTests
{
    [Fact]
    public void Name_is_the_lower_case_schema_and_route_prefix() => Assert.Equal("barista", BaristaModule.Name);

    [Fact]
    public void Every_table_lives_in_the_barista_schema()
    {
        var options = new DbContextOptionsBuilder<BaristaDbContext>().UseNpgsql("Host=localhost;Database=coffeeshop").Options;
        using var db = new BaristaDbContext(options);

        Assert.Equal(["barista"], db.Model.GetEntityTypes().Select(e => e.GetSchema()).Distinct());
    }
}
