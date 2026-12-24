using System.Windows;
using System.Windows.Media;

namespace Chowme.Services;

/// <summary>Application colour skins. Every brush is looked up by key from App.xaml resources.</summary>
public static class ThemeManager
{
    private static readonly string[] Keys =
    {
        "BgBrush", "PanelBrush", "PanelAltBrush", "PanelHoverBrush", "BorderBrush", "BorderSoftBrush",
        "TextBrush", "TextDimBrush", "TextFaintBrush",
        "AccentBrush", "AccentHoverBrush", "AccentPressBrush", "AccentSoftBrush",
        "LimeBrush", "OrangeBrush", "CyanBrush", "DangerBrush",
        "TitleBarBrush", "ToolbarBrush", "HeaderBrush", "CardBrush", "DeepPanelBrush", "SelectedBrush", "ControlBorderBrush",
        "ScrollThumbBrush", "ScrollThumbHoverBrush", "ScrollThumbDragBrush", "TrackBrush", "ContextMenuBrush", "CheckBorderBrush"
    };

    public static readonly (string Id, string NameKey)[] Available =
    {
        ("default", "theme.default"),
        ("light", "theme.light"),
        ("darkness", "theme.darkness"),
        ("ocean", "theme.ocean"),
        ("sakura", "theme.sakura"),
        ("forest", "theme.forest"),
        ("sunset", "theme.sunset"),
        ("nord", "theme.nord"),
        ("dracula", "theme.dracula"),
        ("matrix", "theme.matrix"),
        ("mocha", "theme.mocha"),
        ("lavender", "theme.lavender"),
        ("cyberpunk", "theme.cyberpunk")
    };

