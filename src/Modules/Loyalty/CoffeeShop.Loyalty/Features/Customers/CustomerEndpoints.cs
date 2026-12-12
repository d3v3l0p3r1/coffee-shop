using System.Text.RegularExpressions;
using CoffeeShop.Loyalty.Contracts;
using CoffeeShop.Loyalty.Features.Points;
using CoffeeShop.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Loyalty.Features.Customers;

/// <summary>
/// The customer's own data under <c>/api/loyalty/me</c> (policy <c>Customer</c>) and the counter lookup
/// <c>/api/loyalty/customers/lookup</c> (policy <c>Cashier</c>). The customer is found by the token's <c>oid</c>; the
/// customer id is never taken from the request.
/// </summary>
internal static partial class CustomerEndpoints
{
    public const string Path = $"/api/{LoyaltyModule.Name}";

    public static void MapCustomers(this IEndpointRouteBuilder app)
    {
        var me = app.MapGroup($"{Path}/me").WithTags(LoyaltyModule.Name).RequireAuthorization(CoffeeShopPolicies.Customer);
        me.MapGet("/", Get);
        me.MapPut("/", Put);
        me.MapDelete("/", Delete);
        me.MapGet("/balance", GetBalance);
        me.MapGet("/history", History);
        me.MapGet("/export", Export);

        app.MapPost($"{Path}/customers/lookup", Lookup).WithTags(LoyaltyModule.Name).RequireAuthorization(CoffeeShopPolicies.Cashier);
    }

    private static async Task<IResult> Get(LoyaltyDbContext db, ICurrentUser user, CancellationToken ct)
    {
        if (await FindAsync(db, user, ct) is not { } customer)
        {
            return TypedResults.NotFound();
        }

        var (points, available) = await Ledger.GetAsync(db, customer.Id, ct);
        return TypedResults.Ok(ProfileDto.From(customer, points, available));
    }

    /// <summary>Creates the profile (terms accepted) or updates it. Phone numbers are unique among active customers.</summary>
    private static async Task<IResult> Put(
        ProfileRequest body, LoyaltyDbContext db, ICurrentUser user, IOptions<LoyaltyOptions> options, TimeProvider clock, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        var firstName = Clean(body.FirstName);
        var email = Clean(body.Email);
        var phone = NormalizePhone(body.Phone);
        if (firstName is { Length: > Customer.MaxFirstName })
        {
            errors["firstName"] = [$"At most {Customer.MaxFirstName} characters."];
        }

        if (email is not null && (email.Length > Customer.MaxEmail || !EmailPattern().IsMatch(email)))
        {
            errors["email"] = ["Not a valid email address."];
        }

        if (Clean(body.Phone) is not null && phone is null)
        {
            errors["phone"] = ["Not a valid phone number."];
        }

        var customer = await FindAsync(db, user, ct);
        if (customer is null && body.AcceptedTermsVersion != options.Value.TermsVersion)
        {
            errors["acceptedTermsVersion"] = [$"Accept the current terms ({options.Value.TermsVersion}) to create a profile."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        if (phone is not null && await db.Customers.AnyAsync(c => c.Phone == phone && c.ExternalObjectId != user.UserObjectId, ct))
        {
            return TypedResults.Problem("This phone number belongs to another profile.", statusCode: StatusCodes.Status409Conflict);
        }

        var now = clock.GetUtcNow();
        if (customer is null)
        {
            customer = new Customer
            {
                ExternalObjectId = user.UserObjectId,
                CardCode = Customer.NewCardCode(),
                Status = CustomerStatus.Active,
                CreatedAt = now,
            };
            db.Customers.Add(customer);
        }

        if (body.AcceptedTermsVersion is { } terms && terms == options.Value.TermsVersion)
        {
            customer.TermsVersion = terms;
        }

        if (body.MarketingConsent != customer.MarketingConsent)
        {
            customer.ConsentAt = now; // when the choice was made, either way
        }

        customer.FirstName = firstName;
        customer.Email = email;
        customer.Phone = phone;
        customer.MarketingConsent = body.MarketingConsent;
        customer.HomeStoreId = body.HomeStoreId ?? customer.HomeStoreId;
        customer.LastActivityAt = now;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return TypedResults.Problem("The profile changed at the same time; try again.", statusCode: StatusCodes.Status409Conflict);
        }

        var (points, available) = await Ledger.GetAsync(db, customer.Id, ct);
        return TypedResults.Ok(ProfileDto.From(customer, points, available));
    }

    /// <summary>
    /// Erases the profile (§8.4 hard deletion of personal data): name, email, phone, card code and the link to the
    /// sign-in account go; the random customer id and its anonymous ledger stay, so the totals still add up. Open
    /// reservations are released.
    /// </summary>
    private static async Task<IResult> Delete(LoyaltyDbContext db, ICurrentUser user, TimeProvider clock, CancellationToken ct)
    {
        if (await FindAsync(db, user, ct) is not { } customer)
        {
            return TypedResults.NoContent();
        }

        var now = clock.GetUtcNow();
        customer.Erase(now);
        await ReleaseReservationsAsync(db, customer.Id, now, ct);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private static async Task<IResult> GetBalance(LoyaltyDbContext db, ICurrentUser user, CancellationToken ct)
    {
        if (await FindAsync(db, user, ct) is not { } customer)
        {
            return TypedResults.NotFound();
        }

        var (points, available) = await Ledger.GetAsync(db, customer.Id, ct);
        return TypedResults.Ok(new BalanceDto(points, available));
    }

    private static async Task<IResult> History(int? limit, LoyaltyDbContext db, ICurrentUser user, CancellationToken ct)
    {
        if (await FindAsync(db, user, ct) is not { } customer)
        {
            return TypedResults.NotFound();
        }

        var take = Math.Clamp(limit ?? 50, 1, 200);
        var entries = await db.PointsEntries.AsNoTracking().Where(e => e.CustomerId == customer.Id)
            .OrderByDescending(e => e.At).ThenByDescending(e => e.Id).Take(take).ToListAsync(ct);
        return TypedResults.Ok(entries.Select(ToDto).ToList());
    }

    /// <summary>Everything Loyalty holds about the customer, as one JSON download (§10 data access).</summary>
    private static async Task<IResult> Export(LoyaltyDbContext db, ICurrentUser user, TimeProvider clock, CancellationToken ct)
    {
        if (await FindAsync(db, user, ct) is not { } customer)
        {
            return TypedResults.NotFound();
        }

        var (points, available) = await Ledger.GetAsync(db, customer.Id, ct);
        var entries = await db.PointsEntries.AsNoTracking().Where(e => e.CustomerId == customer.Id)
            .OrderBy(e => e.At).ThenBy(e => e.Id).ToListAsync(ct);
        var redemptions = await db.Redemptions.AsNoTracking().Where(r => r.CustomerId == customer.Id)
            .OrderBy(r => r.ReservedAt).ToListAsync(ct);
        var export = new
        {
            ExportedAt = clock.GetUtcNow(),
            Profile = ProfileDto.From(customer, points, available),
            customer.LastActivityAt,
            PointsHistory = entries.Select(ToDto).ToList(),
            Redemptions = redemptions.Select(r => new
            {
                r.Id,
                r.RewardId,
                r.RewardName,
                r.PointsCost,
                Status = r.Status.ToString(),
                r.OrderId,
                r.StoreId,
                r.ReservedAt,
                r.ConfirmedAt,
                r.ReleasedAt,
            }).ToList(),
        };
        return TypedResults.Json(export, statusCode: StatusCodes.Status200OK, contentType: "application/json");
    }

    /// <summary>
    /// Finds an active customer by <c>phone</c> (any common US spelling or E.164) or by the <c>code</c> behind the QR in
    /// the customer app. 404 for an unknown or erased customer. A POST with a body, not a query string, so the phone
    /// number never lands in request logs, traces or proxies.
    /// </summary>
    private static async Task<IResult> Lookup(LookupRequest body, LoyaltyDbContext db, CancellationToken ct)
    {
        var (phone, code) = (body.Phone, body.Code);
        if ((phone is null) == (code is null))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["query"] = ["Give either phone or code."] });
        }

