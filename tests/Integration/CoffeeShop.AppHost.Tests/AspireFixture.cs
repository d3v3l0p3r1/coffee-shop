using System.Collections.Concurrent;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Microsoft.Extensions.DependencyInjection;

[assembly: AssemblyFixture(typeof(CoffeeShop.AppHost.Tests.AspireFixture))]

namespace CoffeeShop.AppHost.Tests;

/// <summary>The whole local system (Kafka, Postgres, migrate, host) started once, like <c>aspire run</c>. Needs Docker.</summary>
public sealed class AspireFixture : IAsyncLifetime
{
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(4);

    private readonly CancellationTokenSource _stopping = new();
    private Task _watch = Task.CompletedTask;

    public DistributedApplication App { get; private set; } = null!;

    /// <summary>Every line the host has logged since start-up (T36: the personal data scan reads it).</summary>
    public ConcurrentQueue<string> HostLog { get; } = new();

    public async ValueTask InitializeAsync()
    {
        var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.CoffeeShop_AppHost>(["CoffeeShop:PersistData=false"]);
        App = await builder.BuildAsync();
        _watch = WatchHostLogAsync(_stopping.Token);
        await App.StartAsync();

        using var timeout = new CancellationTokenSource(StartupTimeout);
        await App.ResourceNotifications.WaitForResourceAsync("migrate", KnownResourceStates.Finished, timeout.Token);
        await App.ResourceNotifications.WaitForResourceHealthyAsync("host", timeout.Token);
    }

    public async ValueTask DisposeAsync()
    {
        await _stopping.CancelAsync();
        await _watch;
        _stopping.Dispose();
        if (App is not null)
        {
            await App.DisposeAsync();
        }
    }

    /// <summary>
    /// Collects the log of every instance of the host (a restart makes a new one). Logs are kept per instance id, so
    /// the instances are found through the resource notifications, as the dashboard does.
    /// </summary>
    private async Task WatchHostLogAsync(CancellationToken ct)
    {
        var logs = App.Services.GetRequiredService<ResourceLoggerService>();
        var watching = new HashSet<string>();
        var readers = new List<Task>();
        try
        {
            await foreach (var update in App.ResourceNotifications.WatchAsync(ct))
            {
                if (update.Resource.Name == "host" && watching.Add(update.ResourceId))
                {
                    readers.Add(ReadAsync(logs, update.ResourceId, ct));
                }
            }
        }
        catch (OperationCanceledException)
        {
        }

        await Task.WhenAll(readers);
    }

    private async Task ReadAsync(ResourceLoggerService logs, string resourceId, CancellationToken ct)
    {
        try
        {
            await foreach (var batch in logs.WatchAsync(resourceId).WithCancellation(ct))
            {
                foreach (var line in batch)
                {
                    HostLog.Enqueue(line.Content);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
