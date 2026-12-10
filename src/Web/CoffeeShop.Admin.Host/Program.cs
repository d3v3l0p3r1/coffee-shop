// Static host of the back-office PWA (T22): serves the Blazor WebAssembly files and /client-config.json from its own
// configuration (section Admin), so one container image runs in every environment. No API here: the app calls the
// host (CoffeeShop.Host) directly, allowed by its CORS origins.
var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();

var app = builder.Build();
app.MapDefaultEndpoints();

app.UseSecurityHeaders();   // nosniff, no-referrer, no framing, Permissions-Policy, HSTS (ServiceDefaults)

app.MapGet("/client-config.json", (IConfiguration configuration, HttpContext context) =>
{
    // Never cached (a stale API address or client id would break the PWA); ResponseCache metadata alone sets nothing.
    context.Response.Headers.CacheControl = "no-store";
    var admin = configuration.GetSection("Admin");
    return Results.Json(new
    {
        apiBaseUrl = WithTrailingSlash(admin["ApiBaseUrl"] ?? throw new InvalidOperationException("Admin:ApiBaseUrl is not set.")),
        auth = new
        {
            mode = admin["Auth:Mode"] ?? "Entra",
            storeId = admin["Auth:StoreId"],
            authority = admin["Auth:Authority"],
            clientId = admin["Auth:ClientId"],
            scope = admin["Auth:Scope"],
        },
    });
});

app.MapStaticAssets();
app.MapFallbackToFile("index.html");

await app.RunAsync();

static string WithTrailingSlash(string url) => url.EndsWith('/') ? url : url + "/";

/// <summary>Entry point; public for tests.</summary>
public partial class Program;
