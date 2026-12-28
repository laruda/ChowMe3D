using System.Globalization;
using System.Windows;
using System.Windows.Input;
using Chowme.Core;
using Chowme.Services;

namespace Chowme;

/// <summary>Values returned by the curve key window.</summary>
public sealed class CurveKeyResult
{
    public int Frame { get; init; }
    public float Value { get; init; }
    public float InTangent { get; init; }
    public float OutTangent { get; init; }
    public float InWeight { get; init; }
    public float OutWeight { get; init; }
}

/// <summary>Window that edits the frame, value, tangents and weights of one curve key.</summary>
public partial class CurveKeyWindow : Window
{
    private readonly int _initialFrame;
    private readonly int _maxFrame;
    private readonly HashSet<int> _occupiedFrames;
    private readonly float _initialInTangent, _initialOutTangent, _initialInWeight, _initialOutWeight;
    private readonly bool _editTangents;

    public CurveKeyResult? Result { get; private set; }

    public CurveKeyWindow(string header, int frame, float value, float inTangent, float outTangent,
        float inWeight, float outWeight, bool editTangents, int maxFrame, IEnumerable<int> occupiedFrames)
    {
        InitializeComponent();
        _initialFrame = frame;
        _maxFrame = maxFrame;
        _occupiedFrames = new HashSet<int>(occupiedFrames);
        _initialInTangent = inTangent;
        _initialOutTangent = outTangent;
        _initialInWeight = inWeight;
        _initialOutWeight = outWeight;
        _editTangents = editTangents;

        Title = Loc.T("yoink.editor.keydlg.title");
        TitleText.Text = Loc.T("yoink.editor.keydlg.title");
        HeaderText.Text = header;
        FrameLabel.Text = Loc.T("yoink.editor.keydlg.frame");
        ValueLabel.Text = Loc.T("yoink.editor.keydlg.value");
        InTangentLabel.Text = Loc.T("yoink.editor.keydlg.inTangent");
        OutTangentLabel.Text = Loc.T("yoink.editor.keydlg.outTangent");
        InWeightLabel.Text = Loc.T("yoink.editor.keydlg.inWeight");
        OutWeightLabel.Text = Loc.T("yoink.editor.keydlg.outWeight");
        TangentInfo.Text = Loc.T("yoink.editor.keydlg.tangentInfo");
        OkButton.Content = Loc.T("btn.apply");
        CancelButton.Content = Loc.T("btn.cancel");

        FrameBox.Text = frame.ToString(CultureInfo.InvariantCulture);
        ValueBox.Text = Format(value);
        InTangentBox.Text = Format(inTangent);
        OutTangentBox.Text = Format(outTangent);
        InWeightBox.Text = Format(inWeight);
        OutWeightBox.Text = Format(outWeight);
        foreach (var box in new[] { InTangentBox, OutTangentBox, InWeightBox, OutWeightBox })
        {
            box.IsEnabled = editTangents;
            box.Opacity = editTangents ? 1 : 0.45;
        }
        InTangentLabel.Opacity = OutTangentLabel.Opacity = InWeightLabel.Opacity = OutWeightLabel.Opacity = editTangents ? 1 : 0.45;

        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Loaded += (_, _) => { Activate(); ValueBox.Focus(); ValueBox.SelectAll(); };
    }

    private static string Format(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private static bool TryParse(string text, out float value) =>
        float.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void ShowError()
    {
        ErrorText.Text = Loc.T("yoink.editor.keydlg.error");
        ErrorText.Visibility = Visibility.Visible;
    }

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;
        float inTangent = _initialInTangent, outTangent = _initialOutTangent;
        float inWeight = _initialInWeight, outWeight = _initialOutWeight;
        bool tangentsOk = !_editTangents ||
            (TryParse(InTangentBox.Text, out inTangent) && TryParse(OutTangentBox.Text, out outTangent) &&
             TryParse(InWeightBox.Text, out inWeight) && TryParse(OutWeightBox.Text, out outWeight));
        if (!int.TryParse(FrameBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int frame) ||
            frame < 0 || frame > _maxFrame ||
            (frame != _initialFrame && _occupiedFrames.Contains(frame)) ||
            !TryParse(ValueBox.Text, out float value) || !tangentsOk)
        {
            ShowError();
            return;
        }
        Result = new CurveKeyResult
        {
            Frame = frame,
            Value = value,
            InTangent = _editTangents ? inTangent : _initialInTangent,
            OutTangent = _editTangents ? outTangent : _initialOutTangent,
            InWeight = _editTangents ? Math.Clamp(inWeight, AnimationEditSession.MinWeight, AnimationEditSession.MaxWeight) : _initialInWeight,
            OutWeight = _editTangents ? Math.Clamp(outWeight, AnimationEditSession.MinWeight, AnimationEditSession.MaxWeight) : _initialOutWeight
        };
        DialogResult = true;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => DialogResult = false;
}
