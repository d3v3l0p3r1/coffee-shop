using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Barista.Features.Tickets;

/// <summary>
/// Every <see cref="BaristaOptions.HousekeepingInterval"/>: Ready tickets untouched for <see cref="BaristaOptions.ReadyToDone"/>
/// become Done (hub <c>TicketRemoved</c>), and tickets received more than <see cref="BaristaOptions.Retention"/> ago are
/// deleted (plan §8.1: tickets are short-lived). Safe with several replicas: a concurrent change makes the save fail and
/// the ticket is looked at again next round.
/// </summary>
internal sealed partial class TicketHousekeeping(
    IServiceScopeFactory scopes, IOptions<BaristaOptions> options, TimeProvider clock, ILogger<TicketHousekeeping> logger) : BackgroundService
{
    private const int BatchSize = 200;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.HousekeepingInterval, clock);
        do
        {
            try
            {
                await RunAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                LogFailed(logger, ex);
            }
        }
        while (await WaitAsync(timer, stoppingToken));
    }

    /// <summary>One round; returns how many tickets became Done and how many were deleted.</summary>
    internal async Task<(int Done, int Purged)> RunAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BaristaDbContext>();
        var notifications = scope.ServiceProvider.GetRequiredService<TicketNotifications>();

        var readyBefore = now - options.Value.ReadyToDone;
        var stale = await db.Tickets.IgnoreQueryFilters()
            .Where(t => t.Status == TicketStatus.Ready && t.LastActionAt <= readyBefore)
            .OrderBy(t => t.LastActionAt).Take(BatchSize).ToListAsync(ct);
        foreach (var ticket in stale)
        {
            ticket.MarkDone(now);
            notifications.Add(ticket, KdsHub.TicketRemoved);
        }

        var done = 0;
        try
        {
            await db.SaveChangesAsync(ct);
            done = stale.Count;
        }
        catch (DbUpdateConcurrencyException)
        {
            notifications.Discard(); // a recall or undo meanwhile: next round
        }

        var purgeBefore = now - options.Value.Retention;
        var purged = await db.Tickets.IgnoreQueryFilters().Where(t => t.ReceivedAt < purgeBefore).ExecuteDeleteAsync(ct);
        if (done > 0)
        {
            LogDone(logger, done);
        }

        if (purged > 0)
        {
            LogPurged(logger, purged, options.Value.Retention); // retention evidence (T34): Information, so it reaches Log Analytics
        }

        return (done, purged);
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

    [LoggerMessage(Level = LogLevel.Debug, Message = "Ticket housekeeping: {Done} done")]
    private static partial void LogDone(ILogger logger, int done);

    [LoggerMessage(Level = LogLevel.Information, Message = "Retention: deleted {Count} barista tickets older than {Retention}")]
    private static partial void LogPurged(ILogger logger, int count, TimeSpan retention);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ticket housekeeping failed")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
