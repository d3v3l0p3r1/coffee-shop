using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using CoffeeShop.Ordering.Contracts.Events;

namespace CoffeeShop.Web.Shared;

/// <summary>
/// Typed client for the host's API, for the shop PWAs. Every failure is an <see cref="ApiException"/> with the server's
/// message; a 401 while a staff member is signed in locks the session (expired or revoked staff token).
/// </summary>
public sealed class CoffeeShopApi(HttpClient http, StaffSession staff)
{
    /// <summary>camelCase, enums as strings: the host's JSON.</summary>
    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private string? _bootstrapETag;
    private PosBootstrap? _bootstrap;

    /// <summary><c>GET /bff/pos/bootstrap</c>; a 304 answers the copy from the last call.</summary>
    public async Task<PosBootstrap> GetBootstrapAsync(CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "bff/pos/bootstrap");
        if (_bootstrapETag is not null && _bootstrap is not null)
        {
            request.Headers.TryAddWithoutValidation("If-None-Match", _bootstrapETag);
        }

        using var response = await SendAsync(request, ct, HttpStatusCode.NotModified);
        if (response.StatusCode == HttpStatusCode.NotModified)
        {
            return _bootstrap!;
        }

        _bootstrap = await ReadAsync<PosBootstrap>(response, ct);
        _bootstrapETag = response.Headers.ETag?.ToString();
        return _bootstrap;
    }

    public Task<PinSessionResponse> StartPinSessionAsync(Guid staffId, string pin, CancellationToken ct = default) =>
        PostAsync<PinSessionResponse>("api/catalog/staff/pin-sessions", new PinSessionRequest(staffId, pin), ct);

    public Task<QuoteResponse> QuoteAsync(CreateOrderRequest order, CancellationToken ct = default) =>
        PostAsync<QuoteResponse>("api/ordering/orders/quote", order, ct);

    /// <summary>Creates the order; the same request again (a retry) answers the same order.</summary>
    public Task<OrderResponse> CreateOrderAsync(CreateOrderRequest order, CancellationToken ct = default) =>
        PostAsync<OrderResponse>("api/ordering/orders", order, ct);

    public async Task<OrderResponse> GetOrderAsync(Guid orderId, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/ordering/orders/{orderId}");
        using var response = await SendAsync(request, ct);
        return await ReadAsync<OrderResponse>(response, ct);
    }

    /// <summary>Today's orders of the store (business day of the store), newest first.</summary>
    public async Task<OrderPage> ListOrdersAsync(OrderStatus? status = null, int? number = null, Guid? cursor = null, CancellationToken ct = default)
    {
        var query = new List<string>();
        if (status is { } s)
        {
            query.Add($"status={s}");
        }

        if (number is { } n)
        {
            query.Add($"number={n}");
        }

        if (cursor is { } c)
        {
            query.Add($"cursor={c}");
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, "api/ordering/orders" + (query.Count > 0 ? "?" + string.Join('&', query) : ""));
        using var response = await SendAsync(request, ct);
        return await ReadAsync<OrderPage>(response, ct);
    }

    public Task<OrderResponse> CancelOrderAsync(Guid orderId, OrderCancelReason reason = OrderCancelReason.CancelledByStaff, CancellationToken ct = default) =>
        PostAsync<OrderResponse>($"api/ordering/orders/{orderId}/cancel", new CancelOrderRequest(reason), ct);

    /// <summary>"86" an item (sold out) or bring it back.</summary>
    public async Task SetAvailabilityAsync(Guid menuItemId, bool isAvailable, string? reason = null, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Patch, $"api/catalog/admin/items/{menuItemId}/availability")
        {
            Content = JsonContent.Create(new AvailabilityRequest(isAvailable, reason), options: Json),
        };
        using var response = await SendAsync(request, ct);
    }

    /// <summary>The store's active card readers; <see cref="CardTerminal.IsPairedWithMe"/> marks this device's own.</summary>
    public async Task<IReadOnlyList<CardTerminal>> GetTerminalsAsync(CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "api/payments/terminals");
        using var response = await SendAsync(request, ct);
        return await ReadAsync<List<CardTerminal>>(response, ct);
    }

    /// <summary>
    /// Starts a card payment on a reader (202). Idempotent on the payment id. A 409 with problem type
    /// <see cref="OrderNotReady"/> and <c>Retry-After</c> means Payments has not seen the order yet: try again.
    /// </summary>
    public Task<PaymentInfo> StartCardPaymentAsync(StartCardPaymentRequest body, CancellationToken ct = default) =>
        PostAsync<PaymentInfo>("api/payments/terminal-payments", body, ct);

    /// <summary>Stops a card payment still on the reader; 409 when the customer already paid.</summary>
    public Task<PaymentInfo> CancelCardPaymentAsync(Guid paymentId, CancellationToken ct = default) =>
        PostAsync<PaymentInfo>($"api/payments/terminal-payments/{paymentId}/cancel", new { }, ct);

    public async Task<PaymentInfo> GetPaymentAsync(Guid paymentId, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/payments/payments/{paymentId}");
        using var response = await SendAsync(request, ct);
        return await ReadAsync<PaymentInfo>(response, ct);
    }

    /// <summary>Problem type of a 409 from <see cref="StartCardPaymentAsync"/> while the order is still on its way to Payments.</summary>
    public const string OrderNotReady = "https://coffeeshop/problems/order-not-ready";

    /// <summary>Problem type of a 409 from <see cref="PayCashAsync"/> when this register has no open drawer.</summary>
    public const string DrawerClosed = "https://coffeeshop/problems/drawer-closed";

    /// <summary>
    /// Cash (T24): 201 with the rounded amount, change and tip; idempotent on the payment id. 409
    /// <see cref="OrderNotReady"/> (retry) or <see cref="DrawerClosed"/>; 400 for too little cash or an overtip.
    /// </summary>
    public Task<PaymentInfo> PayCashAsync(CashPaymentRequest body, CancellationToken ct = default) =>
        PostAsync<PaymentInfo>("api/payments/cash-payments", body, ct);

    /// <summary>The open drawer of this device, or null when none is open.</summary>
    public async Task<DrawerSession?> GetCurrentDrawerAsync(CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "api/payments/drawer-sessions/current");
        using var response = await SendAsync(request, ct, alsoOk: HttpStatusCode.NotFound);
        return response.StatusCode == HttpStatusCode.NotFound ? null : await ReadAsync<DrawerSession>(response, ct);
    }

    /// <summary>Opens the drawer of this device with a float; 409 when one is already open.</summary>
    public Task<DrawerSession> OpenDrawerAsync(OpenDrawerRequest body, CancellationToken ct = default) =>
        PostAsync<DrawerSession>("api/payments/drawer-sessions", body, ct);

    /// <summary>Paid in / paid out with a reason (a manager).</summary>
    public Task<DrawerSession> AddDrawerMovementAsync(Guid drawerId, DrawerMovementRequest body, CancellationToken ct = default) =>
        PostAsync<DrawerSession>($"api/payments/drawer-sessions/{drawerId}/movements", body, ct);

    /// <summary>Counts and closes the drawer (a manager): the answer carries expected and variance.</summary>
    public Task<DrawerSession> CloseDrawerAsync(Guid drawerId, CloseDrawerRequest body, CancellationToken ct = default) =>
        PostAsync<DrawerSession>($"api/payments/drawer-sessions/{drawerId}/close", body, ct);

    /// <summary>The payments of an order (every attempt), oldest first.</summary>
    public async Task<IReadOnlyList<PaymentInfo>> GetOrderPaymentsAsync(Guid orderId, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/payments/payments?orderId={orderId}");
        using var response = await SendAsync(request, ct);
        return await ReadAsync<List<PaymentInfo>>(response, ct);
    }

    /// <summary>
    /// Refunds an order or some lines (T25, a manager). Idempotent on the refund id. 409 when more than is left or (cash)
    /// <see cref="DrawerClosed"/>; 403 when it needs an owner; 502 when the card processor is down (nothing refunded).
    /// </summary>
    public Task<RefundInfo> RefundAsync(CreateRefundRequest body, CancellationToken ct = default) =>
        PostAsync<RefundInfo>("api/payments/refunds", body, ct);

    /// <summary>The refunds of an order.</summary>
    public Task<IReadOnlyList<RefundInfo>> GetOrderRefundsAsync(Guid orderId, CancellationToken ct = default) =>
        GetRefundsAsync($"orderId={orderId}", ct);

    /// <summary>Pending refunds of the store: cash refunds of cancelled paid orders waiting to be paid out.</summary>
    public Task<IReadOnlyList<RefundInfo>> GetPendingRefundsAsync(CancellationToken ct = default) =>
        GetRefundsAsync("status=Pending", ct);

    /// <summary>Pays a pending cash refund out of this register's open drawer (a manager).</summary>
    public Task<RefundInfo> CompleteRefundAsync(Guid refundId, CancellationToken ct = default) =>
        PostAsync<RefundInfo>($"api/payments/refunds/{refundId}/complete", new { }, ct);

    /// <summary>The receipts of an order (T26): the sale, then any refunds. Empty until the order is paid.</summary>
    public async Task<IReadOnlyList<ReceiptInfo>> GetReceiptsAsync(Guid orderId, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/payments/receipts/{orderId}");
        using var response = await SendAsync(request, ct);
        return await ReadAsync<List<ReceiptInfo>>(response, ct);
    }

    /// <summary>
    /// Print: answers the receipt for this tablet to print. Email: Payments sends the PDF (the address is not kept).
    /// 404 while the order has no receipt yet; 400 for a bad address; 502 when the email could not be sent.
    /// </summary>
    public Task<ReceiptInfo> DeliverReceiptAsync(Guid orderId, DeliverReceiptRequest body, CancellationToken ct = default) =>
        PostAsync<ReceiptInfo>($"api/payments/receipts/{orderId}/deliver", body, ct);

    /// <summary>The X report of a business day (default today) and what stops its close (a manager; T27).</summary>
    public async Task<DayPreview> GetDayPreviewAsync(DateOnly? businessDate = null, CancellationToken ct = default)
    {
        var query = businessDate is { } date ? $"?businessDate={date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)}" : "";
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/payments/day-closes/preview{query}");
        using var response = await SendAsync(request, ct);
        return await ReadAsync<DayPreview>(response, ct);
    }

    /// <summary>Closes the day (a manager): 409 while a drawer of the day is open, a card payment runs, or it is already closed.</summary>
    public Task<DayCloseInfo> CloseDayAsync(DateOnly? businessDate = null, CancellationToken ct = default) =>
        PostAsync<DayCloseInfo>("api/payments/day-closes", new CloseDayRequest(businessDate), ct);

    /// <summary>
    /// <c>GET /api/barista/tickets</c>: <paramref name="recent"/> false for the display (New, InProgress, Ready, briefly
    /// Cancelled; oldest first), true for the recall list (Ready and Done of the last 30 min, newest first).
    /// </summary>
    public async Task<KdsTicketList> GetTicketsAsync(bool recent = false, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "api/barista/tickets?status=" + (recent ? "recent" : "active"));
        using var response = await SendAsync(request, ct);
        return new KdsTicketList(await ReadAsync<List<KdsTicket>>(response, ct), response.Headers.Date);
    }

    /// <summary>New → InProgress; a repeat (double tap) is harmless.</summary>
    public Task<KdsTicket> StartTicketAsync(Guid ticketId, CancellationToken ct = default) => TicketActionAsync(ticketId, "start", ct);

    /// <summary>New or InProgress → Ready; a repeat is harmless.</summary>
    public Task<KdsTicket> ReadyTicketAsync(Guid ticketId, CancellationToken ct = default) => TicketActionAsync(ticketId, "ready", ct);

    /// <summary>Reverts the last start or ready within 10 s; 409 (<see cref="ApiException"/>) when it is too late.</summary>
    public Task<KdsTicket> UndoTicketAsync(Guid ticketId, CancellationToken ct = default) => TicketActionAsync(ticketId, "undo", ct);

    /// <summary>Ready or Done → Ready again (back on the display for 2 min).</summary>
    public Task<KdsTicket> RecallTicketAsync(Guid ticketId, CancellationToken ct = default) => TicketActionAsync(ticketId, "recall", ct);

    private async Task<IReadOnlyList<RefundInfo>> GetRefundsAsync(string query, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/payments/refunds?{query}");
        using var response = await SendAsync(request, ct);
        return await ReadAsync<List<RefundInfo>>(response, ct);
    }

    private async Task<KdsTicket> TicketActionAsync(Guid ticketId, string action, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"api/barista/tickets/{ticketId}/{action}");
        using var response = await SendAsync(request, ct);
        return await ReadAsync<KdsTicket>(response, ct);
    }

    private async Task<T> PostAsync<T>(string path, object body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body, body.GetType(), options: Json) };
        using var response = await SendAsync(request, ct);
        return await ReadAsync<T>(response, ct);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct, HttpStatusCode? alsoOk = null)
    {
        var response = await http.SendAsync(request, ct);
        if (response.IsSuccessStatusCode || response.StatusCode == alsoOk)
        {
            return response;
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.Unauthorized && staff.IsSignedIn)
            {
                staff.Lock();
            }

            throw await ApiException.FromAsync(response, ct);
        }
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken ct) =>
        await response.Content.ReadFromJsonAsync<T>(Json, ct) ?? throw new ApiException(response.StatusCode, "The server sent an empty answer.");
}
