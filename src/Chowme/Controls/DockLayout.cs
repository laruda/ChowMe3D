using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Chowme.Controls;

/// <summary>Drop zone of a panel tab over a target pane.</summary>
public enum DockZone { Left, Right, Top, Bottom, Center }

/// <summary>Node of the Animation Editor dock layout tree.</summary>
public abstract class DockNode { }

/// <summary>A pane with one or more panels shown as tabs. <see cref="Active"/> is the visible tab.</summary>
public sealed class DockTabs : DockNode
{
    public List<string> Panels { get; set; } = new();
    public string? Active { get; set; }
}

/// <summary>Two nodes side by side or one above the other. <see cref="Vertical"/> true means rows
/// (first on top, second below). <see cref="Ratio"/> is the share of the first node (0.15..0.85).</summary>
public sealed class DockSplit : DockNode
{
    public bool Vertical { get; set; }
    public double Ratio { get; set; } = 0.5;
    public DockNode First { get; set; } = new DockTabs();
    public DockNode Second { get; set; } = new DockTabs();
}

/// <summary>Position and size (in device independent pixels) of a panel in its own floating window.</summary>
public sealed class DockFloating
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; } = 480;
    public double Height { get; set; } = 360;
}

/// <summary>
/// Layout of the Animation Editor panels: properties/dopesheet, curves, 3D preview and animation assistant.
/// The model is pure data: it moves panels between panes, groups them as tabs, splits panes on any edge and
/// saves or loads itself as JSON. The default layout separates the animation assistant from the preview.
/// </summary>
public sealed class DockLayout
{
    public const string Sheet = "sheet";
    public const string Curves = "curves";
    public const string Preview = "preview";
    public const string Assistant = "assistant";
    public const string Ik = "ik";
    public const double MinRatio = 0.15;
    public const double MaxRatio = 0.85;
    public const double MinFloatWidth = 260;
    public const double MinFloatHeight = 180;
    /// <summary>Panels that are always part of the editor layout.</summary>
    public static readonly string[] PanelIds = { Sheet, Curves, Preview, Assistant };
    /// <summary>Every panel the dock can host: the core panels plus optional ones such as the IK window.</summary>
    public static readonly string[] AllPanelIds = { Sheet, Curves, Preview, Assistant, Ik };

    public DockNode Root { get; set; } = new DockTabs();

    /// <summary>Panels shown in their own window. A floating panel stays in the layout tree so docking it
    /// back returns it to its place; only the window geometry is stored here.</summary>
    public Dictionary<string, DockFloating> Floating { get; set; } = new();

    /// <summary>Floating window geometry per monitor and DPI scale (key: display|dpi). When a panel floats on a
    /// display with a saved entry, that geometry is restored instead of the generic <see cref="Floating"/> one.</summary>
    public Dictionary<string, Dictionary<string, DockFloating>> FloatingByDisplay { get; set; } = new();

    public bool IsFloating(string panelId) => Floating.ContainsKey(panelId);

    /// <summary>Stores the floating geometry for a display key (monitor name + DPI) and as the current geometry.</summary>
    public void SetFloatingForDisplay(string displayKey, string panelId, double left, double top, double width, double height)
    {
        SetFloating(panelId, left, top, width, height);
        if (string.IsNullOrWhiteSpace(displayKey) || !Floating.TryGetValue(panelId, out var rect)) return;
        if (!FloatingByDisplay.TryGetValue(displayKey, out var bucket))
        {
            bucket = new Dictionary<string, DockFloating>();
            FloatingByDisplay[displayKey] = bucket;
        }
        bucket[panelId] = CloneFloating(rect);
    }

    /// <summary>Geometry to use for a floating panel on the given display: the display-specific entry when it
    /// exists, otherwise the generic floating rectangle.</summary>
    public DockFloating? ResolveFloating(string displayKey, string panelId)
    {
        if (!string.IsNullOrWhiteSpace(displayKey) && FloatingByDisplay.TryGetValue(displayKey, out var bucket) &&
            bucket.TryGetValue(panelId, out var specific))
            return specific;
        return Floating.TryGetValue(panelId, out var rect) ? rect : null;
    }

