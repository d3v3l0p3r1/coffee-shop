using CoffeeShop.Payments.Features.CashPayments;

namespace CoffeeShop.Payments.Tests;

/// <summary>T24 acceptance 1: cash is rounded down to the nickel, never up, over every cents value.</summary>
public sealed class CashRoundingTests
{
    [Fact]
    public void Every_cents_value_rounds_down_to_the_nickel_and_never_up()
    {
        foreach (var dollars in new[] { 0m, 1m, 4m, 20m, 99m, 1234m })
        {
            for (var cents = 0; cents < 100; cents++)
            {
                var total = dollars + (cents / 100m);
                var (due, adjustment) = CashRounding.Round(total, 0.05m);

                Assert.Equal(0m, due % 0.05m);
                Assert.True(due <= total, $"{total} rounded up to {due}");
                Assert.True(total - due < 0.05m, $"{total} rounded down too far to {due}");
                Assert.Equal(total - due, adjustment);
                Assert.Equal((cents % 5) / 100m, adjustment); // 0–4 → 0, 5–9 → 5
            }
        }
    }

    [Theory]
    [InlineData("20.53", "20.50", "0.03")]
    [InlineData("20.55", "20.55", "0.00")]
    [InlineData("20.59", "20.55", "0.04")]
    [InlineData("0.04", "0.00", "0.04")]
    public void The_spec_examples(string total, string due, string adjustment) =>
        Assert.Equal((decimal.Parse(due, System.Globalization.CultureInfo.InvariantCulture), decimal.Parse(adjustment, System.Globalization.CultureInfo.InvariantCulture)),
            CashRounding.Round(decimal.Parse(total, System.Globalization.CultureInfo.InvariantCulture), 0.05m));

    [Fact]
    public void Another_increment_from_the_store_settings_is_used() =>
        Assert.Equal((20.50m, 0.03m), CashRounding.Round(20.53m, 0.10m));
}
