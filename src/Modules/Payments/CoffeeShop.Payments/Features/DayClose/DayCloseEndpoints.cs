using System.Globalization;
using System.Text;
using System.Text.Json;
using CoffeeShop.Persistence;
using CoffeeShop.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CoffeeShop.Payments.Features.DayClose;

/// <summary>Body of <c>POST /day-closes</c>; the business date defaults to today's.</summary>
internal sealed record CloseDayRequest(DateOnly? BusinessDate);

/// <summary>Body of <c>POST /day-closes/{id}/reopen</c>.</summary>
internal sealed record ReopenDayRequest(string? Reason);

/// <summary>A day close with its Z report.</summary>
internal sealed record DayCloseResponse(
    Guid Id, DateOnly BusinessDate, int Version, DayCloseStatus Status, DateTimeOffset ClosedAt, Guid? ClosedBy,
    DateTimeOffset? ReopenedAt, Guid? ReopenedBy, string? ReopenReason, ZReport Report)
{
    public static DayCloseResponse From(DayClose d) =>
        new(d.Id, d.BusinessDate, d.Version, d.Status, d.ClosedAt, d.ClosedBy, d.ReopenedAt, d.ReopenedBy, d.ReopenReason, DayCloseService.Read(d));
}

/// <summary>The X report: live figures, what blocks the close, and the Z report in force if the day is closed.</summary>
internal sealed record DayPreviewResponse(ZReport Report, IReadOnlyList<string> Blockers, DayCloseResponse? Closed);

/// <summary>Day close (T27): X report, Z report, reopen, history, PDF and the tips export for payroll.</summary>
internal static class DayCloseEndpoints
{
    public const string Path = $"/api/{PaymentsModule.Name}/day-closes";
    public const string TipsPath = $"/api/{PaymentsModule.Name}/exports/tips";

    /// <summary>Problem type of a 409 when the business day is closed (a paper slip or drawer reopen for it).</summary>
    public const string DayClosed = "https://coffeeshop/problems/day-closed";

    /// <summary>The longest range of the history and the tips export.</summary>
    public const int MaxDays = 93;

    public static void MapDayCloses(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup(Path).WithTags(PaymentsModule.Name);
        group.MapGet("/preview", PreviewAsync).RequireAuthorization(CoffeeShopPolicies.Manager);
        group.MapPost("", CloseAsync).RequireAuthorization(CoffeeShopPolicies.Manager);
        group.MapPost("/{id:guid}/reopen", ReopenAsync).RequireAuthorization(CoffeeShopPolicies.Owner);
        group.MapGet("", ListAsync).RequireAuthorization(CoffeeShopPolicies.Manager);
        group.MapGet("/{id:guid}", GetAsync).RequireAuthorization(CoffeeShopPolicies.Manager);
        group.MapGet("/{id:guid}.pdf", PdfAsync).RequireAuthorization(CoffeeShopPolicies.Manager);
        app.MapGet(TipsPath, TipsAsync).WithTags(PaymentsModule.Name).RequireAuthorization(CoffeeShopPolicies.Manager);
    }

    /// <summary>Live figures of a day (default: today), checked against the PSP.</summary>
    private static async Task<IResult> PreviewAsync(DateOnly? businessDate, PaymentsDbContext db, DayCloseService days, ICurrentStore store, CancellationToken ct)
    {
        var storeId = store.StoreId!.Value;
        var date = businessDate ?? await days.TodayAsync(storeId, ct);
        var closed = await db.DayCloses.AsNoTracking().SingleOrDefaultAsync(d => d.BusinessDate == date && d.Status == DayCloseStatus.Closed, ct);
        var version = await NextVersionAsync(db, date, ct);
        var preview = await days.PreviewAsync(storeId, date, version, checkPsp: true, ct);
        return TypedResults.Ok(new DayPreviewResponse(preview.Report, preview.Blockers, closed is null ? null : DayCloseResponse.From(closed)));
    }

    /// <summary>
    /// Closes the day: refused (409, <c>reasons</c>) while a drawer of the day is open or a card payment is running, or
    /// when the day is already closed. Stores the Z report as it is now; it never changes after.
    /// </summary>
    private static async Task<IResult> CloseAsync(
        CloseDayRequest body, PaymentsDbContext db, DayCloseService days, ICurrentStore store, ICurrentUser user, PaymentsMetrics metrics, TimeProvider clock, CancellationToken ct)
    {
        var storeId = store.StoreId!.Value;
        var date = body.BusinessDate ?? await days.TodayAsync(storeId, ct);
        if (await days.IsClosedAsync(date, ct))
        {
            return TypedResults.Problem($"{date:yyyy-MM-dd} is already closed.", statusCode: StatusCodes.Status409Conflict, type: DayClosed);
        }

        var version = await NextVersionAsync(db, date, ct);
        var preview = await days.PreviewAsync(storeId, date, version, checkPsp: true, ct);
        if (preview.Blockers.Count > 0)
        {
            return TypedResults.Problem(
                string.Join(" ", preview.Blockers), statusCode: StatusCodes.Status409Conflict, title: "The day cannot be closed yet",
                extensions: new Dictionary<string, object?> { ["reasons"] = preview.Blockers });
        }

        var close = new DayClose
        {
            Id = Guid.CreateVersion7(),
            StoreId = storeId,
            BusinessDate = date,
            Version = version,
            Status = DayCloseStatus.Closed,
            Document = JsonSerializer.Serialize(preview.Report, DayCloseService.Json),
            ClosedAt = clock.GetUtcNow(),
            ClosedBy = user.StaffId ?? user.UserObjectId,
        };
        db.DayCloses.Add(close);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return TypedResults.Problem($"{date:yyyy-MM-dd} was closed meanwhile.", statusCode: StatusCodes.Status409Conflict, type: DayClosed);
        }

