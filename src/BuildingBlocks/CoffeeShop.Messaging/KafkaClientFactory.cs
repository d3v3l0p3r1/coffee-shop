using Azure.Core;
using Azure.Identity;
using Confluent.Kafka;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Messaging;

/// <summary>
/// Builds Kafka clients with the configured authentication. For <see cref="KafkaAuth.EntraId"/> the token refresh
/// handler gets a token for <c>https://&lt;namespace&gt;.servicebus.windows.net/.default</c> from
/// <c>DefaultAzureCredential</c> (user-assigned managed identity through <c>AZURE_CLIENT_ID</c>).
/// </summary>
internal sealed class KafkaClientFactory(IOptions<KafkaOptions> options, IHostEnvironment environment)
{
    private readonly Lazy<TokenCredential> _credential = new(() => new DefaultAzureCredential());

    public KafkaOptions Options => options.Value;

    public string ClientId(string role) =>
        $"{options.Value.ClientId ?? environment.ApplicationName}-{role}-{Environment.MachineName}".ToLowerInvariant();

    public IProducer<string, string> CreateProducer(ProducerConfig config)
    {
        options.Value.Apply(config);
        var builder = new ProducerBuilder<string, string>(config);
        if (options.Value.EffectiveAuth == KafkaAuth.EntraId)
        {
            builder.SetOAuthBearerTokenRefreshHandler((client, _) => RefreshToken(client));
        }

        return builder.Build();
    }

    public IConsumer<string, string> CreateConsumer(
        ConsumerConfig config, Action<IConsumer<string, string>, List<TopicPartition>>? onRevoked = null, Action<string>? onStatistics = null)
    {
        options.Value.Apply(config);
        var builder = new ConsumerBuilder<string, string>(config);
        if (options.Value.EffectiveAuth == KafkaAuth.EntraId)
        {
            builder.SetOAuthBearerTokenRefreshHandler((client, _) => RefreshToken(client));
        }

        if (onRevoked is not null)
        {
            builder.SetPartitionsRevokedHandler((consumer, partitions) => onRevoked(consumer, [.. partitions.Select(p => p.TopicPartition)]));
        }

        if (onStatistics is not null)
        {
            builder.SetStatisticsHandler((_, json) => onStatistics(json));
        }

        return builder.Build();
    }

    public IAdminClient CreateAdmin()
    {
        var config = new AdminClientConfig();
        options.Value.Apply(config);
        var builder = new AdminClientBuilder(config);
        if (options.Value.EffectiveAuth == KafkaAuth.EntraId)
        {
            builder.SetOAuthBearerTokenRefreshHandler((client, _) => RefreshToken(client));
        }

        return builder.Build();
    }

    private void RefreshToken(IClient client)
    {
        try
        {
            var host = options.Value.BootstrapServers.Split(',')[0].Split(':')[0];
            var token = _credential.Value.GetToken(new TokenRequestContext([$"https://{host}/.default"]), CancellationToken.None);
            client.OAuthBearerSetToken(token.Token, token.ExpiresOn.ToUnixTimeMilliseconds(), principalName: "coffeeshop");
        }
        catch (AuthenticationFailedException ex)
        {
            client.OAuthBearerSetTokenFailure(ex.Message);
        }
    }
}
