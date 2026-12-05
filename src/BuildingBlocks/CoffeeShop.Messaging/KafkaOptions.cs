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

    public string BootstrapServers { get; set; } = "localhost:9092";

    /// <summary>Event Hubs connection string. When set, SASL_SSL/PLAIN is used.</summary>
    public string? ConnectionString { get; set; }

    /// <summary>Consumer group id. Defaults to the service name.</summary>
    public string? GroupId { get; set; }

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
