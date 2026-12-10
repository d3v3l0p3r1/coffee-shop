using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Npgsql;

namespace CoffeeShop.AppHost.Tests.Scenarios;

/// <summary>Faults that stop part of the shared AppHost: this collection runs alone, after the parallel tests.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ResilienceCollection
{
    public const string Name = "Resilience";
}

/// <summary>
/// T33 resilience scenarios that run on every E2E run: Kafka down for a while, and the host killed while the modules
/// are handling events. Orders, payments and tickets must be neither lost nor duplicated. The PSP failure scenario is
/// scenario 3 (declined card, then cash); the rest are manual (<c>tests/Load/README.md</c>).
/// </summary>
[Trait("Category", "Integration")]
[Collection(ResilienceCollection.Name)]
public sealed class ResilienceTests(AspireFixture aspire)
{
    private static readonly TimeSpan Recovery = TimeSpan.FromMinutes(2);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Orders_taken_while_kafka_is_down_are_delivered_after_it_comes_back()
    {
        using var shop = await E2EShop.OpenAsync(aspire.App, "E2E Kafka outage");
        await shop.PlaceAsync("ToGo", shop.Line("Latte")); // Ordering's copies are up to date

        // The broker stops answering (paused, as a network cut would look). Stopping the local container instead would
        // also wipe its topics and offsets, which Event Hubs never does.
        var broker = ContainerId("kafka");
        await DockerAsync("pause", broker);
        var outage = Stopwatch.StartNew();
        List<Guid> orders = [];
        try
        {
            // The counter keeps selling: orders are stored with their events in Ordering's outbox.
            for (var i = 0; i < 5; i++)
            {
                orders.Add((await shop.PlaceAsync("ToGo", shop.Line("Latte"), shop.Line("Flat white"))).GetProperty("id").GetGuid());
            }

            await using var db = await OpenDbAsync();
            Assert.Equal(5L, await CountAsync(db, "SELECT count(*) FROM ordering.outbox_messages WHERE sent_at IS NULL AND message_key = ANY($1)", Keys(orders)));
        }
        finally
        {
            var remaining = TimeSpan.FromSeconds(45) - outage.Elapsed; // an outage of at least 45 s: past the consumers' 30 s session timeout
            if (remaining > TimeSpan.Zero)
            {
                await Task.Delay(remaining, Ct);
            }

            await DockerAsync("unpause", broker);
        }

        TestContext.Current.SendDiagnosticMessage($"Kafka was down {outage.Elapsed.TotalSeconds:F0} s");
        foreach (var orderId in orders)
        {
            await E2EShop.UntilAsync(async () =>
            {
                using var response = await shop.Pos.PostAsJsonAsync("/api/payments/cash-payments", new { paymentId = PaymentId(orderId), orderId, amountTendered = 20.00m }, Ct);
                return response.StatusCode == HttpStatusCode.Conflict && response.Headers.RetryAfter is not null ? null : await E2EShop.ReadAsync(response);
            }, Recovery);
            await shop.OrderAsync(orderId, "Paid", Recovery); // each consumer group rejoins in its own time after the outage
            await shop.TicketAsync(orderId, "New", Recovery);
        }

        await AssertExactlyOnceAsync(orders);
    }

    [Fact]
    public async Task Killing_the_host_while_modules_handle_events_loses_and_duplicates_nothing()
    {
        using var shop = await E2EShop.OpenAsync(aspire.App, "E2E host kill");
        List<Guid> orders = [];
        for (var i = 0; i < 20; i++)
        {
            orders.Add((await shop.PlaceAsync("DineIn", shop.Line("Latte"), shop.Line("Cortado"))).GetProperty("id").GetGuid());
        }

        // The register pays every order in cash, retrying with the same payment id through the outage as the POS does,
        // while the host is restarted (killed) a few payments in: Payments, Ordering and Barista are mid-way through the events.
        var paid = 0;
        var counter = Task.Run(async () =>
        {
            foreach (var orderId in orders)
            {
                await PayThroughFaultsAsync(shop, orderId);
                Interlocked.Increment(ref paid);
            }
        }, Ct);
        await E2EShop.UntilAsync(() => Task.FromResult(Volatile.Read(ref paid) >= 5 ? (System.Text.Json.JsonElement?)default(System.Text.Json.JsonElement) : null));
        await KillAsync("host");
        await aspire.App.ResourceCommands.ExecuteCommandAsync("host", KnownResourceCommands.StartCommand, Ct);
        await counter.WaitAsync(Recovery + Recovery, Ct);
        using (var timeout = new CancellationTokenSource(Recovery))
        {
            await aspire.App.ResourceNotifications.WaitForResourceHealthyAsync("host", WaitBehavior.WaitOnResourceUnavailable, timeout.Token);
        }

        foreach (var orderId in orders)
        {
            await shop.OrderAsync(orderId, "Paid", Recovery); // each consumer group rejoins in its own time after the outage
            await shop.TicketAsync(orderId, "New", Recovery);
        }

        await AssertExactlyOnceAsync(orders);
    }

