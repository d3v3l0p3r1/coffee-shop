using CoffeeShop.Loyalty.Contracts;
using CoffeeShop.Persistence;

namespace CoffeeShop.Loyalty.Features.Rewards;

/// <summary>A reward of one store: a free item or an amount off, for a number of points. Managers edit them.</summary>
[Audited]
internal sealed class Reward : Entity, IStoreScoped, IAuditable, IAggregateRoot
{
    public const int MaxName = 60;

    public Guid StoreId { get; set; }

    public string Name { get; set; } = string.Empty;

    public int PointsCost { get; set; }

    public RewardDiscountType DiscountType { get; set; }

    /// <summary>Amount off, for <see cref="RewardDiscountType.Amount"/>.</summary>
    public decimal? DiscountValue { get; set; }

    /// <summary>The free item, for <see cref="RewardDiscountType.FreeItem"/>.</summary>
    public Guid? MenuItemId { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public string? UpdatedBy { get; set; }
}

/// <summary>
/// A reward taken by a customer: <see cref="RedemptionStatus.Reserved"/> for 15 minutes (or until the order it is
/// attached to is placed or cancelled), then <see cref="RedemptionStatus.Confirmed"/> (points spent) or
/// <see cref="RedemptionStatus.Released"/>. Copies the reward's terms, so editing the reward changes nothing here.
/// </summary>
internal sealed class Redemption : Entity, IAggregateRoot
{
    public Guid CustomerId { get; set; }

    public Guid StoreId { get; set; }

    public Guid RewardId { get; set; }

    public string RewardName { get; set; } = string.Empty;

    public int PointsCost { get; set; }

    public RewardDiscountType DiscountType { get; set; }

    public decimal? DiscountValue { get; set; }

    public Guid? MenuItemId { get; set; }

    public RedemptionStatus Status { get; set; }

    public Guid? OrderId { get; set; }

    public DateTimeOffset ReservedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? ConfirmedAt { get; set; }

    public DateTimeOffset? ReleasedAt { get; set; }

    public RedemptionDto ToDto() => new(
        Id, CustomerId, StoreId, RewardId, RewardName, Status, DiscountType, DiscountValue, MenuItemId, OrderId, ExpiresAt);
}
