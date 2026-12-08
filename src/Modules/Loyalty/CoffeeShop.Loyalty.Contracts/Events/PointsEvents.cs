using CoffeeShop.Messaging;

namespace CoffeeShop.Loyalty.Contracts.Events;

/// <summary>Topics owned by the Loyalty module (phase 2).</summary>
public static class LoyaltyTopics
{
    /// <summary>Points events, key = customerId, 2 partitions.</summary>
    public const string PointsEvents = "loyalty.points-events.v1";
}

/// <summary>Points earned for an order. Key = customerId.</summary>
[EventType("coffeeshop.loyalty.PointsEarned.v1", Topic = LoyaltyTopics.PointsEvents)]
public sealed record PointsEarned(Guid CustomerId, Guid OrderId, int Points, int Balance) : IntegrationEvent;

/// <summary>Points taken back after a refund. Key = customerId.</summary>
[EventType("coffeeshop.loyalty.PointsReversed.v1", Topic = LoyaltyTopics.PointsEvents)]
public sealed record PointsReversed(Guid CustomerId, Guid OrderId, int Points, int Balance) : IntegrationEvent;

/// <summary>A reward was redeemed on an order. Key = customerId.</summary>
[EventType("coffeeshop.loyalty.RewardRedeemed.v1", Topic = LoyaltyTopics.PointsEvents)]
public sealed record RewardRedeemed(Guid CustomerId, Guid RedemptionId, Guid RewardId, Guid OrderId, int Points, int Balance) : IntegrationEvent;
