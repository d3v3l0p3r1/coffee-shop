using System.Reflection;
using CoffeeShop.Modularity;

namespace CoffeeShop.ArchitectureTests;

/// <summary>The assemblies under test, found next to the test binary.</summary>
internal static class Assemblies
{
    private const string FixturePrefix = "CoffeeShop.Bad";

    private static readonly Lazy<IReadOnlyList<Assembly>> AllCoffeeShop = new(() =>
        [.. Directory.GetFiles(AppContext.BaseDirectory, "CoffeeShop.*.dll")
            .Select(path => Assembly.LoadFrom(path))
            .Where(a => !a.GetName().Name!.EndsWith("Tests", StringComparison.Ordinal))]);

    public static Assembly Host => typeof(Program).Assembly;

    /// <summary>Real module implementation assemblies (contain an <see cref="IModule"/>).</summary>
    public static IReadOnlyList<Assembly> Modules =>
        [.. AllCoffeeShop.Value.Where(a => IsModule(a) && !IsFixture(a))];

    /// <summary>Real module .Contracts assemblies.</summary>
    public static IReadOnlyList<Assembly> Contracts =>
        [.. AllCoffeeShop.Value.Where(a => a.GetName().Name!.EndsWith(".Contracts", StringComparison.Ordinal) && !IsFixture(a))];

    public static Assembly BadModule => AllCoffeeShop.Value.Single(a => a.GetName().Name == FixturePrefix);

    public static Assembly BadContracts => AllCoffeeShop.Value.Single(a => a.GetName().Name == $"{FixturePrefix}.Contracts");

    public static TheoryData<string> ModuleNames => [.. Modules.Select(a => a.GetName().Name!)];

    public static TheoryData<string> ContractsNames => [.. Contracts.Select(a => a.GetName().Name!)];

    public static Assembly ByName(string name) => AllCoffeeShop.Value.Single(a => a.GetName().Name == name);

    private static bool IsFixture(Assembly a) => a.GetName().Name!.StartsWith(FixturePrefix, StringComparison.Ordinal);

    private static bool IsModule(Assembly a) =>
        a.GetName().Name != "CoffeeShop.Modularity" && a.GetTypes().Any(t => typeof(IModule).IsAssignableFrom(t) && !t.IsInterface);
}
