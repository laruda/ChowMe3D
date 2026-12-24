using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Chowme.Services;

namespace Chowme.Controls;

/// <summary>Editable number box paired with a slider: type a value, press Enter or leave the field.</summary>
public static class NumericField
{
    public static TextBox CreateForSlider(Slider slider, string format, bool enabled = true, string? automationId = null, string? tip = null)
    {
        double min = slider.Minimum;
        double max = slider.Maximum;
        var box = new TextBox
        {
            Text = slider.Value.ToString(format, Loc.Culture),
            IsEnabled = enabled,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = string.IsNullOrEmpty(tip) ? Loc.T("slider.edit.tip") : $"{tip}\n{Loc.T("slider.edit.tip")}"
        };
        if (Application.Current?.TryFindResource("SliderValueBox") is Style style) box.Style = style;
        if (!string.IsNullOrEmpty(automationId)) AutomationProperties.SetAutomationId(box, automationId);

        void UpdateFromSlider()
        {
            if (!box.IsKeyboardFocused) box.Text = slider.Value.ToString(format, Loc.Culture);
        }

        void Commit()
        {
            string raw = (box.Text ?? "").Trim().Replace(',', '.');
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value))
            {
                box.Text = slider.Value.ToString(format, Loc.Culture);
                return;
            }
            value = Math.Clamp(value, min, max);
            if (Math.Abs(slider.Value - value) > 1e-12) slider.Value = value;
            box.Text = slider.Value.ToString(format, Loc.Culture);
        }

        slider.ValueChanged += (_, _) => UpdateFromSlider();
        box.GotKeyboardFocus += (_, _) => box.SelectAll();
        box.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (box.IsKeyboardFocusWithin) return;
            box.Focus();
            e.Handled = true;
        };
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Commit();
                box.SelectAll();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                box.Text = slider.Value.ToString(format, Loc.Culture);
                Keyboard.ClearFocus();
                e.Handled = true;
            }
        };
        box.LostKeyboardFocus += (_, _) => Commit();
        return box;
    }

    /// <summary>Wires an existing TextBox in XAML as a numeric input for a slider.</summary>
    public static void WireExisting(Slider slider, TextBox box, Func<double, string> display, string? automationId = null)
    {
        double min = slider.Minimum;
        double max = slider.Maximum;
        box.ToolTip = Loc.T("slider.edit.tip");
        if (!string.IsNullOrEmpty(automationId)) AutomationProperties.SetAutomationId(box, automationId);

        void Commit()
        {
            string raw = (box.Text ?? "").Trim().Replace(',', '.').TrimEnd('°', '%').Trim();
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value))
            {
                box.Text = display(slider.Value);
                return;
            }
            value = Math.Clamp(value, min, max);
            if (Math.Abs(slider.Value - value) > 1e-12) slider.Value = value;
            box.Text = display(slider.Value);
        }

        box.GotKeyboardFocus += (_, _) => box.SelectAll();
        box.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (box.IsKeyboardFocusWithin) return;
            box.Focus();
            e.Handled = true;
        };
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Commit();
                box.SelectAll();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                box.Text = display(slider.Value);
                Keyboard.ClearFocus();
                e.Handled = true;
            }
        };
        box.LostKeyboardFocus += (_, _) => Commit();
        slider.ValueChanged += (_, _) =>
        {
            if (!box.IsKeyboardFocused) box.Text = display(slider.Value);
        };
    }
}
