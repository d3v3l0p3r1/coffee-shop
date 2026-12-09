using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.AspNetCore.Mvc.Testing;

namespace CoffeeShop.Host.Tests;

public sealed class ModuleTelemetryTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Request_into_a_module_is_tagged_with_the_module_name()
    {
        var requests = new ConcurrentBag<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Microsoft.AspNetCore",
            Sample = (ref _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = requests.Add,
        };
        ActivitySource.AddActivityListener(listener);
        using var client = factory.CreateClient();

        // The database is not running in this test; the request fails, but it is still traced and tagged.
        using var _ = await client.GetAsync(new Uri($"/api/payments/payments/{Guid.CreateVersion7()}", UriKind.Relative), TestContext.Current.CancellationToken);

        // The server activity stops just after the response is sent, so give it a moment.
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!requests.Any(IsPaymentsRequest) && DateTime.UtcNow < deadline)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.Contains(requests, a => IsPaymentsRequest(a) && (string?)a.GetTagItem("module") == "payments");
    }

    private static bool IsPaymentsRequest(Activity activity) =>
        activity.GetTagItem("url.path") is string path && path.StartsWith("/api/payments", StringComparison.Ordinal);
}
