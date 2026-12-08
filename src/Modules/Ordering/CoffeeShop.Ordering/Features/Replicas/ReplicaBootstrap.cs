using System.Text.Json;
using CoffeeShop.Catalog.Contracts.Events;
using CoffeeShop.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Ordering.Features.Replicas;

/// <summary>Whether the replicas may be used: set once the bootstrap finished (or was not needed).</summary>
internal sealed class ReplicaReadiness
{
    private volatile bool _ready;

    public bool IsReady => _ready;

    public void MarkReady() => _ready = true;
}

/// <summary>Readiness check <c>ordering-replicas</c>: unhealthy until the menu copy is bootstrapped, so no traffic arrives before.</summary>
internal sealed class ReplicaHealthCheck(ReplicaReadiness readiness) : IHealthCheck
{
    public const string Name = "ordering-replicas";

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(readiness.IsReady
            ? HealthCheckResult.Healthy("Menu and store replicas are ready.")
            : HealthCheckResult.Unhealthy("Menu and store replicas are being bootstrapped from catalog.menu-snapshot.v1."));
}

/// <summary>
/// On start: if the replicas are empty (first start, new database), reads <c>catalog.menu-snapshot.v1</c> from the
/// beginning and applies it with the version check, then marks the replicas ready. Retries with back-off until it
/// succeeds; the live consumer runs at the same time and keeps whatever version is newer.
/// </summary>
internal sealed partial class ReplicaBootstrap(
    IServiceScopeFactory scopes,
    ISnapshotReader snapshots,
    ReplicaReadiness readiness,
    IOptions<OrderingOptions> options,
    ILogger<ReplicaBootstrap> logger) : BackgroundService
{
    private static readonly string MenuItemType = EventTypeRegistry.Describe(typeof(MenuItemChanged)).Type;
    private static readonly string StoreType = EventTypeRegistry.Describe(typeof(StoreSettingsChanged)).Type;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var delay = TimeSpan.FromSeconds(1);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunAsync(stoppingToken);
                readiness.MarkReady();
                return;
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                LogFailed(logger, ex, delay);
            }

            try
            {
                await Task.Delay(delay, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 30));
        }
    }

    /// <summary>Bootstraps when needed; returns the number of snapshot messages read.</summary>
    internal async Task<int> RunAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrderingDbContext>();
        if (!options.Value.BootstrapFromSnapshot
            || await db.MenuItemReplicas.IgnoreQueryFilters().AnyAsync(ct)
            || await db.StoreReplicas.IgnoreQueryFilters().AnyAsync(ct))
        {
            return 0;
        }

        var read = await snapshots.ReadAsync(CatalogTopics.MenuSnapshot, (message, token) => ApplyAsync(db, message, token), ct);
        LogBootstrapped(logger, read);
        return read;
    }

    internal static async Task ApplyAsync(OrderingDbContext db, SnapshotMessage message, CancellationToken ct)
    {
        if (message.Type == MenuItemType)
        {
            if (message.Payload is null)
            {
                if (Guid.TryParse(message.Key.AsSpan("menu:".Length), out var itemId))
                {
                    await ReplicaStore.DeleteMenuItemAsync(db, message.StoreId, itemId, ct);
                }

                return;
            }

            await ReplicaStore.ApplyAsync(db, Deserialize<MenuItemChanged>(message.Payload), ct);
        }
        else if (message.Type == StoreType && message.Payload is not null)
        {
            await ReplicaStore.ApplyAsync(db, Deserialize<StoreSettingsChanged>(message.Payload), ct);
        }

        // RecipeChanged and unknown types: not needed by Ordering.
    }

    private static T Deserialize<T>(string payload) =>
        JsonSerializer.Deserialize<T>(payload, EventSerialization.Options) ?? throw new InvalidOperationException($"Empty {typeof(T).Name} in the snapshot.");

    [LoggerMessage(Level = LogLevel.Information, Message = "Ordering replicas bootstrapped from the menu snapshot ({Count} messages)")]
    private static partial void LogBootstrapped(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ordering replica bootstrap failed; retrying in {Delay}")]
    private static partial void LogFailed(ILogger logger, Exception exception, TimeSpan delay);
}
