using CoffeeShop.Messaging;
using CoffeeShop.Ordering.Contracts.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Ordering.Features.Orders;

/// <summary>
/// Every <see cref="OrderingOptions.SweepInterval"/>: cancels Pending orders without payment after
/// <see cref="OrderingOptions.PendingTimeout"/> (reason <c>PaymentTimeout</c>; paper slips excepted) and erases ticket
/// labels older than <see cref="OrderingOptions.TicketLabelRetention"/>. Safe with several replicas: a concurrent
/// change makes the save fail and the order is looked at again next round.
/// </summary>
internal sealed partial class PendingOrderSweeper(
    IServiceScopeFactory scopes, IOptions<OrderingOptions> options, TimeProvider clock, ILogger<PendingOrderSweeper> logger) : BackgroundService
{
    private const int BatchSize = 100;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.SweepInterval, clock);
        do
        {
            try
            {
                await SweepAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                LogFailed(logger, ex);
            }
        }
        while (await WaitAsync(timer, stoppingToken));
    }

    /// <summary>One round; returns the number of orders cancelled.</summary>
    internal async Task<int> SweepAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var cutoff = now - options.Value.PendingTimeout;
        var cancelled = 0;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OrderingDbContext>();
            var ids = await db.Orders.IgnoreQueryFilters().IgnoreAutoIncludes()
                .Where(o => o.Status == OrderStatus.Pending && o.PriceSource == PriceSource.Server && o.CreatedAt < cutoff)
                .OrderBy(o => o.CreatedAt).Select(o => o.Id).Take(BatchSize).ToListAsync(ct);
            foreach (var id in ids)
            {
                cancelled += await CancelAsync(id, now, ct) ? 1 : 0;
            }

            var labelCutoff = now - options.Value.TicketLabelRetention;
            var erased = await db.Orders.IgnoreQueryFilters()
                .Where(o => o.TicketLabel != null && o.CreatedAt < labelCutoff)
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.TicketLabel, (string?)null), ct);
            if (erased > 0)
            {
                LogLabelsErased(logger, erased, options.Value.TicketLabelRetention); // retention evidence (T34)
            }
        }

        if (cancelled > 0)
        {
            LogCancelled(logger, cancelled);
        }

        return cancelled;
    }

    private async Task<bool> CancelAsync(Guid id, DateTimeOffset now, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrderingDbContext>();
        var order = await db.Orders.IgnoreQueryFilters().AsSplitQuery().SingleAsync(o => o.Id == id, ct);
        if (order.Status != OrderStatus.Pending)
        {
            return false;
        }

        var transition = order.Cancel(OrderCancelReason.PaymentTimeout, now);
        OrderEvents.For(scope.ServiceProvider.GetRequiredService<IEventPublisher>(), order, transition, now);
        scope.ServiceProvider.GetRequiredService<OrderNotifications>().Add(order);
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false; // paid or cancelled meanwhile
        }
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try
        {
            return await timer.WaitForNextTickAsync(ct);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Cancelled {Count} unpaid orders after the payment timeout")]
    private static partial void LogCancelled(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Retention: erased {Count} ticket labels older than {Retention}")]
    private static partial void LogLabelsErased(ILogger logger, int count, TimeSpan retention);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Pending order sweep failed")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
