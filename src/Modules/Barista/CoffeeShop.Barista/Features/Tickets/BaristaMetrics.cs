using System.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;

namespace CoffeeShop.Barista.Features.Tickets;

/// <summary>
/// Meter <c>CoffeeShop.Barista</c> (T19): the order-to-ready SLA (plan §11) for the T31 dashboard. Each histogram is
/// recorded once per station of the ticket, tag <c>station</c>. Azure Monitor keeps only sum, count, min and max of a
/// histogram, so each Ready is also logged with <c>OrderToReadySeconds</c>; the T31 workbook takes p50/p95 from those logs.
/// </summary>
internal sealed partial class BaristaMetrics
{
    public const string MeterName = "CoffeeShop.Barista";

    private readonly Histogram<double> _orderToReady;
    private readonly Histogram<double> _waitToStart;

    private readonly ILogger<BaristaMetrics> _logger;

    public BaristaMetrics(IMeterFactory meters, ILogger<BaristaMetrics> logger)
    {
        _logger = logger;
        var meter = meters.Create(MeterName);
        _orderToReady = meter.CreateHistogram<double>("barista.order_to_ready_seconds", "s", "Ticket received until marked Ready.");
        _waitToStart = meter.CreateHistogram<double>("barista.wait_to_start_seconds", "s", "Ticket received until a barista starts it.");
    }

    public void Started(Ticket ticket)
    {
        if (ticket.StartedAt is { } at)
        {
            Record(_waitToStart, ticket, at);
        }
    }

    public void Ready(Ticket ticket)
    {
        if (ticket.ReadyAt is { } at)
        {
            Record(_orderToReady, ticket, at);
            LogReady(_logger, ticket.Id, Math.Round(Math.Max(0, (at - ticket.ReceivedAt).TotalSeconds), 1));
        }
    }

    private static void Record(Histogram<double> histogram, Ticket ticket, DateTimeOffset at)
    {
        var seconds = Math.Max(0, (at - ticket.ReceivedAt).TotalSeconds);
        foreach (var station in ticket.Stations)
        {
            histogram.Record(seconds, new KeyValuePair<string, object?>("station", station));
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Ticket {TicketId} ready after {OrderToReadySeconds} s")]
    private static partial void LogReady(ILogger logger, Guid ticketId, double orderToReadySeconds);
}