        metrics.Closed(preview.Report);
        return TypedResults.Created($"{Path}/{close.Id}", DayCloseResponse.From(close));
    }

    /// <summary>An owner reopens a closed day: this version is kept as superseded; the next close is a new version.</summary>
    private static async Task<IResult> ReopenAsync(Guid id, ReopenDayRequest body, PaymentsDbContext db, ICurrentUser user, TimeProvider clock, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(body.Reason) || body.Reason.Trim().Length > 200)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["reason"] = ["A reason (up to 200 characters) is required."] });
        }

        if (await db.DayCloses.SingleOrDefaultAsync(d => d.Id == id, ct) is not { } close)
        {
            return TypedResults.NotFound();
        }

        if (close.Status != DayCloseStatus.Closed)
        {
            return TypedResults.Problem("This version was already reopened.", statusCode: StatusCodes.Status409Conflict);
        }

        close.Status = DayCloseStatus.Superseded;
        close.ReopenedAt = clock.GetUtcNow();
        close.ReopenedBy = user.StaffId ?? user.UserObjectId;
        close.ReopenReason = body.Reason.Trim();
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(DayCloseResponse.From(close));
    }

    /// <summary>Every version of the days in the range (default: the last 31 days), newest first.</summary>
    private static async Task<IResult> ListAsync(DateOnly? from, DateOnly? to, PaymentsDbContext db, DayCloseService days, ICurrentStore store, CancellationToken ct)
    {
        var end = to ?? await days.TodayAsync(store.StoreId!.Value, ct);
        var start = from ?? end.AddDays(-30);
        if (Range(start, end) is { } error)
        {
            return error;
        }

        var closes = await db.DayCloses.AsNoTracking().Where(d => d.BusinessDate >= start && d.BusinessDate <= end)
            .OrderByDescending(d => d.BusinessDate).ThenByDescending(d => d.Version).ToListAsync(ct);
        return TypedResults.Ok(closes.Select(DayCloseResponse.From).ToList());
    }

    private static async Task<IResult> GetAsync(Guid id, PaymentsDbContext db, CancellationToken ct) =>
        await db.DayCloses.AsNoTracking().SingleOrDefaultAsync(d => d.Id == id, ct) is { } close
            ? TypedResults.Ok(DayCloseResponse.From(close))
            : TypedResults.NotFound();

    private static async Task<IResult> PdfAsync(Guid id, PaymentsDbContext db, CancellationToken ct)
    {
        if (await db.DayCloses.AsNoTracking().SingleOrDefaultAsync(d => d.Id == id, ct) is not { } close)
        {
            return TypedResults.NotFound();
        }

        var pdf = ZReportPdf.Render(DayCloseService.Read(close), close.Status == DayCloseStatus.Superseded);
        return TypedResults.File(pdf, "application/pdf", $"z-report-{close.BusinessDate:yyyy-MM-dd}-v{close.Version}.pdf");
    }

    /// <summary>
    /// Tips per staff and day for payroll (CSV, UTF-8 with BOM so Excel reads it): from the Z report in force, live for a
    /// day not closed yet. Columns: <c>business_date, staff_id, staff_name, card_tips, cash_tips, orders_count</c>.
    /// </summary>
    private static async Task<IResult> TipsAsync(DateOnly? from, DateOnly? to, string? format, DayCloseService days, ICurrentStore store, CancellationToken ct)
    {
        if (format is not (null or "csv"))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["format"] = ["Only csv."] });
        }

        if (from is not { } start || to is not { } end)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["from"] = ["from and to are required."] });
        }

        if (Range(start, end) is { } error)
        {
            return error;
        }

        var csv = new StringBuilder("business_date,staff_id,staff_name,card_tips,cash_tips,orders_count\r\n");
        for (var date = start; date <= end; date = date.AddDays(1))
        {
            foreach (var row in await days.TipsAsync(store.StoreId!.Value, date, ct))
            {
                csv.Append(CultureInfo.InvariantCulture, $"{date:yyyy-MM-dd},{row.StaffId},{Quote(row.StaffName)},{row.CardTips:0.00},{row.CashTips:0.00},{row.OrdersCount}\r\n");
            }
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
        return TypedResults.File(bytes, "text/csv; charset=utf-8", $"tips-{start:yyyy-MM-dd}-{end:yyyy-MM-dd}.csv");
    }

    // A name never starts a formula in Excel, and quotes are doubled.
    internal static string Quote(string value)
    {
        var text = value.Length > 0 && "=+-@\t\r".Contains(value[0], StringComparison.Ordinal) ? "'" + value : value;
        return text.IndexOfAny([',', '"', '\r', '\n']) >= 0 || text != value ? $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : text;
    }

    private static Microsoft.AspNetCore.Http.HttpResults.ValidationProblem? Range(DateOnly from, DateOnly to) =>
        to < from || to.DayNumber - from.DayNumber >= MaxDays
            ? TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["to"] = [$"to must be on or after from, at most {MaxDays} days."] })
            : null;

    private static async Task<int> NextVersionAsync(PaymentsDbContext db, DateOnly date, CancellationToken ct) =>
        (await db.DayCloses.Where(d => d.BusinessDate == date).MaxAsync(d => (int?)d.Version, ct) ?? 0) + 1;
}
