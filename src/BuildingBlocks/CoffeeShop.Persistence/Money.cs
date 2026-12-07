namespace CoffeeShop.Persistence;

/// <summary>
/// An amount with its ISO 4217 currency. Stored as <c>&lt;name&gt;_amount numeric(12,2)</c> and
/// <c>&lt;name&gt;_currency char(3)</c>. Arithmetic throws when currencies differ.
/// </summary>
public readonly record struct Money(decimal Amount, string Currency)
{
    /// <summary>US dollars, rounded to cents (half away from zero).</summary>
    public static Money Usd(decimal amount) => new(decimal.Round(amount, 2, MidpointRounding.AwayFromZero), "USD");

    /// <summary>Zero in <paramref name="currency"/>.</summary>
    public static Money Zero(string currency) => new(0m, currency);

    public static Money operator +(Money left, Money right) => new(left.Amount + right.Amount, SameCurrency(left, right));

    public static Money operator -(Money left, Money right) => new(left.Amount - right.Amount, SameCurrency(left, right));

    public static Money operator *(Money money, int quantity) => money with { Amount = money.Amount * quantity };

    public static Money operator *(int quantity, Money money) => money * quantity;

    /// <summary>Same as <c>+</c>, for languages without operator overloading.</summary>
    public static Money Add(Money left, Money right) => left + right;

    /// <summary>Same as <c>-</c>.</summary>
    public static Money Subtract(Money left, Money right) => left - right;

    /// <summary>Same as <c>*</c>.</summary>
    public static Money Multiply(Money money, int quantity) => money * quantity;

    /// <inheritdoc />
    public override string ToString() => $"{Amount:0.00} {Currency}";

    private static string SameCurrency(Money left, Money right) =>
        string.Equals(left.Currency, right.Currency, StringComparison.Ordinal)
            ? left.Currency
            : throw new InvalidOperationException($"Cannot combine {left.Currency} and {right.Currency}.");
}
