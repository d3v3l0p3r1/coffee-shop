using System.Data.Common;
using CoffeeShop.Security;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

namespace CoffeeShop.Ordering.Features.Orders;

/// <summary>Pushed to group <c>store:{storeId}</c> on every status change (method name <see cref="OrdersHub.StatusChanged"/>).</summary>
internal sealed record OrderStatusChanged(Guid OrderId, int OrderNumber, OrderStatus Status, DateTimeOffset At);

/// <summary>
/// Pushed to group <c>store:{storeId}</c> (method <see cref="OrdersHub.MenuChangedMethod"/>) once Ordering's menu or store copy
/// changed, so POS screens reload the menu and quotes already use the new prices (T22: changes reach the POS in &lt; 2 s).
/// </summary>
internal sealed record MenuChanged(Guid StoreId, DateTimeOffset At);

/// <summary>
/// SignalR hub <c>/hubs/orders</c> (T18): POS screens and managers join their store's group on connect and receive
/// <see cref="OrderStatusChanged"/> and <see cref="MenuChanged"/>. Read-only: clients call nothing. One replica in the
/// MVP, so no backplane (T40).
/// </summary>
internal sealed class OrdersHub : Hub
{
    public const string Path = "/hubs/orders";
    public const string StatusChanged = "OrderStatusChanged";
    public const string MenuChangedMethod = "MenuChanged";

    public static string StoreGroup(Guid storeId) => $"store:{storeId}";

    public override async Task OnConnectedAsync()
    {
        if (!Guid.TryParse(Context.User?.FindFirst(CoffeeShopClaims.StoreId)?.Value, out var storeId))
        {
            Context.Abort(); // an account without a store has nothing to watch
            return;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, StoreGroup(storeId), Context.ConnectionAborted);
        await base.OnConnectedAsync();
    }
}

/// <summary>
/// Status changes of the current DI scope, sent to the hub only after the database commit (so a client that reads the
/// order on the message sees the new state). Sending is best effort: POS screens also refresh on reconnect.
/// </summary>
internal sealed partial class OrderNotifications(IHubContext<OrdersHub> hub, TimeProvider clock, ILogger<OrderNotifications> logger)
{
    private readonly List<(Guid StoreId, string Method, object Message)> _pending = [];

    public void Add(Order order) =>
        _pending.Add((order.StoreId, OrdersHub.StatusChanged, new OrderStatusChanged(order.Id, order.OrderNumber, order.Status, order.StatusChangedAt)));

    /// <summary>The menu or store copy of <paramref name="storeId"/> changed (once per scope and store).</summary>
    public void AddMenuChanged(Guid storeId)
    {
        if (!_pending.Exists(p => p.StoreId == storeId && p.Method == OrdersHub.MenuChangedMethod))
        {
            _pending.Add((storeId, OrdersHub.MenuChangedMethod, new MenuChanged(storeId, clock.GetUtcNow())));
        }
    }

    public async Task FlushAsync(CancellationToken ct)
    {
        var batch = _pending.ToList();
        _pending.Clear();
        foreach (var (storeId, method, message) in batch)
        {
            try
            {
                await hub.Clients.Group(OrdersHub.StoreGroup(storeId)).SendAsync(method, message, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogSendFailed(logger, ex, method, storeId);
            }
        }
    }

    public void Discard() => _pending.Clear();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not push {Method} for store {StoreId} to the hub")]
    private static partial void LogSendFailed(ILogger logger, Exception exception, string method, Guid storeId);
}

/// <summary>Flushes <see cref="OrderNotifications"/> after a commit: of the explicit transaction, or of a save without one.</summary>
internal sealed class OrderNotificationInterceptor(OrderNotifications notifications) : SaveChangesInterceptor, IDbTransactionInterceptor
{
    public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context?.Database.CurrentTransaction is null)
        {
            await notifications.FlushAsync(cancellationToken);
        }

        return result;
    }

    async Task IDbTransactionInterceptor.TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken) =>
        await notifications.FlushAsync(cancellationToken);

    Task IDbTransactionInterceptor.TransactionRolledBackAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken)
    {
        notifications.Discard();
        return Task.CompletedTask;
    }
}
