using System.Text.Json;
using CoffeeShop.Catalog.Contracts;
using CoffeeShop.Catalog.Contracts.Events;
using CoffeeShop.Messaging;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Payments.Features.CardPayments;
using CoffeeShop.Payments.Features.Drawers;
using CoffeeShop.Payments.Features.Refunds;
using CoffeeShop.Payments.Features.Stores;
using CoffeeShop.Payments.Providers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CoffeeShop.Payments.Features.DayClose;

/// <summary>The live Z report of a day (X report), what stops its close, and whether it is closed.</summary>
internal sealed record DayPreview(ZReport Report, IReadOnlyList<string> Blockers);

/// <summary>Loads a business day and computes its Z report (T27); reads staff names from Catalog when it is in this host.</summary>
internal sealed partial class DayCloseService(
    PaymentsDbContext db, IPaymentProvider provider, IServiceProvider services, TimeProvider clock, ILogger<DayCloseService> logger)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The store's replica (time zone, business day start); UTC and midnight before Catalog's first event.</summary>
    public async Task<StoreReplica> StoreAsync(Guid storeId, CancellationToken ct) =>
        await db.StoreReplicas.AsNoTracking().SingleOrDefaultAsync(s => s.StoreId == storeId, ct)
        ?? new StoreReplica { StoreId = storeId };

    /// <summary>Today's business date in the store.</summary>
    public async Task<DateOnly> TodayAsync(Guid storeId, CancellationToken ct) => (await StoreAsync(storeId, ct)).BusinessDate(clock.GetUtcNow());

    /// <summary>True when the day has a Z report in force (a sale or drawer change for it is refused).</summary>
    public Task<bool> IsClosedAsync(DateOnly date, CancellationToken ct) =>
        db.DayCloses.AnyAsync(d => d.BusinessDate == date && d.Status == DayCloseStatus.Closed, ct);

    /// <summary>The report and, for a close, why it cannot happen yet: drawers still open, card payments still running.</summary>
    public async Task<DayPreview> PreviewAsync(Guid storeId, DateOnly date, int version, bool checkPsp, CancellationToken ct)
    {
        var input = await LoadAsync(storeId, date, ct);
        var psp = checkPsp ? await ReconcileAsync(input, ct) : ZPsp.NotChecked("Not checked.");
        var report = ZReportBuilder.Build(input, version, clock.GetUtcNow(), psp);

        var blockers = new List<string>();
        var orderIds = input.Orders.Select(o => o.OrderId).ToList();
        var running = await db.Payments.CountAsync(p => orderIds.Contains(p.OrderId) && (p.Status == PaymentStatus.Initiated || p.Status == PaymentStatus.Processing), ct);
        if (running > 0)
        {
            blockers.Add($"{running} card payment(s) still running on a reader.");
        }

        var open = input.Drawers.Count(d => d.Session.IsOpen);
        if (open > 0)
        {
            blockers.Add($"{open} cash drawer(s) still open: count and close them first.");
        }

        return new DayPreview(report, blockers);
    }

    /// <summary>The tips rows of a day for payroll: from the Z report in force, or live while the day is open.</summary>
    public async Task<IReadOnlyList<ZStaffTips>> TipsAsync(Guid storeId, DateOnly date, CancellationToken ct)
    {
        if (await db.DayCloses.AsNoTracking().SingleOrDefaultAsync(d => d.BusinessDate == date && d.Status == DayCloseStatus.Closed, ct) is { } closed)
        {
            return Read(closed).Tips.ByStaff;
        }

        var input = await LoadAsync(storeId, date, ct);
        return ZReportBuilder.Build(input, 0, clock.GetUtcNow(), ZPsp.NotChecked("Not checked.")).Tips.ByStaff;
    }

    public static ZReport Read(DayClose close) =>
        JsonSerializer.Deserialize<ZReport>(close.Document, Json) ?? throw new InvalidOperationException($"Day close {close.Id} has no report.");

    private async Task<ZReportInput> LoadAsync(Guid storeId, DateOnly date, CancellationToken ct)
    {
        var store = await StoreAsync(storeId, ct);
        var (from, to) = store.Window(date);
        var settings = store.Payload is { Length: > 2 } payload ? JsonSerializer.Deserialize<StoreSettingsChanged>(payload, EventSerialization.Options) : null;

        var orders = await db.OrderSnapshots.AsNoTracking().Where(o => o.BusinessDate == date).ToListAsync(ct);
        var orderIds = orders.Select(o => o.OrderId).ToList();
        var payments = await db.Payments.AsNoTracking().Where(p => orderIds.Contains(p.OrderId) && p.Status == PaymentStatus.Succeeded).ToListAsync(ct);
        var refunds = await db.Refunds.AsNoTracking()
            .Where(r => r.Status == RefundStatus.Succeeded && r.CompletedAt >= from && r.CompletedAt < to).ToListAsync(ct);
        var refundPaymentIds = refunds.Select(r => r.PaymentId).Distinct().ToList();
        var refunded = await db.Payments.AsNoTracking().Where(p => refundPaymentIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var pending = await db.Refunds.CountAsync(r => r.Status == RefundStatus.Pending && r.CreatedAt < to, ct);

        var sessions = await db.DrawerSessions.AsNoTracking().Where(s => s.OpenedAt >= from && s.OpenedAt < to).ToListAsync(ct);
        var sessionIds = sessions.Select(s => s.Id).ToList();
        var movements = (await db.CashMovements.AsNoTracking().Where(m => sessionIds.Contains(m.DrawerSessionId)).ToListAsync(ct))
            .ToLookup(m => m.DrawerSessionId);

        return new ZReportInput(
            storeId,
            settings?.Name,
            date,
            from,
            to,
            store.TimeZone,
            settings?.Currency ?? orders.FirstOrDefault()?.Currency ?? "USD",
            orders,
            payments,
            refunds,
            refunded,
            pending,
            [.. sessions.Select(s => (s, (IReadOnlyList<CashMovement>)[.. movements[s.Id]]))],
            await StaffAsync(ct));
    }

    private async Task<IReadOnlyDictionary<Guid, string>> StaffAsync(CancellationToken ct)
    {
        if (services.GetService<ICatalogQueries>() is not { } catalog)
        {
            return new Dictionary<Guid, string>();
        }

        var roster = await catalog.GetStaffRosterAsync(ct);
        return roster.ToDictionary(s => s.Id, s => s.DisplayName);
    }

    // Charges an hour either side of the window are read, so a payment tapped just before the day's start still matches.
    private async Task<ZPsp> ReconcileAsync(ZReportInput input, CancellationToken ct)
    {
        IReadOnlyList<PspCharge> charges;
        try
        {
            charges = await provider.ListChargesAsync(input.From.AddHours(-1), input.To.AddHours(1), ct);
        }
        catch (PspException ex)
        {
            LogPspUnavailable(logger, ex, input.BusinessDate);
            return ZPsp.NotChecked($"The PSP could not be read: {ex.Message}");
        }

        var cards = input.Payments.Where(p => p.Method == PaymentMethod.Card).ToList();
        var psp = ZReportBuilder.Reconcile(cards, charges, input.StoreId, input.From, input.To);
        if (psp.Difference != 0 || psp.Unmatched.Count > 0)
        {
            LogCardMismatch(logger, input.BusinessDate, psp.Difference, psp.Unmatched.Count);
        }

        return psp;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Day close {BusinessDate}: the PSP could not be read")]
    private static partial void LogPspUnavailable(ILogger logger, Exception exception, DateOnly businessDate);

    [LoggerMessage(Level = LogLevel.Error, Message = "Day close {BusinessDate}: card total differs from the PSP by {Difference} ({Unmatched} unmatched)")]
    private static partial void LogCardMismatch(ILogger logger, DateOnly businessDate, decimal difference, int unmatched);
}
