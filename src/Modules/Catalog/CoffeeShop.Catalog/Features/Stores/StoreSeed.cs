using CoffeeShop.Messaging;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Catalog.Features.Stores;

/// <summary>Options of section <c>Catalog:SeedStore</c>: the first shop, created by <c>migrate</c> if missing.</summary>
internal sealed class SeedStoreOptions
{
    public const string SectionName = "Catalog:SeedStore";

    /// <summary>Well-known id of the Manhattan shop: the value of the store attribute of its Entra accounts.</summary>
    public static readonly Guid ManhattanStoreId = Guid.Parse("019b0000-0000-7000-8000-000000000001");

    public bool Enabled { get; set; } = true;

    public Guid Id { get; set; } = ManhattanStoreId;

    /// <summary>Opening date: the seed tax rate is effective from it.</summary>
    public DateOnly OpensOn { get; set; } = new(2026, 1, 1);
}

/// <summary>
/// Seeds the Manhattan shop (T17) with the values of the task: <c>America/New_York</c>, USD, <c>NY-NYC</c>, 8.875 %
/// from the opening date, cash rounding 0.05, max bill 100.00, business day from 04:00, and the proposed rule table.
/// Values wait for the accountant's sign-off (T02 B2); once the store exists the seed never changes it again.
/// </summary>
internal sealed partial class StoreSeed(IOptions<SeedStoreOptions> options, ILogger<StoreSeed> logger) : IModuleDataSeed
{
    public const decimal NycRate = 0.08875m; // 4 % state + 4.5 % city + 0.375 % MCTD

    public string Schema => CatalogModule.Name;

    public static IEnumerable<StoreTaxRule> ProposedRules() =>
    [
        new() { TaxCategory = TaxCategory.PreparedFoodAndDrink, ConsumptionMode = ConsumptionMode.DineIn, Taxable = true },
        new() { TaxCategory = TaxCategory.PreparedFoodAndDrink, ConsumptionMode = ConsumptionMode.ToGo, Taxable = true },
        new() { TaxCategory = TaxCategory.PackagedGroceryFood, ConsumptionMode = ConsumptionMode.DineIn, Taxable = true },
        new() { TaxCategory = TaxCategory.PackagedGroceryFood, ConsumptionMode = ConsumptionMode.ToGo, Taxable = false },
        new() { TaxCategory = TaxCategory.NonFood, ConsumptionMode = ConsumptionMode.DineIn, Taxable = true },
        new() { TaxCategory = TaxCategory.NonFood, ConsumptionMode = ConsumptionMode.ToGo, Taxable = true },
        new() { TaxCategory = TaxCategory.NotTaxable, ConsumptionMode = ConsumptionMode.DineIn, Taxable = false },
        new() { TaxCategory = TaxCategory.NotTaxable, ConsumptionMode = ConsumptionMode.ToGo, Taxable = false },
    ];

    public async Task SeedAsync(IServiceProvider scope, CancellationToken cancellationToken)
    {
        var seed = options.Value;
        var db = scope.GetRequiredService<CatalogDbContext>();
        if (!seed.Enabled || await db.Stores.AnyAsync(s => s.Id == seed.Id, cancellationToken))
        {
            return;
        }

        scope.GetRequiredService<ScopeContext>().StoreId = seed.Id; // audit rows belong to the store
        var store = new Store
        {
            Id = seed.Id,
            Name = "Manhattan",
            Code = "MAN1",
            City = "New York",
            State = "NY",
            TimeZone = "America/New_York",
            Currency = "USD",
            TaxJurisdiction = "NY-NYC",
            CashMaxBill = 100.00m,
            CashRoundingIncrement = 0.05m,
            BusinessDayStartsAt = new TimeOnly(4, 0),
            TaxRates = [new StoreTaxRate { StoreId = seed.Id, Rate = NycRate, EffectiveFrom = seed.OpensOn }],
            TaxRules = [.. ProposedRules().Select(r => { r.StoreId = seed.Id; return r; })],
        };
        StoreSettings.Publish(store, scope.GetRequiredService<IEventPublisher>());
        db.Stores.Add(store);
        await db.SaveChangesAsync(cancellationToken);
        LogSeeded(logger, store.Id);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Seeded store {StoreId} (Manhattan)")]
    private static partial void LogSeeded(ILogger logger, Guid storeId);
}
