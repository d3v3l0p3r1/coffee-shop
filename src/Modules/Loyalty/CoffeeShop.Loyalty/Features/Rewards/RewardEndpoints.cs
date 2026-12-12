using CoffeeShop.Loyalty.Contracts;
using CoffeeShop.Loyalty.Features.Customers;
using CoffeeShop.Loyalty.Features.Points;
using CoffeeShop.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Loyalty.Features.Rewards;

/// <summary>
/// Rewards and redemptions (T36). <c>/rewards</c> and <c>/redemptions</c> serve a signed-in customer and the counter
/// (policy <c>CustomerOrCashier</c>); <c>/admin/rewards</c> is for managers of the store (policy <c>Manager</c>, audited).
/// </summary>
internal static class RewardEndpoints
{
    public const string Path = $"/api/{LoyaltyModule.Name}";

    public static void MapRewards(this IEndpointRouteBuilder app)
    {
        var shared = app.MapGroup(Path).WithTags(LoyaltyModule.Name).RequireAuthorization(CoffeeShopPolicies.CustomerOrCashier);
        shared.MapGet("/rewards", List);
        shared.MapPost("/rewards/{id:guid}/redeem", Redeem);
        shared.MapDelete("/redemptions/{id:guid}", Release);

        var admin = app.MapGroup($"{Path}/admin/rewards").WithTags(LoyaltyModule.Name).RequireAuthorization(CoffeeShopPolicies.Manager);
        admin.MapGet("/", AdminList);
        admin.MapPost("/", Create);
        admin.MapPut("/{id:guid}", Update);
        admin.MapDelete("/{id:guid}", Delete);
    }

