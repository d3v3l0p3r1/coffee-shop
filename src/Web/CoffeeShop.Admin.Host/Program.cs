// Static host of the back-office PWA (T22): serves the Blazor WebAssembly files and /client-config.json from its own
// configuration (section Admin), so one container image runs in every environment. No API here: the app calls the
// host (CoffeeShop.Host) directly, allowed by its CORS origins.
var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();

var app = builder.Build();
app.MapDefaultEndpoints();

app.Use(async (context, next) =>
{
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers.XFrameOptions = "DENY";
    await next();
});

app.MapGet("/client-config.json", (IConfiguration configuration) =>
{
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
}).WithMetadata(new Microsoft.AspNetCore.Mvc.ResponseCacheAttribute { NoStore = true, Location = Microsoft.AspNetCore.Mvc.ResponseCacheLocation.None });

app.MapStaticAssets();
app.MapFallbackToFile("index.html");

await app.RunAsync();

static string WithTrailingSlash(string url) => url.EndsWith('/') ? url : url + "/";

/// <summary>Entry point; public for tests.</summary>
public partial class Program;
