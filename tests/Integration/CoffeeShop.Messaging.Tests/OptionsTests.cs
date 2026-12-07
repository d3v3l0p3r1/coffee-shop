using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Messaging.Tests;

public sealed class OptionsTests
{
    [Fact]
    public void Retry_delays_default_when_not_configured()
    {
        var options = Build([]);
        Assert.Equal(KafkaOptions.DefaultHandlerRetryDelays, options.HandlerRetryDelays);
        Assert.Equal(KafkaOptions.DefaultRetryTopicDelays, options.RetryTopicDelays);
    }

    [Fact]
    public void Configured_retry_delays_replace_the_defaults()
    {
        var options = Build(new() { ["Kafka:HandlerRetryDelays:0"] = "00:00:00.050", ["Kafka:RetryTopicDelays:0"] = "00:00:10" });
        Assert.Equal([TimeSpan.FromMilliseconds(50)], options.HandlerRetryDelays);
        Assert.Equal([TimeSpan.FromSeconds(10)], options.RetryTopicDelays);
    }

    private static KafkaOptions Build(Dictionary<string, string?> settings)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new());
        builder.Configuration.AddInMemoryCollection(settings);
        builder.AddKafkaMessaging();
        using var host = builder.Build();
        return host.Services.GetRequiredService<IOptions<KafkaOptions>>().Value;
    }
}