        Customer? customer;
        if (phone is not null)
        {
            if (NormalizePhone(phone) is not { } normalized)
            {
                return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["phone"] = ["Not a valid phone number."] });
            }

            customer = await db.Customers.AsNoTracking().SingleOrDefaultAsync(c => c.Phone == normalized && c.Status == CustomerStatus.Active, ct);
        }
        else
        {
            var normalized = code!.Trim().ToUpperInvariant();
            customer = await db.Customers.AsNoTracking().SingleOrDefaultAsync(c => c.CardCode == normalized && c.Status == CustomerStatus.Active, ct);
        }

        if (customer is null)
        {
            return TypedResults.NotFound();
        }

        var (points, available) = await Ledger.GetAsync(db, customer.Id, ct);
        return TypedResults.Ok(new LookupDto(customer.Id, customer.FirstName, points, available));
    }

    internal static Task<Customer?> FindAsync(LoyaltyDbContext db, ICurrentUser user, CancellationToken ct) =>
        user.UserObjectId is { } oid
            ? db.Customers.SingleOrDefaultAsync(c => c.ExternalObjectId == oid && c.Status == CustomerStatus.Active, ct)
            : Task.FromResult<Customer?>(null);

    internal static async Task ReleaseReservationsAsync(LoyaltyDbContext db, Guid customerId, DateTimeOffset now, CancellationToken ct)
    {
        var open = await db.Redemptions.Where(r => r.CustomerId == customerId && r.Status == RedemptionStatus.Reserved && r.OrderId == null).ToListAsync(ct);
        foreach (var redemption in open)
        {
            redemption.Status = RedemptionStatus.Released;
            redemption.ReleasedAt = now;
        }
    }

    /// <summary>E.164 for a US number typed any common way (<c>(212) 555-0123</c>, <c>212.555.0123</c>, <c>+1 212…</c>); null when invalid.</summary>
    internal static string? NormalizePhone(string? phone)
    {
        if (Clean(phone) is not { } value)
        {
            return null;
        }

        var plus = value.StartsWith('+');
        var digits = new string([.. value.Where(char.IsAsciiDigit)]);
        if (!plus && digits.Length == 10)
        {
            digits = "1" + digits;
        }

        var e164 = "+" + digits;
        return E164Pattern().IsMatch(e164) && (plus || digits.Length == 11) ? e164 : null;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static HistoryEntryDto ToDto(PointsEntry e) => new(e.Id, e.At, e.Reason.ToString(), e.Delta, e.StoreId, e.OrderId, e.RedemptionId);

    [GeneratedRegex(@"^\+[1-9][0-9]{6,14}$")]
    private static partial Regex E164Pattern();

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailPattern();
}