    private static async Task PayThroughFaultsAsync(E2EShop shop, Guid orderId)
    {
        var deadline = DateTime.UtcNow + Recovery;
        while (true)
        {
            try
            {
                using var attempt = CancellationTokenSource.CreateLinkedTokenSource(Ct);
                attempt.CancelAfter(TimeSpan.FromSeconds(10));
                using var response = await shop.Pos.PostAsJsonAsync("/api/payments/cash-payments", new { paymentId = PaymentId(orderId), orderId, amountTendered = 20.00m }, attempt.Token);
                if (response.IsSuccessStatusCode)
                {
                    return;
                }

                if (response.StatusCode == HttpStatusCode.Unauthorized)
                {
                    await shop.SignInAsync(); // the restarted host has a new development signing key
                }
            }
            catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !Ct.IsCancellationRequested))
            {
                // the host is down; try again
            }

            Assert.True(DateTime.UtcNow < deadline, $"Order {orderId} could not be paid in {Recovery}.");
            await Task.Delay(250, Ct);
        }
    }

    /// <summary>One payment, one Payments copy, one ticket per order; every outbox row sent.</summary>
    private async Task AssertExactlyOnceAsync(List<Guid> orders)
    {
        await using var db = await OpenDbAsync();
        var ids = orders.ToArray();
        Assert.Equal(orders.Count, await CountAsync(db, "SELECT count(*) FROM payments.payments WHERE order_id = ANY($1) AND status = 'Succeeded'", ids));
        Assert.Equal(orders.Count, await CountAsync(db, "SELECT count(*) FROM payments.payments WHERE order_id = ANY($1)", ids));
        Assert.Equal(orders.Count, await CountAsync(db, "SELECT count(*) FROM payments.order_snapshots WHERE order_id = ANY($1)", ids));
        Assert.Equal(orders.Count, await CountAsync(db, "SELECT count(*) FROM payments.cash_movements WHERE order_id = ANY($1)", ids));
        Assert.Equal(orders.Count, await CountAsync(db, "SELECT count(*) FROM ordering.order_payments WHERE order_id = ANY($1)", ids));
        Assert.Equal(orders.Count, await CountAsync(db, "SELECT count(*) FROM barista.tickets WHERE order_id = ANY($1)", ids));
        await E2EShop.UntilAsync(async () => await CountAsync(db, "SELECT count(*) FROM ordering.outbox_messages WHERE sent_at IS NULL AND message_key = ANY($1)", Keys(orders)) == 0
            && await CountAsync(db, "SELECT count(*) FROM payments.outbox_messages WHERE sent_at IS NULL AND message_key = ANY($1)", Keys(orders)) == 0
                ? default(System.Text.Json.JsonElement)
                : null);
    }

    /// <summary>
    /// Kills the resource's process tree outright (no graceful shutdown: in-flight requests, consumer batches and
    /// outbox sends are cut off) and waits until the AppHost has seen it go.
    /// </summary>
    private async Task KillAsync(string resource)
    {
        Assert.True(aspire.App.ResourceNotifications.TryGetCurrentState(resource, out var state));
        var pid = state.Snapshot.Properties.Single(p => p.Name == "executable.pid").Value;
        using (var process = Process.GetProcessById(Convert.ToInt32(pid, System.Globalization.CultureInfo.InvariantCulture)))
        {
            process.Kill(entireProcessTree: true);
        }

        await aspire.App.ResourceNotifications.WaitForResourceAsync(resource, [KnownResourceStates.Exited, KnownResourceStates.Finished, KnownResourceStates.FailedToStart], Ct);
    }

    private string ContainerId(string resource)
    {
        Assert.True(aspire.App.ResourceNotifications.TryGetCurrentState(resource, out var state));
        return Convert.ToString(state.Snapshot.Properties.Single(p => p.Name == "container.id").Value, System.Globalization.CultureInfo.InvariantCulture)!;
    }

    private static async Task DockerAsync(string command, string container)
    {
        using var docker = Process.Start(new ProcessStartInfo("docker", [command, container]) { RedirectStandardError = true })!;
        await docker.WaitForExitAsync(Ct);
        Assert.True(docker.ExitCode == 0, $"docker {command}: {await docker.StandardError.ReadToEndAsync(Ct)}");
    }

    private static Guid PaymentId(Guid orderId) => new(orderId.ToByteArray().Reverse().ToArray());

    private static string[] Keys(IEnumerable<Guid> orders) => [.. orders.Select(o => o.ToString())];

    private async Task<NpgsqlConnection> OpenDbAsync()
    {
        var db = new NpgsqlConnection(await aspire.App.GetConnectionStringAsync("coffeeshop", Ct));
        await db.OpenAsync(Ct);
        return db;
    }

    private static async Task<long> CountAsync(NpgsqlConnection db, string sql, object value)
    {
        await using var command = new NpgsqlCommand(sql, db) { Parameters = { new() { Value = value } } };
        return Convert.ToInt64(await command.ExecuteScalarAsync(Ct), System.Globalization.CultureInfo.InvariantCulture);
    }
}
