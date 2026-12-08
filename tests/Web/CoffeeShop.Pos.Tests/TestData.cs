using System.Net;
using System.Net.Http.Json;
using CoffeeShop.Catalog.Contracts;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Web.Shared;
using Microsoft.Extensions.Time.Testing;

namespace CoffeeShop.Pos.Tests;

/// <summary>A small menu as the bootstrap sends it: a latte with a required milk group and optional extras.</summary>
internal static class TestData
{
    public static readonly Guid Milk = Guid.CreateVersion7();
    public static readonly Guid Extras = Guid.CreateVersion7();
    public static readonly Guid Whole = Guid.CreateVersion7();
    public static readonly Guid Oat = Guid.CreateVersion7();
    public static readonly Guid Shot = Guid.CreateVersion7();
    public static readonly Guid Vanilla = Guid.CreateVersion7();
    public static readonly Guid Caramel = Guid.CreateVersion7();

    public static MenuModifierGroupDto MilkGroup { get; } = new(Milk, "Milk", 1, 1,
    [
        new(Whole, "Whole milk", 0m, ["milk"], true),
        new(Oat, "Oat milk", 0.75m, ["gluten"], true),
    ]);

    public static MenuModifierGroupDto ExtrasGroup { get; } = new(Extras, "Extras", 0, 2,
    [
        new(Shot, "Extra shot", 0.90m, [], true),
        new(Vanilla, "Vanilla syrup", 0.60m, [], true),
        new(Caramel, "Caramel syrup", 0.60m, ["milk"], false),
    ]);

    public static IReadOnlyDictionary<Guid, MenuModifierGroupDto> Groups { get; } = new Dictionary<Guid, MenuModifierGroupDto>
    {
        [Milk] = MilkGroup,
        [Extras] = ExtrasGroup,
    };

    public static MenuEntryDto Latte { get; } = Item("Latte", [new("S", "Small", 4.50m), new("M", "Medium", 5.25m)], [Milk, Extras], ["soy"]);

    public static MenuEntryDto Croissant { get; } = Item("Croissant", [new("R", "Regular", 3.75m)], [], ["gluten"], Station.Food);

    public static MenuEntryDto Item(string name, IReadOnlyList<MenuSizeDto> sizes, IReadOnlyList<Guid> groups, IReadOnlyList<string> allergens, Station station = Station.Bar) =>
        new(Guid.CreateVersion7(), name, null, TaxCategory.PreparedFoodAndDrink, station, false, [], sizes, groups, allergens, null, null, true, null, 1);

    public static QuoteResponse Quote(decimal subtotal, decimal tax, params OrderLineResponse[] lines) =>
        new(new DateOnly(2026, 12, 8), lines, subtotal, 0m, subtotal, 0m, 0.08875m, tax, subtotal + tax, "USD");

    public static (CoffeeShopApi Api, StubHandler Http, StaffSession Staff) Api(FakeTimeProvider clock)
    {
        var http = new StubHandler();
        var staff = new StaffSession(new ClientOptions { ApiBaseUrl = new Uri("http://api.test/") }, clock);
        return (new CoffeeShopApi(new HttpClient(http) { BaseAddress = new Uri("http://api.test/") }, staff), http, staff);
    }
}

/// <summary>Answers API calls from a function and records them.</summary>
internal sealed class StubHandler : HttpMessageHandler
{
    private readonly List<(HttpMethod Method, string Path, string? Body)> _calls = [];

    public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.NotFound);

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

    public static HttpResponseMessage Json<T>(T body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = JsonContent.Create(body, options: CoffeeShopApi.Json) };

    public static HttpResponseMessage Problem(HttpStatusCode status, string detail, object? extensions = null) =>
        new(status) { Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(new { title = "Problem", detail, unavailableItems = extensions }), System.Text.Encoding.UTF8, "application/problem+json") };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        lock (_calls)
        {
            _calls.Add((request.Method, request.RequestUri!.AbsolutePath, body));
        }

        return Respond(request);
    }
}
