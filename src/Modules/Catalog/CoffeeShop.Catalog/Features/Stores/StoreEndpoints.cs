using CoffeeShop.Catalog.Features.Menu;
using CoffeeShop.Messaging;
using CoffeeShop.Persistence;
using CoffeeShop.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Catalog.Features.Stores;

/// <summary>Store settings and sales tax configuration (T17).</summary>
internal static class StoreEndpoints
{
    public const string Path = $"/api/{CatalogModule.Name}/stores";

    public static void MapStores(this IEndpointRouteBuilder app)
    {
        var stores = app.MapGroup(Path).WithTags(CatalogModule.Name);
        stores.MapGet("/current", Current).RequireAuthorization(); // any signed-in caller with a store
        stores.MapGet("/", List).RequireAuthorization(CoffeeShopPolicies.Owner);
        stores.MapGet("/{id:guid}", Get).RequireAuthorization(CoffeeShopPolicies.Owner);
        stores.MapPost("/", Create).RequireAuthorization(CoffeeShopPolicies.Owner);
        stores.MapPut("/{id:guid}", Update).RequireAuthorization(CoffeeShopPolicies.Owner);
        stores.MapPost("/{id:guid}/tax-rates", AddTaxRate).RequireAuthorization(CoffeeShopPolicies.Owner);
        stores.MapDelete("/{id:guid}/tax-rates/{effectiveFrom}", DeleteTaxRate).RequireAuthorization(CoffeeShopPolicies.Owner);
        stores.MapPut("/{id:guid}/tax-rules", ReplaceTaxRules).RequireAuthorization(CoffeeShopPolicies.Owner);
    }

    internal static IQueryable<Store> Stores(CatalogDbContext db, bool tracked = false) =>
        (tracked ? db.Stores : db.Stores.AsNoTracking()).AsSplitQuery().Include(s => s.TaxRates).Include(s => s.TaxRules);

    private static async Task<IResult> Current(CatalogDbContext db, ICurrentStore store, TimeProvider clock, CancellationToken ct)
    {
        if (store.StoreId is not { } storeId)
        {
            return MenuEndpoints.NoStore();
        }

        return await Stores(db).SingleOrDefaultAsync(s => s.Id == storeId, ct) is { } found
            ? TypedResults.Ok(StoreResponse.From(found, clock.GetUtcNow()))
            : TypedResults.Problem("The store of this account is not configured.", statusCode: StatusCodes.Status404NotFound);
    }

    private static async Task<IResult> List(CatalogDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        return TypedResults.Ok((await Stores(db).OrderBy(s => s.Name).ThenBy(s => s.Id).ToListAsync(ct)).Select(s => StoreResponse.From(s, now)).ToList());
    }

    private static async Task<IResult> Get(Guid id, CatalogDbContext db, TimeProvider clock, CancellationToken ct) =>
        await Stores(db).SingleOrDefaultAsync(s => s.Id == id, ct) is { } found
            ? TypedResults.Ok(StoreResponse.From(found, clock.GetUtcNow()))
            : TypedResults.NotFound();

    /// <summary>
    /// A new store with the given settings and no rates or rules yet (add them next). Idempotent by <c>id</c>: the store
    /// id is what Entra puts into the store attribute of the shop's accounts.
    /// </summary>
    private static async Task<IResult> Create(StoreRequest body, CatalogDbContext db, IEventPublisher events, TimeProvider clock, CancellationToken ct)
    {
        var id = body.Id ?? Guid.CreateVersion7();
        if (await Stores(db).SingleOrDefaultAsync(s => s.Id == id, ct) is { } existing)
        {
            return TypedResults.Ok(StoreResponse.From(existing, clock.GetUtcNow()));
        }

        var errors = StoreValidator.Store(body);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var store = new Store { Id = id, Name = "", TimeZone = "", Currency = "", TaxJurisdiction = "" };
        StoreSettings.Apply(store, body);
        StoreSettings.Publish(store, events);
        db.Stores.Add(store);
        await db.SaveChangesAsync(ct);
        return TypedResults.Created($"{Path}/{id}", StoreResponse.From(store, clock.GetUtcNow()));
    }

