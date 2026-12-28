using System.Text;

namespace Chowme.Core;

/// <summary>
/// Writes a Unity editor script (AssetPostprocessor) next to the exported FBX.
/// The script reads the model's _events.json sidecar and adds the events to each imported clip.
/// Unity only runs AssetPostprocessor scripts that live inside an Editor folder, so the file goes
/// into an "Editor" subfolder beside the model.
/// </summary>
public static class UnityEventsScript
{
    public const string EditorFolder = "Editor";
    public const string ScriptFileName = "ChowmeEventsPostprocessor.cs";

    /// <summary>Writes the script into &lt;folder&gt;/Editor and returns its path.</summary>
    public static string Write(string folder)
    {
        string editorFolder = Path.Combine(folder, EditorFolder);
        Directory.CreateDirectory(editorFolder);
        string path = Path.Combine(editorFolder, ScriptFileName);
        File.WriteAllText(path, Source, new UTF8Encoding(false));
        return path;
    }

    /// <summary>Text of the Unity AssetPostprocessor script.</summary>
    public const string Source = """
// Chowme 3D events importer for Unity.
// Keep this file inside an Editor folder of the Unity project (next to the FBX export it is in <model folder>/Editor/).
// It reads <model name>_events.json from the FBX folder and adds its events to each matching imported clip.
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

public class ChowmeEventsPostprocessor : AssetPostprocessor
{
    [Serializable]
    public class EventItem
    {
        public float time;
        public float frame;
        public string name;
        public string data;
    }

    [Serializable]
    public class Take
    {
        public string name;
        public float duration;
        public float fps;
        public EventItem[] events;
    }

    [Serializable]
    public class Sidecar
    {
        public int version;
        public string timeUnit;
        public Take[] takes;
    }

    void OnPreprocessAnimation()
    {
        ModelImporter importer = assetImporter as ModelImporter;
        if (importer == null) return;
        if (!assetPath.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase)) return;

        string folder = Path.GetDirectoryName(assetPath) ?? "";
        string jsonPath = Path.Combine(folder, Path.GetFileNameWithoutExtension(assetPath) + "_events.json");
        if (!File.Exists(jsonPath)) return;

        Sidecar sidecar;
        try
        {
            sidecar = JsonUtility.FromJson<Sidecar>(File.ReadAllText(jsonPath));
        }
        catch (Exception e)
        {
            Debug.LogWarning("Chowme events: cannot read " + jsonPath + ": " + e.Message);
            return;
        }
        if (sidecar == null || sidecar.takes == null) return;

        // clipAnimations is empty until the user edits the import settings; defaultClipAnimations has the takes.
        ModelImporterClipAnimation[] clips = importer.clipAnimations;
        if (clips == null || clips.Length == 0) clips = importer.defaultClipAnimations;
        if (clips == null || clips.Length == 0) return;

        bool changed = false;
        foreach (ModelImporterClipAnimation clip in clips)
        {
            if (clip == null) continue;
            Take take = FindTake(sidecar, clip);
            if (take == null || take.events == null || take.events.Length == 0) continue;

            List<AnimationEvent> events = new List<AnimationEvent>();
            if (clip.events != null) events.AddRange(clip.events);

            foreach (EventItem item in take.events)
            {
                if (item == null) continue;
                string function = item.name ?? "";
                if (function.Length == 0) continue;
                float time = Mathf.Max(0f, item.time);

                bool exists = false;
                foreach (AnimationEvent existing in events)
                {
                    if (existing != null && existing.functionName == function && Mathf.Abs(existing.time - time) < 0.0001f)
                    {
                        exists = true;
                        break;
                    }
                }
                if (exists) continue;

                AnimationEvent ev = new AnimationEvent();
                ev.time = time;
                ev.functionName = function;
                ev.stringParameter = item.data ?? "";
                events.Add(ev);
                changed = true;
            }
            clip.events = events.ToArray();
        }

        if (changed)
        {
            importer.clipAnimations = clips;
            Debug.Log("Chowme events: " + jsonPath + " applied to " + assetPath);
        }
    }

    private static Take FindTake(Sidecar sidecar, ModelImporterClipAnimation clip)
    {
        foreach (Take take in sidecar.takes)
        {
            if (take == null || string.IsNullOrEmpty(take.name)) continue;
            if (take.name == clip.name || take.name == clip.takeName) return take;
        }
        foreach (Take take in sidecar.takes)
        {
            if (take == null || string.IsNullOrEmpty(take.name)) continue;
            if (ShortName(take.name) == clip.name || ShortName(take.name) == ShortName(clip.takeName)) return take;
        }
        return null;
    }

    private static string ShortName(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        int cut = value.LastIndexOf('|');
        return cut >= 0 && cut + 1 < value.Length ? value.Substring(cut + 1) : value;
    }
}
#endif
""";
}
