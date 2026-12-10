using System.Text;
using System.Text.Json;
using CoffeeShop.Catalog.Contracts.Events;
using CoffeeShop.Messaging;
using CoffeeShop.Payments.Features.DayClose;
using CoffeeShop.Persistence;
using CoffeeShop.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Payments.Features.SalesTax;

/// <summary>Body of <c>POST /reports/sales-tax/signoffs</c>.</summary>
internal sealed record SignoffRequest(DateOnly? From, DateOnly? To, string? Note);

internal sealed record SignoffResponse(Guid Id, DateOnly From, DateOnly To, string Note, decimal TaxableSales, decimal NetTaxDue, Guid? SignedBy, DateTimeOffset SignedAt)
{
    public static SignoffResponse Of(SalesTaxSignoff s) => new(s.Id, s.From, s.To, s.Note, s.TaxableSales, s.NetTaxDue, s.SignedBy, s.SignedAt);
}

/// <summary>The quarterly NY sales tax report (T28): JSON, CSV or PDF from the closed Z reports, and the accountant's sign-off.</summary>
internal static class SalesTaxEndpoints
{
    public const string Path = $"/api/{PaymentsModule.Name}/reports/sales-tax";

    /// <summary>The longest period: a year.</summary>
    public const int MaxDays = 366;

    public static void MapSalesTax(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup(Path).WithTags(PaymentsModule.Name);
        group.MapGet("", ReportAsync).RequireAuthorization(CoffeeShopPolicies.Manager);
        group.MapGet("/signoffs", SignoffsAsync).RequireAuthorization(CoffeeShopPolicies.Manager);
        group.MapPost("/signoffs", SignOffAsync).RequireAuthorization(CoffeeShopPolicies.Owner);
    }

    /// <summary>The report of [from, to] (default: the current NY sales tax quarter) as <c>json</c>, <c>csv</c> or <c>pdf</c>.</summary>
    private static async Task<IResult> ReportAsync(
        DateOnly? from, DateOnly? to, string? format, PaymentsDbContext db, DayCloseService days, ICurrentStore store, IOptions<PaymentsOptions> options,
        TimeProvider clock, CancellationToken ct)
    {
        if (format is not (null or "json" or "csv" or "pdf"))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["format"] = ["json, csv or pdf."] });
        }

        var storeId = store.StoreId!.Value;
        var today = await days.TodayAsync(storeId, ct);
        var (start, end) = (from, to) switch
        {
            ({ } f, { } t) => (f, t),
            (null, null) => SalesTaxReportBuilder.QuarterOf(today),
            _ => (default, default),
        };
        if (start == default || end < start || end.DayNumber - start.DayNumber >= MaxDays)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["to"] = [$"Give both from and to (or neither), to on or after from, at most {MaxDays} days."] });
        }

        var report = await BuildAsync(db, days, storeId, start, end, today, options.Value, clock, ct);
        return format switch
        {
            "csv" => TypedResults.File(
                [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(SalesTaxReportBuilder.Csv(report))], "text/csv; charset=utf-8", $"sales-tax-{start:yyyy-MM-dd}-{end:yyyy-MM-dd}.csv"),
            "pdf" => TypedResults.File(SalesTaxPdf.Render(report), "application/pdf", $"sales-tax-{start:yyyy-MM-dd}-{end:yyyy-MM-dd}.pdf"),
            _ => TypedResults.Ok(report),
        };
    }

    private static async Task<IResult> SignoffsAsync(DateOnly? from, DateOnly? to, PaymentsDbContext db, CancellationToken ct)
    {
        var query = db.SalesTaxSignoffs.AsNoTracking();
        if (from is { } f)
        {
            query = query.Where(s => s.To >= f);
        }

        if (to is { } t)
        {
            query = query.Where(s => s.From <= t);
        }

        var signoffs = await query.OrderByDescending(s => s.SignedAt).Take(100).ToListAsync(ct);
        return TypedResults.Ok(signoffs.Select(SignoffResponse.Of).ToList());
    }

    /// <summary>The owner records the accountant's review of a period, with the figures as they are now.</summary>
    private static async Task<IResult> SignOffAsync(
        SignoffRequest body, PaymentsDbContext db, DayCloseService days, ICurrentStore store, ICurrentUser user, IOptions<PaymentsOptions> options,
        TimeProvider clock, CancellationToken ct)
    {
        if (body.From is not { } from || body.To is not { } to || to < from || to.DayNumber - from.DayNumber >= MaxDays)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["to"] = ["from and to are required, to on or after from."] });
        }

        if (string.IsNullOrWhiteSpace(body.Note) || body.Note.Trim().Length > 1000)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["note"] = ["A note (up to 1000 characters) is required."] });
        }

        var storeId = store.StoreId!.Value;
        var report = await BuildAsync(db, days, storeId, from, to, await days.TodayAsync(storeId, ct), options.Value, clock, ct);
        var signoff = new SalesTaxSignoff
        {
            Id = Guid.CreateVersion7(),
            StoreId = storeId,
            From = from,
            To = to,
            Note = body.Note.Trim(),
            TaxableSales = report.TaxableSales,
            NetTaxDue = report.NetTaxDue,
            SignedBy = user.StaffId ?? user.UserObjectId,
            SignedAt = clock.GetUtcNow(),
        };
        db.SalesTaxSignoffs.Add(signoff);
        await db.SaveChangesAsync(ct);
        return TypedResults.Created($"{Path}/signoffs/{signoff.Id}", SignoffResponse.Of(signoff));
    }

    private static async Task<SalesTaxReport> BuildAsync(
        PaymentsDbContext db, DayCloseService days, Guid storeId, DateOnly from, DateOnly to, DateOnly today, PaymentsOptions options, TimeProvider clock,
        CancellationToken ct)
    {
        var closes = await db.DayCloses.AsNoTracking()
            .Where(d => d.Status == DayCloseStatus.Closed && d.BusinessDate >= from && d.BusinessDate <= to)
            .ToListAsync(ct);
        var replica = await days.StoreAsync(storeId, ct);
        var settings = replica.Payload is { Length: > 2 } payload ? JsonSerializer.Deserialize<StoreSettingsChanged>(payload, EventSerialization.Options) : null;
        return SalesTaxReportBuilder.Build(
            storeId, settings?.Name, settings?.TaxJurisdiction, from, to, [.. closes.Select(DayCloseService.Read)], today, options.SalesTaxMonthlyThreshold, clock.GetUtcNow());
    }
}
