namespace CoffeeShop.Loyalty.Contracts;

/// <summary>
/// Read-only queries other modules may run against the Loyalty module (T36). In-process today; after an extraction
/// (T44) an internal HTTP API with managed identity authentication. Loyalty is optional (off by default), so callers
/// resolve this with <c>GetService</c> and treat a missing service as "loyalty is off".
/// </summary>
public interface ILoyaltyQueries
{
    /// <summary>A reward redemption, for Ordering to check and price it; <see langword="null"/> when unknown.</summary>
    Task<RedemptionDto?> GetRedemptionAsync(Guid redemptionId, CancellationToken cancellationToken);

    /// <summary>
    /// How to reach a customer (Notifications, T38), or <see langword="null"/> when the customer is unknown or erased.
    /// The only way personal data leaves the Loyalty module; never put it in an event or another schema.
    /// </summary>
    Task<ContactDto?> GetCustomerContactAsync(Guid customerId, CancellationToken cancellationToken);

    /// <summary>How to reach the guest of an online order without an account (T37), or <see langword="null"/>.</summary>
    Task<ContactDto?> GetGuestContactAsync(Guid orderId, CancellationToken cancellationToken);
}

/// <summary>State of a redemption.</summary>
public enum RedemptionStatus
{
    /// <summary>Points held for 15 minutes, or until the order it is attached to is placed or cancelled.</summary>
    Reserved,

    /// <summary>The order was placed: points taken.</summary>
    Confirmed,

    /// <summary>Expired or the order was cancelled: points free again.</summary>
    Released,
}

/// <summary>What a reward gives.</summary>
public enum RewardDiscountType
{
    /// <summary>One unit of <see cref="RedemptionDto.MenuItemId"/> free.</summary>
    FreeItem,

    /// <summary><see cref="RedemptionDto.DiscountValue"/> off the order.</summary>
    Amount,
}

/// <summary>A redemption as Ordering needs it.</summary>
/// <param name="Id">The <c>loyaltyRedemptionId</c> an order passes.</param>
/// <param name="CustomerId">Whose points it spends; the order must be for this customer.</param>
/// <param name="StoreId">Store of the reward; the order must be in this store.</param>
/// <param name="RewardId">The reward it was taken from.</param>
/// <param name="RewardName">Reward name, for the discount line.</param>
/// <param name="Status">Reserved, Confirmed or Released.</param>
/// <param name="DiscountType">Free item or amount off.</param>
/// <param name="DiscountValue">Amount off, for <see cref="RewardDiscountType.Amount"/>.</param>
/// <param name="MenuItemId">The free item, for <see cref="RewardDiscountType.FreeItem"/>.</param>
/// <param name="OrderId">The order it is attached to, once Loyalty has seen that order's <c>OrderCreated</c>.</param>
/// <param name="ExpiresAt">End of the hold while no order is attached.</param>
public sealed record RedemptionDto(
    Guid Id,
    Guid CustomerId,
    Guid StoreId,
    Guid RewardId,
    string RewardName,
    RedemptionStatus Status,
    RewardDiscountType DiscountType,
    decimal? DiscountValue,
    Guid? MenuItemId,
    Guid? OrderId,
    DateTimeOffset ExpiresAt);

/// <summary>Contact details. Only for sending what the customer asked for (receipts, order ready, marketing with consent).</summary>
public sealed record ContactDto(string? FirstName, string? Email, string? Phone, bool MarketingConsent);
