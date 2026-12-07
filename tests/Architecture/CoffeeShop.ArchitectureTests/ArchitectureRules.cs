using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using CoffeeShop.Messaging;
using CoffeeShop.Modularity;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.ArchitectureTests;

/// <summary>
/// The module rules of the plan (§3.2, T05). Each rule returns its violations, so the same code checks the real
/// modules (no violations allowed) and the deliberately broken fixture module (every rule must fire).
/// </summary>
internal static class ArchitectureRules
{
    private static readonly string[] AllowedBuildingBlocks =
    [
        "CoffeeShop.Modularity", "CoffeeShop.Messaging", "CoffeeShop.Messaging.Abstractions",
        "CoffeeShop.Persistence", "CoffeeShop.Security",
        "CoffeeShop.Contracts", // scaffold events, removed in T07
    ];

    private static readonly string[] AllowedForContracts =
    [
        "CoffeeShop.Messaging.Abstractions",
        "CoffeeShop.Contracts", // scaffold events, removed in T07
    ];

    /// <summary>Rule 1: a module depends only on building blocks and other modules' .Contracts.</summary>
    public static IEnumerable<string> ModuleReferences(Assembly module) =>
        CoffeeShopReferences(module)
            .Where(name => !AllowedBuildingBlocks.Contains(name) && !name.EndsWith(".Contracts", StringComparison.Ordinal))
            .Select(name => $"{module.GetName().Name} references {name}");

    /// <summary>Rule 2: a .Contracts assembly depends only on the BCL, Messaging.Abstractions and other .Contracts.</summary>
    public static IEnumerable<string> ContractsReferences(Assembly contracts) =>
        contracts.GetReferencedAssemblies()
            .Select(a => a.Name!)
            .Where(name => !IsBcl(name) && !AllowedForContracts.Contains(name) && !name.EndsWith(".Contracts", StringComparison.Ordinal))
            .Select(name => $"{contracts.GetName().Name} references {name}");

    /// <summary>Rule 3: the host uses a module only through its public module class.</summary>
    public static IEnumerable<string> HostUsesOnlyModuleClasses(Assembly host, IReadOnlyCollection<Assembly> modules)
    {
        var moduleNames = modules.Select(m => m.GetName().Name!).ToHashSet(StringComparer.Ordinal);
        var allowed = modules.SelectMany(m => m.GetExportedTypes()).Where(IsModuleClass).Select(t => t.FullName!).ToHashSet(StringComparer.Ordinal);

        using var stream = File.OpenRead(host.Location);
        using var pe = new PEReader(stream);
        var md = pe.GetMetadataReader();
        foreach (var handle in md.TypeReferences)
        {
            var typeRef = md.GetTypeReference(handle);
            if (typeRef.ResolutionScope.Kind != HandleKind.AssemblyReference)
            {
                continue;
            }

            var assembly = md.GetString(md.GetAssemblyReference((AssemblyReferenceHandle)typeRef.ResolutionScope).Name);
            var fullName = $"{md.GetString(typeRef.Namespace)}.{md.GetString(typeRef.Name)}";
            if (moduleNames.Contains(assembly) && !allowed.Contains(fullName))
            {
                yield return $"{host.GetName().Name} uses {fullName} from {assembly}";
            }
        }
    }

    /// <summary>Rule 4: every DbContext of a module maps every entity to the module's schema.</summary>
    public static IEnumerable<string> DbContextSchemas(Assembly module)
    {
        var name = ModuleName(module);
        foreach (var contextType in module.GetTypes().Where(t => typeof(DbContext).IsAssignableFrom(t) && !t.IsAbstract))
        {
            var optionsType = typeof(DbContextOptionsBuilder<>).MakeGenericType(contextType);
            var optionsBuilder = (DbContextOptionsBuilder)Activator.CreateInstance(optionsType)!;
            optionsBuilder.UseNpgsql("Host=localhost;Database=architecture-test");
            using var context = (DbContext)Activator.CreateInstance(contextType, optionsBuilder.Options)!;

            foreach (var entity in context.Model.GetEntityTypes().Where(e => e.GetSchema() != name))
            {
                yield return $"{contextType.Name} maps {entity.ClrType.Name} to schema '{entity.GetSchema() ?? "(default)"}' instead of '{name}'";
            }
        }
    }

    /// <summary>Rule 5: the module class is the only public type of an implementation project.</summary>
    /// EF Core migrations and the model snapshot are generated as public and are not API, so they are ignored.
    public static IEnumerable<string> OnlyModuleClassIsPublic(Assembly module) =>
        module.GetExportedTypes().Where(t => !IsModuleClass(t) && !IsGeneratedMigration(t)).Select(t => $"{module.GetName().Name} exposes public type {t.FullName}");

    /// <summary>Rule 6: a module does not consume, through Kafka, events it publishes itself (its own .Contracts).</summary>
    public static IEnumerable<string> NoSelfConsumedEvents(Assembly module)
    {
        var ownContracts = $"{module.GetName().Name}.Contracts";
        return module.GetTypes()
            .SelectMany(t => t.GetInterfaces()
                .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEventHandler<>))
                .Select(i => (Handler: t, Event: i.GetGenericArguments()[0])))
            .Where(x => x.Event.Assembly.GetName().Name == ownContracts)
            .Select(x => $"{x.Handler.Name} consumes {x.Event.Name}, which its own module publishes; call in-module code instead");
    }

    /// <summary>Module name from the module class (<see cref="IModule.Name"/>).</summary>
    public static string ModuleName(Assembly module)
    {
        var type = module.GetTypes().Single(t => typeof(IModule).IsAssignableFrom(t) && !t.IsAbstract);
        return ((IModule)Activator.CreateInstance(type)!).Name;
    }

    private static bool IsGeneratedMigration(Type type) =>
        typeof(Microsoft.EntityFrameworkCore.Migrations.Migration).IsAssignableFrom(type)
        || typeof(Microsoft.EntityFrameworkCore.Infrastructure.ModelSnapshot).IsAssignableFrom(type);

    private static bool IsModuleClass(Type type) => typeof(IModule).IsAssignableFrom(type) && type.IsSealed;

    private static IEnumerable<string> CoffeeShopReferences(Assembly assembly) =>
        assembly.GetReferencedAssemblies().Select(a => a.Name!).Where(n => n.StartsWith("CoffeeShop.", StringComparison.Ordinal));

    private static bool IsBcl(string name) =>
        name is "netstandard" or "mscorlib" || name.StartsWith("System", StringComparison.Ordinal) || name == "Microsoft.Win32.Primitives";
}
