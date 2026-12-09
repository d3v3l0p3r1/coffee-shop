using CoffeeShop.Persistence;
using CoffeeShop.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CoffeeShop.Payments.Features.Terminals;

internal sealed record TerminalRequest(string PspReaderId, string Label, Guid? PairedDeviceId, bool IsActive = true);

/// <summary><paramref name="IsPairedWithMe"/>: paired with the calling device, so the POS picks it without asking.</summary>
internal sealed record TerminalResponse(Guid Id, string Label, Guid? PairedDeviceId, bool IsActive, bool IsPairedWithMe);

/// <summary>The store's card readers: the POS lists them, a manager registers and pairs them (audited).</summary>
internal static class TerminalEndpoints
{
    public const string Path = $"/api/{PaymentsModule.Name}/terminals";

    public static void MapTerminals(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup(Path).WithTags(PaymentsModule.Name);
        group.MapGet("/", ListAsync).RequireAuthorization(CoffeeShopPolicies.Cashier);
        group.MapPost("/", CreateAsync).RequireAuthorization(CoffeeShopPolicies.Manager);
        group.MapPut("/{id:guid}", UpdateAsync).RequireAuthorization(CoffeeShopPolicies.Manager);
    }

    /// <summary>Active readers of the caller's store (managers also see inactive ones).</summary>
    private static async Task<IResult> ListAsync(PaymentsDbContext db, ICurrentUser user, CancellationToken ct)
    {
        var manager = user.Roles.Contains(CoffeeShopRoles.Manager) || user.Roles.Contains(CoffeeShopRoles.Owner);
        var terminals = await db.Terminals.AsNoTracking().Where(t => t.IsActive || manager).OrderBy(t => t.Label).ToListAsync(ct);
        var device = user.DeviceId;
        return TypedResults.Ok(terminals.Select(t => new TerminalResponse(t.Id, t.Label, t.PairedDeviceId, t.IsActive, device is not null && t.PairedDeviceId == device)).ToList());
    }

    private static async Task<IResult> CreateAsync(TerminalRequest body, PaymentsDbContext db, ICurrentStore store, CancellationToken ct)
    {
        if (Validate(body) is { } problem)
        {
            return problem;
        }

        var terminal = new Terminal
        {
            Id = Guid.CreateVersion7(),
            StoreId = store.StoreId!.Value,
            PspReaderId = body.PspReaderId.Trim(),
            Label = body.Label.Trim(),
            PairedDeviceId = body.PairedDeviceId,
            IsActive = body.IsActive,
        };
        db.Terminals.Add(terminal);
        return await SaveAsync(db, ct) ?? TypedResults.Created($"{Path}/{terminal.Id}", Response(terminal));
    }

    private static async Task<IResult> UpdateAsync(Guid id, TerminalRequest body, PaymentsDbContext db, CancellationToken ct)
    {
        if (Validate(body) is { } problem)
        {
            return problem;
        }

        if (await db.Terminals.SingleOrDefaultAsync(t => t.Id == id, ct) is not { } terminal)
        {
            return TypedResults.NotFound();
        }

        terminal.PspReaderId = body.PspReaderId.Trim();
        terminal.Label = body.Label.Trim();
        terminal.PairedDeviceId = body.PairedDeviceId;
        terminal.IsActive = body.IsActive;
        return await SaveAsync(db, ct) ?? TypedResults.Ok(Response(terminal));
    }

    private static TerminalResponse Response(Terminal t) => new(t.Id, t.Label, t.PairedDeviceId, t.IsActive, false);

    private static Microsoft.AspNetCore.Http.HttpResults.ValidationProblem? Validate(TerminalRequest body)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(body.PspReaderId) || body.PspReaderId.Trim().Length > 100)
        {
            errors["pspReaderId"] = ["The reader id from the PSP (e.g. tmr_…), at most 100 characters."];
        }

        if (string.IsNullOrWhiteSpace(body.Label) || body.Label.Trim().Length > 60)
        {
            errors["label"] = ["A label of at most 60 characters."];
        }

        return errors.Count > 0 ? TypedResults.ValidationProblem(errors) : null;
    }

    private static async Task<IResult?> SaveAsync(PaymentsDbContext db, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return null;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return TypedResults.Problem("This reader is already registered.", statusCode: StatusCodes.Status409Conflict);
        }
    }
}
