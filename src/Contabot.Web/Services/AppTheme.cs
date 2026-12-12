using MudBlazor;

namespace Contabot.Web.Services;

/// <summary>Colores de MudBlazor (diálogos, avisos): siguen los mismos tokens que app.css.</summary>
public static class AppTheme
{
    public static readonly MudTheme Instance = new()
    {
        PaletteLight = new PaletteLight
        {
            Primary = "#0A7F6D", PrimaryContrastText = "#FFFFFF", Error = "#C2413F", Surface = "#FFFFFF",
            Background = "#F6F8FA", TextPrimary = "#101418", TextSecondary = "#4B535C", LinesDefault = "rgba(13,16,20,.09)",
        },
        PaletteDark = new PaletteDark
        {
            Primary = "#5EEAD4", PrimaryContrastText = "#04201B", Error = "#F08A8A", Surface = "#12171D",
            Background = "#0B0E12", TextPrimary = "#E9ECEF", TextSecondary = "#A0A8B1", LinesDefault = "rgba(255,255,255,.07)",
            OverlayDark = "rgba(0,0,0,.55)",
        },
        LayoutProperties = new LayoutProperties { DefaultBorderRadius = "12px" },
    };
}