    /// <summary>Active rewards of a store: the caller's store for staff, <c>storeId</c> for a customer.</summary>
    private static async Task<IResult> List(Guid? storeId, LoyaltyDbContext db, ICurrentUser user, CancellationToken ct)
    {
        var store = user.IsCustomer ? storeId : user.StoreId;
        if (store is not { } id)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["storeId"] = ["Name the store."] });
        }

        var rewards = await db.Rewards.IgnoreQueryFilters().AsNoTracking()
            .Where(r => r.StoreId == id && r.IsActive).OrderBy(r => r.PointsCost).ThenBy(r => r.Name).ToListAsync(ct);
        return TypedResults.Ok(rewards.Select(RewardDto.From).ToList());
    }

    /// <summary>
    /// Holds the reward's points for <see cref="LoyaltyOptions.ReservationTime"/>; the order that uses it passes the
    /// returned id as <c>loyaltyRedemptionId</c>. 409 when the available points do not cover it. The balance row is
    /// touched, so two redeems at once cannot both spend the same points.
    /// </summary>
    private static async Task<IResult> Redeem(
        Guid id, RedeemRequest? body, LoyaltyDbContext db, ICurrentUser user, IOptions<LoyaltyOptions> options, TimeProvider clock, CancellationToken ct)
    {
        Guid customerId;
        if (user.IsCustomer)
        {
            if (await CustomerEndpoints.FindAsync(db, user, ct) is not { } self)
            {
                return TypedResults.Problem("Create a loyalty profile first.", statusCode: StatusCodes.Status404NotFound);
            }

            customerId = self.Id;
        }
        else if (body?.CustomerId is { } looked && await db.Customers.AnyAsync(c => c.Id == looked && c.Status == CustomerStatus.Active, ct))
        {
            customerId = looked;
        }
        else
        {
            return TypedResults.Problem("Look the customer up first.", statusCode: StatusCodes.Status404NotFound);
        }

        var reward = await db.Rewards.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(r => r.Id == id && r.IsActive, ct);
        if (reward is null || (!user.IsCustomer && reward.StoreId != user.StoreId))
        {
            return TypedResults.NotFound();
        }

        var now = clock.GetUtcNow();
        var (_, available) = await Ledger.GetAsync(db, customerId, ct);
        var balance = await db.Balances.FindAsync([customerId], ct);
        if (balance is null || available < reward.PointsCost)
        {
            return TypedResults.Problem(
                $"{reward.Name} needs {reward.PointsCost} points; {Math.Max(0, available)} available.", statusCode: StatusCodes.Status409Conflict);
        }

        balance.UpdatedAt = now; // new xmin: a concurrent redeem for this customer fails instead of double spending
        var redemption = new Redemption
        {
            CustomerId = customerId,
            StoreId = reward.StoreId,
            RewardId = reward.Id,
            RewardName = reward.Name,
            PointsCost = reward.PointsCost,
            DiscountType = reward.DiscountType,
            DiscountValue = reward.DiscountValue,
            MenuItemId = reward.MenuItemId,
            Status = RedemptionStatus.Reserved,
            ReservedAt = now,
            ExpiresAt = now + options.Value.ReservationTime,
        };
        db.Redemptions.Add(redemption);
        if (await db.Customers.FindAsync([customerId], ct) is { } customer)
        {
            customer.LastActivityAt = now;
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return TypedResults.Problem("Points changed at the same time; try again.", statusCode: StatusCodes.Status409Conflict);
        }

        return TypedResults.Created($"{Path}/redemptions/{redemption.Id}", redemption.ToDto());
    }

    /// <summary>Gives a reservation back before an order uses it (the customer changed their mind). Idempotent.</summary>
    private static async Task<IResult> Release(Guid id, LoyaltyDbContext db, ICurrentUser user, TimeProvider clock, CancellationToken ct)
    {
        var redemption = await db.Redemptions.FindAsync([id], ct);
        if (redemption is null)
        {
            return TypedResults.NotFound();
        }

        if (user.IsCustomer)
        {
            if (await CustomerEndpoints.FindAsync(db, user, ct) is not { } self || self.Id != redemption.CustomerId)
            {
                return TypedResults.NotFound();
            }
        }
        else if (redemption.StoreId != user.StoreId)
        {
            return TypedResults.NotFound();
        }

        if (redemption.Status == RedemptionStatus.Released)
        {
            return TypedResults.Ok(redemption.ToDto());
        }

        if (redemption.Status == RedemptionStatus.Confirmed || redemption.OrderId is not null)
        {
            return TypedResults.Problem("An order uses this reward; cancel the order instead.", statusCode: StatusCodes.Status409Conflict);
        }

        redemption.Status = RedemptionStatus.Released;
        redemption.ReleasedAt = clock.GetUtcNow();
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return TypedResults.Problem("The reward changed at the same time; try again.", statusCode: StatusCodes.Status409Conflict);
        }

        return TypedResults.Ok(redemption.ToDto());
    }

    private static async Task<IResult> AdminList(LoyaltyDbContext db, CancellationToken ct)
    {
        var rewards = await db.Rewards.AsNoTracking().OrderBy(r => r.PointsCost).ThenBy(r => r.Name).ToListAsync(ct);
        return TypedResults.Ok(rewards.Select(RewardDto.From).ToList());
    }

    private static async Task<IResult> Create(RewardRequest body, LoyaltyDbContext db, ICurrentUser user, CancellationToken ct)
    {
        if (user.StoreId is null)
        {
            return NoStore();
        }

        if (Validate(body) is { } errors)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var reward = new Reward();
        Apply(reward, body);
        db.Rewards.Add(reward); // store, created/updated columns filled on save
        await db.SaveChangesAsync(ct);
        return TypedResults.Created($"{Path}/admin/rewards/{reward.Id}", RewardDto.From(reward));
    }

    private static async Task<IResult> Update(Guid id, RewardRequest body, LoyaltyDbContext db, CancellationToken ct)
    {
        if (Validate(body) is { } errors)
        {
            return TypedResults.ValidationProblem(errors);
        }

        if (await db.Rewards.SingleOrDefaultAsync(r => r.Id == id, ct) is not { } reward)
        {
            return TypedResults.NotFound();
        }

        Apply(reward, body); // open redemptions keep the terms they were taken with
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return TypedResults.Problem("The reward changed at the same time; reload it.", statusCode: StatusCodes.Status409Conflict);
        }

        return TypedResults.Ok(RewardDto.From(reward));
    }

    private static async Task<IResult> Delete(Guid id, LoyaltyDbContext db, CancellationToken ct)
    {
        if (await db.Rewards.SingleOrDefaultAsync(r => r.Id == id, ct) is not { } reward)
        {
            return TypedResults.NotFound();
        }

        db.Rewards.Remove(reward); // redemptions copied the terms; the audit log keeps the deleted row
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private static void Apply(Reward reward, RewardRequest body)
    {
        reward.Name = body.Name.Trim();
        reward.PointsCost = body.PointsCost;
        reward.DiscountType = body.DiscountType;
        reward.DiscountValue = body.DiscountType == RewardDiscountType.Amount ? body.DiscountValue : null;
        reward.MenuItemId = body.DiscountType == RewardDiscountType.FreeItem ? body.MenuItemId : null;
        reward.IsActive = body.IsActive;
    }

    private static Dictionary<string, string[]>? Validate(RewardRequest body)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(body.Name) || body.Name.Trim().Length > Reward.MaxName)
        {
            errors["name"] = [$"1 to {Reward.MaxName} characters."];
        }

        if (body.PointsCost is < 1 or > 100_000)
        {
            errors["pointsCost"] = ["1 to 100000 points."];
        }

        if (!Enum.IsDefined(body.DiscountType))
        {
            errors["discountType"] = ["FreeItem or Amount."];
        }
        else if (body.DiscountType == RewardDiscountType.FreeItem && body.MenuItemId is null)
        {
            errors["menuItemId"] = ["A free-item reward names the menu item."];
        }
        else if (body.DiscountType == RewardDiscountType.Amount
            && (body.DiscountValue is not { } value || value <= 0 || value > 1000 || decimal.Round(value, 2) != value))
        {
            errors["discountValue"] = ["An amount reward gives 0.01 to 1000.00 off."];
        }

        return errors.Count > 0 ? errors : null;
    }

    private static ProblemHttpResult NoStore() => TypedResults.Problem(
        "Your sign-in is not tied to a store.", statusCode: StatusCodes.Status403Forbidden);
}
