using CoffeeShop.Payments.Contracts.Events;
using CoffeeShop.Payments.Providers;
using CoffeeShop.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Payments.Features.CardPayments;

/// <summary>
/// Every <see cref="PaymentsOptions.MonitorInterval"/>: card payments still open after <see cref="PaymentsOptions.CardTimeout"/>
/// (90 s) are read from the PSP. Settled there (a lost webhook) → applied; still waiting → the payment fails with
/// <c>Timeout</c>, then the reader action is cancelled (a success that slips in meanwhile is still recorded). So a lost webhook is settled well within 5 minutes.
/// </summary>
internal sealed partial class CardPaymentMonitor(
    IServiceScopeFactory scopes, IOptions<PaymentsOptions> options, TimeProvider clock, ILogger<CardPaymentMonitor> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogRunFailed(logger, ex);
            }

            await Task.Delay(options.Value.MonitorInterval, clock, stoppingToken);
        }
    }

    /// <summary>One pass; returns how many payments it closed.</summary>
    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        var cutoff = clock.GetUtcNow() - options.Value.CardTimeout;
        List<(Guid Id, Guid StoreId)> due;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
            due = (await db.Payments.IgnoreQueryFilters().AsNoTracking()
                .Where(p => (p.Status == PaymentStatus.Initiated || p.Status == PaymentStatus.Processing) && p.CreatedAt < cutoff)
                .OrderBy(p => p.CreatedAt).Take(100)
                .Select(p => new { p.Id, p.StoreId }).ToListAsync(ct))
                .Select(p => (p.Id, p.StoreId)).ToList();
        }

        var closed = 0;
        foreach (var (id, storeId) in due)
        {
            try
            {
                closed += await SettleAsync(id, storeId, ct) ? 1 : 0;
            }
            catch (DbUpdateConcurrencyException)
            {
                // A webhook or the POS changed it meanwhile: done there.
            }
            catch (PspException ex)
            {
                LogPspFailed(logger, ex, id, ex.Message);
            }
        }

        return closed;
    }

    private async Task<bool> SettleAsync(Guid id, Guid storeId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ScopeContext>().StoreId = storeId;
        var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        var provider = scope.ServiceProvider.GetRequiredService<IPaymentProvider>();
        var settlement = scope.ServiceProvider.GetRequiredService<PaymentSettlement>();
        var payment = await db.Payments.SingleOrDefaultAsync(p => p.Id == id, ct);
        if (payment is not { IsOpen: true })
        {
            return false;
        }

        if (payment.PspReference is { } reference
            && await settlement.ApplyAsync(payment, await provider.GetPaymentAsync(reference, ct), null, ct))
        {
            LogReconciled(logger, payment.Id, payment.Status);
            await db.SaveChangesAsync(ct);
            return true;
        }

        // Our own timeout is recorded first, so the webhook that the reader cancel triggers finds the payment closed.
        settlement.Fail(payment, PaymentFailureReason.Timeout, retryable: true);
        await db.SaveChangesAsync(ct);

        if (payment is { PspReference: { } paidReference, PspReaderId: { } reader })
        {
            await provider.CancelTerminalActionAsync(reader, ct);

            // The customer may have paid while we cancelled: the money was taken, so the success wins.
            if (await provider.GetPaymentAsync(paidReference, ct) is { Status: PspStatus.Succeeded } paid
                && await settlement.ApplyAsync(payment, paid, null, ct))
            {
                await db.SaveChangesAsync(ct);
            }
        }

        return true;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Card payment monitor pass failed")]
    private static partial void LogRunFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Card payment {PaymentId}: the PSP could not be reached: {Reason}")]
    private static partial void LogPspFailed(ILogger logger, Exception exception, Guid paymentId, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Card payment {PaymentId} settled by reconciliation (no webhook): {Status}")]
    private static partial void LogReconciled(ILogger logger, Guid paymentId, PaymentStatus status);
}
