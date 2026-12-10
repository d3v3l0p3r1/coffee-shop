using Confluent.Kafka;

namespace CoffeeShop.Messaging;

/// <summary>How the clients authenticate to the broker.</summary>
public enum KafkaAuth
{
    /// <summary>Local Kafka, PLAINTEXT.</summary>
    None,

    /// <summary>Azure Event Hubs with managed identity: SASL_SSL + OAUTHBEARER via <c>DefaultAzureCredential</c>.</summary>
    EntraId,

    /// <summary>Fallback: SASL_SSL + PLAIN with the Event Hubs connection string (from Key Vault).</summary>
    ConnectionString,
}

/// <summary>
/// Kafka settings (section <c>Kafka</c>). Locally the Aspire Kafka container; in Azure the Event Hubs Kafka endpoint
/// <c>{namespace}.servicebus.windows.net:9093</c> with <see cref="KafkaAuth.EntraId"/>.
/// </summary>
public sealed class KafkaOptions
{
    public const string SectionName = "Kafka";

    /// <summary>Broker list. <c>ConnectionStrings:kafka</c> (set by the Aspire AppHost) wins when present.</summary>
    public string BootstrapServers { get; set; } = "localhost:9092";

    /// <summary>Authentication mode. Default <see cref="KafkaAuth.None"/>; <see cref="KafkaAuth.ConnectionString"/> when only a connection string is set.</summary>
    public KafkaAuth? Auth { get; set; }

    /// <summary>Event Hubs connection string, for <see cref="KafkaAuth.ConnectionString"/>.</summary>
    public string? ConnectionString { get; set; }

    /// <summary>Client id prefix: <c>&lt;ClientId&gt;-&lt;module&gt;-&lt;replica&gt;</c>. Defaults to the application name.</summary>
    public string? ClientId { get; set; }

    /// <summary>Idempotent producer. Turn off for Event Hubs Standard if it rejects it (T08 open point); consumers are idempotent anyway.</summary>
    public bool EnableIdempotence { get; set; } = true;

    /// <summary>
    /// Development only: create every topic of <see cref="TopicCatalog"/> at startup with its partition count,
    /// so local Kafka matches Event Hubs (where Bicep creates the topics). Set by the AppHost.
    /// </summary>
    public bool CreateTopics { get; set; }

    /// <summary>
    /// Waits between in-process attempts before a message goes to the retry topic. Default 200 ms, 1 s, 5 s (so 4 attempts).
    /// Empty means the default; configuration replaces the whole list (the binder would otherwise append to an initialised array).
    /// </summary>
    public TimeSpan[] HandlerRetryDelays { get; set; } = [];

    /// <summary>Delays of the retry-topic rounds. Default 1, 5, 15 minutes; after the last round the message goes to the DLQ.</summary>
    public TimeSpan[] RetryTopicDelays { get; set; } = [];

    /// <summary>Run the outbox relays in this process (one per module with a DbContext). Default on.</summary>
    public bool OutboxRelay { get; set; } = true;

    /// <summary>Run the modules' event consumers in this process. Default on; module tests without Kafka turn it off.</summary>
    public bool Consumers { get; set; } = true;

    /// <summary>
    /// A consumer that stays out of its group this long while a broker is reachable is closed and created again
    /// (<see cref="GroupMembershipWatch"/>). Default 1 minute.
    /// </summary>
    public TimeSpan ConsumerRejoinTimeout { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>Fallback poll of the outbox when no in-process commit signals new rows (other replicas). Default 1 s.</summary>
    public TimeSpan OutboxPollInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Rows per relay transaction. Default 100.</summary>
    public int OutboxBatchSize { get; set; } = 100;

    /// <summary>Sent outbox rows are deleted after this. Default 7 days.</summary>
    public TimeSpan OutboxRetention { get; set; } = TimeSpan.FromDays(7);

    /// <summary>Inbox rows are deleted after this; longer than topic retention (7 d) plus the retry window. Default 30 days.</summary>
    public TimeSpan InboxRetention { get; set; } = TimeSpan.FromDays(30);

    internal static readonly TimeSpan[] DefaultHandlerRetryDelays = [TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5)];

    internal static readonly TimeSpan[] DefaultRetryTopicDelays = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15)];

    internal KafkaAuth EffectiveAuth => Auth ?? (string.IsNullOrWhiteSpace(ConnectionString) ? KafkaAuth.None : KafkaAuth.ConnectionString);

    internal void Apply(ClientConfig config)
    {
        config.BootstrapServers = BootstrapServers;
        switch (EffectiveAuth)
        {
            case KafkaAuth.ConnectionString:
                config.SecurityProtocol = SecurityProtocol.SaslSsl;
                config.SaslMechanism = SaslMechanism.Plain;
                config.SaslUsername = "$ConnectionString";
                config.SaslPassword = ConnectionString;
                break;
            case KafkaAuth.EntraId:
                config.SecurityProtocol = SecurityProtocol.SaslSsl;
                config.SaslMechanism = SaslMechanism.OAuthBearer;
                break;
            case KafkaAuth.None:
            default:
                break;
        }
    }
}
