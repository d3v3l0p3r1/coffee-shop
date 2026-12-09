using MudBlazor;

namespace CoffeeShop.Admin.Layout;

internal static class AdminTheme
{
    public static MudTheme Theme { get; } = new()
    {
        PaletteLight = new PaletteLight
        {
            Primary = "#4e342e",
            Secondary = "#00796b",
            AppbarBackground = "#4e342e",
        },
    };
}
