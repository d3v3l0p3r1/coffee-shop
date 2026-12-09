using System.Net;
using System.Net.Http.Json;
using CoffeeShop.Admin.Api;
using CoffeeShop.Admin.Auth;
using CoffeeShop.Web.Shared;

namespace CoffeeShop.Admin.Tests;

/// <summary>A signed-in back-office user with fixed roles.</summary>
internal sealed class FakeSession(params string[] roles) : IAdminSession
{
    public event Action? Changed;

    public bool IsSignedIn => true;

    public string? Name => "Test user";

    public IReadOnlySet<string> Roles { get; } = roles.ToHashSet();

    public Task InitializeAsync()
    {
        Changed?.Invoke();
        return Task.CompletedTask;
    }

    public Task SignOutAsync() => Task.CompletedTask;

    public Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken) => Task.FromResult<string?>("token");
}

/// <summary>Answers API calls from a function and records them (method, path, body).</summary>
internal sealed class FakeApi : HttpMessageHandler
{
    private readonly List<(HttpMethod Method, string Path, string? Body)> _calls = [];

    public Func<HttpRequestMessage, string?, HttpResponseMessage> Respond { get; set; } = (_, _) => new HttpResponseMessage(HttpStatusCode.NotFound);

    public IReadOnlyList<(HttpMethod Method, string Path, string? Body)> Calls
    {
        get
        {
            lock (_calls)
            {
                return [.. _calls];
            }
        }
    }

    public AdminApi Client => new(new HttpClient(this) { BaseAddress = new Uri("http://api.test/") });

    public static HttpResponseMessage Json<T>(T body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = JsonContent.Create(body, options: CoffeeShopApi.Json) };

    public static HttpResponseMessage Validation(params (string Field, string Message)[] errors) =>
        new(HttpStatusCode.BadRequest)
        {
            Content = new StringContent(
                System.Text.Json.JsonSerializer.Serialize(new { title = "One or more validation errors occurred.", errors = errors.ToDictionary(e => e.Field, e => new[] { e.Message }) }),
                System.Text.Encoding.UTF8, "application/problem+json"),
        };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        lock (_calls)
        {
            _calls.Add((request.Method, request.RequestUri!.AbsolutePath, body));
        }

        return Respond(request, body);
    }
}
