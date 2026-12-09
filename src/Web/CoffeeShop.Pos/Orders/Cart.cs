using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Web.Shared;

namespace CoffeeShop.Pos.Orders;

public sealed record CartOption(Guid OptionId, string Name);

/// <summary>A line of the cart. Prices are never computed here: they come from the server quote.</summary>
public sealed record CartLine(Guid LineId, Guid MenuItemId, string Name, string? SizeCode, string? SizeName, int Quantity, IReadOnlyList<CartOption> Options, string? Notes);

public enum QuoteState
{
    Empty,
    Pending,
    Ready,
    Failed,
}

/// <summary>
/// The order being entered (T20). It starts with For here / To go, keeps its lines on the device until Pay, and asks
/// the server for a quote 300 ms after the last change: the totals on screen are always the server's. The order id is
/// created with the cart, so a retried Pay creates the same order once.
/// </summary>
public sealed class Cart(CoffeeShopApi api, TimeProvider clock) : IDisposable
{
    public static readonly TimeSpan QuoteDelay = TimeSpan.FromMilliseconds(300);

    private readonly List<CartLine> _lines = [];
    private CancellationTokenSource? _pendingQuote;
    private int _version;

    /// <summary>Raised after every change of lines, mode or quote. Handlers may run on a timer: use InvokeAsync.</summary>
    public event Action? Changed;

    public Guid OrderId { get; private set; } = Guid.CreateVersion7();

    public ConsumptionMode? Mode { get; private set; }

    public string? TicketLabel { get; set; }

    /// <summary>
    /// A paper-slip sale from an outage (T24, a manager): the original time from the slip. Priced and dated at that time;
    /// paid in cash; no KDS ticket.
    /// </summary>
    public DateTimeOffset? RecordedAt { get; private set; }

    public bool IsPaperSlip => RecordedAt is not null;

    public IReadOnlyList<CartLine> Lines => _lines;

    public QuoteResponse? Quote { get; private set; }

    public QuoteState QuoteState { get; private set; } = QuoteState.Empty;

    public string? QuoteError { get; private set; }

    /// <summary>Lines removed because the server said they are sold out, for a notice.</summary>
    public IReadOnlyList<string> RemovedNotice { get; private set; } = [];

    /// <summary>The last scheduled quote (tests and Pay await it).</summary>
    public Task QuoteTask { get; private set; } = Task.CompletedTask;

    /// <summary>Pay is possible when the quote for exactly these lines is in.</summary>
    public bool CanPay => Mode is not null && _lines.Count > 0 && QuoteState == QuoteState.Ready;

    public void SetMode(ConsumptionMode mode)
    {
        Mode = mode;
        Requote();
    }

    public void Add(CartLine line)
    {
        if (Mode is null)
        {
            throw new InvalidOperationException("Choose For here or To go first.");
        }

        _lines.Add(line);
        Requote();
    }

    public void Remove(Guid lineId)
    {
        _lines.RemoveAll(l => l.LineId == lineId);
        Requote();
    }

    public void ChangeQuantity(Guid lineId, int delta)
    {
        var index = _lines.FindIndex(l => l.LineId == lineId);
        if (index < 0)
        {
            return;
        }

        var quantity = _lines[index].Quantity + delta;
        if (quantity < 1)
        {
            _lines.RemoveAt(index);
        }
        else
        {
            _lines[index] = _lines[index] with { Quantity = Math.Min(quantity, 99) };
        }

        Requote();
    }

    /// <summary>Switches paper-slip entry on (with the slip's time) or off; a new order id, since the order changes.</summary>
    public void SetRecordedAt(DateTimeOffset? recordedAt)
    {
        RecordedAt = recordedAt;
        RenewOrderId();
    }

    /// <summary>Keeps the lines under a new order id (the old order was cancelled or priced differently).</summary>
    public void RenewOrderId()
    {
        OrderId = Guid.CreateVersion7();
        Requote();
    }

    /// <summary>Starts a new order: empty, no mode, a new order id.</summary>
    public void Clear()
    {
        _pendingQuote?.Cancel();
        _lines.Clear();
        Mode = null;
        TicketLabel = null;
        RecordedAt = null;
        Quote = null;
        QuoteError = null;
        QuoteState = QuoteState.Empty;
        RemovedNotice = [];
        OrderId = Guid.CreateVersion7();
        _version++;
        Changed?.Invoke();
    }

    public void Dispose()
    {
        _pendingQuote?.Cancel();
        _pendingQuote?.Dispose();
    }

    public CreateOrderRequest ToRequest() => new(
        OrderId,
        Mode ?? throw new InvalidOperationException("No consumption mode."),
        string.IsNullOrWhiteSpace(TicketLabel) ? null : TicketLabel.Trim(),
        [.. _lines.Select(l => new OrderLineRequest(l.LineId, l.MenuItemId, l.SizeCode, l.Quantity, [.. l.Options.Select(o => new ModifierRequest(o.OptionId, 1))], l.Notes))],
        RecordedAt);

    /// <summary>Drops lines with items or options the server reported as sold out; true when any was removed.</summary>
    public bool RemoveUnavailable(IReadOnlyList<UnavailableItem> unavailable)
    {
        ArgumentNullException.ThrowIfNull(unavailable);
        var removed = _lines.Where(l => unavailable.Any(u => u.MenuItemId == l.MenuItemId && (u.OptionId is null || l.Options.Any(o => o.OptionId == u.OptionId)))).ToList();
        if (removed.Count == 0)
        {
            return false;
        }

        RemovedNotice = [.. removed.Select(l => l.Name)];
        _lines.RemoveAll(removed.Contains);
        Requote();
        return true;
    }

    private void Requote()
    {
        _pendingQuote?.Cancel();
        _pendingQuote?.Dispose();
        _pendingQuote = null;
        var version = ++_version;
        if (Mode is null || _lines.Count == 0)
        {
            Quote = null;
            QuoteError = null;
            QuoteState = QuoteState.Empty;
            QuoteTask = Task.CompletedTask;
            Changed?.Invoke();
            return;
        }

        QuoteState = QuoteState.Pending;
        QuoteError = null;
        var cts = _pendingQuote = new CancellationTokenSource();
        Changed?.Invoke();
        QuoteTask = QuoteAfterDelayAsync(version, ToRequest(), cts.Token);
    }

    private async Task QuoteAfterDelayAsync(int version, CreateOrderRequest request, CancellationToken ct)
    {
        try
        {
            await Task.Delay(QuoteDelay, clock, ct);
            var quote = await api.QuoteAsync(request, ct);
            if (version == _version)
            {
                Quote = quote;
                QuoteState = QuoteState.Ready;
                Changed?.Invoke();
            }
        }
        catch (OperationCanceledException)
        {
            // a newer change scheduled another quote
        }
        catch (ApiException ex) when (version == _version)
        {
            if (ex.UnavailableItems.Count > 0 && RemoveUnavailable(ex.UnavailableItems))
            {
                return; // requoted without them
            }

            Quote = null;
            QuoteError = ex.Message;
            QuoteState = QuoteState.Failed;
            Changed?.Invoke();
        }
        catch (HttpRequestException) when (version == _version)
        {
            Quote = null;
            QuoteError = "No connection to the server.";
            QuoteState = QuoteState.Failed;
            Changed?.Invoke();
        }
    }
}
