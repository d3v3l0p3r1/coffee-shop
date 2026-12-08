using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;

[assembly: AssemblyFixture(typeof(CoffeeShop.AppHost.Tests.AspireFixture))]

namespace CoffeeShop.AppHost.Tests;

/// <summary>The whole local system (Kafka, Postgres, migrate, host) started once, like <c>aspire run</c>. Needs Docker.</summary>
public sealed class AspireFixture : IAsyncLifetime
{
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(4);

    public DistributedApplication App { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.CoffeeShop_AppHost>(["CoffeeShop:PersistData=false"]);
        App = await builder.BuildAsync();
        await App.StartAsync();

        using var timeout = new CancellationTokenSource(StartupTimeout);
        await App.ResourceNotifications.WaitForResourceAsync("migrate", KnownResourceStates.Finished, timeout.Token);
        await App.ResourceNotifications.WaitForResourceHealthyAsync("host", timeout.Token);
    }

    public async ValueTask DisposeAsync()
    {
        if (App is not null)
        {
            await App.DisposeAsync();
        }
    }
}
