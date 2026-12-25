using System.IO;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace Chowme.Linux;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            string? initialFile = desktop.Args?.FirstOrDefault(a => !string.IsNullOrWhiteSpace(a) && File.Exists(a));
            desktop.MainWindow = new MainWindow(initialFile);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