    private static DockFloating CloneFloating(DockFloating rect) => new()
    {
        Left = rect.Left,
        Top = rect.Top,
        Width = rect.Width,
        Height = rect.Height
    };

    /// <summary>Marks a panel as floating and stores its window rectangle. Values are clamped to safe limits.</summary>
    public void SetFloating(string panelId, double left, double top, double width, double height)
    {
        if (Array.IndexOf(AllPanelIds, panelId) < 0) return;
        if (!double.IsFinite(left) || !double.IsFinite(top)) return;
        Floating[panelId] = new DockFloating
        {
            Left = Math.Clamp(left, -100000, 100000),
            Top = Math.Clamp(top, -100000, 100000),
            Width = Math.Clamp(double.IsFinite(width) ? width : 480, MinFloatWidth, 6000),
            Height = Math.Clamp(double.IsFinite(height) ? height : 360, MinFloatHeight, 4000)
        };
    }

    /// <summary>Docks a floating panel back into the editor layout.</summary>
    public bool RemoveFloating(string panelId)
    {
        foreach (var bucket in FloatingByDisplay.Values) bucket.Remove(panelId);
        return Floating.Remove(panelId);
    }

    /// <summary>Adds an optional panel as a new pane on the right of the layout when it is not in the tree yet.</summary>
    public bool AddPanel(string panelId)
    {
        if (Array.IndexOf(AllPanelIds, panelId) < 0 || FindTabs(panelId) != null) return false;
        Root = Split(false, 0.72, Root, Leaf(panelId));
        return true;
    }

    /// <summary>Removes an optional panel from the layout tree and clears its floating geometry.</summary>
    public bool RemovePanel(string panelId)
    {
        if (FindTabs(panelId) == null) return false;
        if (Array.IndexOf(PanelIds, panelId) >= 0) return false;
        RemoveFloating(panelId);
        var root = RemovePanelNode(Root, panelId);
        if (root == null) return false;
        Root = root;
        return true;
    }

    public static DockLayout CreateDefault() => new()
    {
        Root = Split(false, 0.78,
            Split(true, 0.62, Leaf(Sheet), Leaf(Curves)),
            Split(true, 0.56, Leaf(Preview), Leaf(Assistant)))
    };

    public static DockTabs Leaf(string id) => new() { Panels = new List<string> { id }, Active = id };

    public static DockSplit Split(bool vertical, double ratio, DockNode first, DockNode second) =>
        new() { Vertical = vertical, Ratio = ratio, First = first, Second = second };

    /// <summary>Pane that contains the panel, or null.</summary>
    public DockTabs? FindTabs(string panelId) => FindTabs(Root, panelId);

    private static DockTabs? FindTabs(DockNode? node, string panelId)
    {
        switch (node)
        {
            case DockTabs tabs:
                return tabs.Panels.Contains(panelId) ? tabs : null;
            case DockSplit split:
                return FindTabs(split.First, panelId) ?? FindTabs(split.Second, panelId);
            default:
                return null;
        }
    }

    /// <summary>Shows a panel tab. Returns false when the panel is not in the layout.</summary>
    public bool SetActive(string panelId)
    {
        var tabs = FindTabs(panelId);
        if (tabs == null) return false;
        tabs.Active = panelId;
        return true;
    }

