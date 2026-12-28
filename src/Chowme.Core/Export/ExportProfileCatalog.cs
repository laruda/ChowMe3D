namespace Chowme.Core;

/// <summary>Custom export profiles stored on disk, plus the selected profile name.</summary>
public sealed class ExportProfileCatalog
{
    private readonly string _path;
    private readonly List<ExportProfile> _custom;

    public string SelectedName { get; private set; } = "Default";
    public IReadOnlyList<ExportProfile> CustomProfiles => _custom;
    public bool SelectedIsCustom => IsCustom(SelectedName);

    public ExportProfileCatalog(string path, string? selectedName)
    {
        _path = path;
        _custom = ExportProfiles.Load(path);
        SelectedName = Find(selectedName)?.Name ?? "Default";
    }

    /// <summary>Built-in profiles first, then custom ones that do not replace a built-in.</summary>
    public List<ExportProfile> All() => ExportProfiles.Combine(_custom);

    public ExportProfile? Find(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        string trimmed = name.Trim();
        return All().FirstOrDefault(p => string.Equals(p.Name, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    public bool IsCustom(string? name) =>
        !string.IsNullOrWhiteSpace(name)
        && _custom.Any(p => string.Equals(p.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    public ExportProfile? Select(string? name)
    {
        var profile = Find(name);
        if (profile != null) SelectedName = profile.Name;
        return profile;
    }

    public string SuggestName() => SelectedIsCustom ? SelectedName : "MyEngine";

    public ExportProfile Save(string name, string? format, string? fps, ExportOptions options)
    {
        var profile = new ExportProfile
        {
            Name = string.IsNullOrWhiteSpace(name) ? "Default" : name.Trim(),
            Format = string.IsNullOrWhiteSpace(format) ? "fbx" : format,
            Fps = string.IsNullOrWhiteSpace(fps) ? "30" : fps,
            Options = (options ?? new ExportOptions()).Clone()
        };
        ExportProfiles.Upsert(_custom, profile);
        ExportProfiles.Save(_path, _custom);
        SelectedName = profile.Name;
        return profile;
    }

    /// <summary>Deletes a custom profile and its file entry. Returns false for a built-in profile.</summary>
    public bool Delete(string name)
    {
        if (!IsCustom(name)) return false;
        var removed = Find(name);
        ExportProfiles.Remove(_custom, name);
        ExportProfiles.Save(_path, _custom);
        if (removed != null && string.Equals(SelectedName, removed.Name, StringComparison.OrdinalIgnoreCase))
            SelectedName = "Default";
        return true;
    }
}
