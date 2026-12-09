using System.Net;
using Bunit;
using CoffeeShop.Admin.Api;
using CoffeeShop.Admin.Auth;
using CoffeeShop.Admin.Components;
using CoffeeShop.Admin.Layout;
using CoffeeShop.Admin.Pages;
using CoffeeShop.Catalog.Contracts;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Web.Shared;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace CoffeeShop.Admin.Tests;

/// <summary>bUnit tests of the back-office pages (T22): item editor validation and server errors, role rules in the UI.</summary>
public sealed class PageTests : BunitContext
{
    private static readonly Category Coffee = new(Guid.CreateVersion7(), "Coffee", 1, true);
    private static readonly ModifierGroup Milk = new(Guid.CreateVersion7(), "Milk", 0, 1, [new MenuModifierOptionDto(Guid.CreateVersion7(), "Oat milk", 0.75m, [], true)]);

    private readonly FakeApi _api = new();

    public PageTests()
    {
        Services.AddMudServices();
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(_api.Client);
        Services.AddSingleton(new ClientOptions { ApiBaseUrl = new Uri("http://api.test/") });
        _api.Respond = (request, body) => request.RequestUri!.AbsolutePath switch
        {
            "/api/catalog/admin/categories" => FakeApi.Json(new[] { Coffee }),
            "/api/catalog/admin/modifier-groups" => FakeApi.Json(new[] { Milk }),
            "/api/catalog/admin/items" when request.Method == HttpMethod.Post => Created(body!),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        };
    }

    [Fact]
    public void Saving_an_empty_item_marks_the_fields_and_sends_nothing()
    {
        SignedIn(AdminRoles.Manager);
        var editor = RenderEditor();

        editor.Find("[data-test=save]").Click();

        editor.WaitForAssertion(() => Assert.Contains("Please fix the marked fields.", editor.Find("[data-test=save-error]").TextContent, StringComparison.Ordinal));
        Assert.Contains("Required, at most 60 characters.", editor.Markup, StringComparison.Ordinal);
        Assert.Contains("Required, zero or more.", editor.Markup, StringComparison.Ordinal); // the price of the first size
        Assert.DoesNotContain(_api.Calls, c => c.Method == HttpMethod.Post);
    }

    [Fact]
    public void A_valid_item_is_posted_with_its_sizes_groups_and_allergens()
    {
        SignedIn(AdminRoles.Manager);
        var editor = RenderEditor();

        editor.Find("[data-test=name]").Input("Flat white");
        editor.Find("[data-test=size-price]").Input("4.25");
        editor.Find("[data-test='group-Milk']").Change(true);
        editor.Find("[data-test='allergen-milk']").Change(true);
        editor.Find("[data-test=save]").Click();

        editor.WaitForAssertion(() => Assert.Contains(_api.Calls, c => c.Method == HttpMethod.Post));
        var body = _api.Calls.Single(c => c.Method == HttpMethod.Post).Body!;
        Assert.Contains("\"name\":\"Flat white\"", body, StringComparison.Ordinal);
        Assert.Contains("\"price\":4.25", body, StringComparison.Ordinal);
        Assert.Contains(Milk.Id.ToString(), body, StringComparison.Ordinal);
        Assert.Contains("\"allergens\":[\"milk\"]", body, StringComparison.Ordinal);
        Assert.Contains($"\"categoryId\":\"{Coffee.Id}\"", body, StringComparison.Ordinal);
    }

