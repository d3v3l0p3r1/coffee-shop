using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using CoffeeShop.Security;
using CoffeeShop.Security.Testing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace CoffeeShop.Catalog.Tests;

/// <summary>
/// Every Catalog endpoint that declares its access × every kind of caller → expected status, generated from the
/// endpoint metadata (T14 tests). An allowed call may still fail validation or find nothing, but never with
/// 403 or an authentication challenge.
/// </summary>
[Trait("Category", "Integration")]
[Collection(CatalogAppCollection.Name)]
public sealed partial class PolicyMatrixTests(CatalogApp catalog)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_endpoint_answers_every_role_as_its_policies_say()
    {
        var store = Guid.CreateVersion7();
        var pos = TestCaller.Device(store);
        var kds = TestCaller.Device(store, CoffeeShopRoles.KdsDevice);
        var callers = new List<TestCaller?>
        {
            null,
            pos,
            kds,
            await pos.WithStaffAsync(catalog.Tokens, Guid.CreateVersion7(), CoffeeShopRoles.Cashier, Ct),
            await kds.WithStaffAsync(catalog.Tokens, Guid.CreateVersion7(), CoffeeShopRoles.Barista, Ct),
            await pos.WithStaffAsync(catalog.Tokens, Guid.CreateVersion7(), CoffeeShopRoles.Manager, Ct),
            TestCaller.User(CoffeeShopRoles.Manager, store),
            TestCaller.User(CoffeeShopRoles.Owner, store),
            TestCaller.User(CoffeeShopRoles.Admin, store),
        };

        var endpoints = Endpoints();
        Assert.Contains(endpoints, e => e.Pattern == "/api/catalog/staff/pin-sessions");
        Assert.Contains(endpoints, e => e.Pattern == "/api/catalog/admin/items/{id:guid}/availability");
        Assert.All(endpoints, e => Assert.True(e.Declared || e.Anonymous, $"{e.Method} {e.Pattern} declares no access"));

        var failures = new List<string>();
        foreach (var endpoint in endpoints)
        {
            foreach (var caller in callers)
            {
                var expected = Expected(endpoint, caller);
                var actual = await CallAsync(endpoint, caller);
                if (expected != actual)
                {
                    failures.Add($"{endpoint.Method} {endpoint.Pattern} as {caller?.Name ?? "anonymous"}: expected {expected}, got {actual}");
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    private static Access Expected(EndpointInfo endpoint, TestCaller? caller)
    {
        if (endpoint.Anonymous)
        {
            return Access.Allowed;
        }

        if (caller is null)
        {
            return Access.Unauthenticated;
        }

        return endpoint.Policies.All(p => CoffeeShopPolicies.Roles[p].Any(caller.EffectiveRoles.Contains)) ? Access.Allowed : Access.Forbidden;
    }

    private async Task<Access> CallAsync(EndpointInfo endpoint, TestCaller? caller)
    {
        var path = RouteValue().Replace(endpoint.Pattern, m => m.Value.EndsWith(":guid}", StringComparison.Ordinal) ? Guid.CreateVersion7().ToString() : "x");
        using var request = new HttpRequestMessage(new HttpMethod(endpoint.Method), path);
        if (endpoint.Multipart)
        {
            // Routing answers 415 to any other content type before authorization runs.
            request.Content = new MultipartFormDataContent { { new ByteArrayContent([1]), "file", "x.png" } };
        }
        else if (endpoint.Method is "POST" or "PUT" or "PATCH")
        {
            request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
        }

        caller?.Authorize(request);
        using var response = await catalog.Client.SendAsync(request, Ct);
        return response.StatusCode switch
        {
            // A business 401 (wrong PIN) carries no challenge; an authentication 401 does.
            HttpStatusCode.Unauthorized when response.Headers.WwwAuthenticate.Count > 0 => Access.Unauthenticated,
            HttpStatusCode.Forbidden => Access.Forbidden,
            _ => Access.Allowed,
        };
    }

    [GeneratedRegex("\\{[^}]+\\}")]
    private static partial Regex RouteValue();

    // Every Catalog endpoint: each one declares its policies (or plain RequireAuthorization) or is anonymous.
    private List<EndpointInfo> Endpoints() =>
        [.. catalog.App.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText!.StartsWith("/api/catalog/", StringComparison.Ordinal))
            .Select(e => new EndpointInfo(
                e.RoutePattern.RawText!,
                e.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.Single(),
                [.. e.RequiredPolicies()],
                e.Metadata.GetMetadata<IAuthorizeData>() is not null,
                e.Metadata.GetMetadata<IAllowAnonymous>() is not null,
                e.Metadata.GetMetadata<IAcceptsMetadata>()?.ContentTypes.Contains("multipart/form-data") == true))
            ];

    private enum Access
    {
        Allowed,
        Unauthenticated,
        Forbidden,
    }

    private sealed record EndpointInfo(string Pattern, string Method, string[] Policies, bool Declared, bool Anonymous, bool Multipart);
}
