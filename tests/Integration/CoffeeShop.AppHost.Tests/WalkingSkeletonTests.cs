using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Aspire.Hosting.Testing;
using CoffeeShop.Messaging;
using Confluent.Kafka;
using Npgsql;

namespace CoffeeShop.AppHost.Tests;

/// <summary>
/// T13 locally (the first end-to-end test): a menu item created in Catalog reaches Ordering's menu copy over Kafka
/// (T18), an HTTP request creates an order priced from that copy with NY sales tax, OrderCreated goes through
/// Ordering's outbox to Kafka, Payments consumes it through its own group and inbox, the POS pays by card on the
/// fake PSP's reader (T23: start, simulated tap, signed webhook), PaymentSucceeded comes back the same way, Ordering marks the order paid and the
/// barista display has its ticket within 2 s (phase 2 exit, T19). A redelivered OrderCreated has no second effect.
/// </summary>
[Trait("Category", "Integration")]
public sealed class WalkingSkeletonTests(AspireFixture aspire)
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);
    private static readonly string[] ManagerRole = ["Manager"];
    private static readonly string[] KdsRole = ["KdsDevice"];
    private static readonly Guid ManhattanStoreId = Guid.Parse("019b0000-0000-7000-8000-000000000001");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_order_is_paid_through_kafka_and_a_redelivered_event_has_one_effect()
    {
        using var client = aspire.App.CreateHttpClient("host");
        var storeId = ManhattanStoreId; // seeded by migrate with the NYC rate 8.875 % (T17)

        // Every API needs a token (T15); locally the development issuer stands in for Entra ID.
        using var token = await client.PostAsJsonAsync("/dev/token", new { roles = ManagerRole, storeId }, Ct);
        token.EnsureSuccessStatusCode();
        var accessToken = (await token.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("accessToken").GetString();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);

        var categoryId = Guid.CreateVersion7();
        using var category = await client.PostAsJsonAsync("/api/catalog/admin/categories", new { id = categoryId, name = "Coffee" }, Ct);
        Assert.Equal(HttpStatusCode.Created, category.StatusCode);
        using var created = await client.PostAsJsonAsync("/api/catalog/admin/items", new
        {
            categoryId,
            name = "Latte",
            taxCategory = "PreparedFoodAndDrink",
            sizes = new[] { new { sizeCode = "M", name = "Medium", price = 4.50m } },
        }, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var menuItemId = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        var orderId = Guid.CreateVersion7();
        var body = new
        {
            orderId,
            consumptionMode = "ToGo",
            lines = new[] { new { lineId = Guid.CreateVersion7(), menuItemId, sizeCode = "M", quantity = 2 } },
        };

        // The item and the store settings reach Ordering's copy through Kafka; until then the quote is 409.
        var quote = await UntilAsync(async () =>
        {
            using var response = await client.PostAsJsonAsync("/api/ordering/orders/quote", body, Ct);
            return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<JsonElement>(Ct) : (JsonElement?)null;
        });
        Assert.Equal((0.80m, 9.80m), (quote.GetProperty("taxTotal").GetDecimal(), quote.GetProperty("total").GetDecimal())); // 9.00 × 8.875 % = 0.79875

        var started = Stopwatch.StartNew();
        using var placed = await client.PostAsJsonAsync("/api/ordering/orders", body, Ct);
        Assert.Equal(HttpStatusCode.Created, placed.StatusCode);

        // The POS pays by card on the store's reader (T23): the fake PSP taps after 2 s and posts a signed webhook. Until
        // OrderCreated reaches Payments over Kafka the start answers 409 order-not-ready with Retry-After.
        using var reader = await client.PostAsJsonAsync("/api/payments/terminals", new { pspReaderId = $"tmr_fake_{orderId:N}", label = "Skeleton reader" }, Ct);
        Assert.Equal(HttpStatusCode.Created, reader.StatusCode);
        var terminalId = (await reader.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var paymentId = Guid.CreateVersion7();
        await UntilAsync(async () =>
        {
            using var response = await client.PostAsJsonAsync("/api/payments/terminal-payments", new { paymentId, orderId, terminalId }, Ct);
            if (response.StatusCode == HttpStatusCode.Conflict)
            {
                Assert.Equal("1", response.Headers.RetryAfter?.Delta?.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
                return null;
            }

            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        });

        var payment = await UntilAsync(async () =>
        {
            var current = await client.GetFromJsonAsync<JsonElement>($"/api/payments/payments/{paymentId}", Ct);
            return current.GetProperty("status").GetString() == "Succeeded" ? current : (JsonElement?)null;
        });
        var paymentLatency = started.Elapsed;
        Assert.Equal((9.80m, 9.80m), (payment.GetProperty("amountDue").GetDecimal(), payment.GetProperty("amountCollected").GetDecimal()));
        Assert.Equal("4242", payment.GetProperty("cardLast4").GetString());

        await UntilAsync(async () =>
        {
            var order = await client.GetFromJsonAsync<JsonElement>($"/api/ordering/orders/{orderId}", Ct);
            return order.GetProperty("status").GetString() == "Paid" ? order : (JsonElement?)null;
        });
        TestContext.Current.SendDiagnosticMessage($"order → card paid in {paymentLatency.TotalMilliseconds:F0} ms (2 s simulated tap)");

        // Phase 2 exit (T19, T20): the paid order is a ticket on the barista display within 2 s.
        var paidAt = Stopwatch.StartNew();
        using var kds = aspire.App.CreateHttpClient("host");
        using var kdsToken = await kds.PostAsJsonAsync("/dev/token", new { roles = KdsRole, storeId }, Ct);
        kds.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Bearer", (await kdsToken.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("accessToken").GetString());
        var ticket = await UntilAsync(async () =>
        {
            var tickets = await kds.GetFromJsonAsync<JsonElement>("/api/barista/tickets", Ct);
            return tickets.EnumerateArray().Where(t => t.GetProperty("orderId").GetGuid() == orderId).Select(t => (JsonElement?)t).FirstOrDefault();
        });
        Assert.True(paidAt.Elapsed < TimeSpan.FromSeconds(2), $"ticket after {paidAt.Elapsed.TotalMilliseconds:F0} ms");
        Assert.Equal("New", ticket.GetProperty("status").GetString());
        Assert.Equal(["Bar"], ticket.GetProperty("stations").EnumerateArray().Select(s => s.GetString()));

        // Redeliver the original OrderCreated (same ce_id), as a replay or a broker redelivery would.
        var bootstrap = await aspire.App.GetConnectionStringAsync("kafka", Ct);
        var original = ReadOrderCreated(bootstrap!, orderId.ToString());
        var messageId = Guid.Parse(Encoding.UTF8.GetString(original.Headers.GetLastBytes(EventHeaders.Id)));
        using (var producer = new ProducerBuilder<string, string>(new ProducerConfig { BootstrapServers = bootstrap }).Build())
        {
            await producer.ProduceAsync(original.Topic, new Message<string, string> { Key = original.Key, Value = original.Value, Headers = original.Headers }, Ct);
        }

        await using var db = new NpgsqlConnection(await aspire.App.GetConnectionStringAsync("coffeeshop", Ct));
        await db.OpenAsync(Ct);
        await Task.Delay(TimeSpan.FromSeconds(3), Ct); // let the duplicate be consumed
        Assert.Equal(1L, await ScalarAsync(db, "SELECT count(*) FROM payments.payments WHERE order_id = $1", orderId));
        Assert.Equal(1L, await ScalarAsync(db, "SELECT count(*) FROM payments.order_snapshots WHERE order_id = $1", orderId));
        Assert.Equal(1L, await ScalarAsync(db, "SELECT count(*) FROM payments.processed_messages WHERE message_id = $1", messageId));
        Assert.Equal(0L, await ScalarAsync(db, "SELECT count(*) FROM ordering.outbox_messages WHERE sent_at IS NULL AND message_key = $1", orderId.ToString()));
    }

    private sealed record Original(string Topic, string Key, string Value, Headers Headers);

    private static Original ReadOrderCreated(string bootstrap, string key)
    {
        const string topic = "ordering.order-events.v1";
        using var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig
        {
            BootstrapServers = bootstrap,
            GroupId = $"e2e-{Guid.NewGuid():N}",
            EnableAutoCommit = false,
            EnablePartitionEof = true,
        }).Build();
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = bootstrap }).Build();
        var partitions = admin.GetMetadata(topic, TimeSpan.FromSeconds(10)).Topics.Single().Partitions
            .Select(p => new TopicPartitionOffset(topic, p.PartitionId, Offset.Beginning)).ToList();
        consumer.Assign(partitions);
        var eof = new HashSet<int>();
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (eof.Count < partitions.Count && DateTime.UtcNow < deadline)
        {
            var result = consumer.Consume(TimeSpan.FromMilliseconds(500));
            if (result is null)
            {
                continue;
            }

            if (result.IsPartitionEOF)
            {
                eof.Add(result.Partition.Value);
                continue;
            }

            if (result.Message.Key == key
                && result.Message.Headers.TryGetLastBytes(EventHeaders.Type, out var type)
                && Encoding.UTF8.GetString(type) == "coffeeshop.ordering.OrderCreated.v1")
            {
                return new Original(topic, result.Message.Key, result.Message.Value, result.Message.Headers);
            }
        }

        throw new InvalidOperationException($"OrderCreated for {key} not found on {topic}.");
    }

    private static async Task<long> ScalarAsync(NpgsqlConnection db, string sql, object value)
    {
        await using var command = new NpgsqlCommand(sql, db) { Parameters = { new() { Value = value } } };
        return Convert.ToInt64(await command.ExecuteScalarAsync(Ct), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<JsonElement> UntilAsync(Func<Task<JsonElement?>> probe)
    {
        var deadline = DateTime.UtcNow + Wait;
        while (true)
        {
            if (await probe() is { } value)
            {
                return value;
            }

            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail("Condition not met in time.");
            }

            await Task.Delay(200, Ct);
        }
    }
}
