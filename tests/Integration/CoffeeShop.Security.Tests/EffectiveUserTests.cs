using System.Net;
using System.Net.Http.Json;
using CoffeeShop.Persistence;
using CoffeeShop.Security.StaffTokens;
using CoffeeShop.Security.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;

namespace CoffeeShop.Security.Tests;

/// <summary>
/// Effective-role resolution and policies through the real authentication handler (T14 acceptance 3 and 4): a test app
/// with one endpoint per policy, a fake Entra issuer and the real staff token service.
/// </summary>
public sealed class EffectiveUserTests : IAsyncLifetime
{
    private static readonly Guid StoreA = Guid.CreateVersion7();
    private static readonly Guid StoreB = Guid.CreateVersion7();

    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UtcNow);
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IStaffTokenService Tokens => _app.Services.GetRequiredService<IStaffTokenService>();

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton<TimeProvider>(_clock);
        builder.Services.AddScoped<ScopeContext>();
        builder.AddCoffeeShopAuthentication();
        builder.Services.UseFakeEntra();

        _app = builder.Build();
        _app.UseCoffeeShopAuthentication();
        _app.MapGet("/whoami", (ICurrentUser user, ScopeContext scope) => new WhoAmI(
            user.UserObjectId, user.StaffId, user.DeviceId, user.StoreId, [.. user.Roles.Order()], user.IsDevice, user.OverrideStaffId,
            scope.StoreId, scope.UserId, scope.Role, scope.ApprovedBy)).RequireAuthorization();
        foreach (var policy in CoffeeShopPolicies.Roles.Keys.Append(CoffeeShopPolicies.ManagerOverride))
        {
            _app.MapGet($"/policy/{policy}", () => "ok").RequireAuthorization(policy);
        }

        _app.MapGet("/hubs/test/negotiate", () => "ok").RequireAuthorization(CoffeeShopPolicies.Cashier);
        _app.MapGet("/api/test/query-token", () => "ok").RequireAuthorization(CoffeeShopPolicies.Cashier);

        await _app.StartAsync(Ct);
        _client = _app.GetTestClient();
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    [Fact]
    public async Task Without_a_token_protected_endpoints_return_401()
    {
        using var response = await _client.GetAsync(new Uri("/policy/Cashier", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Device_alone_has_device_rights_only()
    {
        var device = TestCaller.Device(StoreA);

        var me = await WhoAmIAsync(device);

        Assert.Equal([CoffeeShopRoles.PosDevice], me.Roles);
        Assert.True(me.IsDevice);
        Assert.Equal(StoreA, me.StoreId);
        Assert.Null(me.StaffId);
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(device, CoffeeShopPolicies.Device));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(device, CoffeeShopPolicies.Cashier));
    }

    [Fact]
    public async Task Staff_token_on_its_device_adds_the_staff_role()
    {
        var staffId = Guid.CreateVersion7();
        var cashier = await TestCaller.Device(StoreA).WithStaffAsync(Tokens, staffId, CoffeeShopRoles.Cashier, Ct);

        var me = await WhoAmIAsync(cashier);

        Assert.Equal([CoffeeShopRoles.Cashier, CoffeeShopRoles.PosDevice], me.Roles);
        Assert.Equal(staffId, me.StaffId);
        Assert.Equal(cashier.ObjectId, me.DeviceId);
        Assert.Equal((StoreA, staffId.ToString(), CoffeeShopRoles.Cashier), (me.ScopeStoreId!.Value, me.ScopeUserId, me.ScopeRole));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(cashier, CoffeeShopPolicies.Cashier));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(cashier, CoffeeShopPolicies.Manager));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(cashier, CoffeeShopPolicies.Barista));
    }

    [Fact]
    public async Task Staff_token_of_store_A_is_ignored_on_a_device_of_store_B()
    {
        var deviceA = TestCaller.Device(StoreA);
        var tokenA = (await deviceA.WithStaffAsync(Tokens, Guid.CreateVersion7(), CoffeeShopRoles.Cashier, Ct)).StaffToken;
        var deviceB = TestCaller.Device(StoreB) with { ObjectId = deviceA.ObjectId, StaffToken = tokenA };

        var me = await WhoAmIAsync(deviceB);

        Assert.Null(me.StaffId);
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(deviceB, CoffeeShopPolicies.Cashier));
    }

    [Fact]
    public async Task Staff_token_of_another_device_is_ignored()
    {
        var token = (await TestCaller.Device(StoreA).WithStaffAsync(Tokens, Guid.CreateVersion7(), CoffeeShopRoles.Cashier, Ct)).StaffToken;
        var otherDevice = TestCaller.Device(StoreA) with { StaffToken = token };

        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(otherDevice, CoffeeShopPolicies.Cashier));
    }

    [Fact]
    public async Task Expired_staff_token_falls_back_to_device_rights()
    {
        var cashier = await TestCaller.Device(StoreA).WithStaffAsync(Tokens, Guid.CreateVersion7(), CoffeeShopRoles.Cashier, Ct);
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(cashier, CoffeeShopPolicies.Cashier));

        _clock.Advance(TimeSpan.FromHours(12) + TimeSpan.FromMinutes(1));

        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(cashier, CoffeeShopPolicies.Cashier));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(cashier, CoffeeShopPolicies.Device));
    }

    [Fact]
    public async Task Staff_token_is_ignored_for_a_non_device_account()
    {
        var device = TestCaller.Device(StoreA);
        var token = (await device.WithStaffAsync(Tokens, Guid.CreateVersion7(), CoffeeShopRoles.Manager, Ct)).StaffToken;
        var barista = TestCaller.User(CoffeeShopRoles.Barista, StoreA) with { ObjectId = device.ObjectId, StaffToken = token };

        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(barista, CoffeeShopPolicies.Manager));
    }

    [Fact]
    public async Task Cashier_with_a_manager_override_token_passes_the_override_policy_and_both_ids_are_recorded()
    {
        var device = TestCaller.Device(StoreA);
        var cashierId = Guid.CreateVersion7();
        var managerId = Guid.CreateVersion7();
        var cashier = await device.WithStaffAsync(Tokens, cashierId, CoffeeShopRoles.Cashier, Ct);
        var managerToken = (await device.WithStaffAsync(Tokens, managerId, CoffeeShopRoles.Manager, Ct)).StaffToken;

        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(cashier, CoffeeShopPolicies.ManagerOverride));

        var approved = cashier with { OverrideToken = managerToken };
        var me = await WhoAmIAsync(approved);

        Assert.Equal(HttpStatusCode.OK, await StatusAsync(approved, CoffeeShopPolicies.ManagerOverride));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(approved, CoffeeShopPolicies.Manager));
        Assert.Equal(managerId, me.OverrideStaffId);
        Assert.Equal((cashierId.ToString(), managerId.ToString()), (me.ScopeUserId, me.ScopeApprovedBy));
    }

    [Fact]
    public async Task Override_token_of_a_cashier_does_not_approve()
    {
        var device = TestCaller.Device(StoreA);
        var cashier = await device.WithStaffAsync(Tokens, Guid.CreateVersion7(), CoffeeShopRoles.Cashier, Ct);
        var otherCashier = (await device.WithStaffAsync(Tokens, Guid.CreateVersion7(), CoffeeShopRoles.Cashier, Ct)).StaffToken;

        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(cashier with { OverrideToken = otherCashier }, CoffeeShopPolicies.ManagerOverride));
    }

    [Fact]
    public async Task Manager_with_an_entra_account_passes_manager_and_override_policies()
    {
        var manager = TestCaller.User(CoffeeShopRoles.Manager, StoreA);

        Assert.Equal(HttpStatusCode.OK, await StatusAsync(manager, CoffeeShopPolicies.Manager));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(manager, CoffeeShopPolicies.ManagerOverride));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(manager, CoffeeShopPolicies.Cashier));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(manager, CoffeeShopPolicies.Owner));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(manager, CoffeeShopPolicies.Device));
    }

    [Fact]
    public async Task Owner_without_a_store_attribute_picks_the_store_with_a_header_but_others_cannot()
    {
        var owner = TestCaller.User(CoffeeShopRoles.Owner, storeId: null);
        var manager = TestCaller.User(CoffeeShopRoles.Manager, storeId: null);

        Assert.Equal(StoreB, (await WhoAmIAsync(owner, StoreB)).StoreId);
        Assert.Null((await WhoAmIAsync(manager, StoreB)).StoreId);
    }

    [Fact]
    public async Task Hubs_take_tokens_from_the_query_string_and_other_paths_do_not()
    {
        var device = TestCaller.Device(StoreA);
        var cashier = await device.WithStaffAsync(Tokens, Guid.CreateVersion7(), CoffeeShopRoles.Cashier, Ct);
        var query = $"access_token={TestIdentity.CreateEntraToken(device.ObjectId, device.Roles, StoreA)}&staff_token={cashier.StaffToken}";

        using var hub = await _client.GetAsync(new Uri($"/hubs/test/negotiate?{query}", UriKind.Relative), Ct);
        using var api = await _client.GetAsync(new Uri($"/api/test/query-token?{query}", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.OK, hub.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, api.StatusCode);
    }

    [Fact]
    public async Task Token_signed_by_another_issuer_is_rejected()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/whoami");
        request.Headers.Authorization = new("Bearer", "eyJhbGciOiJub25lIn0.eyJvaWQiOiIxIn0.");

        using var response = await _client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Customer_token_gives_the_customer_role_only_and_no_store()
    {
        var customer = TestCaller.Customer();

        var me = await WhoAmIAsync(customer, storeHeader: StoreA);

        Assert.Equal(customer.ObjectId, me.UserObjectId);
        Assert.Equal([CoffeeShopRoles.Customer], me.Roles);
        Assert.Null(me.StoreId);
        Assert.Null(me.ScopeStoreId);
        Assert.False(me.IsDevice);
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(customer, CoffeeShopPolicies.Customer));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(customer, CoffeeShopPolicies.CustomerOrCashier));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(customer, CoffeeShopPolicies.Cashier));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(customer, CoffeeShopPolicies.Manager));
    }

    [Fact]
    public async Task Roles_in_a_customer_token_are_ignored()
    {
        var objectId = Guid.CreateVersion7();
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/policy/{CoffeeShopPolicies.Owner}");
        request.Headers.Authorization = new("Bearer", TestIdentity.CreateCustomerToken(objectId, [CoffeeShopRoles.Owner, CoffeeShopRoles.Admin]));

        using var response = await _client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Staff_policies_reject_a_customer_even_with_a_staff_token()
    {
        var device = TestCaller.Device(StoreA);
        var cashier = await device.WithStaffAsync(Tokens, Guid.CreateVersion7(), CoffeeShopRoles.Cashier, Ct);
        var customer = TestCaller.Customer() with { StaffToken = cashier.StaffToken };

        var me = await WhoAmIAsync(customer);

        Assert.Equal([CoffeeShopRoles.Customer], me.Roles);
        Assert.Null(me.StaffId);
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(customer, CoffeeShopPolicies.Cashier));
    }

    [Fact]
    public async Task Staff_policies_never_accept_the_customer_role()
    {
        var staffPolicies = CoffeeShopPolicies.Roles.Where(p => p.Key is not (CoffeeShopPolicies.Customer or CoffeeShopPolicies.CustomerOrCashier));
        Assert.All(staffPolicies, p => Assert.DoesNotContain(CoffeeShopRoles.Customer, p.Value));

        // A staff-tenant token (dev issuer) that claims Customer next to Owner gets the customer role only.
        var mixed = TestCaller.User(CoffeeShopRoles.Owner, StoreA) with { Roles = [CoffeeShopRoles.Owner, CoffeeShopRoles.Customer] };
        var me = await WhoAmIAsync(mixed);
        Assert.Equal([CoffeeShopRoles.Customer], me.Roles);
        Assert.Null(me.StoreId);
    }

    private async Task<HttpStatusCode> StatusAsync(TestCaller caller, string policy)
    {
        using var request = caller.Authorize(new HttpRequestMessage(HttpMethod.Get, $"/policy/{policy}"));
        using var response = await _client.SendAsync(request, Ct);
        return response.StatusCode;
    }

    private async Task<WhoAmI> WhoAmIAsync(TestCaller caller, Guid? storeHeader = null)
    {
        using var request = caller.Authorize(new HttpRequestMessage(HttpMethod.Get, "/whoami"));
        if (storeHeader is { } store)
        {
            request.Headers.Add(CoffeeShopHeaders.StoreId, store.ToString());
        }

        using var response = await _client.SendAsync(request, Ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<WhoAmI>(Ct))!;
    }

    private sealed record WhoAmI(
        Guid? UserObjectId, Guid? StaffId, Guid? DeviceId, Guid? StoreId, string[] Roles, bool IsDevice, Guid? OverrideStaffId,
        Guid? ScopeStoreId, string? ScopeUserId, string? ScopeRole, string? ScopeApprovedBy);
}
