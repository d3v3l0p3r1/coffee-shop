using Confluent.Kafka;

namespace CoffeeShop.Messaging;

/// <summary>
/// Kafka settings. Locally this points at the Kafka container; in Azure it points at the
/// Event Hubs Kafka endpoint ({namespace}.servicebus.windows.net:9093) with the namespace
/// connection string as <see cref="ConnectionString"/>.
/// </summary>
public sealed class KafkaOptions
{
    public const string SectionName = "Kafka";

    /// <summary>Broker list. <c>ConnectionStrings:kafka</c> (set by the Aspire AppHost) wins when present.</summary>
    public string BootstrapServers { get; set; } = "localhost:9092";

    /// <summary>
    /// Development only: create every topic of <see cref="TopicCatalog"/> at startup with its partition count,
    /// so local Kafka matches Event Hubs (where Bicep creates the topics). Set by the AppHost.
    /// </summary>
    public bool CreateTopics { get; set; }

    /// <summary>Event Hubs connection string. When set, SASL_SSL/PLAIN is used.</summary>
    public string? ConnectionString { get; set; }

    internal void Apply(ClientConfig config)
    {
        config.BootstrapServers = BootstrapServers;
        if (!string.IsNullOrWhiteSpace(ConnectionString))
        {
            config.SecurityProtocol = SecurityProtocol.SaslSsl;
            config.SaslMechanism = SaslMechanism.Plain;
            config.SaslUsername = "$ConnectionString";
            config.SaslPassword = ConnectionString;
        }
    }
}
