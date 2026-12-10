using CoffeeShop.Payments.Features.DayClose;
using CoffeeShop.Persistence;
using CoffeeShop.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CoffeeShop.Payments.Features.Drawers;

/// <summary>Cash drawer sessions (T24): open with a float, paid in/out, close with a count.</summary>
internal static class DrawerEndpoints
{
    public const string Path = $"/api/{PaymentsModule.Name}/drawer-sessions";

    /// <summary>Problem type of a 409 when cash needs an open drawer on this device.</summary>
    public const string DrawerClosed = "https://coffeeshop/problems/drawer-closed";

    public static void MapDrawers(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup(Path).WithTags(PaymentsModule.Name);
        group.MapPost("", OpenAsync).RequireAuthorization(CoffeeShopPolicies.Cashier);
        group.MapGet("/current", CurrentAsync).RequireAuthorization(CoffeeShopPolicies.Cashier);
        group.MapGet("/{id:guid}", GetAsync).RequireAuthorization(CoffeeShopPolicies.Cashier);
        group.MapGet("/{id:guid}/movements", MovementsAsync).RequireAuthorization(CoffeeShopPolicies.Cashier);
        group.MapPost("/{id:guid}/movements", AddMovementAsync).RequireAuthorization(CoffeeShopPolicies.Cashier);
        group.MapPost("/{id:guid}/close", CloseAsync).RequireAuthorization(CoffeeShopPolicies.Manager);
        group.MapPost("/{id:guid}/reopen", ReopenAsync).RequireAuthorization(CoffeeShopPolicies.Manager);
    }

    /// <summary>A manager by role, or a cashier with a manager's override token.</summary>
    public static bool IsManager(ICurrentUser user) =>
        CoffeeShopPolicies.Roles[CoffeeShopPolicies.Manager].Any(user.IsInRole) || user.OverrideStaffId is not null;

