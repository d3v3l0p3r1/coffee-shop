using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Web.Shared;

namespace CoffeeShop.Pos.Kds;

/// <summary>Columns of the barista display.</summary>
public enum KdsColumn
{
    New,
    InProgress,
    Ready,
}

/// <summary>Colour of a ticket's age timer.</summary>
public enum AgeLevel
{
    Normal,
    Warning,
    Late,
}

/// <summary>What the connection dot shows: green, amber (reconnecting), red (offline for more than 10 s).</summary>
public enum ConnectionLevel
{
    Online,
    Reconnecting,
    Offline,
}

/// <summary>Which tickets the display shows (remembered per device).</summary>
public enum StationFilter
{
    All,
    Bar,
    Food,
}

/// <summary>A sound the display plays.</summary>
public enum KdsSound
{
    NewTicket,
    Cancelled,
}

/// <summary>
/// The barista display's state (T21): the store's active tickets, kept current by <see cref="IKdsFeed"/> and re-read
/// whenever the feed (re)connects, so a network cut of any length ends with the right list without a reload. Times are
/// the server's (offset from the list's <c>Date</c> header), so age timers agree between screens.
/// </summary>
public sealed class TicketBoard(CoffeeShopApi api, IKdsFeed feed, TimeProvider clock) : IDisposable
{
    /// <summary>Amber from 3 min, red from 5 min (store setting later).</summary>
    public static readonly TimeSpan WarningAfter = TimeSpan.FromMinutes(3);

    public static readonly TimeSpan LateAfter = TimeSpan.FromMinutes(5);

    /// <summary>A cancelled ticket stays struck through this long (the server's <c>Barista:CancelledVisible</c>).</summary>
    public static readonly TimeSpan CancelledVisible = TimeSpan.FromSeconds(30);

    /// <summary>Disconnected longer than this: red.</summary>
    public static readonly TimeSpan OfflineAfter = TimeSpan.FromSeconds(10);

    private readonly Dictionary<Guid, KdsTicket> _tickets = [];
    private readonly Dictionary<Guid, KdsColumn> _cancelledIn = [];
    private TimeSpan _offset;
    private DateTimeOffset? _disconnectedSince;
    private ITimer? _ticker;
    private bool _started;

    /// <summary>Anything on the display changed (also every second, for the timers).</summary>
    public event Action? Changed;

    /// <summary>A sound to play: a new ticket for this display's station, or a cancel.</summary>
    public event Action<KdsSound>? Sound;

    public StationFilter Filter { get; private set; } = StationFilter.All;

    /// <summary>The last failed list read, shown until the next one works.</summary>
    public string? Error { get; private set; }

    public bool IsLoaded { get; private set; }

    public DateTimeOffset Now => clock.GetUtcNow() + _offset;

    public ConnectionLevel Connection => feed.State == FeedState.Connected
        ? ConnectionLevel.Online
        : _disconnectedSince is { } since && Now - since >= OfflineAfter ? ConnectionLevel.Offline : ConnectionLevel.Reconnecting;

