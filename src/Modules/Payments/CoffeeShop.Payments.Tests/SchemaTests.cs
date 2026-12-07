using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Payments.Tests;

public sealed class SchemaTests
{
    [Fact]
    public void Every_table_lives_in_the_payments_schema()
    {
        var options = new DbContextOptionsBuilder<PaymentsDbContext>()
            .UseNpgsql("Host=localhost;Database=coffeeshop")
            .Options;
        using var db = new PaymentsDbContext(options);

        var schemas = db.Model.GetEntityTypes().Select(e => e.GetSchema()).Distinct().ToList();

        Assert.Equal(["payments"], schemas);
    }
}
