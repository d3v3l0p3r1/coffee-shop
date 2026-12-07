namespace CoffeeShop.Payments;

internal sealed record ChargeResult(bool Succeeded, string? ProviderReference, string? FailureReason);

/// <summary>Seam for the card provider. Stripe Terminal is chosen (D10) and arrives in T23.</summary>
internal interface IPaymentGateway
{
    Task<ChargeResult> ChargeAsync(Guid orderId, decimal amount, string currency, CancellationToken cancellationToken);
    Task RefundAsync(string providerReference, decimal amount, CancellationToken cancellationToken);
}

/// <summary>Development stand-in that approves every charge.</summary>
internal sealed class FakePaymentGateway : IPaymentGateway
{
    public Task<ChargeResult> ChargeAsync(Guid orderId, decimal amount, string currency, CancellationToken cancellationToken) =>
        Task.FromResult(amount > 0
            ? new ChargeResult(true, $"fake_{Guid.NewGuid():N}", null)
            : new ChargeResult(false, null, "Amount must be positive."));

    public Task RefundAsync(string providerReference, decimal amount, CancellationToken cancellationToken) => Task.CompletedTask;
}
