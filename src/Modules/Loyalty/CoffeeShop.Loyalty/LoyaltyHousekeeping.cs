using CoffeeShop.Loyalty.Contracts;
using CoffeeShop.Loyalty.Features.Customers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Loyalty;

/// <summary>
/// Every <see cref="LoyaltyOptions.HousekeepingInterval"/>: releases reservations no order picked up within
/// <see cref="LoyaltyOptions.ReservationTime"/>, erases the personal data of customers inactive for
/// <see cref="LoyaltyOptions.InactivityErasure"/> (24 months, owner decision 2026-12-12) and deletes guest contacts
/// past <see cref="LoyaltyOptions.GuestContactRetention"/>. Set-based updates, so safe with several replicas.
/// </summary>
internal sealed partial class LoyaltyHousekeeping(
    IServiceScopeFactory scopes, IOptions<LoyaltyOptions> options, TimeProvider clock, ILogger<LoyaltyHousekeeping> logger) : BackgroundService
{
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

    /// <summary>One round; returns how many reservations were released, customers erased and guest contacts deleted.</summary>
    internal async Task<(int Released, int Erased, int GuestContacts)> RunAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LoyaltyDbContext>();

        // Only reservations no order has claimed: once OrderCreated attached one, OrderPlaced or OrderCancelled ends it.
        var released = await db.Redemptions
            .Where(r => r.Status == RedemptionStatus.Reserved && r.OrderId == null && r.ExpiresAt <= now)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, RedemptionStatus.Released).SetProperty(r => r.ReleasedAt, now), ct);

        var inactiveBefore = now - options.Value.InactivityErasure;
        var erased = await db.Customers
            .Where(c => c.Status == CustomerStatus.Active && c.LastActivityAt < inactiveBefore)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.ExternalObjectId, (Guid?)null)
                .SetProperty(c => c.FirstName, (string?)null)
                .SetProperty(c => c.Email, (string?)null)
                .SetProperty(c => c.Phone, (string?)null)
                .SetProperty(c => c.CardCode, (string?)null)
                .SetProperty(c => c.MarketingConsent, false)
                .SetProperty(c => c.ConsentAt, (DateTimeOffset?)null)
                .SetProperty(c => c.Status, CustomerStatus.Erased)
                .SetProperty(c => c.ErasedAt, now), ct);

        var guests = await db.GuestContacts.Where(g => g.ExpiresAt <= now).ExecuteDeleteAsync(ct);

        if (released > 0)
        {
            LogReleased(logger, released);
        }

        if (erased > 0)
        {
            LogErased(logger, erased, options.Value.InactivityErasure); // retention evidence (T34): Information
        }

        if (guests > 0)
        {
            LogGuests(logger, guests, options.Value.GuestContactRetention);
        }

        return (released, erased, guests);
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Loyalty: released {Count} expired reward reservations")]
    private static partial void LogReleased(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Retention: erased personal data of {Count} loyalty customers inactive for {Period}")]
    private static partial void LogErased(ILogger logger, int count, TimeSpan period);

    [LoggerMessage(Level = LogLevel.Information, Message = "Retention: deleted {Count} guest contacts older than {Retention}")]
    private static partial void LogGuests(ILogger logger, int count, TimeSpan retention);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Loyalty housekeeping failed")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