    /// <summary>Moves a panel next to or into the pane of another panel. Center groups both as tabs;
    /// Left, Right, Top and Bottom split the target pane. Returns true when the layout changed.</summary>
    public bool MovePanel(string panelId, string targetPanelId, DockZone zone)
    {
        if (string.IsNullOrEmpty(panelId) || string.IsNullOrEmpty(targetPanelId) || panelId == targetPanelId) return false;
        var source = FindTabs(Root, panelId);
        if (source == null || FindTabs(Root, targetPanelId) == null) return false;
        bool wasFloating = Floating.ContainsKey(panelId);
        if (zone == DockZone.Center && source.Panels.Contains(targetPanelId) && !wasFloating) return false;
        var root = RemovePanelNode(Root, panelId);
        if (root == null) return false;
        Root = root;
        var target = FindTabs(Root, targetPanelId);
        if (target == null) return false;
        if (zone == DockZone.Center)
        {
            if (!target.Panels.Contains(panelId)) target.Panels.Add(panelId);
            target.Active = panelId;
            Floating.Remove(panelId);
            return true;
        }
        var leaf = Leaf(panelId);
        bool before = zone == DockZone.Left || zone == DockZone.Top;
        bool vertical = zone == DockZone.Top || zone == DockZone.Bottom;
        var split = Split(vertical, 0.5, before ? leaf : target, before ? target : leaf);
        if (ReferenceEquals(Root, target))
        {
            Root = split;
            Floating.Remove(panelId);
            return true;
        }
        if (!ReplaceNode(Root, target, split)) return false;
        Floating.Remove(panelId);
        return true;
    }

    private static DockNode? RemovePanelNode(DockNode? node, string panelId)
    {
        switch (node)
        {
            case DockTabs tabs:
                if (!tabs.Panels.Remove(panelId)) return tabs;
                if (tabs.Active == panelId)
                    tabs.Active = tabs.Panels.Count > 0 ? tabs.Panels[0] : null;
                return tabs.Panels.Count == 0 ? null : tabs;
            case DockSplit split:
            {
                var first = RemovePanelNode(split.First, panelId);
                if (first == null) return split.Second;
                split.First = first;
                var second = RemovePanelNode(split.Second, panelId);
                if (second == null) return split.First;
                split.Second = second;
                return split;
            }
            default:
                return node;
        }
    }

    private static bool ReplaceNode(DockNode? node, DockNode old, DockNode replacement)
    {
        if (node is not DockSplit split) return false;
        if (ReferenceEquals(split.First, old)) { split.First = replacement; return true; }
        if (ReferenceEquals(split.Second, old)) { split.Second = replacement; return true; }
        return ReplaceNode(split.First, old, replacement) || ReplaceNode(split.Second, old, replacement);
    }

    /// <summary>Tree must hold every core panel exactly once (optional panels at most once), with finite ratios in range.</summary>
    public static bool Validate(DockLayout? layout)
    {
        if (layout?.Root == null) return false;
        var seen = new List<string>();
        if (!Collect(layout.Root, seen, 0)) return false;
        if (seen.Count != seen.Distinct().Count()) return false;
        foreach (var id in PanelIds)
            if (seen.FindAll(x => x == id).Count != 1) return false;
        foreach (var id in seen)
            if (Array.IndexOf(AllPanelIds, id) < 0) return false;
        if (layout.Floating == null) layout.Floating = new Dictionary<string, DockFloating>();
        foreach (var id in layout.Floating.Keys.ToList())
        {
            var rect = layout.Floating[id];
            if (Array.IndexOf(AllPanelIds, id) < 0 || rect == null || !double.IsFinite(rect.Left) || !double.IsFinite(rect.Top))
            {
                layout.Floating.Remove(id);
                continue;
            }
            ClampFloating(rect);
        }
        if (layout.FloatingByDisplay == null) layout.FloatingByDisplay = new Dictionary<string, Dictionary<string, DockFloating>>();
        foreach (var displayKey in layout.FloatingByDisplay.Keys.ToList())
        {
            var bucket = layout.FloatingByDisplay[displayKey];
            if (string.IsNullOrWhiteSpace(displayKey) || bucket == null)
            {
                layout.FloatingByDisplay.Remove(displayKey);
                continue;
            }
            foreach (var id in bucket.Keys.ToList())
            {
                var rect = bucket[id];
                if (!layout.Floating.ContainsKey(id) || rect == null || !double.IsFinite(rect.Left) || !double.IsFinite(rect.Top))
                {
                    bucket.Remove(id);
                    continue;
                }
                ClampFloating(rect);
            }
            if (bucket.Count == 0) layout.FloatingByDisplay.Remove(displayKey);
        }
        return true;
    }

