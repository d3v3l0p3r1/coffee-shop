using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using CoffeeShop.DevSeed;
using Microsoft.Playwright;

[assembly: AssemblyFixture(typeof(CoffeeShop.Pos.E2ETests.PosApp))]

namespace CoffeeShop.Pos.E2ETests;

/// <summary>
/// The whole local system from the AppHost (Kafka, Postgres, migrate, host, POS static host) on empty containers, the
/// demo menu and staff from <c>tools/DevSeed</c>, and a headless Chromium. Needs Docker and a Chromium: Playwright's own
/// (<c>pwsh bin/Debug/net10.0/playwright.ps1 install chromium</c>) or one named by <c>PLAYWRIGHT_CHROMIUM_EXECUTABLE</c>.
/// </summary>
public sealed class PosApp : IAsyncLifetime
{
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(5);

    public DistributedApplication App { get; private set; } = null!;

    public Uri PosUrl { get; private set; } = null!;

    public IBrowser Browser { get; private set; } = null!;

    private IPlaywright? _playwright;

    public async ValueTask InitializeAsync()
    {
        var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.CoffeeShop_AppHost>(["CoffeeShop:PersistData=false"]);
        App = await builder.BuildAsync();
        await App.StartAsync();

        using var timeout = new CancellationTokenSource(StartupTimeout);
        await App.ResourceNotifications.WaitForResourceAsync("migrate", KnownResourceStates.Finished, timeout.Token);
        await App.ResourceNotifications.WaitForResourceHealthyAsync("host", timeout.Token);
        await App.ResourceNotifications.WaitForResourceAsync("pos", KnownResourceStates.Running, timeout.Token);

        using (var api = App.CreateHttpClient("host"))
        {
            await PosDemo.SeedAsync(api, ct: timeout.Token);
        }

        PosUrl = App.GetEndpoint("pos", "http");
        _playwright = await Playwright.CreateAsync();
        try
        {
            Browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
            {
                Headless = true,
                ExecutablePath = Environment.GetEnvironmentVariable("PLAYWRIGHT_CHROMIUM_EXECUTABLE") is { Length: > 0 } path ? path : null,
            });
        }
        catch (PlaywrightException ex)
        {
            NoBrowser = ex.Message.Split('\n')[0];
        }
    }

    /// <summary>Why there is no browser (Chromium not installed), or null.</summary>
    public string? NoBrowser { get; private set; }

    /// <summary>A fresh tablet: new browser context (no service worker, no session), landscape 10".</summary>
    public async Task<IPage> NewTabletAsync()
    {
        if (NoBrowser is not null)
        {
            Assert.Skip($"No Chromium for Playwright: {NoBrowser}");
        }

        var context = await Browser.NewContextAsync(new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 1280, Height = 800 }, BaseURL = PosUrl.ToString() });
        context.SetDefaultTimeout(30_000);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        return page;
    }

    public async ValueTask DisposeAsync()
    {
        if (Browser is not null)
        {
            await Browser.DisposeAsync();
        }

        _playwright?.Dispose();
        if (App is not null)
        {
            await App.DisposeAsync();
        }
    }
}
