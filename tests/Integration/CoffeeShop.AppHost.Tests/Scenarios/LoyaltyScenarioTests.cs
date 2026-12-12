using System.Net;
using Aspire.Hosting.Testing;
using Npgsql;

namespace CoffeeShop.AppHost.Tests.Scenarios;

/// <summary>
/// T36 on the whole local system (Loyalty switched on in the AppHost): a customer signs up, the register finds them by
/// phone, the order earns points over Kafka, a reward is redeemed on a second order, and then the scan (acceptance 5):
/// the customer's name, email and phone appear in no other module's schema, on no Kafka topic and in no host log line.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LoyaltyScenarioTests(AspireFixture aspire)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task S8_a_loyalty_customer_earns_and_redeems_and_their_personal_data_stays_in_the_loyalty_schema()
    {
        using var shop = await E2EShop.OpenAsync(aspire.App, "E2E loyalty");
        using var customer = await shop.CustomerAsync();
        var probe = Guid.NewGuid().ToString("N")[..10];
        var firstName = $"Zq{probe}";
        var email = $"zq{probe}@pii.test";
        var phone = $"+1646{Random.Shared.Next(2_000_000, 9_999_999)}";
        await E2EShop.SendAsync(customer, HttpMethod.Put, "/api/loyalty/me", new
        {
            firstName,
            email,
            phone,
            marketingConsent = true,
            acceptedTermsVersion = "2026-12",
            homeStoreId = shop.StoreId,
        });

        // 1. The register finds the customer by phone; a completed card order earns 4 points (4.76 before tax).
        var found = await E2EShop.SendAsync(shop.Pos, HttpMethod.Post, "/api/loyalty/customers/lookup", new { phone });
        var customerId = found.GetProperty("customerId").GetGuid();
        Assert.Equal(firstName, found.GetProperty("firstName").GetString());
        var order = await shop.PlaceAsync(customerId, "ToGo", shop.Line("Flat white"));
        var orderId = order.GetProperty("id").GetGuid();
        await shop.PayByCardAsync(orderId);
        var ticketId = (await shop.TicketAsync(orderId, "New")).GetProperty("id").GetGuid();
        await E2EShop.SendAsync(shop.Kds, HttpMethod.Post, $"/api/barista/tickets/{ticketId}/ready");
        await shop.OrderAsync(orderId, "Completed");
        var earned = await KafkaProbe.EventsAsync(await BootstrapAsync(), "loyalty.points-events.v1", customerId.ToString(), "coffeeshop.loyalty.PointsEarned.v1");
        Assert.Equal(4, Assert.Single(earned).GetProperty("points").GetInt32());
        await E2EShop.UntilAsync(async () =>
        {
            var b = await E2EShop.SendAsync(customer, HttpMethod.Get, "/api/loyalty/me/balance");
            return b.GetProperty("points").GetInt32() == 4 ? b : null;
        });

        // 2. A $1 reward for 4 points, redeemed at the counter and confirmed when the second order is paid.
        var reward = await E2EShop.SendAsync(shop.Owner, HttpMethod.Post, "/api/loyalty/admin/rewards", new
        {
            name = "$1 off",
            pointsCost = 4,
            discountType = "Amount",
            discountValue = 1.00m,
        }, HttpStatusCode.Created);
        var redemption = await E2EShop.SendAsync(shop.Pos, HttpMethod.Post, $"/api/loyalty/rewards/{reward.GetProperty("id").GetGuid()}/redeem", new { customerId }, HttpStatusCode.Created);
        var redemptionId = redemption.GetProperty("id").GetGuid();
        var second = await shop.PlaceWithRewardAsync(customerId, redemptionId, "ToGo", shop.Line("Flat white"));
        Assert.Equal((1.00m, 4.09m), (second.GetProperty("discountTotal").GetDecimal(), second.GetProperty("total").GetDecimal()));
        await shop.PayCashAsync(second.GetProperty("id").GetGuid(), tendered: 5.00m);
        var redeemed = await KafkaProbe.EventsAsync(await BootstrapAsync(), "loyalty.points-events.v1", customerId.ToString(), "coffeeshop.loyalty.RewardRedeemed.v1");
        Assert.Equal(redemptionId, Assert.Single(redeemed).GetProperty("redemptionId").GetGuid());
        await E2EShop.UntilAsync(async () =>
        {
            var b = await E2EShop.SendAsync(customer, HttpMethod.Get, "/api/loyalty/me/balance");
            return b.GetProperty("points").GetInt32() == 0 ? b : null;
        });

        // 3. The scan: the probes are only in loyalty.customers.
        string[] probes = [firstName, email, phone, phone[2..]];
        Assert.Equal(1, await CountAsync("loyalty", "customers", probes));
        var leaks = new List<string>();
        foreach (var (schema, table) in await TablesAsync())
        {
            if (schema != "loyalty" && await CountAsync(schema, table, probes) > 0)
            {
                leaks.Add($"table {schema}.{table}");
            }
        }

        var messages = KafkaProbe.AllMessages(await BootstrapAsync());
        Assert.Contains(messages, m => m.Contains(customerId.ToString(), StringComparison.Ordinal)); // the scan reads the events that name the customer
        leaks.AddRange(messages.Where(m => probes.Any(p => m.Contains(p, StringComparison.OrdinalIgnoreCase))).Select(m => $"kafka {m.Split(' ')[0]}"));
        var log = aspire.HostLog.ToArray();
        Assert.Contains(log, l => l.Contains("loyalty", StringComparison.OrdinalIgnoreCase)); // the scan reads the host's log, Loyalty's lines included
        leaks.AddRange(log.Where(l => probes.Any(p => l.Contains(p, StringComparison.OrdinalIgnoreCase))).Select(l => $"log {l}"));

        Assert.True(leaks.Count == 0, "Personal data outside the loyalty schema:\n" + string.Join("\n", leaks));
    }

    private async Task<List<(string Schema, string Table)>> TablesAsync()
    {
        await using var db = await OpenAsync();
        await using var command = new NpgsqlCommand("""
            SELECT table_schema, table_name FROM information_schema.tables
            WHERE table_type = 'BASE TABLE' AND table_schema NOT IN ('pg_catalog', 'information_schema')
            ORDER BY 1, 2
            """, db);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var tables = new List<(string, string)>();
        while (await reader.ReadAsync(Ct))
        {
            tables.Add((reader.GetString(0), reader.GetString(1)));
        }

        return tables;
    }

    /// <summary>Rows of the table whose whole text form contains any probe.</summary>
    private async Task<long> CountAsync(string schema, string table, string[] probes)
    {
        await using var db = await OpenAsync();
        var name = $"{new NpgsqlCommandBuilder().QuoteIdentifier(schema)}.{new NpgsqlCommandBuilder().QuoteIdentifier(table)}";
        await using var command = new NpgsqlCommand($"SELECT count(*) FROM {name} AS r WHERE r::text ILIKE ANY ($1)", db)
        {
            Parameters = { new() { Value = probes.Select(p => $"%{p}%").ToArray() } },
        };
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private async Task<NpgsqlConnection> OpenAsync()
    {
        var db = new NpgsqlConnection(await aspire.App.GetConnectionStringAsync("coffeeshop", Ct));
        await db.OpenAsync(Ct);
        return db;
    }

    private async Task<string> BootstrapAsync() => (await aspire.App.GetConnectionStringAsync("kafka", Ct))!;
}
