using CoffeeShop.Catalog.Contracts;
using CoffeeShop.Web.Shared;

namespace CoffeeShop.Pos.Orders;

/// <summary>
/// What the device loaded at start-up from <c>/bff/pos/bootstrap</c>: menu, store and staff roster (T15). Reloaded on
/// demand (ETag: an unchanged menu costs a 304). Kept in memory; the IndexedDB copy for offline use comes with T30.
/// </summary>
public sealed class PosState(CoffeeShopApi api)
{
    public event Action? Changed;

    public PosBootstrap? Bootstrap { get; private set; }

    public string? Error { get; private set; }

    public bool IsLoaded => Bootstrap is not null;

    public IReadOnlyDictionary<Guid, MenuModifierGroupDto> Groups { get; private set; } = new Dictionary<Guid, MenuModifierGroupDto>();

    public async Task LoadAsync(CancellationToken ct = default)
    {
        try
        {
            Apply(await api.GetBootstrapAsync(ct));
            Error = null;
        }
        catch (ApiException ex)
        {
            Error = ex.Message;
        }
        catch (HttpRequestException)
        {
            Error = "No connection to the server.";
        }

        Changed?.Invoke();
    }

    public MenuEntryDto? FindItem(Guid id) =>
        Bootstrap?.Menu.Categories.SelectMany(c => c.Items).FirstOrDefault(i => i.Id == id);

    /// <summary>Marks an item sold out or back on this device right away (Catalog publishes the change to everyone else).</summary>
    public void SetAvailable(Guid itemId, bool isAvailable)
    {
        if (Bootstrap is not { } bootstrap)
        {
            return;
        }

        var categories = bootstrap.Menu.Categories
            .Select(c => c with { Items = [.. c.Items.Select(i => i.Id == itemId ? i with { IsAvailable = isAvailable, AvailabilityReason = null } : i)] })
            .ToList();
        Apply(bootstrap with { Menu = bootstrap.Menu with { Categories = categories } });
        Changed?.Invoke();
    }

    private void Apply(PosBootstrap bootstrap)
    {
        Bootstrap = bootstrap;
        Groups = bootstrap.Menu.ModifierGroups.ToDictionary(g => g.Id);
    }
}
