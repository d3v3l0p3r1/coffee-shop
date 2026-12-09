using System.Text.Json.Serialization;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace CoffeeShop.Web.Shared;

/// <summary>
/// Connection to <c>/hubs/orders</c> (T18): order status changes of the device's store. Reconnects on its own; after a
/// reconnect <see cref="Reconnected"/> tells screens to re-read what they show; <see cref="MenuChanged"/> asks for a menu reload.
/// </summary>
public sealed class OrdersHubClient(ClientOptions options, IDeviceTokenProvider device) : IAsyncDisposable
{
    private HubConnection? _connection;

    public event Action<OrderStatusChanged>? StatusChanged;

    public event Action? Reconnected;

    /// <summary>The store's menu or settings changed (prices, availability, new items): reload the menu.</summary>
    public event Action? MenuChanged;

    public bool IsConnected => _connection?.State == HubConnectionState.Connected;

    public async Task StartAsync(CancellationToken ct = default)
    {
        if (_connection is not null)
        {
            return;
        }

        _connection = new HubConnectionBuilder()
            .WithUrl(new Uri(options.ApiBaseUrl, "hubs/orders"), o => o.AccessTokenProvider = () => device.GetAccessTokenAsync(CancellationToken.None))
            .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
            .WithAutomaticReconnect()
            .Build();
        _connection.On<OrderStatusChanged>("OrderStatusChanged", message => StatusChanged?.Invoke(message));
        _connection.On<System.Text.Json.JsonElement>("MenuChanged", _ => MenuChanged?.Invoke());
        _connection.Reconnected += _ =>
        {
            Reconnected?.Invoke();
            return Task.CompletedTask;
        };
        await _connection.StartAsync(ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }
    }
}
