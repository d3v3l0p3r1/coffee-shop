using CoffeeShop.Persistence;
using CoffeeShop.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Catalog.Features.Audit;

/// <summary>One audit row as the back office shows it.</summary>
internal sealed record AuditEntryResponse(
    Guid Id, DateTimeOffset At, string Action, string Entity, string EntityId, string? ActorId, string? ActorRole, string? ApprovedBy,
    string? Before, string? After);

/// <summary>A page of the audit log, newest first; pass <see cref="NextCursor"/> as <c>cursor</c> for older rows.</summary>
internal sealed record AuditPage(IReadOnlyList<AuditEntryResponse> Items, Guid? NextCursor);

/// <summary>
/// <c>GET /api/catalog/admin/audit</c> (T22, Owner): the catalog audit log of the caller's store (menu, stores, staff),
/// filtered by entity, entity id, actor and time, newest first, 50 per page. Read-only.
/// </summary>
internal static class AuditEndpoints
{
    public const string Path = $"/api/{CatalogModule.Name}/admin/audit";
    private const int PageSize = 50;

    public static void MapAudit(this IEndpointRouteBuilder app) =>
        app.MapGet(Path, List).RequireAuthorization(CoffeeShopPolicies.Owner).WithTags(CatalogModule.Name);

    private static async Task<IResult> List(
        string? entity, string? entityId, string? actor, DateTimeOffset? from, DateTimeOffset? to, Guid? cursor,
        CatalogDbContext db, ICurrentStore store, CancellationToken ct)
    {
        if (store.StoreId is not { } storeId)
        {
            return TypedResults.Problem("The account has no store.", statusCode: StatusCodes.Status403Forbidden);
        }

        var query = db.Set<AuditLogEntry>().AsNoTracking().Where(a => a.StoreId == storeId);
        if (!string.IsNullOrWhiteSpace(entity))
        {
            query = query.Where(a => a.Entity == entity);
        }

        if (!string.IsNullOrWhiteSpace(entityId))
        {
            query = query.Where(a => a.EntityId == entityId);
        }

        if (!string.IsNullOrWhiteSpace(actor))
        {
            query = query.Where(a => a.ActorId == actor);
        }

        if (from is { } since)
        {
            query = query.Where(a => a.At >= since);
        }

        if (to is { } until)
        {
            query = query.Where(a => a.At < until);
        }

        if (cursor is { } before)
        {
            // Ids are UUIDv7: ordering by id is ordering by time, and the cursor is the last id of the previous page.
            query = query.Where(a => a.Id.CompareTo(before) < 0);
        }

        var rows = await query.OrderByDescending(a => a.Id).Take(PageSize + 1).ToListAsync(ct);
        var items = rows.Take(PageSize)
            .Select(a => new AuditEntryResponse(a.Id, a.At, a.Action, a.Entity, a.EntityId, a.ActorId, a.ActorRole, a.ApprovedBy, a.Before, a.After))
            .ToList();
        return TypedResults.Ok(new AuditPage(items, rows.Count > PageSize ? items[^1].Id : null));
    }
}
