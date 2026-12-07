namespace CoffeeShop.Sample.Tests;

public sealed class SampleModuleTests
{
    [Fact]
    public void Name_is_the_lower_case_schema_and_route_prefix() => Assert.Equal("sample", SampleModule.Name);
}
