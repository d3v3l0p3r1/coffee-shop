using System.Data.Common;
using CoffeeShop.Security;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

namespace CoffeeShop.Barista.Features.Tickets;

/// <summary>
/// SignalR hub <c>/hubs/kds</c> (T19): barista displays join their store's group on connect and receive
/// <see cref="TicketCreated"/>, <see cref="TicketUpdated"/>, <see cref="TicketCancelled"/> and <see cref="TicketRemoved"/>
/// with a <see cref="TicketDto"/>. Read-only: clients act through the REST API and re-fetch <c>GET /tickets</c> on
/// reconnect. One replica in the MVP, so no backplane (T40).
/// </summary>
internal sealed class KdsHub : Hub
{
    public const string Path = "/hubs/kds";
    public const string TicketCreated = nameof(TicketCreated);
    public const string TicketUpdated = nameof(TicketUpdated);
    public const string TicketCancelled = nameof(TicketCancelled);
    public const string TicketRemoved = nameof(TicketRemoved);

    /// <summary>Ping interval for displays (default SignalR: 15 s); clients time out after 3 missed pings.</summary>
    public static readonly TimeSpan KeepAliveInterval = TimeSpan.FromSeconds(5);

    public static string StoreGroup(Guid storeId) => $"store:{storeId}";

    public override async Task OnConnectedAsync()
    {
        if (!Guid.TryParse(Context.User?.FindFirst(CoffeeShopClaims.StoreId)?.Value, out var storeId))
        {
            Context.Abort(); // an account without a store has no tickets
            return;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, StoreGroup(storeId), Context.ConnectionAborted);
        await base.OnConnectedAsync();
    }
}

/// <summary>
/// Ticket changes of the current DI scope, sent to the hub only after the database commit (a display that re-fetches on
/// the message sees the new state). Best effort: displays also re-fetch on reconnect.
/// </summary>
internal sealed partial class TicketNotifications(IHubContext<KdsHub> hub, ILogger<TicketNotifications> logger)
{
    private readonly List<(Guid StoreId, string Method, TicketDto Ticket)> _pending = [];

    public void Add(Ticket ticket, string method) => _pending.Add((ticket.StoreId, method, TicketDto.From(ticket)));

    public async Task FlushAsync(CancellationToken ct)
    {
        var batch = _pending.ToList();
        _pending.Clear();
        foreach (var (storeId, method, ticket) in batch)
        {
            try
            {
                await hub.Clients.Group(KdsHub.StoreGroup(storeId)).SendAsync(method, ticket, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogSendFailed(logger, ex, method, ticket.Id);
            }
        }
    }

    public void Discard() => _pending.Clear();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not push {Method} for ticket {TicketId} to the hub")]
    private static partial void LogSendFailed(ILogger logger, Exception exception, string method, Guid ticketId);
}

/// <summary>Flushes <see cref="TicketNotifications"/> after a commit: of the explicit transaction, or of a save without one.</summary>
internal sealed class TicketNotificationInterceptor(TicketNotifications notifications) : SaveChangesInterceptor, IDbTransactionInterceptor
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
