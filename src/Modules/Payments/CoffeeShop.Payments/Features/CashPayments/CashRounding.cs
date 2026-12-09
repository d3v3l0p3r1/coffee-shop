namespace CoffeeShop.Payments.Features.CashPayments;

/// <summary>
/// Customer-favourable cash rounding (NY cash law, plan §10.1): the cash due is the total rounded <b>down</b> to the
/// store's increment (0.05), never up. Example: 20.53 → 20.50, adjustment 0.03. Cards are not rounded.
/// </summary>
internal static class CashRounding
{
    public const decimal DefaultIncrement = 0.05m;

    public static (decimal Due, decimal Adjustment) Round(decimal total, decimal increment)
    {
        if (increment <= 0)
        {
            increment = 0.01m;
        }

        var due = decimal.Round(Math.Floor(total / increment) * increment, 2);
        return (due, total - due);
    }
}
