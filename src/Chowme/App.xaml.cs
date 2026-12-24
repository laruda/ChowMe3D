using System.IO;
using System.Windows;

namespace Chowme;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
                System.Diagnostics.Debug.WriteLine(ex);
        };
        DispatcherUnhandledException += (_, args) =>
        {
            try
            {
                string detail = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}{Environment.NewLine}{args.Exception}";
                if (args.Exception is System.Windows.Markup.XamlParseException xe)
                    detail = $"XAML line {xe.LineNumber}:{xe.LinePosition} uri={xe.BaseUri}{Environment.NewLine}" + detail;
                File.AppendAllText(Path.Combine(Path.GetTempPath(), "chowme-error.log"), detail + Environment.NewLine + Environment.NewLine);
            }
            catch { /* logging must never block the message box */ }
            try { MessageBox.Show(args.Exception.Message, "Chowme 3D", MessageBoxButton.OK, MessageBoxImage.Error); } catch { /* ignore */ }
            args.Handled = true;
        };
        Services.ThemeManager.Apply(Services.AppSettings.Load().Theme);
        base.OnStartup(e);
    }
}
