namespace CoffeeShop.Barista.Tests;

public sealed class BaristaModuleTests
{
    [Fact]
    public void Name_is_the_lower_case_schema_and_route_prefix() => Assert.Equal("barista", BaristaModule.Name);
}
