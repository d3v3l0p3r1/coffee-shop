using System.Globalization;
using System.Net;
using System.Threading.RateLimiting;
using CoffeeShop.Modularity;
using CoffeeShop.Security;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Host;

/// <summary>Configuration section <c>Api</c>: the public API surface of the host (T15).</summary>
internal sealed class ApiOptions
{
    public const string SectionName = "Api";

    /// <summary>PWA origins allowed by CORS (<c>https://pos.…</c>, <c>https://admin.…</c>, <c>https://order.…</c>). Empty: no CORS.</summary>
    public string[] AllowedOrigins { get; set; } = [];

    /// <summary>Default request body limit. Endpoints raise it with <c>[RequestSizeLimit]</c> (images 5 MB, webhooks 1 MB).</summary>
    public long MaxRequestBodyBytes { get; set; } = 256 * 1024;

    /// <summary>Networks whose <c>X-Forwarded-*</c> headers are trusted: the Container Apps environment subnet.</summary>
    public string[] KnownNetworks { get; set; } = [];

    public RateLimitOptions RateLimits { get; set; } = new();
}

internal sealed class RateLimitOptions
{
    /// <summary>Per signed-in account (device or user), per minute.</summary>
    public int PerUserPerMinute { get; set; } = 600;

    /// <summary>PIN sign-in attempts per device, per minute.</summary>
    public int PinSessionsPerDevicePerMinute { get; set; } = 10;

    /// <summary>Anonymous calls per client IP, per minute.</summary>
    public int AnonymousPerIpPerMinute { get; set; } = 120;
}

/// <summary>
/// Everything between the internet and the module endpoints (T15): forwarded headers from the ingress only, header
/// hygiene and security headers, CORS for the PWAs, body limits, authentication, rate limits, per-module OpenAPI.
/// </summary>
internal static class ApiSurface
{
    private const long LargestBody = 5 * 1024 * 1024;
    private static readonly string[] ExemptFromRateLimits = ["/health", "/alive"];
    private static readonly string[] PwaHeaders =
        ["Authorization", "Content-Type", "Idempotency-Key", "If-None-Match", CoffeeShopHeaders.StaffToken, CoffeeShopHeaders.OverrideToken, CoffeeShopHeaders.StoreId, "X-Requested-With", "X-SignalR-User-Agent"];

