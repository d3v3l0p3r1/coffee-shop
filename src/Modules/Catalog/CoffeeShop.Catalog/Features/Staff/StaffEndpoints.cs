using CoffeeShop.Persistence;
using CoffeeShop.Security;
using CoffeeShop.Security.StaffTokens;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Catalog.Features.Staff;

/// <summary>Staff roster, PIN sign-in on shared devices and staff management (T14).</summary>
internal static class StaffEndpoints
{
    public const string JwksPath = $"/api/{CatalogModule.Name}/.well-known/staff-jwks.json";

    public static void MapStaff(this IEndpointRouteBuilder app)
    {
        var staff = app.MapGroup($"/api/{CatalogModule.Name}/staff").WithTags(CatalogModule.Name);
        staff.MapGet("/roster", GetRoster).RequireAuthorization(CoffeeShopPolicies.Device);
        staff.MapPost("/pin-sessions", StartPinSession).RequireAuthorization(CoffeeShopPolicies.Device);
        staff.MapGet("/", List).RequireAuthorization(CoffeeShopPolicies.Manager);
        staff.MapGet("/{id:guid}", Get).RequireAuthorization(CoffeeShopPolicies.Manager);
        staff.MapPost("/", Create).RequireAuthorization(CoffeeShopPolicies.Manager);
        staff.MapPut("/{id:guid}", Update).RequireAuthorization(CoffeeShopPolicies.Manager);
        staff.MapPost("/{id:guid}/pin", SetPin).RequireAuthorization(CoffeeShopPolicies.Manager);
        app.MapStaffTokenJwks(JwksPath);
    }

    private static async Task<IResult> GetRoster(CatalogDbContext db, ICurrentStore store, CancellationToken ct)
    {
        if (store.StoreId is null)
        {
            return NoStore();
        }

        return TypedResults.Ok(await db.Staff.AsNoTracking()
            .Where(s => s.IsActive)
            .OrderBy(s => s.DisplayName)
            .Select(s => new RosterEntry(s.Id, s.DisplayName, s.Role))
            .ToListAsync(ct));
    }

