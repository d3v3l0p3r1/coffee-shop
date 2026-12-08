using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using CoffeeShop.Catalog.Features.Staff;
using CoffeeShop.Persistence;
using CoffeeShop.Security;
using CoffeeShop.Security.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CoffeeShop.Catalog.Tests;

/// <summary>Staff endpoints end to end (T14 acceptance 1, 2, 4, 5, 6).</summary>
[Trait("Category", "Integration")]
[Collection(CatalogAppCollection.Name)]
public sealed partial class StaffApiTests(CatalogApp catalog)
{
    private const string Staff = "/api/catalog/staff";
    private readonly Guid _store = Guid.CreateVersion7();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private TestCaller Manager => field ??= TestCaller.User(CoffeeShopRoles.Manager, _store);

    private TestCaller Pos => field ??= TestCaller.Device(_store);

    [Fact]
    public async Task Roster_lists_the_active_staff_of_the_device_store_without_pin_data()
    {
        var ana = await CreateAsync("Ana K.", CoffeeShopRoles.Cashier, "4821");
        var ben = await CreateAsync("Ben L.", CoffeeShopRoles.Barista, "1357");
        await SendAsync(Manager, HttpMethod.Put, $"{Staff}/{ben.Id}", new { displayName = "Ben L.", role = CoffeeShopRoles.Barista, isActive = false });
        var otherStore = TestCaller.User(CoffeeShopRoles.Manager, Guid.CreateVersion7());
        await SendAsync(otherStore, HttpMethod.Post, Staff, new { displayName = "Cleo M.", role = CoffeeShopRoles.Cashier, pin = "2468" });

        using var response = await SendAsync(Pos, HttpMethod.Get, $"{Staff}/roster");
        var body = await response.Content.ReadAsStringAsync(Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var roster = JsonSerializer.Deserialize<List<RosterEntry>>(body, JsonSerializerOptions.Web)!;
        Assert.Equal([new RosterEntry(ana.Id, "Ana K.", CoffeeShopRoles.Cashier)], roster);
        Assert.DoesNotContain("pin", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Right_pin_returns_a_staff_token_in_under_two_seconds_that_grants_the_staff_role()
    {
        var cashier = await CreateAsync("Ana K.", CoffeeShopRoles.Cashier, "4821");
        var manager = await CreateAsync("Max P.", CoffeeShopRoles.Manager, "9753");

        var watch = Stopwatch.StartNew();
        var session = await PinSessionAsync(cashier.Id, "4821");
        watch.Stop();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"PIN switch took {watch.Elapsed}");
        Assert.Equal(new RosterEntry(cashier.Id, "Ana K.", CoffeeShopRoles.Cashier), session.Staff);
        Assert.InRange(session.ExpiresAt, DateTimeOffset.UtcNow.AddHours(11.9), DateTimeOffset.UtcNow.AddHours(12.1));

        // A cashier cannot call manager endpoints (403); a manager switched in on the same device can.
        using var asCashier = await SendAsync(Pos with { StaffToken = session.StaffToken }, HttpMethod.Get, Staff);
        var managerSession = await PinSessionAsync(manager.Id, "9753");
        using var asManager = await SendAsync(Pos with { StaffToken = managerSession.StaffToken }, HttpMethod.Get, Staff);

        Assert.Equal(HttpStatusCode.Forbidden, asCashier.StatusCode);
        Assert.Equal(HttpStatusCode.OK, asManager.StatusCode);
    }

    [Fact]
    public async Task Five_wrong_pins_lock_that_staff_member_with_423_and_others_are_unaffected()
    {
        var ana = await CreateAsync("Ana K.", CoffeeShopRoles.Cashier, "4821");
        var ben = await CreateAsync("Ben L.", CoffeeShopRoles.Barista, "1357");

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < StaffMember.MaxFailedAttempts; i++)
        {
            using var wrong = await SendAsync(Pos, HttpMethod.Post, $"{Staff}/pin-sessions", new { staffId = ana.Id, pin = "0000" });
            statuses.Add(wrong.StatusCode);
        }

        using var rightButLocked = await SendAsync(Pos, HttpMethod.Post, $"{Staff}/pin-sessions", new { staffId = ana.Id, pin = "4821" });
        using var other = await SendAsync(Pos, HttpMethod.Post, $"{Staff}/pin-sessions", new { staffId = ben.Id, pin = "1357" });

        Assert.Equal([.. Enumerable.Repeat(HttpStatusCode.Unauthorized, 4), HttpStatusCode.Locked], statuses);
        Assert.Equal(HttpStatusCode.Locked, rightButLocked.StatusCode);
        var problem = await rightButLocked.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.InRange(problem.GetProperty("retryAfter").GetInt32(), 1, 300);
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);

        // A manager reset lifts the lock.
        using var reset = await SendAsync(Manager, HttpMethod.Post, $"{Staff}/{ana.Id}/pin", new { pin = "2580" });
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        await PinSessionAsync(ana.Id, "2580");
    }

