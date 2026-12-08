namespace CoffeeShop.Messaging;

/// <summary>Kafka header names of the event envelope (CloudEvents Kafka binding, plan §7.3).</summary>
public static class EventHeaders
{
    /// <summary><c>1.0</c>.</summary>
    public const string SpecVersion = "ce_specversion";

    /// <summary>Message id, UUIDv7 (= outbox row id, used by the inbox).</summary>
    public const string Id = "ce_id";

    /// <summary><c>coffeeshop.&lt;module&gt;.&lt;EventName&gt;.v1</c>.</summary>
    public const string Type = "ce_type";

    /// <summary><c>/coffeeshop/&lt;module&gt;</c>.</summary>
    public const string Source = "ce_source";

    /// <summary>RFC 3339 UTC.</summary>
    public const string Time = "ce_time";

    /// <summary>Aggregate id, same as the Kafka key.</summary>
    public const string Subject = "ce_subject";

    /// <summary><c>application/json</c>.</summary>
    public const string ContentType = "content-type";

    /// <summary>W3C trace context.</summary>
    public const string TraceParent = "traceparent";

    /// <summary>W3C trace state.</summary>
    public const string TraceState = "tracestate";

    /// <summary>Store UUID.</summary>
    public const string StoreId = "store-id";

    /// <summary>Id of the business flow (= orderId for order flows).</summary>
    public const string CorrelationId = "correlation-id";

    /// <summary><c>ce_id</c> of the message that caused this one.</summary>
    public const string CausationId = "causation-id";

    /// <summary>The CloudEvents spec version we use.</summary>
    public const string SpecVersionValue = "1.0";

    /// <summary>The payload content type.</summary>
    public const string JsonContentType = "application/json";
}
