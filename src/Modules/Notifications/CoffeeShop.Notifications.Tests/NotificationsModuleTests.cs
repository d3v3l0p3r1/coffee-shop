namespace CoffeeShop.Notifications.Tests;

public sealed class NotificationsModuleTests
{
    [Fact]
    public void Name_is_the_lower_case_schema_and_route_prefix() => Assert.Equal("notifications", NotificationsModule.Name);
}
