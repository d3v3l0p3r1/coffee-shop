using System.Text.Json.Serialization;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace CoffeeShop.Web.Shared;

/// <summary>State of the live connection of a display.</summary>
public enum FeedState
{
    Connecting,
    Connected,
    Reconnecting,
}

/// <summary>Live ticket changes for the barista display (<c>/hubs/kds</c>); an interface so tests can play the server.</summary>
public interface IKdsFeed
{
    /// <summary>A hub message: <see cref="KdsHubClient.TicketCreated"/>, <c>TicketUpdated</c>, <c>TicketCancelled</c> or <c>TicketRemoved</c>.</summary>
    event Action<string, KdsTicket>? Received;

    /// <summary>The connection changed. On <see cref="FeedState.Connected"/> (first time or again) the display re-reads its list.</summary>
    event Action<FeedState>? StateChanged;

    FeedState State { get; }

    /// <summary>Connects and keeps connecting for as long as the app runs: a display never gives up.</summary>
    Task StartAsync(CancellationToken ct = default);
}

/// <summary>
/// Connection to <c>/hubs/kds</c> (T19) for the store of the device token. Unlike the POS it retries forever (every
/// 1–5 s), also when the first connect fails or the connection closes, so a network cut of any length heals by itself.
/// </summary>
public sealed class KdsHubClient(ClientOptions options, IDeviceTokenProvider device) : IKdsFeed, IAsyncDisposable
{
    public const string TicketCreated = nameof(TicketCreated);
    public const string TicketUpdated = nameof(TicketUpdated);
    public const string TicketCancelled = nameof(TicketCancelled);
    public const string TicketRemoved = nameof(TicketRemoved);

    /// <summary>Silence after which the line counts as dead (the hub pings every 5 s).</summary>
    public static readonly TimeSpan ServerTimeout = TimeSpan.FromSeconds(15);

    private static readonly TimeSpan[] Delays = [TimeSpan.Zero, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5)];

    private readonly CancellationTokenSource _stop = new();
    private HubConnection? _connection;

    public event Action<string, KdsTicket>? Received;

    public event Action<FeedState>? StateChanged;

    public FeedState State { get; private set; } = FeedState.Connecting;

    public Task StartAsync(CancellationToken ct = default)
    {
        if (_connection is not null)
        {
            return Task.CompletedTask;
        }

        _connection = new HubConnectionBuilder()
            .WithUrl(new Uri(options.ApiBaseUrl, "hubs/kds"), o => o.AccessTokenProvider = () => device.GetAccessTokenAsync(CancellationToken.None))
            .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
            .WithAutomaticReconnect(new ForeverRetry())
            .Build();
        _connection.ServerTimeout = ServerTimeout;
        foreach (var method in new[] { TicketCreated, TicketUpdated, TicketCancelled, TicketRemoved })
        {
            _connection.On<KdsTicket>(method, ticket => Received?.Invoke(method, ticket));
        }

        _connection.Reconnecting += _ => SetStateAsync(FeedState.Reconnecting);
        _connection.Reconnected += _ => SetStateAsync(FeedState.Connected);
        _connection.Closed += error =>
        {
            // Automatic reconnect gave up or the first connect never succeeded: start over.
            _ = ConnectLoopAsync();
            return Task.CompletedTask;
        };
        _ = ConnectLoopAsync();
        return Task.CompletedTask;
    }

    private async Task ConnectLoopAsync()
    {
        await SetStateAsync(State == FeedState.Connecting ? FeedState.Connecting : FeedState.Reconnecting);
        for (var attempt = 0; !_stop.IsCancellationRequested; attempt++)
        {
            try
            {
                await _connection!.StartAsync(_stop.Token);
                await SetStateAsync(FeedState.Connected);
                return;
            }
            catch (Exception) when (!_stop.IsCancellationRequested)
            {
                await SetStateAsync(FeedState.Reconnecting);
                try
                {
                    await Task.Delay(Delays[Math.Min(attempt + 1, Delays.Length - 1)], _stop.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private Task SetStateAsync(FeedState state)
    {
        if (State != state || state == FeedState.Connected)
        {
            State = state;
            StateChanged?.Invoke(state);
        }

        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }

        _stop.Dispose();
    }

    private sealed class ForeverRetry : IRetryPolicy
    {
        public TimeSpan? NextRetryDelay(RetryContext retryContext) => Delays[(int)Math.Min(retryContext.PreviousRetryCount, Delays.Length - 1)];
    }
}
