namespace CoffeeShop.Ordering.Tests;

public sealed class OrderTests
{
    [Theory]
    [InlineData("Paid", "Preparing", true)]
    [InlineData("Preparing", "Ready", true)]
    [InlineData("Ready", "Completed", true)]
    [InlineData("Placed", "Preparing", false)]
    [InlineData("Paid", "Completed", false)]
    [InlineData("Completed", "Ready", false)]
    [InlineData("Cancelled", "Preparing", false)]
    public void Status_moves_only_forward_one_step(string from, string to, bool allowed) =>
        Assert.Equal(allowed, Order.CanMove(Enum.Parse<OrderStatus>(from), Enum.Parse<OrderStatus>(to)));

    [Fact]
    public void Total_is_the_sum_of_lines()
    {
        var order = new Order
        {
            Items =
            [
                new OrderItem { Name = "Cappuccino", Size = "Medium", Quantity = 2, UnitPrice = 5.25m },
                new OrderItem { Name = "Croissant", Size = "Regular", Quantity = 1, UnitPrice = 3.75m },
            ],
        };

        Assert.Equal(14.25m, order.Total);
    }

    [Fact]
    public void New_order_ids_are_uuid_v7() => Assert.Equal(7, new Order().Id.Version);
}
