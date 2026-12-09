using System.Net;
using System.Text.Json;

namespace CoffeeShop.Web.Shared;

/// <summary>A failed API call, with the problem details the host sent (title, detail, field errors).</summary>
public sealed class ApiException : Exception
{
    public ApiException()
    {
    }

    public ApiException(string message) : base(message)
    {
    }

    public ApiException(string message, Exception innerException) : base(message, innerException)
    {
    }

    public ApiException(
        HttpStatusCode status, string message, IReadOnlyDictionary<string, string[]>? errors = null, IReadOnlyList<UnavailableItem>? unavailable = null)
        : base(message)
    {
        Status = status;
        Errors = errors ?? new Dictionary<string, string[]>();
        UnavailableItems = unavailable ?? [];
    }

    public HttpStatusCode Status { get; }

    /// <summary>Field errors of a validation problem (<c>errors</c>), keyed as the server names them.</summary>
    public IReadOnlyDictionary<string, string[]> Errors { get; } = new Dictionary<string, string[]>();

    /// <summary>The problem's <c>type</c> URI, e.g. Payments' <c>order-not-ready</c>.</summary>
    public string? ProblemType { get; init; }

    /// <summary>The <c>Retry-After</c> header in seconds, when the server sent one.</summary>
    public TimeSpan? RetryAfter { get; init; }

    /// <summary>Items or options the server refused as sold out (409 of a quote or create, extension <c>unavailableItems</c>).</summary>
    public IReadOnlyList<UnavailableItem> UnavailableItems { get; } = [];

    /// <summary>A message a cashier can read: the problem's detail, else its title, else the first field error.</summary>
    public static async Task<ApiException> FromAsync(HttpResponseMessage response, CancellationToken ct)
    {
        string? title = null;
        string? detail = null;
        string? type = null;
        Dictionary<string, string[]>? errors = null;
        List<UnavailableItem>? unavailable = null;
        try
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            if (body.Length > 0)
            {
                using var json = JsonDocument.Parse(body);
                var root = json.RootElement;
                if (root.ValueKind == JsonValueKind.Object)
                {
                    title = root.TryGetProperty("title", out var t) ? t.GetString() : null;
                    detail = root.TryGetProperty("detail", out var d) ? d.GetString() : null;
                    type = root.TryGetProperty("type", out var ty) && ty.ValueKind == JsonValueKind.String ? ty.GetString() : null;
                    if (root.TryGetProperty("unavailableItems", out var u) && u.ValueKind == JsonValueKind.Array)
                    {
                        unavailable = u.Deserialize<List<UnavailableItem>>(CoffeeShopApi.Json);
                    }

                    if (root.TryGetProperty("errors", out var e) && e.ValueKind == JsonValueKind.Object)
                    {
                        errors = e.EnumerateObject().ToDictionary(
                            p => p.Name,
                            p => p.Value.ValueKind == JsonValueKind.Array ? [.. p.Value.EnumerateArray().Select(v => v.GetString() ?? "")] : new[] { p.Value.ToString() },
                            StringComparer.OrdinalIgnoreCase);
                    }
                }
                else if (root.ValueKind == JsonValueKind.String)
                {
                    detail = root.GetString();
                }
            }
        }
        catch (JsonException)
        {
            // not problem details: fall back to the status code
        }

        var message = detail ?? errors?.Values.SelectMany(v => v).FirstOrDefault() ?? title ?? Describe(response.StatusCode);
        return new ApiException(response.StatusCode, message, errors, unavailable)
        {
            ProblemType = type,
            RetryAfter = response.Headers.RetryAfter?.Delta,
        };
    }

    private static string Describe(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized => "The device is not signed in.",
        HttpStatusCode.Forbidden => "You are not allowed to do this. Ask a manager.",
        HttpStatusCode.NotFound => "Not found.",
        HttpStatusCode.Conflict => "This changed meanwhile. Try again.",
        HttpStatusCode.TooManyRequests => "Too many attempts. Wait a minute.",
        _ => $"The server answered {(int)status}.",
    };
}

/// <summary>A sold-out item (<see cref="OptionId"/> null) or option of an item.</summary>
public sealed record UnavailableItem(Guid MenuItemId, Guid? OptionId, string? Name);