    private static void ClampFloating(DockFloating rect)
    {
        rect.Left = Math.Clamp(rect.Left, -100000, 100000);
        rect.Top = Math.Clamp(rect.Top, -100000, 100000);
        rect.Width = Math.Clamp(double.IsFinite(rect.Width) ? rect.Width : 480, MinFloatWidth, 6000);
        rect.Height = Math.Clamp(double.IsFinite(rect.Height) ? rect.Height : 360, MinFloatHeight, 4000);
    }

    private static bool Collect(DockNode? node, List<string> seen, int depth)
    {
        if (node == null || depth > 32) return false;
        switch (node)
        {
            case DockTabs tabs:
                if (tabs.Panels.Count == 0) return false;
                foreach (var panel in tabs.Panels)
                {
                    if (string.IsNullOrEmpty(panel)) return false;
                    seen.Add(panel);
                }
                if (tabs.Active == null || !tabs.Panels.Contains(tabs.Active)) tabs.Active = tabs.Panels[0];
                return true;
            case DockSplit split:
                if (!double.IsFinite(split.Ratio)) return false;
                split.Ratio = Math.Clamp(split.Ratio, MinRatio, MaxRatio);
                return Collect(split.First, seen, depth + 1) && Collect(split.Second, seen, depth + 1);
            default:
                return false;
        }
    }

    public string ToJson()
    {
        var root = NodeToJson(Root);
        if (root == null) return "";
        var obj = new JsonObject { ["version"] = 1, ["root"] = root };
        if (Floating.Count > 0)
        {
            var floating = new JsonObject();
            foreach (var pair in Floating)
            {
                floating[pair.Key] = new JsonObject
                {
                    ["left"] = Math.Round(pair.Value.Left, 1),
                    ["top"] = Math.Round(pair.Value.Top, 1),
                    ["width"] = Math.Round(pair.Value.Width, 1),
                    ["height"] = Math.Round(pair.Value.Height, 1)
                };
            }
            obj["floating"] = floating;
        }
        if (FloatingByDisplay.Count > 0)
        {
            var displays = new JsonObject();
            foreach (var display in FloatingByDisplay)
            {
                if (display.Value.Count == 0) continue;
                var bucket = new JsonObject();
                foreach (var pair in display.Value)
                {
                    bucket[pair.Key] = new JsonObject
                    {
                        ["left"] = Math.Round(pair.Value.Left, 1),
                        ["top"] = Math.Round(pair.Value.Top, 1),
                        ["width"] = Math.Round(pair.Value.Width, 1),
                        ["height"] = Math.Round(pair.Value.Height, 1)
                    };
                }
                displays[display.Key] = bucket;
            }
            if (displays.Count > 0) obj["floatingDisplays"] = displays;
        }
        return obj.ToJsonString();
    }

    private static JsonNode? NodeToJson(DockNode? node)
    {
        switch (node)
        {
            case DockTabs tabs:
            {
                var panels = new JsonArray();
                foreach (var panel in tabs.Panels) panels.Add(panel);
                return new JsonObject
                {
                    ["type"] = "tabs",
                    ["active"] = tabs.Active ?? (tabs.Panels.Count > 0 ? tabs.Panels[0] : ""),
                    ["panels"] = panels
                };
            }
            case DockSplit split:
                return new JsonObject
                {
                    ["type"] = "split",
                    ["vertical"] = split.Vertical,
                    ["ratio"] = Math.Round(Math.Clamp(split.Ratio, MinRatio, MaxRatio), 4),
                    ["first"] = NodeToJson(split.First),
                    ["second"] = NodeToJson(split.Second)
                };
            default:
                return null;
        }
    }

