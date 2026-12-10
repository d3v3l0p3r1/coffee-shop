using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.Extensions.Hosting;

/// <summary>
/// The response headers every web host of the shop sends (T15, T32): they stand in for a WAF while there is no Front
/// Door. HSTS is sent by the app because Container Apps ingress does not add it; browsers ignore it over plain HTTP.
/// </summary>
public static class SecurityHeadersExtensions
{
    /// <summary>One year, the usual minimum for HSTS.</summary>
    public const string HstsValue = "max-age=31536000; includeSubDomains";

    /// <summary>Configuration key: send HSTS. Default: everywhere except the Development environment (localhost).</summary>
    public const string HstsSetting = "SecurityHeaders:Hsts";

    private const string PermissionsPolicy = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";

    /// <summary>Removes the <c>Server</c> header that Kestrel adds.</summary>
    public static TBuilder AddSecurityHeaders<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.Configure<KestrelServerOptions>(kestrel => kestrel.AddServerHeader = false);
        return builder;
    }

    /// <summary>
    /// <c>X-Content-Type-Options: nosniff</c>, <c>Referrer-Policy: no-referrer</c>, <c>X-Frame-Options: DENY</c> with
    /// <c>Content-Security-Policy: frame-ancestors 'none'</c> (nothing of ours is ever framed), a <c>Permissions-Policy</c>
    /// that turns off device APIs we never use, and HSTS (see <see cref="HstsSetting"/>). Call it first in the pipeline.
    /// </summary>
    public static WebApplication UseSecurityHeaders(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var hsts = app.Configuration.GetValue(HstsSetting, !app.Environment.IsDevelopment());
        app.Use((context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers.XContentTypeOptions = "nosniff";
                headers["Referrer-Policy"] = "no-referrer";
                headers.XFrameOptions = "DENY";
                headers["Permissions-Policy"] = PermissionsPolicy;
                if (!headers.ContainsKey("Content-Security-Policy"))
                {
                    headers.ContentSecurityPolicy = "frame-ancestors 'none'";
                }

                if (hsts)
                {
                    headers.StrictTransportSecurity = HstsValue;
                }

                headers.Remove("Server");
                headers.Remove("X-Powered-By");
                return Task.CompletedTask;
            });
            return next(context);
        });
        return app;
    }
}
