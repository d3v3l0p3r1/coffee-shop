namespace CoffeeShop.ArchitectureTests;

/// <summary>Module rules on the real modules: every rule must have zero violations.</summary>
public sealed class ArchitectureTests
{
    [Fact]
    public void All_modules_are_found() =>
        Assert.Superset(
            new HashSet<string>(["CoffeeShop.Catalog", "CoffeeShop.Ordering", "CoffeeShop.Payments", "CoffeeShop.Barista", "CoffeeShop.Inventory", "CoffeeShop.Loyalty", "CoffeeShop.Notifications"]),
            Assemblies.Modules.Select(a => a.GetName().Name!).ToHashSet());

    [Theory]
    [MemberData(nameof(Assemblies.ModuleNames), MemberType = typeof(Assemblies))]
    public void Rule1_module_references_only_building_blocks_and_contracts(string module) =>
        Assert.Empty(ArchitectureRules.ModuleReferences(Assemblies.ByName(module)));

    [Theory]
    [MemberData(nameof(Assemblies.ContractsNames), MemberType = typeof(Assemblies))]
    public void Rule2_contracts_reference_only_the_bcl(string contracts) =>
        Assert.Empty(ArchitectureRules.ContractsReferences(Assemblies.ByName(contracts)));

    [Fact]
    public void Rule3_host_uses_modules_only_through_their_module_class() =>
        Assert.Empty(ArchitectureRules.HostUsesOnlyModuleClasses(Assemblies.Host, Assemblies.Modules));

    [Theory]
    [MemberData(nameof(Assemblies.ModuleNames), MemberType = typeof(Assemblies))]
    public void Rule4_every_entity_is_in_the_module_schema(string module) =>
        Assert.Empty(ArchitectureRules.DbContextSchemas(Assemblies.ByName(module)));

    [Theory]
    [MemberData(nameof(Assemblies.ModuleNames), MemberType = typeof(Assemblies))]
    public void Rule5_only_the_module_class_is_public(string module) =>
        Assert.Empty(ArchitectureRules.OnlyModuleClassIsPublic(Assemblies.ByName(module)));

    [Theory]
    [MemberData(nameof(Assemblies.ModuleNames), MemberType = typeof(Assemblies))]
    public void Rule6_no_module_consumes_its_own_events(string module) =>
        Assert.Empty(ArchitectureRules.NoSelfConsumedEvents(Assemblies.ByName(module)));
}

/// <summary>Each rule must catch the deliberate violation in the <c>CoffeeShop.Bad</c> fixture.</summary>
public sealed class ArchitectureRulesCatchViolations
{
    [Fact]
    public void Rule1_catches_a_reference_to_another_module_implementation() =>
        Assert.Contains(ArchitectureRules.ModuleReferences(Assemblies.BadModule), v => v.Contains("CoffeeShop.Catalog", StringComparison.Ordinal));

    [Fact]
    public void Rule2_catches_a_contracts_project_that_uses_ef_core() =>
        Assert.Contains(ArchitectureRules.ContractsReferences(Assemblies.BadContracts), v => v.Contains("EntityFrameworkCore", StringComparison.Ordinal));

    // This test assembly plays the host: it uses a non-module type of the fixture module.
    private static readonly Type UsesModuleInternals = typeof(Bad.PublicHelper);

    [Fact]
    public void Rule3_catches_the_host_using_a_type_other_than_the_module_class() =>
        Assert.Contains(
            ArchitectureRules.HostUsesOnlyModuleClasses(UsesModuleInternals.Assembly == Assemblies.BadModule ? typeof(ArchitectureRulesCatchViolations).Assembly : throw new InvalidOperationException(), [Assemblies.BadModule]),
            v => v.Contains("PublicHelper", StringComparison.Ordinal));

    [Fact]
    public void Rule4_catches_an_entity_outside_the_module_schema() =>
        Assert.Contains(ArchitectureRules.DbContextSchemas(Assemblies.BadModule), v => v.Contains("Thing", StringComparison.Ordinal));

    [Fact]
    public void Rule5_catches_a_second_public_type() =>
        Assert.Contains(ArchitectureRules.OnlyModuleClassIsPublic(Assemblies.BadModule), v => v.Contains("PublicHelper", StringComparison.Ordinal));

    [Fact]
    public void Rule6_catches_a_module_consuming_its_own_event() =>
        Assert.Contains(ArchitectureRules.NoSelfConsumedEvents(Assemblies.BadModule), v => v.Contains("BadEvent", StringComparison.Ordinal));
}
