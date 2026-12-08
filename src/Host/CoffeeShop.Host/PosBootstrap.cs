using System.Security.Cryptography;
using System.Text.Json;
using CoffeeShop.Catalog.Contracts;
using CoffeeShop.Modularity;
using CoffeeShop.Security;

namespace CoffeeShop.Host;

/// <summary>
/// <c>GET /bff/pos/bootstrap</c> (role Device, T15): what a POS or KDS tablet needs at start in one call, composed from
/// Catalog's query interface. After an extraction of Catalog the same interface is served over HTTP (T44) and this
/// endpoint does not change. The ETag is a hash of the content, so an unchanged menu, store and roster answer 304.
/// </summary>
internal static class PosBootstrap
{
    public const string Path = "/bff/pos/bootstrap";

    public sealed record Response(IReadOnlyList<MenuItemDto> Menu, StoreDto? Store, IReadOnlyList<StaffRosterEntryDto> Roster, DateTimeOffset ServerTime);

    public static WebApplication MapPosBootstrap(this WebApplication app)
    {
        // Needs Catalog's queries; a host without Catalog (after an extraction, before T44's HTTP client) has no bootstrap.
        if (!app.Services.GetRequiredService<ModuleCatalog>().Enabled.Any(m => m.ProvidedQueries.Contains(typeof(ICatalogQueries))))
        {
            return app;
        }

        app.MapGet(Path, GetAsync)
            .RequireAuthorization(CoffeeShopPolicies.Device)
            .WithTags("bff")
            .WithName("GetPosBootstrap");
        return app;
    }

    private static async Task<IResult> GetAsync(HttpContext http, ICatalogQueries catalog, TimeProvider clock, CancellationToken ct)
    {
        var menu = await catalog.GetMenuAsync(ct);
        var store = await catalog.GetCurrentStoreAsync(ct);
        var roster = await catalog.GetStaffRosterAsync(ct);

        var content = JsonSerializer.SerializeToUtf8Bytes(new { menu, store, roster }, JsonSerializerOptions.Web);
        var etag = $"\"{Convert.ToHexStringLower(SHA256.HashData(content))[..32]}\"";
        http.Response.Headers.ETag = etag;
        http.Response.Headers.CacheControl = "private, no-cache";
        if (http.Request.Headers.IfNoneMatch.Any(v => v == etag || v == "*"))
        {
            return TypedResults.StatusCode(StatusCodes.Status304NotModified);
        }

        return TypedResults.Ok(new Response(menu, store, roster, clock.GetUtcNow()));
    }
}
