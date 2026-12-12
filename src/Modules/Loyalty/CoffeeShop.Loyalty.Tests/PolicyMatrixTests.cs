using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using CoffeeShop.Security;
using CoffeeShop.Security.Testing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace CoffeeShop.Loyalty.Tests;

/// <summary>
/// Every Loyalty endpoint × every kind of caller, customers included → expected status, from the endpoint metadata.
/// An allowed call may still fail validation or find nothing, but never with 403 or an authentication challenge.
/// </summary>
[Trait("Category", "Integration")]
[Collection(LoyaltyAppCollection.Name)]
public sealed partial class PolicyMatrixTests(LoyaltyApp loyalty)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_endpoint_answers_every_role_as_its_policies_say()
    {
        var store = Guid.CreateVersion7();
        var callers = new List<TestCaller?>
        {
            null,
            TestCaller.Customer(),
            TestCaller.Device(store),
            TestCaller.Device(store, CoffeeShopRoles.KdsDevice),
            TestCaller.User(CoffeeShopRoles.Cashier, store),
            TestCaller.User(CoffeeShopRoles.Barista, store),
            TestCaller.User(CoffeeShopRoles.Manager, store),
            TestCaller.User(CoffeeShopRoles.Owner, store),
            TestCaller.User(CoffeeShopRoles.Admin, store),
        };

        var endpoints = Endpoints();
        Assert.Contains(endpoints, e => e.Pattern == "/api/loyalty/me/export");
        Assert.Contains(endpoints, e => e.Pattern == "/api/loyalty/customers/lookup");
        Assert.All(endpoints, e => Assert.True(e.Policies.Length > 0, $"{e.Method} {e.Pattern} declares no policy"));

        var failures = new List<string>();
        foreach (var endpoint in endpoints)
        {
            foreach (var caller in callers)
            {
                var expected = caller is null ? Access.Unauthenticated
                    : endpoint.Policies.All(p => CoffeeShopPolicies.Roles[p].Any(caller.EffectiveRoles.Contains)) ? Access.Allowed : Access.Forbidden;
                var actual = await CallAsync(endpoint, caller);
                if (expected != actual)
                {
                    failures.Add($"{endpoint.Method} {endpoint.Pattern} as {caller?.Name ?? "anonymous"}: expected {expected}, got {actual}");
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    private async Task<Access> CallAsync(EndpointInfo endpoint, TestCaller? caller)
    {
        var path = RouteValue().Replace(endpoint.Pattern, m => m.Value.EndsWith(":guid}", StringComparison.Ordinal) ? Guid.CreateVersion7().ToString() : "x");
        using var request = new HttpRequestMessage(new HttpMethod(endpoint.Method), path);
        if (endpoint.Method is "POST" or "PUT" or "PATCH")
        {
            request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
        }

        caller?.Authorize(request);
        using var response = await loyalty.Client.SendAsync(request, Ct);
        return response.StatusCode switch
        {
            HttpStatusCode.Unauthorized when response.Headers.WwwAuthenticate.Count > 0 => Access.Unauthenticated,
            HttpStatusCode.Forbidden => Access.Forbidden,
            _ => Access.Allowed,
        };
    }

    [GeneratedRegex("\\{[^}]+\\}")]
    private static partial Regex RouteValue();

    private List<EndpointInfo> Endpoints() =>
        [.. loyalty.App.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText!.StartsWith("/api/loyalty/", StringComparison.Ordinal))
            .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is null) // the module's deployment ping
            .Select(e => new EndpointInfo(
                e.RoutePattern.RawText!.TrimEnd('/'),
                e.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.Single(),
                [.. e.RequiredPolicies()]))
            ];

    private enum Access
    {
        Allowed,
        Unauthenticated,
        Forbidden,
    }

    private sealed record EndpointInfo(string Pattern, string Method, string[] Policies);
}
