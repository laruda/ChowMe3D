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
            {
                Services.ErrorLog.Write("Unhandled exception", ex);
                System.Diagnostics.Debug.WriteLine(ex);
            }
        };
        DispatcherUnhandledException += (_, args) =>
        {
            string detail = args.Exception is System.Windows.Markup.XamlParseException xe
                ? $"XAML line {xe.LineNumber}:{xe.LinePosition} uri={xe.BaseUri}{Environment.NewLine}{args.Exception}"
                : args.Exception.ToString();
            Services.ErrorLog.Write("Unhandled UI exception", detail);
            try { MessageBox.Show(args.Exception.Message, "Chowme 3D", MessageBoxButton.OK, MessageBoxImage.Error); } catch { /* ignore */ }
            args.Handled = true;
        };
        Services.ThemeManager.Apply(Services.AppSettings.Load().Theme);
        base.OnStartup(e);
    }
}