    private static async Task<IResult> StartPinSession(
        PinSessionRequest body, CatalogDbContext db, ICurrentUser user, IStaffTokenService tokens, TimeProvider clock, CancellationToken ct)
    {
        if (user.StoreId is not { } storeId || user.UserObjectId is not { } deviceId)
        {
            return NoStore();
        }

        if (!PinHasher.IsValidFormat(body.Pin))
        {
            return WrongPin();
        }

        // Each attempt changes the failure counter; retry when two attempts on the same profile race (xmin).
        for (var attempt = 1; ; attempt++)
        {
            var staff = await db.Staff.SingleOrDefaultAsync(s => s.Id == body.StaffId, ct);
            if (staff is not { IsActive: true })
            {
                return WrongPin();
            }

            var now = clock.GetUtcNow();
            var check = staff.CheckPin(body.Pin!, now);
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException) when (attempt < 3)
            {
                db.ChangeTracker.Clear();
                continue;
            }

            return check switch
            {
                PinCheck.Ok => TypedResults.Ok(await IssueAsync(staff, storeId, deviceId, tokens, ct)),
                PinCheck.Locked => Locked(staff.LockedUntil!.Value, now),
                _ => WrongPin(),
            };
        }
    }

    private static async Task<PinSessionResponse> IssueAsync(StaffMember staff, Guid storeId, Guid deviceId, IStaffTokenService tokens, CancellationToken ct)
    {
        var token = await tokens.IssueAsync(staff.Id, staff.Role, storeId, deviceId, ct);
        return new PinSessionResponse(token.Token, token.ExpiresAt, new RosterEntry(staff.Id, staff.DisplayName, staff.Role));
    }

    private static async Task<IResult> List(CatalogDbContext db, ICurrentStore store, TimeProvider clock, bool? activeOnly, CancellationToken ct)
    {
        if (store.StoreId is null)
        {
            return NoStore();
        }

        var now = clock.GetUtcNow();
        var staff = await db.Staff.AsNoTracking()
            .Where(s => activeOnly != true || s.IsActive)
            .OrderBy(s => s.DisplayName)
            .ToListAsync(ct);
        return TypedResults.Ok(staff.Select(s => StaffResponse.From(s, now)).ToList());
    }

    private static async Task<IResult> Get(Guid id, CatalogDbContext db, TimeProvider clock, CancellationToken ct) =>
        await db.Staff.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, ct) is { } staff
            ? TypedResults.Ok(StaffResponse.From(staff, clock.GetUtcNow()))
            : TypedResults.NotFound();

    private static async Task<IResult> Create(
        CreateStaffRequest body, CatalogDbContext db, ICurrentStore store, ICurrentUser user, TimeProvider clock, CancellationToken ct)
    {
        if (store.StoreId is not { } storeId)
        {
            return NoStore();
        }

        var errors = StaffValidator.Validate(body.DisplayName, body.Role, body.Pin, pinRequired: true);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        if (!StaffValidator.MayManage(user, body.Role!))
        {
            return TypedResults.Forbid();
        }

        var id = body.Id ?? Guid.CreateVersion7();
        var now = clock.GetUtcNow();
        if (await db.Staff.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, ct) is { } existing)
        {
            // Repeated create with the same client id: the original result, not a duplicate.
            return existing.StoreId == storeId
                ? TypedResults.Ok(StaffResponse.From(existing, now))
                : TypedResults.Conflict();
        }

        var staff = new StaffMember(id)
        {
            StoreId = storeId,
            DisplayName = body.DisplayName!.Trim(),
            Role = body.Role!,
            EntraObjectId = body.EntraObjectId,
        };
        staff.SetPin(body.Pin!, now);
        db.Staff.Add(staff);
        await db.SaveChangesAsync(ct);
        return TypedResults.Created($"/api/{CatalogModule.Name}/staff/{staff.Id}", StaffResponse.From(staff, now));
    }

    private static async Task<IResult> Update(
        Guid id, UpdateStaffRequest body, CatalogDbContext db, ICurrentUser user, TimeProvider clock, CancellationToken ct)
    {
        var errors = StaffValidator.Validate(body.DisplayName, body.Role, pin: null, pinRequired: false);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        if (await db.Staff.SingleOrDefaultAsync(s => s.Id == id, ct) is not { } staff)
        {
            return TypedResults.NotFound();
        }

        if (!StaffValidator.MayManage(user, staff.Role) || !StaffValidator.MayManage(user, body.Role!))
        {
            return TypedResults.Forbid();
        }

        staff.DisplayName = body.DisplayName!.Trim();
        staff.Role = body.Role!;
        staff.IsActive = body.IsActive;
        staff.EntraObjectId = body.EntraObjectId;
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(StaffResponse.From(staff, clock.GetUtcNow()));
    }

    private static async Task<IResult> SetPin(
        Guid id, SetPinRequest body, CatalogDbContext db, ICurrentUser user, TimeProvider clock, CancellationToken ct)
    {
        if (!PinHasher.IsValidFormat(body.Pin))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["pin"] = ["4 to 6 digits."] });
        }

        if (await db.Staff.SingleOrDefaultAsync(s => s.Id == id, ct) is not { } staff)
        {
            return TypedResults.NotFound();
        }

        if (!StaffValidator.MayManage(user, staff.Role))
        {
            return TypedResults.Forbid();
        }

        staff.SetPin(body.Pin!, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private static ProblemHttpResult NoStore() => TypedResults.Problem(
        "The account has no store: device and staff accounts need the store attribute; owners send X-Store-Id.",
        statusCode: StatusCodes.Status400BadRequest);

    private static ProblemHttpResult WrongPin() => TypedResults.Problem("Wrong staff member or PIN.", statusCode: StatusCodes.Status401Unauthorized);

    private static ProblemHttpResult Locked(DateTimeOffset until, DateTimeOffset now)
    {
        var seconds = (int)Math.Ceiling((until - now).TotalSeconds);
        return TypedResults.Problem(
            $"Too many wrong PINs. Try again in {Math.Max(seconds, 1)} seconds or ask a manager to reset the PIN.",
            statusCode: StatusCodes.Status423Locked,
            extensions: new Dictionary<string, object?> { ["lockedUntil"] = until, ["retryAfter"] = Math.Max(seconds, 1) });
    }
}
