using CoffeeShop.Loyalty.Contracts;

namespace CoffeeShop.Loyalty.Features.Rewards;

/// <summary>Body of <c>POST/PUT /admin/rewards</c>.</summary>
internal sealed record RewardRequest(
    string Name, int PointsCost, RewardDiscountType DiscountType, decimal? DiscountValue, Guid? MenuItemId, bool IsActive = true);

internal sealed record RewardDto(
    Guid Id, Guid StoreId, string Name, int PointsCost, RewardDiscountType DiscountType, decimal? DiscountValue, Guid? MenuItemId, bool IsActive)
{
    public static RewardDto From(Reward r) => new(r.Id, r.StoreId, r.Name, r.PointsCost, r.DiscountType, r.DiscountValue, r.MenuItemId, r.IsActive);
}

/// <summary>Body of <c>POST /rewards/{id}/redeem</c>: a cashier names the customer they looked up; a customer sends nothing.</summary>
internal sealed record RedeemRequest(Guid? CustomerId);
