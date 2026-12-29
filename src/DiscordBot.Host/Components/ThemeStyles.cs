using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using MudBlazor;

namespace DiscordBot.Host.Components;

/// <summary>
/// Writes the colors of one mode into the page. Both modes are always present, and only the media attribute decides
/// which one applies. The browser can therefore follow the system setting or switch without asking the server.
/// </summary>
public sealed class ThemeStyles : MudThemeProvider
{
    private static readonly string[] _font =
        ["system-ui", "-apple-system", "Segoe UI", "Roboto", "Helvetica Neue", "Arial", "sans-serif"];

    [Parameter, EditorRequired] public string Media { get; set; } = "";

    [Parameter, EditorRequired] public bool IsDark { get; set; }

    public ThemeStyles()
    {
        // Fonts of the operating system, so that nothing has to be loaded from other servers.
        var typography = new Typography();
        typography.Default.FontFamily = _font;
        typography.H1.FontFamily = _font;
        typography.H2.FontFamily = _font;
        typography.H3.FontFamily = _font;
        typography.H4.FontFamily = _font;
        typography.H5.FontFamily = _font;
        typography.H6.FontFamily = _font;
        typography.Button.TextTransform = "none";
        Theme = new MudTheme
        {
            Typography = typography,
            PaletteLight = new PaletteLight
            {
                Primary = "#4752c4",
                Secondary = "#c2255c",
                AppbarBackground = "#ffffff",
                AppbarText = "#2b2d31",
                Background = "#f6f7f9",
            },
            PaletteDark = new PaletteDark
            {
                Primary = "#949cf7",
                PrimaryContrastText = "#1e1f22",
                Secondary = "#f783ac",
                AppbarBackground = "#1e1f22",
                Background = "#17181b",
                Surface = "#232428",
                DrawerBackground = "#1e1f22",
            },
        };
    }

    public override Task SetParametersAsync(ParameterView parameters)
    {
        // The base class only reads its own parameter.
        var all = parameters.ToDictionary().ToDictionary(entry => entry.Key, entry => (object?)entry.Value);
        all[nameof(IsDarkMode)] = parameters.GetValueOrDefault<bool>(nameof(IsDark));
        return base.SetParametersAsync(ParameterView.FromDictionary(all));
    }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        var css = BuildTheme();
        css = css[(css.IndexOf('>', StringComparison.Ordinal) + 1)..css.LastIndexOf('<')];
        var id = IsDark ? "theme-dark" : "theme-light";
        var scheme = IsDark ? "dark" : "light";
        builder.AddMarkupContent(0,
            $"<style id=\"{id}\" media=\"{Media}\">{css}"
            + $":root{{color-scheme:{scheme}}}</style>");
    }
}