    /// <summary>Takes the session's row lock until the transaction ends, so a sale and a close never interleave.</summary>
    public static Task LockAsync(PaymentsDbContext db, Guid sessionId, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT 1 FROM drawer_sessions WHERE id = {sessionId} FOR UPDATE", ct);

    public static async Task<DrawerSessionResponse> ResponseAsync(PaymentsDbContext db, DrawerSession session, CancellationToken ct)
    {
        var sums = await db.CashMovements.Where(m => m.DrawerSessionId == session.Id)
            .GroupBy(m => m.Type).Select(g => new { Type = g.Key, Amount = g.Sum(m => m.Amount) }).ToListAsync(ct);
        decimal Sum(CashMovementType type) => sums.Where(s => s.Type == type).Sum(s => s.Amount);
        var expected = session.OpeningFloat + sums.Sum(s => s.Amount);
        return new DrawerSessionResponse(
            session.Id, session.DeviceId, session.OpenedAt, session.OpenedByStaffId, session.OpeningFloat,
            Sum(CashMovementType.Sale), Sum(CashMovementType.PaidIn), -Sum(CashMovementType.PaidOut), -Sum(CashMovementType.Refund), expected,
            session.ClosedAt, session.ClosedByStaffId, session.CountedAmount, session.Variance, session.Notes);
    }

    /// <summary>Opens a drawer on the caller's device. Idempotent on the id; a second open drawer on the device is 409.</summary>
    private static async Task<IResult> OpenAsync(
        OpenDrawerRequest body, PaymentsDbContext db, ICurrentStore store, ICurrentUser user, TimeProvider clock, CancellationToken ct)
    {
        if (body.Id == Guid.Empty || body.OpeningFloat is not { } openingFloat || !IsCash(openingFloat, allowZero: true))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["openingFloat"] = ["id and openingFloat (0 or more, cents at most) are required."] });
        }

        if (user.DeviceId is not { } device)
        {
            return TypedResults.Problem("A drawer is opened on a POS device.", statusCode: StatusCodes.Status400BadRequest);
        }

        if (await db.DrawerSessions.SingleOrDefaultAsync(s => s.Id == body.Id, ct) is { } existing)
        {
            return existing.DeviceId == device && existing.OpeningFloat == openingFloat
                ? TypedResults.Ok(await ResponseAsync(db, existing, ct))
                : TypedResults.Problem("This drawer session id is already used.", statusCode: StatusCodes.Status409Conflict);
        }

        var session = new DrawerSession
        {
            Id = body.Id,
            StoreId = store.StoreId!.Value,
            DeviceId = device,
            OpenedAt = clock.GetUtcNow(),
            OpenedByStaffId = user.StaffId,
            OpeningFloat = openingFloat,
        };
        db.DrawerSessions.Add(session);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return TypedResults.Problem("This device already has an open drawer; close it first.", statusCode: StatusCodes.Status409Conflict);
        }

        return TypedResults.Created($"{Path}/{session.Id}", await ResponseAsync(db, session, ct));
    }

    /// <summary>The open drawer of the caller's device with its running expected cash; 404 when none is open.</summary>
    private static async Task<IResult> CurrentAsync(PaymentsDbContext db, ICurrentUser user, CancellationToken ct) =>
        user.DeviceId is { } device && await db.DrawerSessions.AsNoTracking().SingleOrDefaultAsync(s => s.DeviceId == device && s.ClosedAt == null, ct) is { } session
            ? TypedResults.Ok(await ResponseAsync(db, session, ct))
            : TypedResults.NotFound();

    private static async Task<IResult> GetAsync(Guid id, PaymentsDbContext db, CancellationToken ct) =>
        await db.DrawerSessions.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, ct) is { } session
            ? TypedResults.Ok(await ResponseAsync(db, session, ct))
            : TypedResults.NotFound();

    private static async Task<IResult> MovementsAsync(Guid id, PaymentsDbContext db, CancellationToken ct)
    {
        if (!await db.DrawerSessions.AnyAsync(s => s.Id == id, ct))
        {
            return TypedResults.NotFound();
        }

        var movements = await db.CashMovements.AsNoTracking().Where(m => m.DrawerSessionId == id).OrderBy(m => m.At)
            .Select(m => new CashMovementResponse(m.Id, m.Type, m.Amount, m.OrderId, m.StaffId, m.Reason, m.At)).ToListAsync(ct);
        return TypedResults.Ok(movements);
    }

    /// <summary>Paid in / paid out with a reason (a manager, or a cashier with an override token). Idempotent on the id.</summary>
    private static async Task<IResult> AddMovementAsync(
        Guid id, DrawerMovementRequest body, PaymentsDbContext db, ICurrentStore store, ICurrentUser user, TimeProvider clock, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (body.Type is not (CashMovementType.PaidIn or CashMovementType.PaidOut))
        {
            errors["type"] = ["PaidIn or PaidOut."];
        }

        if (body.Amount is not { } amount || !IsCash(amount, allowZero: false))
        {
            errors["amount"] = ["More than zero, cents at most."];
        }

        if (string.IsNullOrWhiteSpace(body.Reason) || body.Reason.Length > 200)
        {
            errors["reason"] = ["A reason is required (200 characters at most)."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        if (!IsManager(user))
        {
            return TypedResults.Problem("Paid in and paid out need a manager (role or override token).", statusCode: StatusCodes.Status403Forbidden);
        }

        var movementId = body.Id is { } given && given != Guid.Empty ? given : Guid.CreateVersion7();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(db, id, ct);
        if (await db.DrawerSessions.SingleOrDefaultAsync(s => s.Id == id, ct) is not { } session)
        {
            return TypedResults.NotFound();
        }

        if (await db.CashMovements.AnyAsync(m => m.Id == movementId, ct))
        {
            return TypedResults.Ok(await ResponseAsync(db, session, ct)); // the same request again
        }

        if (!session.IsOpen)
        {
            return TypedResults.Problem("The drawer is closed.", statusCode: StatusCodes.Status409Conflict, type: DrawerClosed);
        }

        db.CashMovements.Add(new CashMovement
        {
            Id = movementId,
            StoreId = store.StoreId!.Value,
            DrawerSessionId = session.Id,
            Type = body.Type!.Value,
            Amount = body.Type == CashMovementType.PaidOut ? -body.Amount!.Value : body.Amount!.Value,
            StaffId = user.OverrideStaffId ?? user.StaffId,
            Reason = body.Reason!.Trim(),
            At = clock.GetUtcNow(),
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return TypedResults.Ok(await ResponseAsync(db, session, ct));
    }

    /// <summary>Counts the drawer: stores expected and variance (counted − expected). Closing again with the same count is harmless.</summary>
    private static async Task<IResult> CloseAsync(
        Guid id, CloseDrawerRequest body, PaymentsDbContext db, ICurrentUser user, TimeProvider clock, CancellationToken ct)
    {
        if (body.CountedAmount is not { } counted || !IsCash(counted, allowZero: true) || body.Notes?.Length > 500)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["countedAmount"] = ["countedAmount (0 or more, cents at most) is required; notes 500 characters at most."] });
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(db, id, ct);
        if (await db.DrawerSessions.SingleOrDefaultAsync(s => s.Id == id, ct) is not { } session)
        {
            return TypedResults.NotFound();
        }

        if (!session.IsOpen)
        {
            return session.CountedAmount == counted
                ? TypedResults.Ok(await ResponseAsync(db, session, ct))
                : TypedResults.Problem("The drawer is already closed with another count.", statusCode: StatusCodes.Status409Conflict);
        }

        var expected = (await ResponseAsync(db, session, ct)).Expected;
        session.ClosedAt = clock.GetUtcNow();
        session.ClosedByStaffId = user.StaffId;
        session.CountedAmount = counted;
        session.ExpectedAmount = expected;
        session.Variance = counted - expected;
        session.Notes = string.IsNullOrWhiteSpace(body.Notes) ? null : body.Notes.Trim();
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return TypedResults.Ok(await ResponseAsync(db, session, ct));
    }

    /// <summary>
    /// Opens a closed drawer again to enter paper sales of that day (T24); it must be counted again. Refused while its device
    /// has another open drawer.
    /// </summary>
    private static async Task<IResult> ReopenAsync(Guid id, PaymentsDbContext db, DayCloseService days, CancellationToken ct)
    {
        if (await db.DrawerSessions.SingleOrDefaultAsync(s => s.Id == id, ct) is not { } session)
        {
            return TypedResults.NotFound();
        }

        if (session.IsOpen)
        {
            return TypedResults.Ok(await ResponseAsync(db, session, ct));
        }

        var date = (await days.StoreAsync(session.StoreId, ct)).BusinessDate(session.OpenedAt);
        if (await days.IsClosedAsync(date, ct))
        {
            return TypedResults.Problem(
                $"{date:yyyy-MM-dd} is closed; an owner reopens the day first.", statusCode: StatusCodes.Status409Conflict, type: DayCloseEndpoints.DayClosed);
        }

        session.ClosedAt = null;
        session.ClosedByStaffId = null;
        session.CountedAmount = null;
        session.ExpectedAmount = null;
        session.Variance = null;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return TypedResults.Problem("This device has another open drawer; close it first.", statusCode: StatusCodes.Status409Conflict);
        }

        return TypedResults.Ok(await ResponseAsync(db, session, ct));
    }

    public static bool IsCash(decimal amount, bool allowZero) =>
        (allowZero ? amount >= 0 : amount > 0) && amount == decimal.Round(amount, 2) && amount < 1_000_000m;
}