    private static async Task<IResult> Update(Guid id, StoreRequest body, CatalogDbContext db, IEventPublisher events, TimeProvider clock, CancellationToken ct)
    {
        if (await Stores(db, tracked: true).SingleOrDefaultAsync(s => s.Id == id, ct) is not { } store)
        {
            return TypedResults.NotFound();
        }

        var errors = StoreValidator.Store(body);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        StoreSettings.Apply(store, body);
        db.ChangeTracker.DetectChanges();
        if (db.Entry(store).State == EntityState.Modified)
        {
            StoreSettings.Publish(store, events);
        }

        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(StoreResponse.From(store, clock.GetUtcNow()));
    }

    /// <summary>
    /// Adds a rate from a future business date, or changes a future one. Rates effective today or earlier are history
    /// (orders were taxed with them): 409.
    /// </summary>
    private static async Task<IResult> AddTaxRate(Guid id, TaxRateRequest body, CatalogDbContext db, IEventPublisher events, TimeProvider clock, CancellationToken ct)
    {
        var errors = StoreValidator.TaxRate(body);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        if (await Stores(db, tracked: true).SingleOrDefaultAsync(s => s.Id == id, ct) is not { } store)
        {
            return TypedResults.NotFound();
        }

        var today = store.BusinessDate(clock.GetUtcNow());
        if (body.EffectiveFrom <= today)
        {
            return PastRate(today);
        }

        if (store.TaxRates.SingleOrDefault(r => r.EffectiveFrom == body.EffectiveFrom) is { } existing)
        {
            if (existing.Rate == body.Rate)
            {
                return TypedResults.Ok(StoreResponse.From(store, clock.GetUtcNow()));
            }

            existing.Rate = body.Rate!.Value;
        }
        else
        {
            store.TaxRates.Add(new StoreTaxRate { StoreId = id, Rate = body.Rate!.Value, EffectiveFrom = body.EffectiveFrom!.Value });
        }

        StoreSettings.Publish(store, events);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(StoreResponse.From(store, clock.GetUtcNow()));
    }

    private static async Task<IResult> DeleteTaxRate(Guid id, DateOnly effectiveFrom, CatalogDbContext db, IEventPublisher events, TimeProvider clock, CancellationToken ct)
    {
        if (await Stores(db, tracked: true).SingleOrDefaultAsync(s => s.Id == id, ct) is not { } store
            || store.TaxRates.SingleOrDefault(r => r.EffectiveFrom == effectiveFrom) is not { } rate)
        {
            return TypedResults.NotFound();
        }

        var today = store.BusinessDate(clock.GetUtcNow());
        if (effectiveFrom <= today)
        {
            return PastRate(today);
        }

        store.TaxRates.Remove(rate);
        StoreSettings.Publish(store, events);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private static async Task<IResult> ReplaceTaxRules(Guid id, TaxRulesRequest body, CatalogDbContext db, IEventPublisher events, TimeProvider clock, CancellationToken ct)
    {
        var errors = StoreValidator.TaxRules(body, out var rules);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        if (await Stores(db, tracked: true).SingleOrDefaultAsync(s => s.Id == id, ct) is not { } store)
        {
            return TypedResults.NotFound();
        }

        var changed = Collections.Sync(
            store.TaxRules,
            rules.Select(r => new StoreTaxRule { StoreId = id, TaxCategory = r.TaxCategory, ConsumptionMode = r.ConsumptionMode, Taxable = r.Taxable }),
            r => (r.TaxCategory, r.ConsumptionMode),
            (current, wanted) => current.Taxable = wanted.Taxable);
        if (changed)
        {
            StoreSettings.Publish(store, events);
            await db.SaveChangesAsync(ct);
        }

        return TypedResults.Ok(StoreResponse.From(store, clock.GetUtcNow()));
    }

    private static ProblemHttpResult PastRate(DateOnly today) => TypedResults.Problem(
        $"Rates effective on or before today's business date ({today:yyyy-MM-dd}) are history and cannot change; add a rate from a later date.",
        statusCode: StatusCodes.Status409Conflict);
}
