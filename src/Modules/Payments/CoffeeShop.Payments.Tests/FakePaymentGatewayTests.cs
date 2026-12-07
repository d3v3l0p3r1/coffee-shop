namespace CoffeeShop.Payments.Tests;

public sealed class FakePaymentGatewayTests
{
    private readonly FakePaymentGateway _gateway = new();

    [Fact]
    public async Task Approves_a_positive_amount()
    {
        var result = await _gateway.ChargeAsync(Guid.CreateVersion7(), 5.25m, "USD", TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.StartsWith("fake_", result.ProviderReference, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Declines_a_zero_amount()
    {
        var result = await _gateway.ChargeAsync(Guid.CreateVersion7(), 0m, "USD", TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.NotNull(result.FailureReason);
    }
}
