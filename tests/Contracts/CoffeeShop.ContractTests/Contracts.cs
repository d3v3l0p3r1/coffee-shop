using System.Reflection;
using CoffeeShop.Messaging;

namespace CoffeeShop.ContractTests;

/// <summary>The .Contracts assemblies of all modules and their events.</summary>
internal static class Contracts
{
    public static IReadOnlyList<Assembly> Assemblies { get; } =
    [
        typeof(Catalog.Contracts.ICatalogQueries).Assembly,
        typeof(Ordering.Contracts.OrderLine).Assembly,
        typeof(Payments.Contracts.Events.PaymentSucceeded).Assembly,
        typeof(Barista.Contracts.Events.OrderReady).Assembly,
        typeof(Inventory.Contracts.Events.StockLevelLow).Assembly,
        typeof(Loyalty.Contracts.Events.PointsEarned).Assembly,
    ];

    public static EventTypeRegistry Registry { get; } = new(Assemblies);

    public static TheoryData<string> EventTypeNames =>
        [.. Registry.Types.Select(t => EventTypeRegistry.Describe(t).Type).Order(StringComparer.Ordinal)];

    public static Type ByName(string ceType) => Registry.Resolve(ceType) ?? throw new InvalidOperationException(ceType);

    /// <summary>The repository root (folder with CoffeeShop.slnx).</summary>
    public static DirectoryInfo RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CoffeeShop.slnx")))
        {
            dir = dir.Parent;
        }

        return dir ?? throw new InvalidOperationException("Repository root not found.");
    }
}
