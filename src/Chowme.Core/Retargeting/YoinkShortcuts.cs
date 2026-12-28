using System.Text.Json;

namespace Chowme.Core;

/// <summary>Modifier keys of a shortcut, independent of the UI framework.</summary>
[Flags]
public enum ShortcutModifiers
{
    None = 0,
    Control = 1,
    Alt = 2,
    Shift = 4,
    Windows = 8
}

/// <summary>One key combination: modifiers plus a canonical key name (WPF Key names such as Z, F2, Up, Delete, D1).</summary>
public readonly record struct ShortcutBinding(ShortcutModifiers Modifiers, string Key);

/// <summary>Actions that can be bound to a keyboard shortcut in the Yoink window.</summary>
public enum YoinkShortcutAction
{
    Undo,
    SaveProfile,
    Duplicate,
    Rename,
    MoveUp,
    MoveDown,
    Remove,
    Help,
    Close
}

/// <summary>JSON shape of the Yoink shortcuts file. Missing actions keep their default shortcut; an empty text disables an action.</summary>
public sealed class YoinkShortcutConfig
{
    public int Version { get; set; } = YoinkShortcuts.CurrentVersion;
    public Dictionary<string, string> Shortcuts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Keyboard shortcuts of the Yoink window. Defaults are the original shortcuts; a JSON file can override or disable them.
/// Keys use WPF names (Z, F2, Up, Delete, D1, NumPad0); modifiers are Ctrl (or Control), Alt, Shift and Win.
/// </summary>
public sealed class YoinkShortcuts
{
    public const int CurrentVersion = 1;

    /// <summary>Default shortcut text for each action.</summary>
    public static readonly IReadOnlyDictionary<YoinkShortcutAction, string> DefaultTexts = new Dictionary<YoinkShortcutAction, string>
    {
        [YoinkShortcutAction.Undo] = "Ctrl+Z",
        [YoinkShortcutAction.SaveProfile] = "Ctrl+S",
        [YoinkShortcutAction.Duplicate] = "Ctrl+D",
        [YoinkShortcutAction.Rename] = "F2",
        [YoinkShortcutAction.MoveUp] = "Alt+Up",
        [YoinkShortcutAction.MoveDown] = "Alt+Down",
        [YoinkShortcutAction.Remove] = "Delete",
        [YoinkShortcutAction.Help] = "F1",
        [YoinkShortcutAction.Close] = "Escape"
    };

    private readonly Dictionary<YoinkShortcutAction, ShortcutBinding?> _bindings = new();
    private readonly Dictionary<YoinkShortcutAction, string> _texts = new();

    /// <summary>Current binding per action; null means the action has no shortcut.</summary>
    public IReadOnlyDictionary<YoinkShortcutAction, ShortcutBinding?> Bindings => _bindings;

    /// <summary>Canonical text of the shortcut for an action, or an empty string when the action is disabled.</summary>
    public string TextFor(YoinkShortcutAction action) => _texts.TryGetValue(action, out string? text) ? text : "";

    /// <summary>Shortcuts with the default values.</summary>
    public static YoinkShortcuts Default()
    {
        var result = new YoinkShortcuts();
        foreach (var action in Enum.GetValues<YoinkShortcutAction>())
        {
            if (TryParse(DefaultTexts[action], out var binding))
            {
                result._bindings[action] = binding;
                result._texts[action] = Format(binding);
            }
            else
            {
                result._bindings[action] = null;
                result._texts[action] = "";
            }
        }
        return result;
    }