    /// <summary>Reads a layout saved by <see cref="ToJson"/>. Returns null for corrupt or incomplete JSON.</summary>
    public static DockLayout? TryParse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            if (JsonNode.Parse(json) is not JsonObject obj) return null;
            var root = ParseNode(obj["root"], 0);
            if (root == null) return null;
            var layout = new DockLayout { Root = root };
            if (obj["floating"] is JsonObject floating)
            {
                foreach (var pair in floating)
                {
                    if (pair.Value is not JsonObject rect) continue;
                    double left = ReadNumber(rect, "left");
                    double top = ReadNumber(rect, "top");
                    if (double.IsNaN(left) || double.IsNaN(top)) continue;
                    layout.Floating[pair.Key] = new DockFloating
                    {
                        Left = left,
                        Top = top,
                        Width = ReadNumber(rect, "width"),
                        Height = ReadNumber(rect, "height")
                    };
                }
            }
            if (obj["floatingDisplays"] is JsonObject displays)
            {
                foreach (var display in displays)
                {
                    if (string.IsNullOrWhiteSpace(display.Key) || display.Value is not JsonObject bucketJson) continue;
                    var bucket = new Dictionary<string, DockFloating>();
                    foreach (var pair in bucketJson)
                    {
                        if (pair.Value is not JsonObject rect) continue;
                        double left = ReadNumber(rect, "left");
                        double top = ReadNumber(rect, "top");
                        if (double.IsNaN(left) || double.IsNaN(top)) continue;
                        bucket[pair.Key] = new DockFloating
                        {
                            Left = left,
                            Top = top,
                            Width = ReadNumber(rect, "width"),
                            Height = ReadNumber(rect, "height")
                        };
                    }
                    if (bucket.Count > 0) layout.FloatingByDisplay[display.Key] = bucket;
                }
            }
            return Validate(layout) ? layout : null;
        }
        catch
        {
            return null;
        }
    }

    private static double ReadNumber(JsonObject obj, string name) =>
        obj[name] is JsonValue value && value.TryGetValue<double>(out var number) && double.IsFinite(number)
            ? number
            : double.NaN;

    private static DockNode? ParseNode(JsonNode? node, int depth)
    {
        if (depth > 32 || node is not JsonObject obj) return null;
        string type = obj["type"] is JsonValue tv && tv.TryGetValue<string>(out var t) ? t : "";
        if (type == "tabs")
        {
            if (obj["panels"] is not JsonArray array) return null;
            var tabs = new DockTabs();
            foreach (var item in array)
            {
                if (item is not JsonValue value || !value.TryGetValue<string>(out var id) || string.IsNullOrEmpty(id)) return null;
                tabs.Panels.Add(id);
            }
            if (tabs.Panels.Count == 0) return null;
            string? active = obj["active"] is JsonValue av && av.TryGetValue<string>(out var a) ? a : null;
            tabs.Active = active != null && tabs.Panels.Contains(active) ? active : tabs.Panels[0];
            return tabs;
        }
        if (type == "split")
        {
            bool vertical = obj["vertical"] is JsonValue vv && vv.TryGetValue<bool>(out var b) && b;
            double ratio = 0.5;
            if (obj["ratio"] is JsonValue rv && rv.TryGetValue<double>(out var d) && double.IsFinite(d))
                ratio = Math.Clamp(d, MinRatio, MaxRatio);
            var first = ParseNode(obj["first"], depth + 1);
            var second = ParseNode(obj["second"], depth + 1);
            if (first == null || second == null) return null;
            return new DockSplit { Vertical = vertical, Ratio = ratio, First = first, Second = second };
        }
        return null;
    }
}

/// <summary>Named Animation Editor layout profiles stored in %APPDATA%\Chowme\yoink-editor-layouts.json.</summary>
public static class DockProfileStore
{
    public static Dictionary<string, string> Load(string path)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(path)) return result;
            var data = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
            if (data == null) return result;
            foreach (var pair in data)
                if (!string.IsNullOrWhiteSpace(pair.Key) && !string.IsNullOrWhiteSpace(pair.Value))
                    result[pair.Key.Trim()] = pair.Value;
        }
        catch { /* corrupt profile file: start with no profiles */ }
        return result;
    }

    public static void Save(string path, Dictionary<string, string> profiles)
    {
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, JsonSerializer.Serialize(profiles));
        }
        catch { /* disk error: profiles stay in memory for this session */ }
    }
}
