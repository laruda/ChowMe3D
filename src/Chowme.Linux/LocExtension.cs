using Avalonia.Markup.Xaml;
using Chowme.Services;

namespace Chowme.Linux;

/// <summary>XAML markup extension that reads a text from the shared Loc table.</summary>
public sealed class LocExtension : MarkupExtension
{
    public LocExtension() { }

    public LocExtension(string key) => Key = key;

    public string Key { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) => Loc.T(Key);
}