    [Fact]
    public async Task Wrong_pin_unknown_inactive_or_foreign_staff_get_401()
    {
        var ana = await CreateAsync("Ana K.", CoffeeShopRoles.Cashier, "4821");
        var gone = await CreateAsync("Gus O.", CoffeeShopRoles.Cashier, "1111");
        await SendAsync(Manager, HttpMethod.Put, $"{Staff}/{gone.Id}", new { displayName = "Gus O.", role = CoffeeShopRoles.Cashier, isActive = false });
        var otherDevice = TestCaller.Device(Guid.CreateVersion7());

        foreach (var (device, staffId, pin) in new[]
        {
            (Pos, ana.Id, "4822"), (Pos, ana.Id, "48"), (Pos, Guid.CreateVersion7(), "4821"), (Pos, gone.Id, "1111"), (otherDevice, ana.Id, "4821"),
        })
        {
            using var response = await SendAsync(device, HttpMethod.Post, $"{Staff}/pin-sessions", new { staffId, pin });
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }

    [Fact]
    public async Task Only_an_owner_creates_or_changes_owner_profiles()
    {
        using var byManager = await SendAsync(Manager, HttpMethod.Post, Staff, new { displayName = "Olga O.", role = CoffeeShopRoles.Owner, pin = "1234" });
        var owner = TestCaller.User(CoffeeShopRoles.Owner, _store);
        using var byOwner = await SendAsync(owner, HttpMethod.Post, Staff, new { displayName = "Olga O.", role = CoffeeShopRoles.Owner, pin = "1234" });
        var created = (await byOwner.Content.ReadFromJsonAsync<StaffResponse>(Ct))!;
        using var resetByManager = await SendAsync(Manager, HttpMethod.Post, $"{Staff}/{created.Id}/pin", new { pin = "9999" });
        var ana = await CreateAsync("Ana K.", CoffeeShopRoles.Cashier, "4821");
        using var promote = await SendAsync(Manager, HttpMethod.Put, $"{Staff}/{ana.Id}", new { displayName = "Ana K.", role = CoffeeShopRoles.Owner, isActive = true });

        Assert.Equal(HttpStatusCode.Forbidden, byManager.StatusCode);
        Assert.Equal(HttpStatusCode.Created, byOwner.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, resetByManager.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, promote.StatusCode);
    }

    [Fact]
    public async Task Create_with_a_client_id_is_idempotent_and_validates_input()
    {
        var id = Guid.CreateVersion7();
        var body = new { id, displayName = "Ana K.", role = CoffeeShopRoles.Cashier, pin = "4821" };

        using var first = await SendAsync(Manager, HttpMethod.Post, Staff, body);
        using var again = await SendAsync(Manager, HttpMethod.Post, Staff, body);
        using var invalid = await SendAsync(Manager, HttpMethod.Post, Staff, new { displayName = "", role = "Janitor", pin = "12" });

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(await first.Content.ReadAsStringAsync(Ct), await again.Content.ReadAsStringAsync(Ct));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var errors = (await invalid.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors");
        Assert.True(errors.TryGetProperty("displayName", out _) && errors.TryGetProperty("role", out _) && errors.TryGetProperty("pin", out _));
    }

    [Fact]
    public async Task Staff_changes_are_audited_with_before_and_after_values_and_no_pin_data()
    {
        var ana = await CreateAsync("Ana K.", CoffeeShopRoles.Cashier, "4821");
        await SendAsync(Manager, HttpMethod.Put, $"{Staff}/{ana.Id}", new { displayName = "Ana K.", role = CoffeeShopRoles.Barista, isActive = false });
        await SendAsync(Manager, HttpMethod.Post, $"{Staff}/{ana.Id}/pin", new { pin = "2580" });
        await PinSessionAsyncRaw(ana.Id, "0000");   // inactive now: a sign-in attempt is not an admin change

        await using var scope = catalog.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var rows = await db.Set<AuditLogEntry>().AsNoTracking()
            .Where(a => a.Entity == nameof(StaffMember) && a.EntityId == ana.Id.ToString())
            .OrderBy(a => a.Id).ToListAsync(Ct);
        var stored = await db.Staff.IgnoreQueryFilters().AsNoTracking().SingleAsync(s => s.Id == ana.Id, Ct);

        Assert.Equal(["create", "update", "update"], rows.Select(r => r.Action));
        Assert.All(rows, r => Assert.Equal((_store, Manager.ObjectId.ToString(), CoffeeShopRoles.Manager), (r.StoreId, r.ActorId, r.ActorRole)));
        Assert.Null(rows[0].Before);
        Assert.Equal("""{"isActive":true,"role":"Cashier"}""", Canonical(rows[1].Before));
        Assert.Equal("""{"isActive":false,"role":"Barista"}""", Canonical(rows[1].After));
        Assert.Equal(["pinSetAt"], JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(rows[2].After!)!.Keys);
        foreach (var json in rows.SelectMany(r => new[] { r.Before, r.After }).OfType<string>())
        {
            Assert.DoesNotContain("pinHash", json, StringComparison.Ordinal);
            Assert.DoesNotContain("pinSalt", json, StringComparison.Ordinal);
            Assert.DoesNotContain(Convert.ToBase64String(stored.PinHash), json, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Pin_and_hash_never_appear_in_logs_or_responses()
    {
        const string pin = "739164";
        var ana = await CreateAsync("Ana K.", CoffeeShopRoles.Cashier, pin);
        var responses = new List<string>();
        foreach (var attempt in new[] { "000000", pin })
        {
            using var response = await SendAsync(Pos, HttpMethod.Post, $"{Staff}/pin-sessions", new { staffId = ana.Id, pin = attempt });
            responses.Add(await response.Content.ReadAsStringAsync(Ct));
        }

        using (var list = await SendAsync(Manager, HttpMethod.Get, Staff))
        using (var one = await SendAsync(Manager, HttpMethod.Get, $"{Staff}/{ana.Id}"))
        {
            responses.Add(await list.Content.ReadAsStringAsync(Ct));
            responses.Add(await one.Content.ReadAsStringAsync(Ct));
        }

        await using var scope = catalog.App.Services.CreateAsyncScope();
        var stored = await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Staff
            .IgnoreQueryFilters().AsNoTracking().SingleAsync(s => s.Id == ana.Id, Ct);
        var secrets = new[] { Convert.ToBase64String(stored.PinHash), Convert.ToHexString(stored.PinHash), Convert.ToBase64String(stored.PinSalt) };

        foreach (var text in catalog.Logs.Lines.Concat(responses))
        {
            Assert.DoesNotMatch(StandalonePin(), text);
            Assert.DoesNotContain(secrets, s => text.Contains(s, StringComparison.OrdinalIgnoreCase));
        }

        Assert.DoesNotContain(responses, r => r.Contains("pinHash", StringComparison.OrdinalIgnoreCase) || r.Contains("pinSalt", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Jwks_is_anonymous_and_verifies_issued_tokens()
    {
        var ana = await CreateAsync("Ana K.", CoffeeShopRoles.Cashier, "4821");
        var session = await PinSessionAsync(ana.Id, "4821");

        var jwks = await catalog.Client.GetFromJsonAsync<JsonElement>(StaffEndpoints.JwksPath, Ct);
        var kid = JsonDocument.Parse(System.Buffers.Text.Base64Url.DecodeFromChars(session.StaffToken.Split('.')[0])).RootElement.GetProperty("kid").GetString();

        Assert.Contains(jwks.GetProperty("keys").EnumerateArray(), k => k.GetProperty("kid").GetString() == kid);
    }

    [GeneratedRegex("(?<![0-9a-fA-F])739164(?![0-9a-fA-F])")]
    private static partial Regex StandalonePin();

    private static string Canonical(string? json) =>
        JsonSerializer.Serialize(JsonSerializer.Deserialize<SortedDictionary<string, JsonElement>>(json!));

    private async Task<StaffResponse> CreateAsync(string name, string role, string pin)
    {
        using var response = await SendAsync(role == CoffeeShopRoles.Owner ? TestCaller.User(CoffeeShopRoles.Owner, _store) : Manager,
            HttpMethod.Post, Staff, new { displayName = name, role, pin });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<StaffResponse>(Ct))!;
    }

    private async Task<PinSessionResponse> PinSessionAsync(Guid staffId, string pin)
    {
        using var response = await PinSessionAsyncRaw(staffId, pin);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PinSessionResponse>(Ct))!;
    }

    private Task<HttpResponseMessage> PinSessionAsyncRaw(Guid staffId, string pin) =>
        SendAsync(Pos, HttpMethod.Post, $"{Staff}/pin-sessions", new { staffId, pin });

    private async Task<HttpResponseMessage> SendAsync(TestCaller caller, HttpMethod method, string path, object? body = null)
    {
        using var request = caller.Authorize(new HttpRequestMessage(method, path));
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await catalog.Client.SendAsync(request, Ct);
    }
}
