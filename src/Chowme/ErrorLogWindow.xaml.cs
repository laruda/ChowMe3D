using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Chowme.Services;

namespace Chowme;

/// <summary>Shows the persistent error log and lets the user open the text file with the default editor.</summary>
public partial class ErrorLogWindow : Window
{
    public ErrorLogWindow()
    {
        InitializeComponent();
        Title = Loc.T("errorlog.title") + " — Chowme 3D";
        TitleText.Text = Loc.T("errorlog.title");
        OpenBtn.Content = Loc.T("errorlog.open");
        RefreshBtn.Content = Loc.T("errorlog.refresh");
        CloseBottomBtn.Content = Loc.T("errorlog.close");
        ToolTipService.SetToolTip(CloseBtn, Loc.T("errorlog.close"));
        RefreshLog();
        Activated += (_, _) => RefreshLog();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private void RefreshLog()
    {
        ErrorLog.EnsureFile();
        PathText.Text = Loc.F("errorlog.file", ErrorLog.LogPath);
        string text = ErrorLog.Read();
        LogText.Text = string.IsNullOrWhiteSpace(text) ? Loc.T("errorlog.empty") : text;
        LogText.ScrollToEnd();
    }

    private void OnHeaderDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void OnRefreshClick(object sender, RoutedEventArgs e) => RefreshLog();

    private void OnOpenClick(object sender, RoutedEventArgs e)
    {
        try
        {
            ErrorLog.EnsureFile();
            Process.Start(new ProcessStartInfo(ErrorLog.LogPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Could not open the error log file", ex);
            MessageBox.Show(this, ex.Message, "Chowme 3D", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
