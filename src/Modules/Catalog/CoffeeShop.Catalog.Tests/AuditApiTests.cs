using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoffeeShop.Security;
using CoffeeShop.Security.Testing;

namespace CoffeeShop.Catalog.Tests;

/// <summary>The audit log viewer's API (T22): the owner reads the store's catalog changes, filtered and paged.</summary>
[Trait("Category", "Integration")]
[Collection(CatalogAppCollection.Name)]
public sealed class AuditApiTests(CatalogApp catalog)
{
    private const string Audit = "/api/catalog/admin/audit";
    private readonly Guid _store = Guid.CreateVersion7();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private TestCaller Manager => field ??= TestCaller.User(CoffeeShopRoles.Manager, _store);

    private TestCaller Owner => field ??= TestCaller.User(CoffeeShopRoles.Owner, _store);

    [Fact]
    public async Task The_owner_sees_the_stores_changes_newest_first_filtered_and_paged()
    {
        var staffIds = new List<string>();
        for (var i = 0; i < 52; i++)
        {
            using var created = await SendAsync(Manager, HttpMethod.Post, "/api/catalog/staff", new { displayName = $"Staff {i}", role = CoffeeShopRoles.Cashier, pin = "4821" });
            staffIds.Add((await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetString()!);
        }

        using var category = await SendAsync(Manager, HttpMethod.Post, "/api/catalog/admin/categories", new { name = "Tea", sortOrder = 3 });
        using var otherStore = await SendAsync(TestCaller.User(CoffeeShopRoles.Manager, Guid.CreateVersion7()), HttpMethod.Post, "/api/catalog/admin/categories", new { name = "Elsewhere", sortOrder = 1 });

        var first = await PageAsync(Audit);
        var second = await PageAsync($"{Audit}?cursor={first.GetProperty("nextCursor").GetString()}");
        var staffOnly = await PageAsync($"{Audit}?entity=StaffMember&entityId={staffIds[0]}");
        var byActor = await PageAsync($"{Audit}?actor={Manager.ObjectId}&from={Uri.EscapeDataString(DateTimeOffset.UtcNow.AddMinutes(-5).ToString("O"))}");

        var page1 = first.GetProperty("items").EnumerateArray().ToList();
        var page2 = second.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(50, page1.Count);
        Assert.Equal(3, page2.Count);
        Assert.Equal(JsonValueKind.Null, second.GetProperty("nextCursor").ValueKind);
        Assert.Equal("Category", page1[0].GetProperty("entity").GetString()); // newest first
        Assert.Equal(staffIds[0], page2[^1].GetProperty("entityId").GetString());
        Assert.DoesNotContain(page1.Concat(page2), e => e.GetProperty("after").GetString()!.Contains("Elsewhere", StringComparison.Ordinal));
        var only = Assert.Single(staffOnly.GetProperty("items").EnumerateArray());
        Assert.Equal(("create", "Manager"), (only.GetProperty("action").GetString(), only.GetProperty("actorRole").GetString()));
        Assert.Equal(50, byActor.GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task A_manager_may_not_read_the_audit_log()
    {
        using var response = await SendAsync(Manager, HttpMethod.Get, Audit);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private async Task<JsonElement> PageAsync(string path)
    {
        using var response = await SendAsync(Owner, HttpMethod.Get, path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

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
