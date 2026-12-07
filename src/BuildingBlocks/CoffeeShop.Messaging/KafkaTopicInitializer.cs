using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Messaging;

/// <summary>
/// Development helper: creates the topics of <see cref="TopicCatalog"/> when <see cref="KafkaOptions.CreateTopics"/>
/// is true. Existing topics are left alone. Never enabled in Azure, where Bicep owns the event hubs.
/// </summary>
internal sealed partial class KafkaTopicInitializer(IOptions<KafkaOptions> options, ILogger<KafkaTopicInitializer> logger) : IHostedService
{
    private static readonly TimeSpan RetentionSevenDays = TimeSpan.FromDays(7);

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!options.Value.CreateTopics)
        {
            return;
        }

        var config = new AdminClientConfig();
        options.Value.Apply(config);
        using var admin = new AdminClientBuilder(config).Build();

        var existing = admin.GetMetadata(TimeSpan.FromSeconds(10)).Topics.Select(t => t.Topic).ToHashSet(StringComparer.Ordinal);
        var missing = TopicCatalog.All.Where(t => !existing.Contains(t.Name)).ToList();
        if (missing.Count == 0)
        {
            return;
        }

        var specs = missing.Select(t => new TopicSpecification
        {
            Name = t.Name,
            NumPartitions = t.Partitions,
            ReplicationFactor = 1,
            Configs = t.Compacted
                ? new Dictionary<string, string> { ["cleanup.policy"] = "compact" }
                : new Dictionary<string, string> { ["retention.ms"] = ((long)RetentionSevenDays.TotalMilliseconds).ToString(System.Globalization.CultureInfo.InvariantCulture) },
        });

        try
        {
            await admin.CreateTopicsAsync(specs);
        }
        catch (CreateTopicsException ex) when (ex.Results.All(r => r.Error.Code is ErrorCode.NoError or ErrorCode.TopicAlreadyExists))
        {
            // Another replica created them first.
        }

        LogCreated(logger, missing.Count, string.Join(", ", missing.Select(t => t.Name)));
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Information, Message = "Created {Count} Kafka topics: {Topics}")]
    private static partial void LogCreated(ILogger logger, int count, string topics);
}
