// Static host of the counter POS PWA (T20): serves the Blazor WebAssembly files and /client-config.json from its own
// configuration (section Pos), so one container image runs in every environment. No API here: the PWA calls the host
// (CoffeeShop.Host) directly, allowed by its CORS origins.
var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();

var app = builder.Build();
app.MapDefaultEndpoints();

app.Use(async (context, next) =>
{
    // The PWA shell and its settings must never be stale; the fingerprinted files cache forever (MapStaticAssets).
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    await next();
});

app.MapGet("/client-config.json", (IConfiguration configuration) =>
{
    var pos = configuration.GetSection("Pos");
    return Results.Json(new
    {
        apiBaseUrl = WithTrailingSlash(pos["ApiBaseUrl"] ?? throw new InvalidOperationException("Pos:ApiBaseUrl is not set.")),
        idleLockSeconds = pos.GetValue("IdleLockSeconds", 120),
        auth = new
        {
            mode = pos["Auth:Mode"] ?? "Entra",
            storeId = pos["Auth:StoreId"],
            authority = pos["Auth:Authority"],
            clientId = pos["Auth:ClientId"],
            scope = pos["Auth:Scope"],
        },
    });
}).WithMetadata(new Microsoft.AspNetCore.Mvc.ResponseCacheAttribute { NoStore = true, Location = Microsoft.AspNetCore.Mvc.ResponseCacheLocation.None });

app.MapStaticAssets();
app.MapFallbackToFile("index.html");

await app.RunAsync();

static string WithTrailingSlash(string url) => url.EndsWith('/') ? url : url + "/";

/// <summary>Entry point; public for tests.</summary>
public partial class Program;
