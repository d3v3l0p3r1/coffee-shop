using System.Diagnostics.Metrics;

namespace CoffeeShop.Ordering.Features.Orders;

/// <summary>
/// Meter <c>CoffeeShop.Ordering</c> (T31): <c>ordering.orders_created</c>, one per order stored (not per replay of the
/// same order id), tag <c>channel</c>. The dashboard's "orders per hour" tile.
/// </summary>
internal sealed class OrderingMetrics
{
    public const string MeterName = "CoffeeShop.Ordering";

    private readonly Counter<long> _created;

    public OrderingMetrics(IMeterFactory meters)
    {
        var meter = meters.Create(MeterName);
        _created = meter.CreateCounter<long>("ordering.orders_created", description: "Orders stored");
    }

    public void Created(Order order) =>
        _created.Add(1, new KeyValuePair<string, object?>("channel", order.Channel.ToString()));
}
