using System.Windows.Input;

namespace Chowme.Services;

public sealed record ShortcutDef(string Id, string Category, string DefaultGesture);

/// <summary>Keyboard action table and user-customizable key bindings (stored in settings.json).</summary>
public static class Shortcuts
{
    public static readonly ShortcutDef[] Actions =
    {
        new("view.fit", "view", "F"),
        new("view.reset", "view", "R"),
        new("view.ortho", "view", "O"),
        new("view.fly", "view", "V"),
        new("tools.grid", "tools", "G"),
        new("tools.wire", "tools", "W"),
        new("tools.shadows", "tools", "T"),
        new("tools.measure", "tools", "M"),
        new("tools.clearMeasure", "tools", "Shift+M"),
        new("tools.cycleUnit", "tools", "U"),
        new("anim.playPause", "tools", "Space"),
        new("edit.undo", "tools", "Ctrl+Z"),
        new("edit.redo", "tools", "Ctrl+Y"),
        new("compare.toggle", "compare", "C"),
        new("compare.syncCamera", "compare", "Y"),
        new("file.open", "file", "Ctrl+O"),
        new("file.screenshot", "file", "F12"),
        new("app.presentation", "file", "F11"),
        new("app.settings", "file", "Ctrl+OemComma"),
    };

    /// <summary>Categories in the order shown in the Settings window.</summary>
    public static readonly string[] Categories = { "view", "tools", "compare", "file" };

    private static readonly Dictionary<string, string> Bindings = new();

    public static void Load(AppSettings settings)
    {
        Bindings.Clear();
        foreach (var action in Actions)
        {
            if (settings.Shortcuts.TryGetValue(action.Id, out string? custom) && custom != null)
                Bindings[action.Id] = NormalizeStored(custom);
            else
                Bindings[action.Id] = action.DefaultGesture;
        }
    }

    public static string GetGesture(string actionId) => Bindings.TryGetValue(actionId, out string? g) ? g : "";

    /// <summary>Assigns a gesture and removes the same gesture from any other action.</summary>
    public static void SetGesture(string actionId, string gesture)
    {
        gesture = NormalizeStored(gesture);
        if (gesture.Length > 0)
        {
            foreach (var action in Actions)
            {
                if (action.Id != actionId && string.Equals(GetGesture(action.Id), gesture, StringComparison.OrdinalIgnoreCase))
                    Bindings[action.Id] = "";
            }
        }
        Bindings[actionId] = gesture;
    }

    public static void ResetAll()
    {
        foreach (var action in Actions) Bindings[action.Id] = action.DefaultGesture;
    }

    public static void WriteTo(AppSettings settings)
    {
        settings.Shortcuts = new Dictionary<string, string>(Bindings);
    }

    public static bool TryMatch(Key key, ModifierKeys mods, out string actionId)
    {
        actionId = "";
        string gesture = Canonical(key, mods);
        if (gesture.Length == 0) return false;
        foreach (var action in Actions)
        {
            if (string.Equals(GetGesture(action.Id), gesture, StringComparison.OrdinalIgnoreCase))
            {
                actionId = action.Id;
                return true;
            }
        }
        return false;
    }

    public static bool IsModifierKey(Key key) => key is
        Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
        or Key.LWin or Key.RWin or Key.System or Key.None;

    /// <summary>Builds the canonical binding text for a key press, or "" for a bare modifier.</summary>
    public static string Canonical(Key key, ModifierKeys mods)
    {
        if (IsModifierKey(key)) return "";
        string name = KeyName(key);
        if (name.Length == 0) return "";
        string result = "";
        if (mods.HasFlag(ModifierKeys.Control)) result += "Ctrl+";
        if (mods.HasFlag(ModifierKeys.Alt)) result += "Alt+";
        if (mods.HasFlag(ModifierKeys.Shift)) result += "Shift+";
        return result + name;
    }

    /// <summary>Converts a binding to text for the UI (Ctrl+OemComma becomes Ctrl+,).</summary>
    public static string Display(string gesture)
    {
        if (string.IsNullOrEmpty(gesture)) return "";
        string result = "";
        foreach (string part in gesture.Split('+'))
        {
            if (part.Length == 0) continue;
            result += (result.Length > 0 ? "+" : "") + FriendlyKeyName(part);
        }
        return result;
    }

    private static string NormalizeStored(string gesture)
    {
        gesture = (gesture ?? "").Trim();
        if (gesture.Length == 0) return "";
        bool ctrl = false, alt = false, shift = false;
        string keyPart = "";
        foreach (string raw in gesture.Split('+'))
        {
            string part = raw.Trim();
            if (part.Length == 0) { if (raw.Length == 0) keyPart = "OemPlus"; continue; }
            switch (part.ToLowerInvariant())
            {
                case "ctrl":
                case "control": ctrl = true; break;
                case "alt": alt = true; break;
                case "shift": shift = true; break;
                default: keyPart = part; break;
            }
        }
        if (keyPart.Length == 0) return "";
        if (!Enum.TryParse(keyPart, true, out Key key)) return "";
        return Canonical(key, (ctrl ? ModifierKeys.Control : 0) | (alt ? ModifierKeys.Alt : 0) | (shift ? ModifierKeys.Shift : 0));
    }

    private static string KeyName(Key key)
    {
        if (key >= Key.D0 && key <= Key.D9) return ((char)('0' + (key - Key.D0))).ToString();
        if (key >= Key.NumPad0 && key <= Key.NumPad9) return "NumPad" + (key - Key.NumPad0);
        return key.ToString();
    }

    private static string FriendlyKeyName(string name)
    {
        return name switch
        {
            "OemComma" => ",",
            "OemPeriod" => ".",
            "OemMinus" => "-",
            "OemPlus" => "=",
            "Oem1" => ";",
            "Oem2" => "/",
            "Oem3" => "`",
            "Oem4" => "[",
            "Oem5" => "\\",
            "Oem6" => "]",
            "Oem7" => "'",
            "Oem8" => "#",
            "Return" => "Enter",
            "Escape" => "Esc",
            "Back" => "Backspace",
            "Capital" => "Caps Lock",
            "Next" => "Page Down",
            "Prior" => "Page Up",
            "Snapshot" => "Print Screen",
            _ => name
        };
    }
}