    [Fact]
    public void The_servers_field_errors_land_on_the_fields()
    {
        SignedIn(AdminRoles.Manager);
        _api.Respond = (request, _) => request.RequestUri!.AbsolutePath switch
        {
            "/api/catalog/admin/categories" => FakeApi.Json(new[] { Coffee }),
            "/api/catalog/admin/modifier-groups" => FakeApi.Json(Array.Empty<ModifierGroup>()),
            _ => FakeApi.Validation(("sizes[0].sizeCode", "Server says: code too odd.")),
        };
        var editor = RenderEditor();
        editor.Find("[data-test=name]").Input("Mocha");
        editor.Find("[data-test=size-price]").Input("5");

        editor.Find("[data-test=save]").Click();

        editor.WaitForAssertion(() => Assert.Contains("Server says: code too odd.", editor.Markup, StringComparison.Ordinal));
        Assert.Equal("true", editor.Find("[data-test=size-code]").GetAttribute("aria-invalid"));
        Assert.Contains("see the marked fields", editor.Find("[data-test=save-error]").TextContent, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(AdminRoles.Manager, false)]
    [InlineData(AdminRoles.Owner, true)]
    public void Only_an_owner_edits_the_store_and_its_tax(string role, bool canEdit)
    {
        SignedIn(role);
        _api.Respond = (_, _) => FakeApi.Json(StoreFixture());

        var page = Render<StoreSettings>();

        page.WaitForAssertion(() => Assert.Equal("8.875 %", page.Find("[data-test=current-rate]").TextContent));
        Assert.Equal(!canEdit, page.FindAll("[data-test=read-only]").Count == 1);
        Assert.Equal(canEdit, page.FindAll("[data-test=save-store]").Count == 1);
        Assert.Equal(canEdit, page.FindAll("[data-test=add-rate]").Count == 1);
        Assert.Equal(canEdit, page.FindAll("[data-test=save-rules]").Count == 1);
        Assert.Equal(canEdit, !page.Find("[data-test=store-name]").HasAttribute("readonly"));
    }

    [Theory]
    [InlineData(AdminRoles.Manager, false)]
    [InlineData(AdminRoles.Owner, true)]
    public void Only_an_owner_sees_the_audit_log_and_may_make_owners(string role, bool owner)
    {
        SignedIn(role);
        _api.Respond = (_, _) => FakeApi.Json(new AuditPage([], null));
        var layout = Render<MainLayout>(p => p.Add(l => l.Body, (Microsoft.AspNetCore.Components.RenderFragment)(b => b.AddContent(0, "body"))));

        layout.WaitForAssertion(() => Assert.NotEmpty(layout.FindAll("[data-test=nav-items]")));
        Assert.Equal(owner, layout.FindAll("[data-test=nav-audit]").Count == 1);

        // The layout holds the dialog and popover providers.
        var dialogs = layout;
        var popovers = layout;
        _ = dialogs.InvokeAsync(() => Services.GetRequiredService<IDialogService>().ShowAsync<StaffDialog>("Staff"));
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("[data-test=staff-role]")));
        var select = dialogs.Find("[data-test=staff-role]");
        while (!select.HasAttribute("blazor:onmousedown"))
        {
            select = select.ParentElement!;
        }

        select.MouseDown();
        popovers.WaitForAssertion(() => Assert.NotEmpty(popovers.FindAll(".mud-list-item")));
        var roles = popovers.FindAll(".mud-list-item").Select(i => i.TextContent.Trim()).ToList();
        Assert.Equal(owner, roles.Contains("Owner"));
        Assert.Contains("Manager", roles);
    }

    private void SignedIn(string role) => Services.AddSingleton<IAdminSession>(new FakeSession(role));

    private IRenderedComponent<ItemEditor> RenderEditor()
    {
        Render<MudPopoverProvider>();
        var editor = Render<ItemEditor>();
        editor.WaitForAssertion(() => Assert.NotNull(editor.Find("[data-test=save]")));
        return editor;
    }

    private static HttpResponseMessage Created(string body)
    {
        var request = System.Text.Json.JsonSerializer.Deserialize<ItemRequest>(body, CoffeeShopApi.Json)!;
        return FakeApi.Json(new Item(request.Id!.Value, request.CategoryId, request.Name, request.Description, request.TaxCategory, request.Station, false,
            request.Calories, request.Allergens, [.. request.Sizes.Select(s => new MenuSizeDto(s.SizeCode, s.Name, s.Price))], request.ModifierGroupIds, [],
            null, true, null, null, false, 1), HttpStatusCode.Created);
    }

    private static Store StoreFixture() => new(
        Guid.CreateVersion7(), "Manhattan", "1 Main St", "New York", "NY", "10001", "America/New_York", "USD", "NY-NYC", "123456", "Thank you",
        100m, 0.05m, new TimeOnly(4, 0), [new OpeningHours(DayOfWeek.Monday, new TimeOnly(7, 0), new TimeOnly(19, 0))], true,
        new DateOnly(2026, 12, 8), new TaxRate(0.08875m, new DateOnly(2026, 1, 1)), [new TaxRate(0.08875m, new DateOnly(2026, 1, 1))],
        [.. Enum.GetValues<TaxCategory>().SelectMany(c => Enum.GetValues<ConsumptionMode>().Select(m => new TaxRule(c, m, c != TaxCategory.NotTaxable)))], 4);
}
