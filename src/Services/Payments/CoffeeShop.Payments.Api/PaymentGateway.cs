namespace CoffeeShop.Payments.Api;

public sealed record ChargeResult(bool Succeeded, string? ProviderReference, string? FailureReason);

/// <summary>Seam for the real card provider (Stripe, Adyen, SumUp...). Not chosen yet.</summary>
public interface IPaymentGateway
{
    Task<ChargeResult> ChargeAsync(Guid orderId, decimal amount, string currency, CancellationToken cancellationToken);
    Task RefundAsync(string providerReference, decimal amount, CancellationToken cancellationToken);
}

/// <summary>Development stand-in that approves every charge.</summary>
public sealed class FakePaymentGateway : IPaymentGateway
{
    public Task<ChargeResult> ChargeAsync(Guid orderId, decimal amount, string currency, CancellationToken cancellationToken) =>
        Task.FromResult(amount > 0
            ? new ChargeResult(true, $"fake_{Guid.NewGuid():N}", null)
            : new ChargeResult(false, null, "Amount must be positive."));

    public Task RefundAsync(string providerReference, decimal amount, CancellationToken cancellationToken) => Task.CompletedTask;
}
