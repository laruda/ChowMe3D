using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Chowme.Core;

/// <summary>
/// Writes the events and markers of exported takes as a JSON file next to the FBX.
/// Game engines do not read custom properties of the FBX animation stack, so this sidecar
/// is the portable copy for an import script in the engine.
/// </summary>
public static class AnimationEventsExport
{
    public const string FileSuffix = "_events.json";

    public static string SidecarPath(string modelPath)
    {
        string fullPath = Path.GetFullPath(modelPath);
        string folder = Path.GetDirectoryName(fullPath) ?? "";
        return Path.Combine(folder, Path.GetFileNameWithoutExtension(fullPath) + FileSuffix);
    }

    /// <summary>
    /// Writes the sidecar when at least one animation has events or markers.
    /// Returns the written path, or null when there is nothing to write.
    /// </summary>
    public static string? WriteSidecar(string modelPath, IEnumerable<AnimationData> animations)
    {
        string? json = ToJson(animations);
        if (json == null) return null;
        string path = SidecarPath(modelPath);
        File.WriteAllText(path, json, new UTF8Encoding(false));
        return path;
    }

    /// <summary>JSON text for the takes with events or markers, or null when all are empty.</summary>
    public static string? ToJson(IEnumerable<AnimationData> animations)
    {
        var takes = new JsonArray();
        foreach (var anim in animations)
        {
            if (anim.Events.Count == 0 && anim.Markers.Count == 0) continue;
            double fps = anim.Fps > 0 ? anim.Fps : anim.TicksPerSecond;
            var events = new JsonArray();
            foreach (var ev in anim.Events.OrderBy(e => e.Time))
            {
                var item = new JsonObject
                {
                    ["time"] = Math.Round(ev.Time, 6),
                    ["name"] = ev.Name ?? "",
                    ["data"] = ev.Data ?? ""
                };
                if (fps > 0) item["frame"] = Math.Round(ev.Time * fps, 3);
                events.Add(item);
            }
            var markers = new JsonArray();
            foreach (var marker in anim.Markers.OrderBy(m => m.Time))
            {
                var item = new JsonObject
                {
                    ["time"] = Math.Round(marker.Time, 6),
                    ["name"] = marker.Name ?? "",
                    ["note"] = marker.Note ?? ""
                };
                if (fps > 0) item["frame"] = Math.Round(marker.Time * fps, 3);
                markers.Add(item);
            }
            takes.Add(new JsonObject
            {
                ["name"] = anim.Name ?? "",
                ["duration"] = Math.Round(anim.Duration, 6),
                ["fps"] = Math.Round(fps, 6),
                ["events"] = events,
                ["markers"] = markers
            });
        }
        if (takes.Count == 0) return null;
        var root = new JsonObject
        {
            ["version"] = 1,
            ["timeUnit"] = "seconds",
            ["takes"] = takes
        };
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>Formats a time for the event and marker payloads of the FBX stack.</summary>
    public static string FormatTime(double time) => time.ToString("0.######", CultureInfo.InvariantCulture);
}