    public async Task StartAsync(CancellationToken ct = default)
    {
        if (_started)
        {
            return;
        }

        _started = true;
        _disconnectedSince = Now;
        feed.Received += OnReceived;
        feed.StateChanged += OnStateChanged;
        _ticker = clock.CreateTimer(_ => Tick(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        await feed.StartAsync(ct);
        await LoadAsync(ct); // the feed re-reads again once it connects
    }

    /// <summary>Re-reads the active list from the server (on start, on every (re)connect, and from the retry button).</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        try
        {
            var list = await api.GetTicketsAsync(recent: false, ct);
            if (list.ServerTime is { } serverTime)
            {
                // The Date header has whole seconds: ignore offsets below 2 s rather than jitter the timers.
                var offset = serverTime - clock.GetUtcNow();
                _offset = offset.Duration() < TimeSpan.FromSeconds(2) ? TimeSpan.Zero : offset;
            }

            _tickets.Clear();
            foreach (var ticket in list.Tickets)
            {
                Upsert(ticket);
            }

            Prune();
            Error = null;
            IsLoaded = true;
        }
        catch (ApiException ex)
        {
            Error = ex.Message;
        }
        catch (HttpRequestException)
        {
            Error = "No connection to the server.";
        }

        Changed?.Invoke();
    }

    public void SetFilter(StationFilter filter)
    {
        Filter = filter;
        Changed?.Invoke();
    }

    /// <summary>The tickets of a column for the current filter, oldest first.</summary>
    public IReadOnlyList<KdsTicket> Column(KdsColumn column) =>
        [.. _tickets.Values.Where(t => ColumnOf(t) == column && Matches(t)).OrderBy(t => t.ReceivedAt).ThenBy(t => t.Id)];

    public int Count => _tickets.Values.Count(t => t.Status != TicketStatus.Cancelled && Matches(t));

    public KdsColumn? ColumnOf(KdsTicket ticket) => ticket.Status switch
    {
        TicketStatus.New => KdsColumn.New,
        TicketStatus.InProgress => KdsColumn.InProgress,
        TicketStatus.Ready => KdsColumn.Ready,
        TicketStatus.Cancelled => _cancelledIn.GetValueOrDefault(ticket.Id, KdsColumn.New),
        _ => null,
    };

    /// <summary>How long the ticket has waited since it arrived (until it was made ready).</summary>
    public TimeSpan Age(KdsTicket ticket)
    {
        var age = (ticket.ReadyAt ?? ticket.CancelledAt ?? Now) - ticket.ReceivedAt;
        return age < TimeSpan.Zero ? TimeSpan.Zero : age;
    }

    public AgeLevel Level(KdsTicket ticket)
    {
        if (ticket.Status is not (TicketStatus.New or TicketStatus.InProgress))
        {
            return AgeLevel.Normal;
        }

        var age = Age(ticket);
        return age >= LateAfter ? AgeLevel.Late : age >= WarningAfter ? AgeLevel.Warning : AgeLevel.Normal;
    }

    /// <summary>The one-tap action: New → start, In progress → ready. Null when the ticket has no next step.</summary>
    public async Task<KdsTicket?> AdvanceAsync(KdsTicket ticket, CancellationToken ct = default)
    {
        Func<Guid, CancellationToken, Task<KdsTicket>>? action = ticket.Status switch
        {
            TicketStatus.New => api.StartTicketAsync,
            TicketStatus.InProgress => api.ReadyTicketAsync,
            _ => null,
        };
        return action is null ? null : Apply(await action(ticket.Id, ct));
    }

    public async Task<KdsTicket> UndoAsync(Guid ticketId, CancellationToken ct = default) => Apply(await api.UndoTicketAsync(ticketId, ct));

    public async Task<KdsTicket> RecallAsync(Guid ticketId, CancellationToken ct = default) => Apply(await api.RecallTicketAsync(ticketId, ct));

    /// <summary>Ready and Done tickets of the last 30 min for the recall dialog, newest first.</summary>
    public async Task<IReadOnlyList<KdsTicket>> RecentAsync(CancellationToken ct = default) =>
        [.. (await api.GetTicketsAsync(recent: true, ct)).Tickets.Where(Matches)];

    private KdsTicket Apply(KdsTicket ticket)
    {
        Upsert(ticket);
        Changed?.Invoke();
        return ticket;
    }

    private void OnReceived(string method, KdsTicket ticket)
    {
        var known = _tickets.ContainsKey(ticket.Id);
        if (method == KdsHubClient.TicketRemoved)
        {
            _tickets.Remove(ticket.Id);
            _cancelledIn.Remove(ticket.Id);
        }
        else
        {
            Upsert(ticket);
        }

        if (Matches(ticket))
        {
            if (method == KdsHubClient.TicketCreated && !known)
            {
                Sound?.Invoke(KdsSound.NewTicket);
            }
            else if (method == KdsHubClient.TicketCancelled)
            {
                Sound?.Invoke(KdsSound.Cancelled);
            }
        }

        Changed?.Invoke();
    }

    private void OnStateChanged(FeedState state)
    {
        if (state == FeedState.Connected)
        {
            _disconnectedSince = null;
            _ = LoadAsync(); // whatever happened while the line was down
        }
        else
        {
            _disconnectedSince ??= Now;
        }

        Changed?.Invoke();
    }

    private void Upsert(KdsTicket ticket)
    {
        if (ticket.Status == TicketStatus.Cancelled && !_cancelledIn.ContainsKey(ticket.Id))
        {
            // Keep a cancelled ticket where the barista last saw it.
            _cancelledIn[ticket.Id] = _tickets.TryGetValue(ticket.Id, out var before) && ColumnOf(before) is { } column ? column : KdsColumn.New;
        }

        if (ticket.Status == TicketStatus.Done)
        {
            _tickets.Remove(ticket.Id);
            return;
        }

        _tickets[ticket.Id] = ticket;
    }

    /// <summary>Drops cancelled tickets after 30 s.</summary>
    private void Prune()
    {
        var expired = _tickets.Values
            .Where(t => t.Status == TicketStatus.Cancelled && Now - (t.CancelledAt ?? t.ReceivedAt) >= CancelledVisible)
            .Select(t => t.Id)
            .ToList();
        foreach (var id in expired)
        {
            _tickets.Remove(id);
            _cancelledIn.Remove(id);
        }
    }

    private void Tick()
    {
        Prune();
        Changed?.Invoke();
    }

    private bool Matches(KdsTicket ticket) => Filter switch
    {
        StationFilter.Bar => ticket.Stations.Contains(nameof(Station.Bar)),
        StationFilter.Food => ticket.Stations.Contains(nameof(Station.Food)),
        _ => true,
    };

    public void Dispose()
    {
        feed.Received -= OnReceived;
        feed.StateChanged -= OnStateChanged;
        _ticker?.Dispose();
    }
}
