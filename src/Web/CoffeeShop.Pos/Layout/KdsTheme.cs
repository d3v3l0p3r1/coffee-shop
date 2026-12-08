using MudBlazor;

namespace CoffeeShop.Pos.Layout;

/// <summary>Barista display: dark background, bright text, large type (readable from 2 m).</summary>
internal static class KdsTheme
{
    public static MudTheme Theme { get; } = new()
    {
        PaletteDark = new PaletteDark
        {
            Primary = "#ffb74d",
            Secondary = "#4db6ac",
            Background = "#121212",
            Surface = "#1e1e1e",
            AppbarBackground = "#1e1e1e",
            TextPrimary = "#ffffff",
        },
        Typography = new Typography
        {
            Default = new DefaultTypography { FontSize = "1.25rem" },
        },
    };
}