    private static readonly Dictionary<string, string[]> Palettes = new(StringComparer.OrdinalIgnoreCase)
    {
        // bg, panel, panelAlt, panelHover, border, borderSoft, text, textDim, textFaint,
        // accent, accentHover, accentPress, accentSoft, lime, orange, cyan, danger,
        // titleBar, toolbar, header, card, deepPanel, selected, controlBorder,
        // scrollThumb, scrollHover, scrollDrag, track, contextMenu, checkBorder
        ["default"] = new[]
        {
            "#0B0E18", "#101426", "#161B31", "#1D2440", "#262D4A", "#1B2138",
            "#F2F4FF", "#A8B0CC", "#727B9B",
            "#7C5CFF", "#9277FF", "#6949EA", "#2B2765",
            "#C9F26B", "#FFB45C", "#6EE7F9", "#FF6B7A",
            "#0D1120", "#0E1222", "#10152A", "#13182D", "#12172B", "#232A4C", "#1E2540",
            "#2C3558", "#3D4878", "#5562A0", "#2A3253", "#1A2038", "#3A4468"
        },
        ["light"] = new[]
        {
            "#EEF1F8", "#FFFFFF", "#F3F5FB", "#E6EAF5", "#C9D0E2", "#DFE4F0",
            "#1A1F33", "#4A5370", "#7A839E",
            "#6C4CF1", "#8166FF", "#5B3DDC", "#E2DDFF",
            "#5E9B12", "#C77A16", "#1387A0", "#D94052",
            "#E4E8F3", "#F7F8FC", "#EDF0F8", "#F7F8FC", "#E9EDF6", "#D9DFEE", "#C3CBDE",
            "#BFC7DA", "#AEB8D0", "#98A4C2", "#C8CFE0", "#FFFFFF", "#AEB7CC"
        },
        ["darkness"] = new[]
        {
            "#040507", "#090B10", "#10131B", "#191D29", "#2A2F3F", "#191D29",
            "#F5F6FA", "#A6ADBF", "#6F7789",
            "#E5484D", "#FF6268", "#C93A3F", "#3A171C",
            "#C9F26B", "#FFB45C", "#6EE7F9", "#FF6B7A",
            "#06070B", "#07090E", "#0A0D14", "#0D1017", "#080A0F", "#1B2030", "#252A39",
            "#232838", "#333A4E", "#464E68", "#1D2230", "#0D1017", "#343B4F"
        },
        ["ocean"] = new[]
        {
            "#071720", "#0A1F2B", "#0F2A38", "#163A4B", "#1E4A5C", "#123240",
            "#ECFBFF", "#9CC7D4", "#66909E",
            "#22D3EE", "#4CE0F5", "#12B6CF", "#0F3D4D",
            "#A7E77A", "#FFB86B", "#7CE8FF", "#FF7585",
            "#081B25", "#091E29", "#0B2431", "#0D2735", "#081C26", "#144556", "#1A4354",
            "#1B4759", "#2C6075", "#3F7C93", "#123746", "#0D2735", "#28566A"
        },
        ["sakura"] = new[]
        {
            "#170C16", "#21101F", "#2A1528", "#381C35", "#4D2748", "#351B32",
            "#FFF1F8", "#D6AFC4", "#9C7389",
            "#FF7AB8", "#FF98C9", "#E45F9E", "#4A1F3A",
            "#D8F28A", "#FFC08A", "#8FE8F2", "#FF7387",
            "#1B0E1A", "#1E1020", "#251426", "#2A162B", "#1A0D19", "#42203B", "#4B2A48",
            "#4A2C46", "#63395E", "#7D4A77", "#3A1F38", "#2A162B", "#5D3759"
        },
        ["forest"] = new[]
        {
            "#0B140F", "#101C15", "#16261D", "#1F3528", "#2B4A38", "#1C3326",
            "#F0FAF2", "#A9C8B2", "#748F7C",
            "#7BD88F", "#96E7A7", "#5FBE75", "#1D3B29",
            "#D7F27A", "#FFBC6E", "#7CE3E8", "#FF7484",
            "#0D1812", "#0F1D15", "#12241A", "#13271C", "#0C1711", "#224033", "#214234",
            "#234636", "#365F49", "#4A7A60", "#1A3829", "#13271C", "#326049"
        },
        ["sunset"] = new[]
        {
            "#180E0A", "#21130D", "#2B1911", "#3A2218", "#533224", "#382018",
            "#FFF3EC", "#D8B8A6", "#9E7D6C",
            "#FF8A4C", "#FFA56E", "#E57236", "#482418",
            "#E6F27B", "#FFCC7A", "#7FE3EC", "#FF7385",
            "#1C110C", "#21140E", "#271710", "#2B1912", "#1B100B", "#45271B", "#4B2C20",
            "#4E3125", "#684433", "#835845", "#3D241A", "#2B1912", "#5F3B2C"
        },
        ["nord"] = new[]
        {
            "#2E3440", "#3B4252", "#434C5E", "#4C566A", "#4C566A", "#3B4252",
            "#ECEFF4", "#D8DEE9", "#81A1A1",
            "#88C0D0", "#8FBCBB", "#5E81AC", "#3B4C5E",
            "#A3BE8C", "#D08770", "#88C0D0", "#BF616A",
            "#272C36", "#2A303B", "#2F3643", "#353C4A", "#272D39", "#434C5E", "#4C566A",
            "#4C566A", "#5E6A80", "#6D7A91", "#3B4252", "#2F3643", "#5A667D"
        },
        ["dracula"] = new[]
        {
            "#1E1F29", "#282A36", "#313342", "#3C3F52", "#44475A", "#333546",
            "#F8F8F2", "#BFC2D4", "#7D82A0",
            "#BD93F9", "#C9A7FF", "#A679F0", "#3B2D59",
            "#50FA7B", "#FFB86C", "#8BE9FD", "#FF5555",
            "#191A22", "#1C1D26", "#22242E", "#252733", "#1B1C25", "#3D3F58", "#44475A",
            "#4A4D63", "#5B5F7A", "#6E7392", "#343648", "#282A36", "#555A75"
        },
        ["matrix"] = new[]
        {
            "#030603", "#071008", "#0B190D", "#102615", "#1C4024", "#102A17",
            "#D8FFE0", "#8FD9A0", "#4D8A5D",
            "#39FF14", "#66FF4D", "#2AD10E", "#163A1B",
            "#B6FF5C", "#FFC857", "#49F2E0", "#FF5C66",
            "#020402", "#050A06", "#061008", "#09150B", "#050D07", "#12331A", "#1D4226",
            "#1E4A29", "#2A6338", "#3A804C", "#14331C", "#0A170D", "#2B5C36"
        },
        ["mocha"] = new[]
        {
            "#181825", "#1E1E2E", "#313244", "#45475A", "#585B70", "#313244",
            "#CDD6F4", "#BAC2DE", "#7F849C",
            "#CBA6F7", "#D8B9FF", "#B48BE8", "#3B2E55",
            "#A6E3A1", "#FAB387", "#89DCEB", "#F38BA8",
            "#11111B", "#12121C", "#161622", "#1E1E2E", "#14141F", "#45475A", "#45475A",
            "#45475A", "#585B70", "#6C7086", "#313244", "#1E1E2E", "#585B70"
        },
        ["lavender"] = new[]
        {
            "#F3F0FF", "#FBF9FF", "#EDE8FF", "#E1D9FF", "#CFC3F2", "#E2DAF8",
            "#2A2140", "#5E537A", "#8B80A8",
            "#7C5CFF", "#9277FF", "#6949EA", "#DCD3FF",
            "#5B9A1F", "#C57317", "#12879C", "#D14358",
            "#E8E2FA", "#F6F3FF", "#ECE7FC", "#FFFFFF", "#E9E3F9", "#DCD3FF", "#CFC3F2",
            "#BDB1DF", "#A99BD0", "#9282C0", "#D8CFF0", "#FFFFFF", "#B3A5D8"
        },
        ["cyberpunk"] = new[]
        {
            "#0A0414", "#120924", "#1A0D33", "#26134A", "#3A1E6B", "#251245",
            "#F5EEFF", "#C7A8F5", "#8E6BC8",
            "#FF2E97", "#FF5BAE", "#DB137C", "#45153D",
            "#00F0B5", "#FFB347", "#00F0FF", "#FF3864",
            "#07020F", "#0B0317", "#0F0620", "#150A2B", "#0D051B", "#2A1350", "#3A1E6B",
            "#40227A", "#57309E", "#7342C6", "#261447", "#160A2E", "#4E2A90"
        }
    };

    public static bool IsValid(string? id) => id != null && Palettes.ContainsKey(id);

    public static string Normalize(string? id) => IsValid(id) ? id! : "default";

    /// <summary>Returns four representative colours (background, panel, accent, text) for a theme preview.</summary>
    public static (string Bg, string Panel, string Accent, string Text) Preview(string id)
    {
        var v = Palettes[Normalize(id)];
        return (v[0], v[1], v[9], v[6]);
    }

    public static void Apply(string? themeId)
    {
        if (Application.Current == null) return;
        string id = Normalize(themeId);
        var values = Palettes[id];
        var resources = Application.Current.Resources;
        for (int i = 0; i < Keys.Length; i++)
        {
            Color color = (Color)ColorConverter.ConvertFromString(values[i]);
            string key = Keys[i];
            if (resources[key] is SolidColorBrush existing && !existing.IsFrozen)
            {
                existing.Color = color;
            }
            else
            {
                resources[key] = new SolidColorBrush(color);
            }
        }
    }
}
