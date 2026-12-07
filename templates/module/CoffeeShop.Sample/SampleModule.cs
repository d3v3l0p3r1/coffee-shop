using CoffeeShop.Modularity;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;

namespace CoffeeShop.Sample;

/// <summary>Sample module. Owns the <c>sample</c> schema.</summary>
public sealed class SampleModule : IModule
{
    /// <summary>Module name: route prefix, schema and consumer group.</summary>
    public const string Name = "sample";

    string IModule.Name => Name;

    /// <inheritdoc />
    public void Register(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        // DbContext (schema "sample"), event handlers (consumer group Name), query implementations, options.
    }

    /// <inheritdoc />
    public void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var group = app.MapGroup($"/api/{Name}").WithTags(Name);
        group.MapGet("/ping", () => TypedResults.Ok(Name));
    }
}
