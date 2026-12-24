using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Chowme.Services;

namespace Chowme;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        TitleText.Text = "Chowme 3D";
        VersionText.Text = Loc.T("about.version");
        TaglineText.Text = Loc.T("about.tagline");
        AuthorText.Text = Loc.T("about.author");
        XLinkText.Text = Loc.T("about.x");
        ToolTipService.SetToolTip(XLink, "https://x.com/CruelBoxDevs");
        TechText.Text = Loc.T("about.tech");
        CloseBtn.Content = Loc.T("about.close");
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
        };
    }

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void OnXLinkClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://x.com/CruelBoxDevs") { UseShellExecute = true });
        }
        catch { /* opening the browser is best effort */ }
    }
}