    public static WebApplicationBuilder AddApiSurface(this WebApplicationBuilder builder)
    {
        builder.Services.AddOptions<ApiOptions>().BindConfiguration(ApiOptions.SectionName);
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.AddServerHeader = false;
            kestrel.Limits.MaxRequestBodySize = LargestBody;   // the per-request limit below is lower by default
        });

        builder.Services.AddOptions<ForwardedHeadersOptions>().Configure<IOptions<ApiOptions>>((forwarded, api) =>
        {
            forwarded.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
            foreach (var network in api.Value.KnownNetworks)
            {
                forwarded.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
            }
        });

        builder.Services.AddCors();
        builder.Services.AddOptions<CorsOptions>().Configure<IOptions<ApiOptions>>((cors, api) => cors.AddDefaultPolicy(policy => policy
            .WithOrigins(api.Value.AllowedOrigins)
            .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE")
            .WithHeaders(PwaHeaders)
            .WithExposedHeaders("ETag", "Location", "Retry-After")
            .AllowCredentials()   // SignalR negotiates with credentials; tokens still travel in headers
            .SetPreflightMaxAge(TimeSpan.FromHours(1))));

        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, ct) =>
            {
                var seconds = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
                    ? Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
                    : 60;
                context.HttpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
                await Results.Problem("Too many requests. Try again later.", statusCode: StatusCodes.Status429TooManyRequests)
                    .ExecuteAsync(context.HttpContext);
            };
            options.GlobalLimiter = PartitionedRateLimiter.CreateChained(
                PartitionedRateLimiter.Create<HttpContext, string>(PinSessionPartition),
                PartitionedRateLimiter.Create<HttpContext, string>(CallerPartition));
        });

        foreach (var module in builder.Services.GetModuleCatalog().Enabled)
        {
            builder.Services.AddOpenApi(module.Name, options => options.ShouldInclude = description =>
                ModuleExtensions.IsOwnRoute(module, description.RelativePath ?? string.Empty));
        }

        builder.Services.AddOpenApi("host", options => options.ShouldInclude = description =>
            description.RelativePath?.StartsWith("bff/", StringComparison.Ordinal) == true);
        return builder;
    }

    /// <summary>Middleware up to the endpoints, in order. Call after <c>UseExceptionHandler</c>/<c>UseStatusCodePages</c>.</summary>
    public static WebApplication UseApiSurface(this WebApplication app)
    {
        app.UseForwardedHeaders();
        app.Use(HeaderHygiene);
        app.UseRouting();
        app.UseCors();
        app.Use(BodyLimit);
        app.UseCoffeeShopAuthentication();
        app.UseRateLimiter();
        return app;
    }

    // Internal headers are set by our own components only, never by callers; security headers on every response.
    private static Task HeaderHygiene(HttpContext context, RequestDelegate next)
    {
        foreach (var name in context.Request.Headers.Keys.Where(k => k.StartsWith("X-Internal-", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            context.Request.Headers.Remove(name);
        }

        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers.XContentTypeOptions = "nosniff";
            headers["Referrer-Policy"] = "no-referrer";
            headers.Remove("Server");
            headers.Remove("X-Powered-By");
            return Task.CompletedTask;
        });
        return next(context);
    }

    private static async Task BodyLimit(HttpContext context, RequestDelegate next)
    {
        var limit = context.GetEndpoint()?.Metadata.GetMetadata<IRequestSizeLimitMetadata>()?.MaxRequestBodySize
            ?? context.RequestServices.GetRequiredService<IOptions<ApiOptions>>().Value.MaxRequestBodyBytes;
        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } feature)
        {
            feature.MaxRequestBodySize = limit;
        }

        if (context.Request.ContentLength > limit)
        {
            await Results.Problem($"The request body is larger than {limit} bytes.", statusCode: StatusCodes.Status413PayloadTooLarge)
                .ExecuteAsync(context);
            return;
        }

        await next(context);
    }

    private static RateLimitPartition<string> PinSessionPartition(HttpContext context)
    {
        if (!HttpMethods.IsPost(context.Request.Method) || !context.Request.Path.StartsWithSegments("/api/catalog/staff/pin-sessions"))
        {
            return RateLimitPartition.GetNoLimiter(string.Empty);
        }

        var limits = Limits(context);
        return RateLimitPartition.GetFixedWindowLimiter($"pin:{Caller(context)}", _ => PerMinute(limits.PinSessionsPerDevicePerMinute));
    }

    private static RateLimitPartition<string> CallerPartition(HttpContext context)
    {
        if (ExemptFromRateLimits.Any(p => context.Request.Path.StartsWithSegments(p)))
        {
            return RateLimitPartition.GetNoLimiter(string.Empty);
        }

        var limits = Limits(context);
        return context.User.Identity?.IsAuthenticated == true
            ? RateLimitPartition.GetFixedWindowLimiter($"user:{Caller(context)}", _ => PerMinute(limits.PerUserPerMinute))
            : RateLimitPartition.GetFixedWindowLimiter($"ip:{Caller(context)}", _ => PerMinute(limits.AnonymousPerIpPerMinute));
    }

    // The signed-in account (a device for PIN sessions), else the client IP (after forwarded headers).
    private static string Caller(HttpContext context) =>
        context.User.FindFirst(CoffeeShopClaims.ObjectId)?.Value
        ?? context.Connection.RemoteIpAddress?.ToString()
        ?? IPAddress.None.ToString();

    private static RateLimitOptions Limits(HttpContext context) =>
        context.RequestServices.GetRequiredService<IOptions<ApiOptions>>().Value.RateLimits;

    private static FixedWindowRateLimiterOptions PerMinute(int permits) =>
        new() { PermitLimit = permits, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true };
}
