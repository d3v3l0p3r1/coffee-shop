using MudBlazor;

namespace CoffeeShop.Pos.Layout;

internal static class PosTheme
{
    public static MudTheme Theme { get; } = new()
    {
        PaletteLight = new PaletteLight
        {
            Primary = "#4e342e",
            Secondary = "#00796b",
            AppbarBackground = "#4e342e",
        },
        Typography = new Typography
        {
            Default = new DefaultTypography { FontSize = "1.05rem" },
        },
    };
}
