using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Globalization;

namespace Chowme.Services;

/// <summary>Shared helpers for color swatches and the custom color picker.</summary>
public static class ColorUi
{
    public static Color FromVector3(Vector3 v)
    {
        byte r = (byte)Math.Clamp((int)MathF.Round(v.X * 255f), 0, 255);
        byte g = (byte)Math.Clamp((int)MathF.Round(v.Y * 255f), 0, 255);
        byte b = (byte)Math.Clamp((int)MathF.Round(v.Z * 255f), 0, 255);
        return Color.FromRgb(r, g, b);
    }

    public static Vector3 ToVector3(Color c) => new(c.R / 255f, c.G / 255f, c.B / 255f);

    public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    public static bool TryParseHex(string? text, out Color color)
    {
        color = Colors.White;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string s = text.Trim();
        if (s.StartsWith('#')) s = s[1..];
        if (s.Length != 6) return false;
        if (!int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int value)) return false;
        color = Color.FromRgb((byte)((value >> 16) & 0xFF), (byte)((value >> 8) & 0xFF), (byte)(value & 0xFF));
        return true;
    }

    /// <summary>Small rainbow swatch that opens the custom color picker for any color option.</summary>
    public static Button CreateCustomSwatch(Window owner, Func<Color> getCurrent, Action<Color> apply)
    {
        var gradient = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1)
        };
        gradient.GradientStops.Add(new GradientStop(Color.FromRgb(0xFF, 0x5C, 0x5C), 0.0));
        gradient.GradientStops.Add(new GradientStop(Color.FromRgb(0xFF, 0xD1, 0x5C), 0.25));
        gradient.GradientStops.Add(new GradientStop(Color.FromRgb(0x7F, 0xE0, 0x6B), 0.5));
        gradient.GradientStops.Add(new GradientStop(Color.FromRgb(0x5C, 0xC8, 0xFF), 0.75));
        gradient.GradientStops.Add(new GradientStop(Color.FromRgb(0xA8, 0x7C, 0xFF), 1.0));
        gradient.Freeze();

        var button = new Button
        {
            Style = (Style)Application.Current.FindResource("SwatchButton"),
            Background = gradient,
            ToolTip = Loc.T("color.custom"),
            Tag = "custom",
            Content = new TextBlock
            {
                Text = "+",
                Foreground = Brushes.White,
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, -2, 0, 0)
            }
        };
        System.Windows.Automation.AutomationProperties.SetName(button, Loc.T("color.custom"));
        System.Windows.Automation.AutomationProperties.SetAutomationId(button, "CustomColorButton");
        button.Click += (_, _) =>
        {
            var window = new ColorPickerWindow(getCurrent()) { Owner = owner };
            if (window.ShowDialog() == true) apply(window.Result);
        };
        return button;
    }
}
