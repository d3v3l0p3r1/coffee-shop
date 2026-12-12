using CoffeeShop.Loyalty.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CoffeeShop.Ordering.Features.Orders;

/// <summary>
/// Applies a reserved loyalty reward to an order (T36). Ordering reads the redemption through
/// <see cref="ILoyaltyQueries"/> (read-only, allowed across modules) and turns it into an ordinary discount: a free item
/// is one unit off the first matching line without a discount, an amount is the order discount. Loyalty is optional,
/// so a host without it answers 400.
/// </summary>
internal static class LoyaltyRewards
{
    /// <summary>The redemption the order may use, or the response that says why not.</summary>
    public static async Task<(RedemptionDto? Redemption, IResult? Error)> CheckAsync(
        IServiceProvider services, CreateOrderRequest body, Guid storeId, DateTimeOffset now, CancellationToken ct)
    {
        if (body.LoyaltyRedemptionId is not { } id)
        {
            return (null, null);
        }

        if (services.GetService(typeof(ILoyaltyQueries)) is not ILoyaltyQueries loyalty)
        {
            return (null, Invalid("Loyalty is not switched on for this shop."));
        }

        if (await loyalty.GetRedemptionAsync(id, ct) is not { } redemption)
        {
            return (null, Invalid("Unknown reward redemption."));
        }

        if (body.CustomerId != redemption.CustomerId)
        {
            return (null, Invalid("The order must be for the customer who redeemed the reward (customerId)."));
        }

        if (redemption.StoreId != storeId)
        {
            return (null, Conflict("The reward belongs to another store."));
        }

        var ownOrder = redemption.OrderId == body.OrderId;
        var usable = redemption.Status switch
        {
            RedemptionStatus.Reserved => ownOrder || (redemption.OrderId is null && redemption.ExpiresAt > now),
            RedemptionStatus.Confirmed => ownOrder,
            _ => false,
        };
        if (!usable)
        {
            return (null, Conflict("The reward hold has expired or another order used it; redeem it again."));
        }

        if (redemption.DiscountType == RewardDiscountType.Amount && body.OrderDiscount is not null)
        {
            return (null, Invalid("An amount reward is the order discount; remove the other order discount."));
        }

        return (redemption, null);
    }

    /// <summary>The pricing input with the reward applied, or why it does not fit the order.</summary>
    public static (PricingInput? Input, IResult? Error) Apply(PricingInput input, PricedOrder priced, RedemptionDto redemption)
    {
        if (redemption.DiscountType == RewardDiscountType.Amount)
        {
            return (input with { OrderDiscount = new Discount(DiscountType.Amount, redemption.DiscountValue ?? 0m) }, null);
        }

        var target = input.Lines.FirstOrDefault(l => l.MenuItemId == redemption.MenuItemId && l.Discount is null);
        var line = target is null ? null : priced.Lines.FirstOrDefault(l => l.LineId == target.LineId);
        if (target is null || line is null || line.Quantity < 1)
        {
            return (null, Conflict($"Add the reward's item ({redemption.RewardName}) to the order first."));
        }

        var unit = decimal.Round(line.LineGross / line.Quantity, 2, MidpointRounding.AwayFromZero);
        var lines = input.Lines.Select(l => ReferenceEquals(l, target) ? l with { Discount = new Discount(DiscountType.Amount, unit) } : l).ToList();
        return (input with { Lines = lines }, null);
    }

    private static ValidationProblem Invalid(string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["loyaltyRedemptionId"] = [message] });

    private static ProblemHttpResult Conflict(string message) => TypedResults.Problem(message, statusCode: StatusCodes.Status409Conflict);
}
