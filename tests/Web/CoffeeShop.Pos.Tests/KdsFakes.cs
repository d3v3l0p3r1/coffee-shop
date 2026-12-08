using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Pos.Kds;
using CoffeeShop.Web.Shared;

namespace CoffeeShop.Pos.Tests;

/// <summary>Plays the server side of <c>/hubs/kds</c>.</summary>
internal sealed class FakeFeed : IKdsFeed
{
    public event Action<string, KdsTicket>? Received;

    public event Action<FeedState>? StateChanged;

    public FeedState State { get; private set; } = FeedState.Connecting;

    public Task StartAsync(CancellationToken ct = default) => Task.CompletedTask;

    public void Send(string method, KdsTicket ticket) => Received?.Invoke(method, ticket);

    public void Set(FeedState state)
    {
        State = state;
        StateChanged?.Invoke(state);
    }
}

/// <summary>Records sounds and settings instead of touching the browser.</summary>
internal sealed class FakeDevice : IKdsDevice
{
    public List<KdsSound> Played { get; } = [];

    public Dictionary<string, string> Settings { get; } = [];

    public bool AudioReady { get; set; } = true;

    public Task<bool> UnlockAudioAsync() => Task.FromResult(AudioReady = true);

    public Task<bool> IsAudioReadyAsync() => Task.FromResult(AudioReady);

    public Task PlayAsync(KdsSound sound)
    {
        Played.Add(sound);
        return Task.CompletedTask;
    }

    public Task<bool> KeepAwakeAsync() => Task.FromResult(true);

    public Task<string?> GetSettingAsync(string key) => Task.FromResult(Settings.GetValueOrDefault(key));

    public Task SetSettingAsync(string key, string value)
    {
        Settings[key] = value;
        return Task.CompletedTask;
    }
}

internal static class KdsData
{
    private static int _number = 100;

    public static KdsTicket Ticket(
        DateTimeOffset receivedAt, TicketStatus status = TicketStatus.New, string stations = "Bar", string? label = null,
        ConsumptionMode mode = ConsumptionMode.DineIn, string? note = null) => new(
        Guid.CreateVersion7(), Guid.CreateVersion7(), Interlocked.Increment(ref _number), label, OrderChannel.Counter, mode, status,
        [.. stations.Split(',').Select(s => new KdsTicketLine(Guid.CreateVersion7(), s == "Food" ? "Croissant" : "Latte", "M", 1,
            s == "Food" ? [] : ["Oat milk", "Extra shot"], s == "Food" ? note : null, Enum.Parse<Station>(s), null))],
        stations.Split(','), receivedAt,
        status is TicketStatus.InProgress or TicketStatus.Ready ? receivedAt : null,
        status == TicketStatus.Ready ? receivedAt : null,
        status == TicketStatus.Cancelled ? receivedAt : null);
}
