using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Chowme.Services;

namespace Chowme;

/// <summary>Custom color picker: hex field, RGB sliders and live preview.</summary>
public partial class ColorPickerWindow : Window
{
    private bool _updating;

    public Color Result { get; private set; }

    public ColorPickerWindow(Color initial)
    {
        InitializeComponent();
        Result = initial;
        Title = Loc.T("color.title");
        TitleText.Text = Loc.T("color.title");
        HexLabel.Text = Loc.T("color.hex");
        RedLabel.Text = Loc.T("color.red");
        GreenLabel.Text = Loc.T("color.green");
        BlueLabel.Text = Loc.T("color.blue");
        OkButton.Content = Loc.T("color.ok");
        CancelButton.Content = Loc.T("btn.cancel");
        SetFromColor(initial, updateHex: true);
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Loaded += (_, _) => { Activate(); HexBox.Focus(); HexBox.SelectAll(); };
    }

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void OnSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        // Sliders raise ValueChanged while the XAML is still being loaded; ignore that first pass.
        if (_updating || RedSlider == null || GreenSlider == null || BlueSlider == null
            || RedValue == null || GreenValue == null || BlueValue == null || PreviewBorder == null || HexBox == null) return;
        var color = Color.FromRgb((byte)Math.Round(RedSlider.Value), (byte)Math.Round(GreenSlider.Value), (byte)Math.Round(BlueSlider.Value));
        SetFromColor(color, updateHex: true, updateSliders: false);
    }

    private void OnHexTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updating || HexBox == null || PreviewBorder == null || RedValue == null) return;
        if (ColorUi.TryParseHex(HexBox.Text, out var color))
            SetFromColor(color, updateHex: false);
    }

    private void SetFromColor(Color color, bool updateHex, bool updateSliders = true)
    {
        _updating = true;
        try
        {
            Result = color;
            PreviewBorder.Background = new SolidColorBrush(color);
            if (updateSliders)
            {
                RedSlider.Value = color.R;
                GreenSlider.Value = color.G;
                BlueSlider.Value = color.B;
            }
            RedValue.Text = color.R.ToString();
            GreenValue.Text = color.G.ToString();
            BlueValue.Text = color.B.ToString();
            if (updateHex) HexBox.Text = ColorUi.ToHex(color);
        }
        finally
        {
            _updating = false;
        }
    }

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        if (ColorUi.TryParseHex(HexBox.Text, out var typed)) Result = typed;
        else
        {
            // Keep whatever the sliders show if the hex field is incomplete.
            Result = Color.FromRgb((byte)Math.Round(RedSlider.Value), (byte)Math.Round(GreenSlider.Value), (byte)Math.Round(BlueSlider.Value));
        }
        DialogResult = true;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => DialogResult = false;
}