    /// <summary>Parses text such as "Ctrl+Shift+Z", "Alt+Up", "F2" or "Del". An empty text is not a valid binding (use it in the file to disable an action).</summary>
    public static bool TryParse(string? text, out ShortcutBinding binding)
    {
        binding = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string[] parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return false;
        ShortcutModifiers modifiers = ShortcutModifiers.None;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                    modifiers |= ShortcutModifiers.Control;
                    break;
                case "alt":
                    modifiers |= ShortcutModifiers.Alt;
                    break;
                case "shift":
                    modifiers |= ShortcutModifiers.Shift;
                    break;
                case "win":
                case "windows":
                case "meta":
                    modifiers |= ShortcutModifiers.Windows;
                    break;
                default:
                    return false;
            }
        }
        string? key = CanonicalKey(parts[^1]);
        if (key == null) return false;
        binding = new ShortcutBinding(modifiers, key);
        return true;
    }

    /// <summary>Canonical text of a binding, for example "Ctrl+Alt+Up".</summary>
    public static string Format(ShortcutBinding binding)
    {
        var parts = new List<string>(5);
        if ((binding.Modifiers & ShortcutModifiers.Control) != 0) parts.Add("Ctrl");
        if ((binding.Modifiers & ShortcutModifiers.Alt) != 0) parts.Add("Alt");
        if ((binding.Modifiers & ShortcutModifiers.Shift) != 0) parts.Add("Shift");
        if ((binding.Modifiers & ShortcutModifiers.Windows) != 0) parts.Add("Win");
        parts.Add(binding.Key);
        return string.Join("+", parts);
    }

    /// <summary>
    /// Reads shortcuts from JSON. Actions that are not listed keep their defaults and an empty shortcut disables the action.
    /// Invalid entries, unknown actions and conflicts are reported in <paramref name="warnings"/> and use the default shortcut.
    /// </summary>
    public static YoinkShortcuts FromJson(string? json, out List<string> warnings)
    {
        warnings = new List<string>();
        YoinkShortcutConfig? config = null;
        if (!string.IsNullOrWhiteSpace(json))
        {
            var options = new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            };
            try
            {
                config = JsonSerializer.Deserialize<YoinkShortcutConfig>(json, options);
            }
            catch (JsonException)
            {
                warnings.Add("Invalid JSON");
            }
        }

        var overrides = new Dictionary<YoinkShortcutAction, ShortcutBinding?>();
        if (config?.Shortcuts != null)
        {
            foreach (var pair in config.Shortcuts)
            {
                if (int.TryParse(pair.Key, out _) || !Enum.TryParse(pair.Key, true, out YoinkShortcutAction action) || !Enum.IsDefined(action))
                {
                    warnings.Add($"Unknown shortcut action '{pair.Key}'");
                    continue;
                }
                string value = pair.Value ?? "";
                if (string.IsNullOrWhiteSpace(value) || value.Equals("none", StringComparison.OrdinalIgnoreCase) || value.Equals("disabled", StringComparison.OrdinalIgnoreCase))
                {
                    overrides[action] = null;
                    continue;
                }
                if (!TryParse(value, out var binding))
                {
                    warnings.Add($"Invalid shortcut '{value}' for {action}");
                    continue;
                }
                overrides[action] = binding;
            }
        }

        var actions = Enum.GetValues<YoinkShortcutAction>();
        var result = new YoinkShortcuts();
        var claimed = new Dictionary<ShortcutBinding, YoinkShortcutAction>();
        var assigned = new HashSet<YoinkShortcutAction>();

        // Explicit user bindings claim their keys first.
        foreach (var action in actions)
        {
            if (!overrides.TryGetValue(action, out var binding)) continue;
            if (binding is { } chosen)
            {
                if (claimed.TryGetValue(chosen, out var other))
                {
                    warnings.Add($"Shortcut {Format(chosen)} is used by {other} and {action}; {action} keeps its default");
                    continue;
                }
                claimed[chosen] = action;
                result._bindings[action] = chosen;
                result._texts[action] = Format(chosen);
            }
            else
            {
                result._bindings[action] = null;
                result._texts[action] = "";
            }
            assigned.Add(action);
        }

        // The remaining actions get their default shortcut; a default whose key is claimed by a custom binding is disabled.
        foreach (var action in actions)
        {
            if (assigned.Contains(action)) continue;
            if (TryParse(DefaultTexts[action], out var fallback) && !claimed.ContainsKey(fallback))
            {
                claimed[fallback] = action;
                result._bindings[action] = fallback;
                result._texts[action] = Format(fallback);
            }
            else
            {
                warnings.Add($"Default shortcut for {action} conflicts with a custom shortcut; {action} is disabled");
                result._bindings[action] = null;
                result._texts[action] = "";
            }
        }
        return result;
    }

    /// <summary>Writes every action with its current shortcut text; empty text means disabled.</summary>
    public string ToJson()
    {
        var config = new YoinkShortcutConfig { Version = CurrentVersion };
        foreach (var action in Enum.GetValues<YoinkShortcutAction>())
            config.Shortcuts[action.ToString()] = TextFor(action);
        return JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>Saves the shortcuts file. Returns false when the file cannot be written.</summary>
    public bool Save(string path)
    {
        try
        {
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(path, ToJson());
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Loads the shortcuts file; when the file does not exist, writes one with the default shortcuts.</summary>
    public static YoinkShortcuts LoadOrCreate(string path, out List<string> warnings)
    {
        warnings = new List<string>();
        try
        {
            if (!File.Exists(path))
            {
                var defaults = Default();
                defaults.Save(path);
                return defaults;
            }
            return FromJson(File.ReadAllText(path), out warnings);
        }
        catch
        {
            warnings.Add("Could not read the shortcuts file; defaults are used");
            return Default();
        }
    }

    private static string? CanonicalKey(string token)
    {
        string text = token.Trim();
        if (text.Length == 0) return null;
        if (text.Length == 1)
        {
            char c = char.ToUpperInvariant(text[0]);
            if (c >= 'A' && c <= 'Z') return c.ToString();
            if (c >= '0' && c <= '9') return "D" + c;
            return null;
        }
        string lower = text.ToLowerInvariant();
        switch (lower)
        {
            case "del":
            case "delete":
                return "Delete";
            case "esc":
            case "escape":
                return "Escape";
            case "return":
            case "enter":
                return "Enter";
            case "space":
            case "spacebar":
                return "Space";
            case "up":
            case "arrowup":
                return "Up";
            case "down":
            case "arrowdown":
                return "Down";
            case "left":
            case "arrowleft":
                return "Left";
            case "right":
            case "arrowright":
                return "Right";
            case "pgup":
            case "pageup":
                return "PageUp";
            case "pgdn":
            case "pagedown":
                return "PageDown";
            case "ins":
            case "insert":
                return "Insert";
            case "back":
            case "backspace":
                return "Backspace";
            case "tab":
                return "Tab";
            case "home":
                return "Home";
            case "end":
                return "End";
            case "prtsc":
            case "printscreen":
                return "PrintScreen";
            case "pause":
                return "Pause";
        }
        if (lower.Length == 2 && lower[0] == 'd' && lower[1] >= '0' && lower[1] <= '9')
            return "D" + lower[1];
        if (lower.Length >= 2 && lower[0] == 'f' && int.TryParse(lower[1..], out int functionKey) && functionKey >= 1 && functionKey <= 24)
            return "F" + functionKey;
        if (lower.StartsWith("numpad", StringComparison.Ordinal) && int.TryParse(lower[6..], out int numPad) && numPad >= 0 && numPad <= 9)
            return "NumPad" + numPad;
        return null;
    }
}
