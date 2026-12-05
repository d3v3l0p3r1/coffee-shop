namespace CoffeeShop.Ordering.Api;

/// <summary>Reads current prices from the Catalog service so clients can't set their own.</summary>
public sealed class CatalogClient(HttpClient http)
{
    public sealed record MenuItemSize(string Size, decimal Price);
    public sealed record MenuItem(Guid Id, string Name, bool IsAvailable, List<MenuItemSize> Sizes);

    public Task<MenuItem?> GetMenuItemAsync(Guid id, CancellationToken cancellationToken) =>
        http.GetFromJsonAsync<MenuItem>($"/api/menu/{id}", cancellationToken);
}
